using System.Security.Claims;
using System.Text;
using ClosedXML.Excel;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using QuestPDF.Infrastructure;

QuestPDF.Settings.License = LicenseType.Community;

var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Kms")
    ?? throw new InvalidOperationException("Configure ConnectionStrings__Kms.");
var options = new DbContextOptionsBuilder<KmsDbContext>().UseMySQL(connection).Options;
await using var db = new KmsDbContext(options);
if (!db.Database.GetDbConnection().Database.EndsWith("_ci", StringComparison.Ordinal))
    throw new InvalidOperationException("A disposable MySQL database ending in _ci is required.");

var tag = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
var periodClosed = new DateOnly(2026, 10, 1);
var periodOpen = new DateOnly(2026, 11, 1);
var today = new DateOnly(2026, 11, 20);
var clock = new FixedClock(AttendanceScope.UtcAt(today, new TimeOnly(10, 0)));
var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
var scope = new AttendanceScope(db, clock, config);
var reports = new ReportService(db, scope);

// 1. Role authorization checks
Assert(ReportService.CanAccess(PrincipalWithRole("SchoolManagement"), config), "SchoolManagement must access reports.");
Assert(ReportService.CanAccess(PrincipalWithRole(SchoolSetup.Accountant), config), "Accountant must access reports.");
Assert(!ReportService.CanAccess(PrincipalWithRole(SchoolSetup.Guardian), config), "Guardian must be denied.");
Assert(!ReportService.CanAccess(PrincipalWithRole(SchoolSetup.Teacher), config), "Teacher must be denied.");

// 2. Seed two age groups, two classrooms, two students, and two distinct periods
var year = new SchoolYear { Code = $"RPT-{tag}", StartsOn = new DateOnly(2026, 9, 1), EndsOn = new DateOnly(2027, 5, 31) };
var groupA = new AgeGroup { Code = $"RA{tag}", Name = $"Khối Mầm {tag}", MinimumCompletedMonths = 36, MaximumCompletedMonths = 47, CapacityLimit = 20 };
var groupB = new AgeGroup { Code = $"RB{tag}", Name = $"Khối Lá {tag}", MinimumCompletedMonths = 48, MaximumCompletedMonths = 59, CapacityLimit = 25 };
var manager = Account($"rpt-bgh-{tag}");
var studentA = new Student { Code = $"RPT-A-{tag}", FullName = "Bé An Báo Cáo", DateOfBirth = new DateOnly(2023, 3, 1), Sex = ChildSex.Female };
var studentB = new Student { Code = $"RPT-B-{tag}", FullName = "Bé Bình Báo Cáo", DateOfBirth = new DateOnly(2022, 3, 1), Sex = ChildSex.Male };
db.AddRange(year, groupA, groupB, manager, studentA, studentB);
await db.SaveChangesAsync();

var roomA = new Classroom { Code = $"MA-{tag}", Name = $"Lớp Mầm A {tag}", SchoolYearId = year.Id, AgeGroupId = groupA.Id, Capacity = 10 };
var roomB = new Classroom { Code = $"LB-{tag}", Name = $"Lớp Lá B {tag}", SchoolYearId = year.Id, AgeGroupId = groupB.Id, Capacity = 15 };
db.AddRange(roomA, roomB);
await db.SaveChangesAsync();

var feeA = new FeeSchedule { AgeGroupId = groupA.Id, EffectiveFromMonth = new DateOnly(2026, 9, 1), TuitionAmount = 1_000_000m, DailyMealAmount = 30_000m };
var feeB = new FeeSchedule { AgeGroupId = groupB.Id, EffectiveFromMonth = new DateOnly(2026, 9, 1), TuitionAmount = 1_500_000m, DailyMealAmount = 35_000m };
db.AddRange(
    feeA, feeB,
    new StudentPlacement { StudentId = studentA.Id, ClassroomId = roomA.Id, StartsOn = new DateOnly(2026, 9, 1), ApprovedById = manager.Id },
    new StudentPlacement { StudentId = studentB.Id, ClassroomId = roomB.Id, StartsOn = new DateOnly(2026, 9, 1), ApprovedById = manager.Id });
await db.SaveChangesAsync();

// Period 1 (Oct 2026 — past, fully closed, paid, and measured for roomA)
var octDay = new DateOnly(2026, 10, 5);
db.AddRange(
    new AttendanceRecord { StudentId = studentA.Id, ClassroomId = roomA.Id, SchoolDate = octDay, Status = AttendanceStatus.CheckedOut, CheckedInById = manager.Id, CheckedInAtUtc = AttendanceScope.UtcAt(octDay, new TimeOnly(7, 30)) },
    new MealRoster { ClassroomId = roomA.Id, SchoolDate = octDay, ClosedById = manager.Id, ClosedAtUtc = AttendanceScope.UtcAt(octDay, new TimeOnly(8, 30)) });
var invOctA = new FeeInvoice
{
    Code = $"HP-OCT-A-{tag}", StudentId = studentA.Id, ClassroomId = roomA.Id, FeeScheduleId = feeA.Id,
    BillingMonth = periodClosed, Status = InvoiceStatus.Paid, TotalAmount = 1_600_000m,
    IssuedById = manager.Id, IssuedAtUtc = AttendanceScope.UtcAt(octDay, new TimeOnly(9, 0))
};
db.FeeInvoices.Add(invOctA);
await db.SaveChangesAsync();
db.Payments.Add(new Payment
{
    FeeInvoiceId = invOctA.Id, Method = PaymentMethod.Cash, Amount = 1_600_000m,
    ConfirmedById = manager.Id, ReceivedAtUtc = AttendanceScope.UtcAt(octDay, new TimeOnly(10, 0)),
    ConfirmedAtUtc = AttendanceScope.UtcAt(octDay, new TimeOnly(10, 0))
});
var growthRef = new GrowthReference
{
    Version = $"WHO-{tag}", Sex = ChildSex.Female, Indicator = GrowthIndicator.WeightForAge,
    Axis = GrowthReferenceAxis.AgeInMonths, AxisValue = 43, L = -0.35m, M = 15.1m, S = 0.12m
};
var growthRec = new GrowthRecord
{
    StudentId = studentA.Id, RecordedById = manager.Id, MeasuredOn = octDay,
    WeightKg = 14.8m, StatureCm = 98.5m, StatureMethod = StatureMethod.StandingHeight
};
db.AddRange(growthRef, growthRec);
await db.SaveChangesAsync();
db.GrowthAssessments.Add(new GrowthAssessment
{
    GrowthRecordId = growthRec.Id, Indicator = GrowthIndicator.WeightForAge,
    GrowthReferenceId = growthRef.Id, ZScore = -0.25m, AlertCategory = "Normal"
});

// Period 2 (Nov 2026 — current month, unclosed attendance & unpaid invoice for roomB)
var novDay = new DateOnly(2026, 11, 10);
db.AddRange(
    new AttendanceRecord { StudentId = studentB.Id, ClassroomId = roomB.Id, SchoolDate = novDay, Status = AttendanceStatus.CheckedIn, CheckedInById = manager.Id, CheckedInAtUtc = AttendanceScope.UtcAt(novDay, new TimeOnly(7, 45)) },
    new FeeInvoice
    {
        Code = $"HP-NOV-B-{tag}", StudentId = studentB.Id, ClassroomId = roomB.Id, FeeScheduleId = feeB.Id,
        BillingMonth = periodOpen, Status = InvoiceStatus.Unpaid, TotalAmount = 2_200_000m,
        IssuedById = manager.Id, IssuedAtUtc = AttendanceScope.UtcAt(novDay, new TimeOnly(9, 0))
    });
await db.SaveChangesAsync();

// 3. Cross-check filters across 2 classrooms and 2 periods
var octRoomA = await reports.BuildAsync(periodClosed, groupA.Id, roomA.Id, default);
Assert(octRoomA.EnrolledStudents == 1 && octRoomA.TotalCapacity == 10, "Oct Room A enrollment mismatch.");
Assert(octRoomA.PresentDays == 1 && octRoomA.UnclosedAttendanceDays == 0, "Oct Room A attendance mismatch.");
Assert(octRoomA.CollectedRevenue == 1_600_000m && octRoomA.UnpaidInvoices == 0, "Oct Room A revenue mismatch.");
Assert(octRoomA.MeasuredStudents == 1 && octRoomA.HealthAlerts == 0, "Oct Room A growth mismatch.");
Assert(!octRoomA.IsProvisional, "Fully closed past period for Room A must NOT be provisional.");

var octRoomB = await reports.BuildAsync(periodClosed, groupB.Id, roomB.Id, default);
Assert(octRoomB.EnrolledStudents == 1 && octRoomB.CollectedRevenue == 0m, "Oct Room B must not leak Room A revenue.");
Assert(octRoomB.IsProvisional, "Oct Room B with no attendance/invoices/growth must be provisional.");

var novRoomB = await reports.BuildAsync(periodOpen, groupB.Id, roomB.Id, default);
Assert(novRoomB.EnrolledStudents == 1 && novRoomB.PresentDays == 1 && novRoomB.UnclosedAttendanceDays == 1,
    "Nov Room B must flag unclosed attendance.");
Assert(novRoomB.TotalBilled == 2_200_000m && novRoomB.CollectedRevenue == 0m && novRoomB.UnpaidInvoices == 1,
    "Nov Room B must show unpaid billed amount.");
Assert(novRoomB.IsProvisional && novRoomB.AttendanceProvisional && novRoomB.RevenueProvisional && novRoomB.HealthProvisional,
    "Nov Room B must be marked provisional.");

// 4. Verify Excel (.xlsx) export with Vietnamese content + AuditEvent
var excel = await reports.ExportExcelAsync(manager.Id, "Ban giám hiệu", periodClosed, groupA.Id, roomA.Id, default);
Assert(excel.FileName == "bao-cao-kms-2026-10.xlsx", "Unexpected Excel filename.");
Assert(excel.Content.Length > 500, "Excel output is unexpectedly empty.");
using (var ms = new MemoryStream(excel.Content))
using (var wb = new XLWorkbook(ms))
{
    var ws = wb.Worksheet("Báo cáo kỳ");
    Assert(ws.Cell(1, 1).GetString().Contains("KỲ 10/2026", StringComparison.Ordinal), "Excel header must contain Vietnamese period.");
    Assert(ws.Cell(3, 2).GetString() == "Đã chốt", "Closed Oct Room A export must show 'Đã chốt'.");
    Assert(ws.Cell(8, 2).GetValue<decimal>() == 1_600_000m, "Excel collected revenue must match DB.");
    Assert(ws.Cell(12, 1).GetString() == roomA.Name, "Excel detail row must match filtered classroom.");
}

// 5. Verify PDF (.pdf) export + AuditEvent
var pdf = await reports.ExportPdfAsync(manager.Id, "Ban giám hiệu", periodOpen, groupB.Id, roomB.Id, default);
Assert(pdf.FileName == "bao-cao-kms-2026-11.pdf", "Unexpected PDF filename.");
Assert(pdf.Content.Length > 1000 && Encoding.ASCII.GetString(pdf.Content, 0, 5) == "%PDF-",
    "PDF output must be a valid non-empty PDF document.");

var excelAudit = await db.AuditEvents.AsNoTracking()
    .AnyAsync(x => x.ActorUserId == manager.Id && x.Action == "report.export.excel" &&
                   x.ResourceType == "Report" && x.ResourceKey == $"2026-10|g:{groupA.Id}|c:{roomA.Id}");
var pdfAudit = await db.AuditEvents.AsNoTracking()
    .AnyAsync(x => x.ActorUserId == manager.Id && x.Action == "report.export.pdf" &&
                   x.ResourceType == "Report" && x.ResourceKey == $"2026-11|g:{groupB.Id}|c:{roomB.Id}");
Assert(excelAudit && pdfAudit, "Both Excel and PDF export audit events must be recorded.");

Console.WriteLine("Reports KPI filtering, provisional flags, role checks, Excel/PDF exports, and audit checks passed.");

static KmsUser Account(string username) => new()
{
    UserName = username,
    NormalizedUserName = username.ToUpperInvariant(),
    DisplayName = username,
    SecurityStamp = Guid.NewGuid().ToString("N")
};

static ClaimsPrincipal PrincipalWithRole(string role) =>
    new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, role)], "test"));

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class FixedClock(DateTime utc) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
