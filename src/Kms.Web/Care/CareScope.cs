using System.Data;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kms.Web.Care;

public sealed class CareFailure(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed record CareActorCapabilities(
    bool IsHealthStaff,
    bool IsManagement,
    bool IsAssignedTeacher,
    bool IsGuardian,
    bool CanManageHealthRecords,
    bool CanViewSchoolAlerts,
    bool CanViewHealthDashboard);

public sealed class CareScope(KmsDbContext db, TimeProvider clock, IConfiguration configuration)
{
    public const string HealthPageUrl = "/suc-khoe";

    private static readonly TimeZoneInfo SchoolZone = ResolveSchoolZone();

    public DateTime UtcNow => clock.GetUtcNow().UtcDateTime;
    public DateOnly Today => LocalDate(UtcNow);

    public string HealthRole =>
        SchoolSetup.Health(configuration);

    public string ManagementRole =>
        configuration["Care:ManagementRole"]
        ?? SchoolSetup.Management(configuration);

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

    public Task<bool> IsHealthStaff(long actor, CancellationToken ct) =>
        IsInRole(actor, HealthRole, ct);

    public Task<bool> IsManagement(long actor, CancellationToken ct) =>
        IsInRole(actor, ManagementRole, ct);

    public async Task<bool> IsHealthOrManagement(long actor, CancellationToken ct) =>
        await IsHealthStaff(actor, ct) || await IsManagement(actor, ct);

    public async Task RequireHealthOrManagement(long actor, CancellationToken ct)
    {
        if (!await IsHealthOrManagement(actor, ct))
            throw new CareFailure(403, "Chỉ Nhân viên Y tế/Dinh dưỡng hoặc Ban Giám Hiệu mới có quyền thực hiện thao tác này.");
    }

    public async Task RequireSchoolAlertsAccess(long actor, CancellationToken ct)
    {
        if (!await IsHealthOrManagement(actor, ct))
            throw new CareFailure(403, "Chỉ nhân viên y tế hoặc Ban giám hiệu mới có quyền xem cảnh báo toàn trường.");
    }

    public async Task RequireHealthStaff(long actor, CancellationToken ct)
    {
        if (!await IsHealthStaff(actor, ct))
            throw new CareFailure(403, "Chỉ nhân viên y tế mới có quyền cập nhật hồ sơ hoặc xác minh cảnh báo.");
    }

    public async Task<CareActorCapabilities> GetActorCapabilitiesAsync(long actor, CancellationToken ct)
    {
        var isHealth = await IsHealthStaff(actor, ct);
        var isManagement = await IsManagement(actor, ct);
        var isTeacher = await Assignments(actor, Today).AnyAsync(ct);
        var isGuardian = await db.GuardianStudents.AsNoTracking().AnyAsync(x => x.GuardianUserId == actor, ct);
        var canManage = isHealth || isManagement;
        return new CareActorCapabilities(
            IsHealthStaff: isHealth,
            IsManagement: isManagement,
            IsAssignedTeacher: isTeacher,
            IsGuardian: isGuardian,
            CanManageHealthRecords: canManage,
            CanViewSchoolAlerts: canManage,
            CanViewHealthDashboard: canManage);
    }

    /// <summary>
    /// Trả về null nếu người dùng có quyền xem toàn trường (Nhân viên y tế/dinh dưỡng hoặc BGH);
    /// ngược lại trả về danh sách StudentId thuộc phạm vi lớp phụ trách (giáo viên) và/hoặc con ruột/được liên kết (phụ huynh).
    /// </summary>
    public async Task<HashSet<long>?> GetAccessibleStudentIdsAsync(long actor, CancellationToken ct)
    {
        if (await IsHealthOrManagement(actor, ct))
            return null;

        var guardianStudentIds = await db.GuardianStudents.AsNoTracking()
            .Where(x => x.GuardianUserId == actor)
            .Select(x => x.StudentId)
            .ToListAsync(ct);

        var teacherStudentIds = await (from placement in Placements(Today)
                                       join assignment in Assignments(actor, Today) on placement.ClassroomId equals assignment.ClassroomId
                                       select placement.StudentId)
            .Distinct()
            .ToListAsync(ct);

        return guardianStudentIds.Concat(teacherStudentIds).ToHashSet();
    }

    public Task<bool> IsGuardian(long actor, long studentId, CancellationToken ct) =>
        db.GuardianStudents.AsNoTracking().AnyAsync(x => x.GuardianUserId == actor && x.StudentId == studentId, ct);

    public Task<bool> IsTeacherOfClass(long actor, long classroomId, DateOnly day, CancellationToken ct) =>
        Assignments(actor, day).AnyAsync(x => x.ClassroomId == classroomId, ct);

    public async Task<bool> IsTeacherOfStudent(long actor, long studentId, DateOnly day, CancellationToken ct)
    {
        return await (from placement in Placements(day)
                      join assignment in Assignments(actor, day) on placement.ClassroomId equals assignment.ClassroomId
                      where placement.StudentId == studentId
                      select placement.Id).AnyAsync(ct);
    }

    public async Task RequireStudentReadAccess(long actor, long studentId, CancellationToken ct)
    {
        if (await IsHealthStaff(actor, ct) || await IsManagement(actor, ct))
            return;
        if (await IsGuardian(actor, studentId, ct))
            return;
        if (await IsTeacherOfStudent(actor, studentId, Today, ct))
            return;
        throw new CareFailure(403, "Bạn không có quyền xem hồ sơ sức khỏe của trẻ này.");
    }

    public async Task RequireClassroomReadAccess(long actor, long classroomId, CancellationToken ct)
    {
        if (await IsHealthStaff(actor, ct) || await IsManagement(actor, ct))
            return;
        if (await IsTeacherOfClass(actor, classroomId, Today, ct))
            return;
        throw new CareFailure(403, "Bạn không có quyền xem thông tin sức khỏe của lớp học này.");
    }

    public Task<List<long>> UsersInRole(string roleName, CancellationToken ct)
    {
        var normalized = roleName.Trim().ToUpperInvariant();
        return (from membership in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
                where role.NormalizedName == normalized
                select membership.UserId).Distinct().ToListAsync(ct);
    }

    public Task<List<long>> GuardiansOfStudent(long studentId, CancellationToken ct) =>
        db.GuardianStudents.AsNoTracking()
            .Where(x => x.StudentId == studentId)
            .Select(x => x.GuardianUserId)
            .Distinct()
            .ToListAsync(ct);

    public async Task<List<long>> CurrentTeachersOfStudent(long studentId, DateOnly day, CancellationToken ct)
    {
        var classroomIds = await Placements(day)
            .Where(x => x.StudentId == studentId)
            .Select(x => x.ClassroomId)
            .Distinct()
            .ToListAsync(ct);
        if (classroomIds.Count == 0)
            return [];

        return await db.ClassAssignments.AsNoTracking()
            .Where(x => classroomIds.Contains(x.ClassroomId) && x.StartsOn <= day && (x.EndsOn == null || x.EndsOn >= day))
            .Select(x => x.StaffUserId)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task<IDbContextTransaction> LockStudent(long studentId, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var rows = await db.Database.SqlQuery<long>(
                $"SELECT Id AS Value FROM students WHERE Id = {studentId} FOR UPDATE").ToListAsync(ct);
            if (rows.Count != 1)
                throw new CareFailure(404, "Không tìm thấy hồ sơ học sinh.");
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<IDbContextTransaction> LockIngredient(long ingredientId, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var rows = await db.Database.SqlQuery<long>(
                $"SELECT Id AS Value FROM ingredients WHERE Id = {ingredientId} FOR UPDATE").ToListAsync(ct);
            if (rows.Count != 1)
                throw new CareFailure(404, "Không tìm thấy nguyên liệu.");
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<IDbContextTransaction> LockAgeGroup(long ageGroupId, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var rows = await db.Database.SqlQuery<long>(
                $"SELECT Id AS Value FROM age_groups WHERE Id = {ageGroupId} FOR UPDATE").ToListAsync(ct);
            if (rows.Count != 1)
                throw new CareFailure(404, "Không tìm thấy khối tuổi.");
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<IDbContextTransaction> LockWeeklyMenu(long weeklyMenuId, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var rows = await db.Database.SqlQuery<long>(
                $"SELECT Id AS Value FROM weekly_menus WHERE Id = {weeklyMenuId} FOR UPDATE").ToListAsync(ct);
            if (rows.Count != 1)
                throw new CareFailure(404, "Không tìm thấy thực đơn tuần.");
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
            throw new CareFailure(400, $"{label} cần từ 1 đến {max} ký tự.");
        return result;
    }

    public static string? OptionalText(string? value, int max, string label)
    {
        var result = value?.Trim();
        if (string.IsNullOrEmpty(result))
            return null;
        if (result.Length > max)
            throw new CareFailure(400, $"{label} không vượt quá {max} ký tự.");
        return result;
    }

    public void Audit(long? actor, string action, string resourceType, string resourceKey, string outcome, DateTime at) =>
        db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actor,
            Action = action.Length <= 80 ? action : action[..80],
            ResourceType = resourceType.Length <= 80 ? resourceType : resourceType[..80],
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

        var safeKey = eventKey.Length <= 120 ? eventKey : eventKey[..120];
        var existing = await db.Notifications.AsNoTracking()
            .Where(x => x.EventKey == safeKey && targets.Contains(x.RecipientId))
            .Select(x => x.RecipientId)
            .ToListAsync(ct);

        var existingSet = existing.ToHashSet();
        var pending = targets.Where(id => !existingSet.Contains(id));
        db.Notifications.AddRange(pending.Select(id => new Notification
        {
            RecipientId = id,
            EventKey = safeKey,
            Title = title.Length <= 160 ? title : title[..160],
            Body = body.Length <= 1000 ? body : body[..1000],
            RelativeUrl = relativeUrl.Length <= 255 ? relativeUrl : relativeUrl[..255],
            CreatedAtUtc = at
        }));
    }

    private static TimeZoneInfo ResolveSchoolZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"); }
    }
}
