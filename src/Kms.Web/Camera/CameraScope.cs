using System.Data;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kms.Web.Camera;

public sealed class CameraFailure(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class CameraScope(KmsDbContext db, TimeProvider clock, IConfiguration configuration)
{
    private static readonly TimeZoneInfo SchoolZone = ResolveSchoolZone();

    public DateTime UtcNow => clock.GetUtcNow().UtcDateTime;
    public DateOnly Today => LocalDate(UtcNow);

    public string ManagementRole =>
        configuration["Camera:ManagementRole"]
        ?? configuration["Attendance:ManagementRole"]
        ?? "SchoolManagement";

    public string TechnicianRole =>
        configuration["Camera:TechnicianRole"]
        ?? "CameraTechnician";

    public string SchoolName =>
        configuration["Camera:SchoolName"]
        ?? "Truong Mam Non KMS G10";

    public static DateOnly LocalDate(DateTime utc) =>
        DateOnly.FromDateTime(ToLocalTime(utc));

    public static DateTime ToLocalTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SchoolZone);

    public static DateTime UtcAt(DateOnly day, TimeOnly time) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(time), SchoolZone);

    public IQueryable<ClassAssignment> Assignments(long actor, DateOnly day) =>
        db.ClassAssignments.AsNoTracking().Where(x =>
            x.StaffUserId == actor && x.StartsOn <= day && (x.EndsOn == null || x.EndsOn >= day));

    public IQueryable<StudentPlacement> Placements(DateOnly day) =>
        db.StudentPlacements.AsNoTracking().Where(x =>
            x.StartsOn <= day && (x.EndsOn == null || x.EndsOn >= day));

    public Task<bool> IsInRole(long actor, string roleName, CancellationToken ct)
    {
        var normalized = roleName.Trim().ToUpperInvariant();
        return (from membership in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
                where membership.UserId == actor && role.NormalizedName == normalized
                select membership.UserId).AnyAsync(ct);
    }

    public Task<bool> IsManagement(long actor, CancellationToken ct) =>
        IsInRole(actor, ManagementRole, ct);

    public Task<bool> IsTechnician(long actor, CancellationToken ct) =>
        IsInRole(actor, TechnicianRole, ct);

    public async Task RequireManagement(long actor, CancellationToken ct)
    {
        if (!await IsManagement(actor, ct))
            throw new CameraFailure(403, "Chỉ Ban Giám Hiệu mới có quyền thực hiện thao tác này.");
    }

    public async Task RequireManagementOrTechnician(long actor, CancellationToken ct)
    {
        if (!await IsManagement(actor, ct) && !await IsTechnician(actor, ct))
            throw new CameraFailure(403, "Chỉ Ban Giám Hiệu hoặc Cán bộ Kỹ thuật Camera mới có quyền thực hiện thao tác này.");
    }

    public Task<bool> IsGuardian(long actor, long studentId, CancellationToken ct) =>
        db.GuardianStudents.AsNoTracking().AnyAsync(x => x.GuardianUserId == actor && x.StudentId == studentId, ct);

    public Task<bool> IsTeacherOfClass(long actor, long classroomId, DateOnly day, CancellationToken ct) =>
        Assignments(actor, day).AnyAsync(x => x.ClassroomId == classroomId, ct);

    public Task<List<long>> UsersInRole(string roleName, CancellationToken ct)
    {
        var normalized = roleName.Trim().ToUpperInvariant();
        return (from membership in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
                where role.NormalizedName == normalized
                select membership.UserId).Distinct().ToListAsync(ct);
    }

    public async Task<IDbContextTransaction> LockClass(long classroomId, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var rows = await db.Database.SqlQuery<long>(
                $"SELECT Id AS Value FROM classrooms WHERE Id = {classroomId} FOR UPDATE").ToListAsync(ct);
            if (rows.Count != 1)
                throw new CameraFailure(404, "Không tìm thấy lớp học.");
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<IDbContextTransaction> LockRequest(long requestId, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var rows = await db.Database.SqlQuery<long>(
                $"SELECT Id AS Value FROM camera_requests WHERE Id = {requestId} FOR UPDATE").ToListAsync(ct);
            if (rows.Count != 1)
                throw new CameraFailure(404, "Không tìm thấy đơn yêu cầu trích xuất camera.");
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
            throw new CameraFailure(400, $"{label} cần từ 1 đến {max} ký tự.");
        return result;
    }

    public static string? OptionalText(string? value, int max, string label)
    {
        var result = value?.Trim();
        if (string.IsNullOrEmpty(result))
            return null;
        if (result.Length > max)
            throw new CameraFailure(400, $"{label} không vượt quá {max} ký tự.");
        return result;
    }

    public void Audit(long? actor, string action, string resourceType, string resourceKey, string outcome, DateTime at) =>
        db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actor,
            Action = action,
            ResourceType = resourceType,
            ResourceKey = resourceKey.Length <= 80 ? resourceKey : resourceKey[..80],
            Outcome = outcome.Length <= 48 ? outcome : outcome[..48],
            OccurredAtUtc = at
        });

    public async Task NotifyAsync(
        IEnumerable<long> recipients, string eventKey, string title, string body,
        string relativeUrl, DateTime at, CancellationToken ct)
    {
        var targets = recipients.Where(x => x > 0).Distinct().ToList();
        if (targets.Count == 0)
            return;

        var existing = await db.Notifications.AsNoTracking()
            .Where(x => x.EventKey == eventKey && targets.Contains(x.RecipientId))
            .Select(x => x.RecipientId)
            .ToListAsync(ct);

        var existingSet = existing.ToHashSet();
        var pending = targets.Where(id => !existingSet.Contains(id));
        db.Notifications.AddRange(pending.Select(id => new Notification
        {
            RecipientId = id,
            EventKey = eventKey,
            Title = title.Length <= 160 ? title : title[..160],
            Body = body.Length <= 1000 ? body : body[..1000],
            RelativeUrl = relativeUrl,
            CreatedAtUtc = at
        }));
    }

    private static TimeZoneInfo ResolveSchoolZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"); }
    }
}
