using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kms.Web.School;

public sealed class EnrollmentService(KmsDbContext db, AttendanceScope scope, IWebHostEnvironment environment)
{
    private const int MaxCertificateBytes = 3 * 1024 * 1024;
    private readonly string certificateDirectory =
        Path.Combine(environment.ContentRootPath, "App_Data", "enrollment-certificates");

    public async Task<EnrollmentApplication> Submit(long actor, long? guardian, long yearId, string? name,
        DateOnly birth, ChildSex sex, bool atSchool, IFormFile? certificate, CancellationToken ct)
    {
        if (!Enum.IsDefined(sex) || birth == default || birth >= scope.Today)
            throw new AttendanceFailure(400, "Ngày sinh hoặc giới tính chưa hợp lệ.");
        var year = await db.SchoolYears.FindAsync([yearId], ct);
        if (year is null || year.EndsOn < scope.Today)
            throw new AttendanceFailure(400, "Năm học đã kết thúc hoặc không tồn tại.");
        var date = StartDate(year);
        await GroupFor(birth, date, ct);
        var entry = new EnrollmentApplication
        {
            SchoolYearId = year.Id, SubmittedById = actor, GuardianUserId = guardian,
            ChildName = AttendanceScope.Text(name, 150, "Họ tên trẻ"), DateOfBirth = birth, Sex = sex,
            Channel = atSchool ? AdmissionChannel.AtSchool : AdmissionChannel.Online,
            Status = AdmissionStatus.Submitted, SubmittedAtUtc = scope.UtcNow
        };
        if (certificate is null)
        {
            db.EnrollmentApplications.Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }

        if (certificate.Length is < 8 or > MaxCertificateBytes)
            throw new AttendanceFailure(400, "Giấy khai sinh cần tệp PDF, JPEG hoặc PNG tối đa 3 MB.");
        using var buffer = new MemoryStream((int)certificate.Length);
        await certificate.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var (type, extension) = CertificateType(bytes);
        var file = new StoredFile
        {
            StorageKey = Guid.NewGuid().ToString("N"), OriginalName = "giay-khai-sinh." + extension,
            ContentType = type, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            SizeBytes = bytes.Length, UploadedById = actor, UploadedAtUtc = scope.UtcNow
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        Directory.CreateDirectory(certificateDirectory);
        var path = CertificatePath(file.StorageKey);
        try
        {
            await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await stream.WriteAsync(bytes, ct);
            db.StoredFiles.Add(file);
            await db.SaveChangesAsync(ct);
            entry.BirthCertificateFileId = file.Id;
            db.EnrollmentApplications.Add(entry);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        return entry;
    }

    public async Task<(string Path, StoredFile File)?> Certificate(long applicationId, long actor, bool management,
        CancellationToken ct)
    {
        var file = await (from app in db.EnrollmentApplications
                          join stored in db.StoredFiles on app.BirthCertificateFileId equals (long?)stored.Id
                          where app.Id == applicationId && (management || app.GuardianUserId == actor)
                          select stored).SingleOrDefaultAsync(ct);
        if (file is null || !Guid.TryParseExact(file.StorageKey, "N", out _)) return null;
        var path = CertificatePath(file.StorageKey);
        return File.Exists(path) ? (path, file) : null;
    }

    private string CertificatePath(string storageKey) => Path.Combine(certificateDirectory, storageKey);

    private static (string Type, string Extension) CertificateType(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith("%PDF-"u8)) return ("application/pdf", "pdf");
        if (data.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })) return ("image/jpeg", "jpg");
        if (data.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ("image/png", "png");
        throw new AttendanceFailure(400, "Giấy khai sinh phải có định dạng PDF, JPEG hoặc PNG.");
    }

    public async Task<string> Review(long actor, long id, long? chosenClass, bool approve, string? reason,
        CancellationToken ct)
    {
        var yearId = await db.EnrollmentApplications.Where(x => x.Id == id)
            .Select(x => (long?)x.SchoolYearId).SingleOrDefaultAsync(ct)
            ?? throw new AttendanceFailure(404, "Không tìm thấy hồ sơ.");
        await using var tx = await LockYear(yearId, ct);
        var entry = await db.EnrollmentApplications.SingleAsync(x => x.Id == id, ct);
        if (entry.Status is not (AdmissionStatus.Submitted or AdmissionStatus.Waitlisted))
            throw new AttendanceFailure(409, "Hồ sơ đã được xử lý.");
        entry.ReviewedById = actor;
        entry.ReviewedAtUtc = scope.UtcNow;
        string message;
        if (approve)
        {
            var year = await db.SchoolYears.SingleAsync(x => x.Id == yearId, ct);
            var start = StartDate(year);
            if (start > year.EndsOn) throw new AttendanceFailure(409, "Năm học đã kết thúc.");
            var ageGroup = await GroupFor(entry.DateOfBirth, start, ct);
            var rooms = await db.Classrooms.Where(x => x.SchoolYearId == yearId && x.AgeGroupId == ageGroup.Id)
                .ToListAsync(ct);
            var roomIds = rooms.Select(x => x.Id).ToArray();
            var placements = roomIds.Length == 0 ? [] : await db.StudentPlacements.AsNoTracking()
                .Where(x => roomIds.Contains(x.ClassroomId) && x.StartsOn <= year.EndsOn &&
                    (x.EndsOn == null || x.EndsOn >= start)).ToListAsync(ct);
            var byRoom = placements.ToLookup(x => x.ClassroomId);
            var candidates = rooms.Select(room => new { Room = room, Count = PeakOccupancy(byRoom[room.Id], start) })
                .OrderBy(x => x.Count).ThenBy(x => x.Room.Code).ToList();
            if (chosenClass is not null && !candidates.Any(x => x.Room.Id == chosenClass))
                throw new AttendanceFailure(400, "Lớp được chọn phải cùng năm học và phù hợp độ tuổi.");
            var proposed = candidates.FirstOrDefault(x => (chosenClass is null || x.Room.Id == chosenClass) &&
                x.Count < Math.Min(x.Room.Capacity, ageGroup.CapacityLimit));
            if (proposed is null && chosenClass is not null && candidates.Any(x =>
                    x.Count < Math.Min(x.Room.Capacity, ageGroup.CapacityLimit)))
                throw new AttendanceFailure(409, "Lớp đã đủ sĩ số. Chọn lớp khác hoặc để hệ thống tự chọn.");
            if (proposed is null)
            {
                var last = await db.EnrollmentApplications
                    .Where(x => x.SchoolYearId == yearId && x.Status == AdmissionStatus.Waitlisted)
                    .MaxAsync(x => (int?)x.WaitlistPosition, ct);
                entry.Status = AdmissionStatus.Waitlisted;
                entry.WaitlistPosition ??= (last ?? 0) + 1;
                message = $"Đã đưa vào danh sách chờ, vị trí {entry.WaitlistPosition}.";
            }
            else
            {
                var prefix = $"HS{year.StartsOn.Year}{ageGroup.Code}";
                var last = await db.Students.Where(x => x.Code.StartsWith(prefix) && x.Code.Length == prefix.Length + 4)
                    .OrderByDescending(x => x.Code).Select(x => x.Code).FirstOrDefaultAsync(ct);
                var number = last is null ? 1 : int.Parse(last.AsSpan(prefix.Length), CultureInfo.InvariantCulture) + 1;
                if (number > 9999) throw new AttendanceFailure(409, "Đã hết mã học sinh cho nhóm tuổi trong năm.");
                var student = new Student
                {
                    Code = prefix + number.ToString("0000", CultureInfo.InvariantCulture), FullName = entry.ChildName,
                    DateOfBirth = entry.DateOfBirth, Sex = entry.Sex, EnrollmentApplicationId = entry.Id
                };
                db.Students.Add(student);
                entry.Status = AdmissionStatus.Approved;
                entry.WaitlistPosition = null;
                entry.ReviewNotes = null;
                await db.SaveChangesAsync(ct);
                db.StudentPlacements.Add(new StudentPlacement
                {
                    StudentId = student.Id, ClassroomId = proposed.Room.Id, StartsOn = start,
                    EndsOn = year.EndsOn, ApprovedById = actor
                });
                if (entry.GuardianUserId is { } guardianId)
                    db.GuardianStudents.Add(new GuardianStudent
                    {
                        StudentId = student.Id, GuardianUserId = guardianId,
                        Relationship = "Phụ huynh", CanPickUp = true
                    });
                message = $"Đã xếp lớp {proposed.Room.Name}, mã học sinh {student.Code}.";
            }
        }
        else
        {
            entry.Status = AdmissionStatus.Rejected;
            entry.WaitlistPosition = null;
            entry.ReviewNotes = AttendanceScope.Text(reason, 1000, "Lý do từ chối");
            message = "Đã từ chối hồ sơ.";
        }
        scope.Audit(actor, "enrollment.review", nameof(EnrollmentApplication), id, entry.Status.ToString(), scope.UtcNow);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return message;
    }

    internal async Task<IDbContextTransaction> LockYear(long yearId, CancellationToken ct)
    {
        var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var ids = await db.Database.SqlQuery<long>(
                $"SELECT Id AS Value FROM school_years WHERE Id = {yearId} FOR UPDATE").ToListAsync(ct);
            if (ids.Count != 1) throw new AttendanceFailure(404, "Không tìm thấy năm học.");
            return tx;
        }
        catch
        {
            await tx.DisposeAsync();
            throw;
        }
    }

    private DateOnly StartDate(SchoolYear year) => year.StartsOn > scope.Today ? year.StartsOn : scope.Today;

    private static int PeakOccupancy(IEnumerable<StudentPlacement> placements, DateOnly start)
    {
        var events = new List<(int Day, int Change)>();
        foreach (var placement in placements)
        {
            events.Add((Math.Max(start.DayNumber, placement.StartsOn.DayNumber), 1));
            if (placement.EndsOn is { } end) events.Add((end.DayNumber + 1, -1));
        }
        var occupied = 0;
        var peak = 0;
        foreach (var (_, change) in events.OrderBy(x => x.Day).ThenBy(x => x.Change))
        {
            occupied += change;
            peak = Math.Max(occupied, peak);
        }
        return peak;
    }

    private async Task<AgeGroup> GroupFor(DateOnly birth, DateOnly start, CancellationToken ct)
    {
        if (start < birth.AddMonths(18) || start > birth.AddYears(6))
            throw new AttendanceFailure(400, "Trẻ cần từ đủ 18 tháng đến ngày tròn 6 tuổi tại ngày nhập học.");

        var months = (start.Year - birth.Year) * 12 + start.Month - birth.Month;
        if (birth.AddMonths(months) > start) months--;
        return await db.AgeGroups.Where(x => x.MinimumCompletedMonths <= months && x.MaximumCompletedMonths >= months)
            .OrderByDescending(x => x.MinimumCompletedMonths).ThenBy(x => x.Id).FirstOrDefaultAsync(ct)
            ?? throw new AttendanceFailure(400, "Độ tuổi ngày nhập học chưa thuộc nhóm tuổi đã cấu hình.");
    }
}
