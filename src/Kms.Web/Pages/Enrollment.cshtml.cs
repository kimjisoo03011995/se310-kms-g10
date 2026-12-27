using System.Globalization;
using System.Security.Claims;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Pages;

[Authorize]
public sealed class EnrollmentModel(KmsDbContext db, EnrollmentService enrollment, AttendanceScope scope,
    UserManager<KmsUser> accounts, IConfiguration config) : PageModel
{
    public bool Management => User.IsInRole(SchoolSetup.Management(config));
    public bool CanSubmit => Management || User.IsInRole(SchoolSetup.Guardian);
    public DateOnly Today => scope.Today;
    private long Actor => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);
    public IReadOnlyList<SchoolYear> Years { get; private set; } = [];
    public IReadOnlyList<AgeGroup> Groups { get; private set; } = [];
    public IReadOnlyList<Classroom> Rooms { get; private set; } = [];
    public IReadOnlyList<Applicant> Applications { get; private set; } = [];
    public sealed record Applicant(EnrollmentApplication Application, string? Code, string? Room);

    public async Task OnGetAsync(CancellationToken ct)
    {
        Years = await db.SchoolYears.AsNoTracking().OrderByDescending(x => x.StartsOn).ToListAsync(ct);
        if (Management)
        {
            Groups = await db.AgeGroups.AsNoTracking().OrderBy(x => x.MinimumCompletedMonths).ToListAsync(ct);
            Rooms = await db.Classrooms.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct);
        }
        Applications = await (from item in db.EnrollmentApplications.AsNoTracking()
            where Management || item.GuardianUserId == Actor
            orderby item.Status == AdmissionStatus.Waitlisted ? 0 : item.Status == AdmissionStatus.Submitted ? 1 : 2,
                item.WaitlistPosition, item.Id descending
            select new Applicant(item, db.Students.Where(s => s.EnrollmentApplicationId == item.Id)
                .Select(s => s.Code).FirstOrDefault(),
                (from student in db.Students
                 join placement in db.StudentPlacements on student.Id equals placement.StudentId
                 join room in db.Classrooms on placement.ClassroomId equals room.Id
                 where student.EnrollmentApplicationId == item.Id
                 orderby placement.StartsOn descending
                 select room.Name).FirstOrDefault())).Take(100).ToListAsync(ct);
    }

    public Task<IActionResult> OnPostSubmitAsync(long yearId, string? name, DateOnly birth, ChildSex sex,
        string? guardianUsername, IFormFile? certificate, CancellationToken ct) => Save(CanSubmit, async () =>
    {
        var guardian = Management
            ? await accounts.FindByNameAsync(AttendanceScope.Text(guardianUsername, 256, "Tài khoản phụ huynh"))
            : await accounts.GetUserAsync(User);
        if (guardian is null || !await accounts.IsInRoleAsync(guardian, SchoolSetup.Guardian))
            throw new AttendanceFailure(400, "Tài khoản phụ huynh chưa được cấp hoặc không hợp lệ.");
        await enrollment.Submit(Actor, guardian.Id, yearId, name, birth, sex, Management, certificate, ct);
        return "Đã nộp hồ sơ tuyển sinh.";
    }, ct);

    public async Task<IActionResult> OnGetCertificateAsync(long id, CancellationToken ct)
    {
        var result = await enrollment.Certificate(id, Actor, Management, ct);
        if (result is not { } certificate) return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return PhysicalFile(certificate.Path, certificate.File.ContentType, certificate.File.OriginalName);
    }

    public Task<IActionResult> OnPostReviewAsync(long id, long? roomId, bool approve, string? reason,
        CancellationToken ct) => Save(Management, () => enrollment.Review(Actor, id, roomId, approve, reason, ct), ct);

    public Task<IActionResult> OnPostYearAsync(string? code, DateOnly start, DateOnly end, CancellationToken ct) =>
        Save(Management, async () =>
        {
            if (start.Year is < 2000 or > 2100 || end < start)
                throw new AttendanceFailure(400, "Ngày năm học không hợp lệ.");
            var yearStart = new DateOnly(start.Year, 1, 1);
            var nextYear = yearStart.AddYears(1);
            if (await db.SchoolYears.AnyAsync(x => (x.StartsOn >= yearStart && x.StartsOn < nextYear) ||
                    (x.StartsOn <= end && x.EndsOn >= start), ct))
                throw new AttendanceFailure(400, "Ngày năm học không hợp lệ hoặc trùng năm học hiện có.");
            db.SchoolYears.Add(new SchoolYear { Code = AttendanceScope.Text(code, 20, "Mã năm học"), StartsOn = start, EndsOn = end });
            await db.SaveChangesAsync(ct);
            return "Đã tạo năm học.";
        }, ct);

    public Task<IActionResult> OnPostGroupAsync(string? code, string? name, int min, int max, int capacity, CancellationToken ct) =>
        Save(Management, async () =>
        {
            var value = AttendanceScope.Text(code, 10, "Mã nhóm tuổi").ToUpperInvariant();
            if (!value.All(char.IsAsciiLetter) || min < 18 || max > 72 || max < min || capacity is < 1 or > 100 ||
                await db.AgeGroups.AnyAsync(x => x.MinimumCompletedMonths <= max && x.MaximumCompletedMonths >= min, ct))
                throw new AttendanceFailure(400, "Dùng mã chữ cái, mốc 18–72 tháng không trùng và sĩ số 1–100.");
            db.AgeGroups.Add(new AgeGroup { Code = value, Name = AttendanceScope.Text(name, 80, "Tên nhóm tuổi"),
                MinimumCompletedMonths = min, MaximumCompletedMonths = max, CapacityLimit = capacity });
            await db.SaveChangesAsync(ct);
            return "Đã tạo nhóm tuổi.";
        }, ct);

    public Task<IActionResult> OnPostRoomAsync(long yearId, long groupId, string? code, string? name, int capacity,
        CancellationToken ct) => Save(Management, async () =>
    {
        var group = await db.AgeGroups.FindAsync([groupId], ct);
        if (group is null || !await db.SchoolYears.AnyAsync(x => x.Id == yearId, ct) || capacity < 1 || capacity > group.CapacityLimit)
            throw new AttendanceFailure(400, "Kiểm tra năm học, nhóm tuổi và giới hạn sĩ số.");
        db.Classrooms.Add(new Classroom { SchoolYearId = yearId, AgeGroupId = groupId,
            Code = AttendanceScope.Text(code, 24, "Mã lớp"), Name = AttendanceScope.Text(name, 100, "Tên lớp"), Capacity = capacity });
        await db.SaveChangesAsync(ct);
        return "Đã tạo lớp.";
    }, ct);

    public Task<IActionResult> OnPostStaffAsync(string? username, string? name, string? password, string? role,
        CancellationToken ct) => Save(Management, async () =>
    {
        if (role != SchoolSetup.Teacher && role != SchoolSetup.Caregiver && role != SchoolSetup.Accountant)
            throw new AttendanceFailure(400, "Vai trò nhân viên không hợp lệ.");
        await CreateAccount(username, name, password, role, "Họ tên nhân viên", ct);
        return "Đã tạo tài khoản nhân viên.";
    }, ct);

    public Task<IActionResult> OnPostGuardianAccountAsync(string? username, string? name, string? password,
        CancellationToken ct) => Save(Management, async () =>
    {
        await CreateAccount(username, name, password, SchoolSetup.Guardian, "Họ tên phụ huynh", ct);
        return "Đã cấp tài khoản phụ huynh.";
    }, ct);

    private async Task CreateAccount(string? username, string? name, string? password, string role,
        string nameLabel, CancellationToken ct)
    {
        if (password is null)
            throw new AttendanceFailure(400, "Nhập mật khẩu ban đầu.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = new KmsUser { UserName = username, DisplayName = AttendanceScope.Text(name, 150, nameLabel) };
        var result = await accounts.CreateAsync(user, password);
        if (result.Succeeded) result = await accounts.AddToRoleAsync(user, role);
        if (!result.Succeeded) throw new AttendanceFailure(400, string.Join(" ", result.Errors.Select(x => x.Description)));
        await tx.CommitAsync(ct);
    }

    public Task<IActionResult> OnPostAssignAsync(long roomId, string? username, ClassStaffRole role,
        DateOnly start, DateOnly? end, CancellationToken ct) => Save(Management, async () =>
    {
        var staff = await accounts.FindByNameAsync(AttendanceScope.Text(username, 256, "Tài khoản nhân viên"));
        if (!Enum.IsDefined(role) || staff is null || !await accounts.IsInRoleAsync(staff,
                role == ClassStaffRole.LeadTeacher ? SchoolSetup.Teacher : SchoolSetup.Caregiver))
            throw new AttendanceFailure(400, "Tài khoản nhân viên không khớp loại phân công.");
        await using var tx = await scope.LockClass(roomId, ct);
        var year = await (from room in db.Classrooms join y in db.SchoolYears on room.SchoolYearId equals y.Id
                          where room.Id == roomId select y).SingleAsync(ct);
        end ??= year.EndsOn;
        if (start < year.StartsOn || end < start || end > year.EndsOn || await db.ClassAssignments.AnyAsync(x =>
                x.ClassroomId == roomId && (x.StaffUserId == staff.Id || (role == ClassStaffRole.LeadTeacher && x.Role == role)) &&
                x.StartsOn <= end && (x.EndsOn == null || x.EndsOn >= start), ct))
            throw new AttendanceFailure(400, "Ngày phân công ngoài năm học hoặc trùng phân công hiện có.");
        db.ClassAssignments.Add(new ClassAssignment { ClassroomId = roomId, StaffUserId = staff.Id, Role = role,
            StartsOn = start, EndsOn = end });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return "Đã phân công nhân viên vào lớp.";
    }, ct);

    private async Task<IActionResult> Save(bool allowed, Func<Task<string>> action, CancellationToken ct)
    {
        if (!allowed) return Forbid();
        if (ModelState.IsValid)
        {
            try
            {
                TempData["Success"] = await action();
                return RedirectToPage();
            }
            catch (AttendanceFailure ex) { ModelState.AddModelError("", ex.Message); }
            catch (DbUpdateException) { ModelState.AddModelError("", "Không thể lưu. Kiểm tra mã và dữ liệu đã tồn tại."); }
        }
        await OnGetAsync(ct);
        return Page();
    }
}
