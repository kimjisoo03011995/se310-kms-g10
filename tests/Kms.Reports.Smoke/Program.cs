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

// 2. Seed two school years (previous year + current year), two age groups, classrooms, and students
var prevYear = new SchoolYear { Code = $"RPT-OLD-{tag}", StartsOn = new DateOnly(2025, 9, 1), EndsOn = new DateOnly(2026, 5, 31) };
var year = new SchoolYear { Code = $"RPT-{tag}", StartsOn = new DateOnly(2026, 9, 1), EndsOn = new DateOnly(2027, 5, 31) };
var groupA = new AgeGroup { Code = $"RA{tag}", Name = $"Khối Mầm {tag}", MinimumCompletedMonths = 36, MaximumCompletedMonths = 47, CapacityLimit = 20 };
var groupB = new AgeGroup { Code = $"RB{tag}", Name = $"Khối Lá {tag}", MinimumCompletedMonths = 48, MaximumCompletedMonths = 59, CapacityLimit = 25 };
var manager = Account($"rpt-bgh-{tag}");
var studentA = new Student { Code = $"RPT-A-{tag}", FullName = "Bé An Báo Cáo", DateOfBirth = new DateOnly(2023, 3, 1), Sex = ChildSex.Female };
var studentB = new Student { Code = $"RPT-B-{tag}", FullName = "Bé Bình Báo Cáo", DateOfBirth = new DateOnly(2022, 3, 1), Sex = ChildSex.Male };
var transferChild = new Student { Code = $"RPT-T-{tag}", FullName = "Bé Chuyển Lớp", DateOfBirth = new DateOnly(2023, 2, 1), Sex = ChildSex.Male };
db.AddRange(prevYear, year, groupA, groupB, manager, studentA, studentB, transferChild);
await db.SaveChangesAsync();

// Previous-year classroom in groupA (20 seats) MUST be excluded from 2026-10 / 2026-11 reports!
var oldRoomA = new Classroom { Code = $"MA-OLD-{tag}", Name = $"Lớp Mầm Cũ {tag}", SchoolYearId = prevYear.Id, AgeGroupId = groupA.Id, Capacity = 20 };
var roomA = new Classroom { Code = $"MA-{tag}", Name = $"Lớp Mầm A {tag}", SchoolYearId = year.Id, AgeGroupId = groupA.Id, Capacity = 10 };
var roomA2 = new Classroom { Code = $"MA2-{tag}", Name = $"Lớp Mầm A2 {tag}", SchoolYearId = year.Id, AgeGroupId = groupA.Id, Capacity = 12 };
var roomB = new Classroom { Code = $"LB-{tag}", Name = $"Lớp Lá B {tag}", SchoolYearId = year.Id, AgeGroupId = groupB.Id, Capacity = 15 };
db.AddRange(oldRoomA, roomA, roomA2, roomB);
await db.SaveChangesAsync();

var feeA = new FeeSchedule { AgeGroupId = groupA.Id, EffectiveFromMonth = new DateOnly(2026, 9, 1), TuitionAmount = 1_000_000m, DailyMealAmount = 30_000m };
var feeB = new FeeSchedule { AgeGroupId = groupB.Id, EffectiveFromMonth = new DateOnly(2026, 9, 1), TuitionAmount = 1_500_000m, DailyMealAmount = 35_000m };
db.AddRange(
    feeA, feeB,
    new StudentPlacement { StudentId = studentA.Id, ClassroomId = roomA.Id, StartsOn = new DateOnly(2026, 9, 1), ApprovedById = manager.Id },
    new StudentPlacement { StudentId = studentB.Id, ClassroomId = roomB.Id, StartsOn = new DateOnly(2026, 9, 1), ApprovedById = manager.Id },
    // Mid-month transfer in Nov 2026: roomA (Nov 1-14) -> roomA2 (Nov 15+)
    new StudentPlacement { StudentId = transferChild.Id, ClassroomId = roomA.Id, StartsOn = new DateOnly(2026, 11, 1), EndsOn = new DateOnly(2026, 11, 14), ApprovedById = manager.Id },
    new StudentPlacement { StudentId = transferChild.Id, ClassroomId = roomA2.Id, StartsOn = new DateOnly(2026, 11, 15), ApprovedById = manager.Id });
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
// Transfer child measured on Nov 5 while in roomA (with Underweight alert) -> MUST NOT count in roomA2!
var transferMeasureDay = new DateOnly(2026, 11, 5);
var transferGrowthRec = new GrowthRecord
{
    StudentId = transferChild.Id, RecordedById = manager.Id, MeasuredOn = transferMeasureDay,
    WeightKg = 10.5m, StatureCm = 95.0m, StatureMethod = StatureMethod.StandingHeight
};
db.AddRange(growthRef, growthRec, transferGrowthRec);
await db.SaveChangesAsync();
db.GrowthAssessments.AddRange(
    new GrowthAssessment
    {
        GrowthRecordId = growthRec.Id, Indicator = GrowthIndicator.WeightForAge,
        GrowthReferenceId = growthRef.Id, ZScore = -0.25m, AlertCategory = "Normal"
    },
    new GrowthAssessment
    {
        GrowthRecordId = transferGrowthRec.Id, Indicator = GrowthIndicator.WeightForAge,
        GrowthReferenceId = growthRef.Id, ZScore = -2.40m, AlertCategory = "Underweight"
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

// 3. Verify school-year filtering: groupA in Oct 2026 has ONLY roomA (10) + roomA2 (12) = 22 seats, excluding prevYear oldRoomA (20)
var octGroupA = await reports.BuildAsync(periodClosed, groupA.Id, null, default);
Assert(octGroupA.Classes.Count == 2 && octGroupA.Classes.All(c => c.ClassroomId != oldRoomA.Id),
    "Previous school year classroom must be excluded from current-year period.");
Assert(octGroupA.TotalCapacity == 22, $"Expected groupA capacity 22 (10+12), got {octGroupA.TotalCapacity}.");

var prevYearSnapshot = await reports.BuildAsync(new DateOnly(2025, 10, 1), groupA.Id, null, default);
Assert(prevYearSnapshot.Classes.Count == 1 && prevYearSnapshot.Classes[0].ClassroomId == oldRoomA.Id && prevYearSnapshot.TotalCapacity == 20,
    "Previous-year period must include only previous-year classroom (20 seats).");

// 4. Cross-check filters across 2 classrooms and 2 periods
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

// 5. Verify mid-month transfer growth attribution across Dashboard, Excel, and PDF
var novGroupA = await reports.BuildAsync(periodOpen, groupA.Id, null, default);
var novRowA = novGroupA.Classes.Single(c => c.ClassroomId == roomA.Id);
var novRowA2 = novGroupA.Classes.Single(c => c.ClassroomId == roomA2.Id);
Assert(novRowA.MeasuredStudents == 1 && novRowA.HealthAlerts == 1,
    "Transfer child measured on Nov 5 while in roomA must be counted in roomA.");
Assert(novRowA2.MeasuredStudents == 0 && novRowA2.HealthAlerts == 0,
    "Transfer child measured before moving to roomA2 must NOT be counted in roomA2.");
Assert(novGroupA.MeasuredStudents == 1 && novGroupA.HealthAlerts == 1,
    "Group total must count transfer measurement exactly once.");

var novRoomA2Only = await reports.BuildAsync(periodOpen, groupA.Id, roomA2.Id, default);
Assert(novRoomA2Only.MeasuredStudents == 0 && novRoomA2Only.HealthAlerts == 0,
    "Filtering directly by roomA2 must show 0 measurements and 0 alerts.");

var transferExcel = await reports.ExportExcelAsync(manager.Id, "Ban giám hiệu", periodOpen, groupA.Id, null, default);
using (var ms = new MemoryStream(transferExcel.Content))
using (var wb = new XLWorkbook(ms))
{
    var ws = wb.Worksheet("Báo cáo kỳ");
    Assert(ws.Cell(6, 2).GetString() == "2 trẻ" && ws.Cell(6, 3).GetString() == "2 lớp",
        "Excel must show actual enrollment and the number of classes in the selected school year.");
    Assert(ws.Cell(9, 2).GetString() == "1/2 trẻ đã đo", "Excel total measured must match dashboard.");
    Assert(ws.Cell(11, 3).GetString() == "Sĩ số" && ws.Cell(11, 4).GetString() == "Chỉ tiêu lớp",
        "Excel must show enrollment and capacity in separate columns.");
    var excelRows = Enumerable.Range(12, 2).ToDictionary(r => ws.Cell(r, 1).GetString());
    foreach (var classroom in novGroupA.Classes)
    {
        var row = excelRows[classroom.ClassroomName];
        Assert(ws.Cell(row, 3).GetValue<int>() == classroom.EnrolledStudents &&
               ws.Cell(row, 4).GetValue<int>() == classroom.Capacity,
            $"Excel enrollment and capacity must match the dashboard for {classroom.ClassroomName}.");
    }
    Assert(ws.Cell(excelRows[roomA.Name], 10).GetString() == "1/1", "Excel roomA must show 1 measured / 1 alert.");
    Assert(ws.Cell(excelRows[roomA2.Name], 10).GetString() == "0/0", "Excel roomA2 must show 0 measured / 0 alerts.");
}

var transferPdf = await reports.ExportPdfAsync(manager.Id, "Ban giám hiệu", periodOpen, groupA.Id, null, default);
Assert(transferPdf.Content.Length > 1000 && Encoding.ASCII.GetString(transferPdf.Content, 0, 5) == "%PDF-",
    "Mid-month transfer PDF export must be a valid PDF document.");

// 6. Verify Excel (.xlsx) export with Vietnamese content + AuditEvent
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

// 7. Verify PDF (.pdf) export + AuditEvent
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

Console.WriteLine("Reports school-year filtering, mid-month transfer WHO attribution, provisional flags, role checks, Excel/PDF exports, and audit checks passed.");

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
