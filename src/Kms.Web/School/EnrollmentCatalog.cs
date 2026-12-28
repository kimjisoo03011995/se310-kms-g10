using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.School;

public sealed class EnrollmentCatalog(KmsDbContext db, AttendanceScope scope)
{
    internal static readonly (string Code, string Name, int Min, int Max)[] AgeBands =
    [
        ("GNHATRE", "Nhà trẻ bé", 18, 23),
        ("GNHO", "Nhà trẻ lớn", 24, 35),
        ("GMAM", "Mầm", 36, 47),
        ("GCHOI", "Chồi", 48, 59),
        ("GLA", "Lá", 60, 72)
    ];

    private DateOnly CurrentStart => new(scope.Today.Month >= 9 ? scope.Today.Year : scope.Today.Year - 1, 9, 1);

    public async Task EnsureAsync(CancellationToken ct)
    {
        var start = CurrentStart;
        var lockName = "kms-catalog:" + db.Database.GetDbConnection().Database;
        lockName = lockName[..Math.Min(lockName.Length, 64)];
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var acquired = await db.Database.SqlQuery<int>($"SELECT GET_LOCK({lockName}, 10) AS Value").ToListAsync(ct);
            if (acquired.Single() != 1)
                throw new AttendanceFailure(503, "Đang chuẩn bị danh mục năm học. Hãy thử lại.");
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var groups = await db.AgeGroups.ToListAsync(ct);
                foreach (var band in AgeBands)
                {
                    if (groups.Any(x => x.Code == band.Code ||
                        (x.MinimumCompletedMonths <= band.Max && x.MaximumCompletedMonths >= band.Min)))
                        continue;
                    db.AgeGroups.Add(new AgeGroup { Code = band.Code, Name = band.Name,
                        MinimumCompletedMonths = band.Min, MaximumCompletedMonths = band.Max, CapacityLimit = 20 });
                }
                var current = await EnsureYearAsync(start, ct);
                var next = await EnsureYearAsync(start.AddYears(1), ct);
                if (next.StartsOn > scope.Today)
                    await CarryMissingRoomsAsync(current.Id, next.Id, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            finally
            {
                await db.Database.SqlQuery<int>($"SELECT RELEASE_LOCK({lockName}) AS Value").ToListAsync(CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<SchoolYear> EnsureYearAsync(DateOnly start, CancellationToken ct)
    {
        var end = start.AddYears(1).AddDays(-1);
        var year = await db.SchoolYears.OrderBy(x => x.Id)
            .FirstOrDefaultAsync(x => x.StartsOn == start, ct);
        if (year is not null) return year;

        // Keep the existing year in installations with a custom calendar.
        var overlapping = await db.SchoolYears.OrderByDescending(x => x.StartsOn)
            .FirstOrDefaultAsync(x => x.StartsOn <= end && x.EndsOn >= start, ct);
        if (overlapping is not null) return overlapping;

        var previous = await db.SchoolYears.Where(x => x.EndsOn < start)
            .OrderByDescending(x => x.EndsOn).FirstOrDefaultAsync(ct);
        year = new SchoolYear { Code = $"{start.Year}-{end.Year}", StartsOn = start, EndsOn = end };
        db.SchoolYears.Add(year);
        await db.SaveChangesAsync(ct);
        if (previous is not null) await CarryMissingRoomsAsync(previous.Id, year.Id, ct);
        return year;
    }

    private async Task CarryMissingRoomsAsync(long fromYear, long toYear, CancellationToken ct)
    {
        if (fromYear == toYear) return;
        var codes = await db.Classrooms.Where(x => x.SchoolYearId == toYear).Select(x => x.Code).ToListAsync(ct);
        var known = codes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var previous = await db.Classrooms.AsNoTracking().Where(x => x.SchoolYearId == fromYear).ToListAsync(ct);
        foreach (var room in previous.Where(x => !known.Contains(x.Code)))
            db.Classrooms.Add(new Classroom { SchoolYearId = toYear, AgeGroupId = room.AgeGroupId,
                Code = room.Code, Name = room.Name, Capacity = room.Capacity });
        await db.SaveChangesAsync(ct);
    }
}
