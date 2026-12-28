using System.Data;
using System.Globalization;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kms.Web.Attendance;

public sealed class AttendanceFailure(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class AttendanceScope(KmsDbContext db, TimeProvider clock, IConfiguration configuration)
{
    private static readonly TimeZoneInfo SchoolZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    private static readonly TimeOnly MealCutoff = new(8, 0);

    public DateTime UtcNow => clock.GetUtcNow().UtcDateTime;
    public DateOnly Today => LocalDate(UtcNow);
    public static DateOnly LocalDate(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SchoolZone));

    public static DateTime UtcAt(DateOnly day, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), SchoolZone);

    public static DateTime MealCutoffUtc(DateOnly day) => UtcAt(day, MealCutoff);
    public DateTime DismissalUtc(DateOnly day) => UtcAt(day, configuration.GetValue(
        "Attendance:DismissalTime", new TimeOnly(16, 0)));
    internal DateTime DelegationCutoffUtc(DateOnly day) => DismissalUtc(day).AddMinutes(-30);

    public IQueryable<ClassAssignment> Assignments(long actor, DateOnly day) =>
        db.ClassAssignments.AsNoTracking().Where(x =>
            x.StaffUserId == actor && x.StartsOn <= day && (x.EndsOn == null || x.EndsOn >= day));

    public IQueryable<StudentPlacement> Placements(DateOnly day) =>
        db.StudentPlacements.AsNoTracking().Where(x =>
            x.StartsOn <= day && (x.EndsOn == null || x.EndsOn >= day));

    public async Task RequireTeacher(long actor, long classroom, DateOnly day, CancellationToken ct)
    {
        if (!await Assignments(actor, day).AnyAsync(x => x.ClassroomId == classroom, ct))
            throw new AttendanceFailure(403, "Bạn không phụ trách lớp vào ngày này.");
    }

    public async Task RequireGuardian(long actor, long student, bool forPickup, CancellationToken ct)
    {
        if (!await db.GuardianStudents.AnyAsync(x =>
            x.GuardianUserId == actor && x.StudentId == student && (!forPickup || x.CanPickUp), ct))
            throw new AttendanceFailure(403, "Tài khoản không có quyền thao tác cho trẻ này.");
    }

    // Requests that change the same class/day serialize on the existing classroom row.
    public async Task<IDbContextTransaction> LockClass(long classroom, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var rows = await db.Database.SqlQuery<long>(
                $"SELECT Id AS Value FROM classrooms WHERE Id = {classroom} FOR UPDATE").ToListAsync(ct);
            if (rows.Count != 1)
                throw new AttendanceFailure(404, "Không tìm thấy lớp.");
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public static string Text(string? value, int max, string label)
    {
        var result = value?.Trim();
        if (string.IsNullOrEmpty(result) || result.Length > max)
            throw new AttendanceFailure(400, $"{label} cần từ 1 đến {max} ký tự.");
        return result;
    }

    public void Audit(long actor, string action, string type, long id, string outcome, DateTime at) =>
        db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actor, Action = action, ResourceType = type,
            ResourceKey = id.ToString(CultureInfo.InvariantCulture), Outcome = outcome, OccurredAtUtc = at
        });
}
