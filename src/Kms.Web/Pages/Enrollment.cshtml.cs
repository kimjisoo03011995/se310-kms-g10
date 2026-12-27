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
public sealed class EnrollmentModel(KmsDbContext db, EnrollmentService enrollment, EnrollmentCatalog catalog, AttendanceScope scope,
    UserManager<KmsUser> accounts, IConfiguration config) : PageModel
{
    public bool Management => User.IsInRole(SchoolSetup.Management(config));
    public DateOnly Today => scope.Today;
    private long Actor => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);
    public IReadOnlyList<SchoolYear> Years { get; private set; } = [];
    public IReadOnlyList<AgeGroup> Groups { get; private set; } = [];
    public IReadOnlyList<Classroom> Rooms { get; private set; } = [];
    public IReadOnlyList<Applicant> Applications { get; private set; } = [];
    public IReadOnlyList<ChildOption> UnlinkedChildren { get; private set; } = [];
    public SchoolYear? CurrentYear => Years.FirstOrDefault(x => x.StartsOn <= Today && x.EndsOn >= Today);
    public sealed record Applicant(EnrollmentApplication Application, string? Code, string? Room);
    public sealed record ChildOption(long Id, string Name, DateOnly Birth, string Room, string Code);

    public async Task OnGetAsync(CancellationToken ct)
    {
        if (Management)
            await catalog.EnsureAsync(ct);
        Years = await db.SchoolYears.AsNoTracking().OrderByDescending(x => x.StartsOn).ToListAsync(ct);
        if (Management)
        {
            Groups = await db.AgeGroups.AsNoTracking().OrderBy(x => x.MinimumCompletedMonths).ToListAsync(ct);
            Rooms = await db.Classrooms.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct);
            UnlinkedChildren = await (from child in db.Students
                join application in db.EnrollmentApplications on child.EnrollmentApplicationId equals (long?)application.Id
                join placement in db.StudentPlacements on child.Id equals placement.StudentId
                join room in db.Classrooms on placement.ClassroomId equals room.Id
                where application.Status == AdmissionStatus.Approved &&
                    (placement.EndsOn == null || placement.EndsOn >= Today) &&
                    !db.GuardianStudents.Any(link => link.StudentId == child.Id)
                orderby child.FullName, child.Id
                select new ChildOption(child.Id, child.FullName, child.DateOfBirth, room.Name, child.Code))
                .Distinct().ToListAsync(ct);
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

    public Task<IActionResult> OnPostIntakeAsync(long yearId, string? name, DateOnly birth, ChildSex sex,
        CancellationToken ct) => Save(Management, async () =>
    {
        await enrollment.Submit(Actor, null, yearId, name, birth, sex, atSchool: true, certificate: null, ct);
        return "Đã ghi nhận hồ sơ tại trường. Hồ sơ đang chờ duyệt.";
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

    public Task<IActionResult> OnPostRoomAsync(long groupId, string? name,
        CancellationToken ct) => Save(Management, async () =>
    {
        await catalog.EnsureAsync(ct);
        var year = await db.SchoolYears.Where(x => x.StartsOn <= Today && x.EndsOn >= Today)
            .OrderByDescending(x => x.StartsOn).FirstAsync(ct);
        var group = await db.AgeGroups.FindAsync([groupId], ct);
        if (group is null) throw new AttendanceFailure(400, "Chọn nhóm tuổi hợp lệ.");
        var roomName = AttendanceScope.Text(name, 100, "Tên lớp");
        await using var tx = await enrollment.LockYear(year.Id, ct);
        var rooms = await db.Classrooms.Where(x => x.SchoolYearId == year.Id).ToListAsync(ct);
        if (rooms.Any(x => string.Equals(x.Name, roomName, StringComparison.OrdinalIgnoreCase)))
            throw new AttendanceFailure(409, "Tên lớp đã có trong năm học.");
        var codes = rooms.Select(x => x.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var number = 1;
        while (codes.Contains($"{group.Code}-{number:D3}")) number++;
        db.Classrooms.Add(new Classroom { SchoolYearId = year.Id, AgeGroupId = groupId,
            Code = $"{group.Code}-{number:D3}", Name = roomName, Capacity = group.CapacityLimit });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return "Đã tạo lớp.";
    }, ct);

    public Task<IActionResult> OnPostStaffAsync(string? username, string? name, string? password, string? role,
        CancellationToken ct) => Save(Management, async () =>
    {
        if (role != SchoolSetup.Teacher && role != SchoolSetup.Caregiver && role != SchoolSetup.Accountant)
            throw new AttendanceFailure(400, "Vai trò nhân viên không hợp lệ.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CreateAccount(username, name, password, role, "Họ tên nhân viên");
        await tx.CommitAsync(ct);
        return "Đã tạo tài khoản nhân viên.";
    }, ct);

    public Task<IActionResult> OnPostGuardianAccountAsync(long studentId, string? username, string? name, string? password,
        CancellationToken ct) => Save(Management, async () =>
    {
        if (studentId <= 0) throw new AttendanceFailure(400, "Chọn trẻ đã được duyệt và xếp lớp.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await db.Database.SqlQuery<long>(
            $"SELECT Id AS Value FROM students WHERE Id = {studentId} FOR UPDATE").ToListAsync(ct);
        if (locked.Count != 1) throw new AttendanceFailure(404, "Không tìm thấy trẻ.");
        var record = await (from student in db.Students
            join application in db.EnrollmentApplications on student.EnrollmentApplicationId equals (long?)application.Id
            where student.Id == studentId && application.Status == AdmissionStatus.Approved &&
                db.StudentPlacements.Any(p => p.StudentId == studentId && (p.EndsOn == null || p.EndsOn >= Today))
            select new { Student = student, Application = application }).SingleOrDefaultAsync(ct);
        if (record is null) throw new AttendanceFailure(400, "Chỉ cấp tài khoản cho trẻ đã được duyệt và xếp lớp.");
        if (await db.GuardianStudents.AnyAsync(x => x.StudentId == studentId, ct))
            throw new AttendanceFailure(409, "Trẻ này đã có tài khoản phụ huynh liên kết.");
        var user = await CreateAccount(username, name, password, SchoolSetup.Guardian, "Họ tên phụ huynh");
        db.GuardianStudents.Add(new GuardianStudent { StudentId = studentId, GuardianUserId = user.Id,
            Relationship = "Phụ huynh", CanPickUp = true });
        record.Application.GuardianUserId = user.Id;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return $"Đã cấp tài khoản phụ huynh cho {record.Student.FullName}.";
    }, ct);

    private async Task<KmsUser> CreateAccount(string? username, string? name, string? password, string role,
        string nameLabel)
    {
        if (password is null)
            throw new AttendanceFailure(400, "Nhập mật khẩu ban đầu.");
        var user = new KmsUser { UserName = username, DisplayName = AttendanceScope.Text(name, 150, nameLabel) };
        var result = await accounts.CreateAsync(user, password);
        if (result.Succeeded) result = await accounts.AddToRoleAsync(user, role);
        if (!result.Succeeded) throw new AttendanceFailure(400, string.Join(" ", result.Errors.Select(x => x.Description)));
        return user;
    }

    public Task<IActionResult> OnPostAssignAsync(long roomId, long yearId, string? username,
        CancellationToken ct) => Save(Management, async () =>
    {
        var staff = await accounts.FindByNameAsync(AttendanceScope.Text(username, 256, "Tài khoản nhân viên"));
        if (staff is null) throw new AttendanceFailure(400, "Không tìm thấy tài khoản nhân viên.");
        var teacher = await accounts.IsInRoleAsync(staff, SchoolSetup.Teacher);
        var caregiver = await accounts.IsInRoleAsync(staff, SchoolSetup.Caregiver);
        if (teacher == caregiver)
            throw new AttendanceFailure(400, "Tài khoản cần có một vai trò giáo viên hoặc bảo mẫu để phân lớp.");
        var role = teacher ? ClassStaffRole.LeadTeacher : ClassStaffRole.Caregiver;
        await using var tx = await scope.LockClass(roomId, ct);
        var year = await (from room in db.Classrooms join y in db.SchoolYears on room.SchoolYearId equals y.Id
                          where room.Id == roomId select y).SingleAsync(ct);
        if (year.Id != yearId || year.EndsOn < Today)
            throw new AttendanceFailure(400, "Chọn lớp thuộc đúng năm học đang hoặc sắp diễn ra.");
        var start = year.StartsOn > Today ? year.StartsOn : Today;
        var end = year.EndsOn;
        if (await db.ClassAssignments.AnyAsync(x =>
                x.ClassroomId == roomId && (x.StaffUserId == staff.Id || (role == ClassStaffRole.LeadTeacher && x.Role == role)) &&
                x.StartsOn <= end && (x.EndsOn == null || x.EndsOn >= start), ct))
            throw new AttendanceFailure(400, "Lớp đã có phân công trùng trong năm học này.");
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
