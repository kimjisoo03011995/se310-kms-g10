using System.Globalization;
using System.Security.Claims;
using ClosedXML.Excel;
using Kms.Web.Attendance;
using Kms.Web.Care;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Kms.Web.School;

public sealed record ReportFilterOption(long Id, string Name, long? AgeGroupId = null);

public sealed record ReportClassRow(
    long ClassroomId,
    string ClassroomName,
    string AgeGroupName,
    int EnrolledStudents,
    int Capacity,
    int PresentDays,
    int ExcusedDays,
    int UnexcusedDays,
    int UnclosedAttendanceDays,
    decimal CollectedRevenue,
    decimal TotalBilled,
    int UnpaidInvoices,
    int MeasuredStudents,
    int HealthAlerts,
    bool IsProvisional)
{
    public int TotalAttendanceDays => PresentDays + ExcusedDays + UnexcusedDays;
    public decimal AttendanceRatePercent =>
        TotalAttendanceDays == 0 ? 0m : Math.Round(PresentDays * 100m / TotalAttendanceDays, 1);
}

public sealed record ReportSnapshot(
    DateOnly Month,
    long? AgeGroupId,
    long? ClassroomId,
    string AgeGroupLabel,
    string ClassroomLabel,
    int EnrolledStudents,
    int TotalCapacity,
    int PresentDays,
    int ExcusedDays,
    int UnexcusedDays,
    int UnclosedAttendanceDays,
    decimal CollectedRevenue,
    decimal TotalBilled,
    int UnpaidInvoices,
    int MeasuredStudents,
    int HealthAlerts,
    IReadOnlyDictionary<string, int> HealthBreakdown,
    bool AttendanceProvisional,
    bool RevenueProvisional,
    bool HealthProvisional,
    IReadOnlyList<string> ProvisionalReasons,
    IReadOnlyList<ReportClassRow> Classes,
    IReadOnlyList<ReportFilterOption> AgeGroups,
    IReadOnlyList<ReportFilterOption> Classrooms)
{
    public int TotalAttendanceDays => PresentDays + ExcusedDays + UnexcusedDays;
    public decimal AttendanceRatePercent =>
        TotalAttendanceDays == 0 ? 0m : Math.Round(PresentDays * 100m / TotalAttendanceDays, 1);
    public decimal OccupancyRatePercent =>
        TotalCapacity == 0 ? 0m : Math.Round(EnrolledStudents * 100m / TotalCapacity, 1);
    public decimal CollectionRatePercent =>
        TotalBilled == 0 ? 0m : Math.Round(CollectedRevenue * 100m / TotalBilled, 1);
    public bool IsProvisional => AttendanceProvisional || RevenueProvisional || HealthProvisional;
}

public sealed record ExportedReport(byte[] Content, string FileName, string ContentType);

public sealed class ReportService(KmsDbContext db, AttendanceScope scope)
{
    private static readonly TimeZoneInfo SchoolZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public static bool CanAccess(ClaimsPrincipal user, IConfiguration config) =>
        user.IsInRole(SchoolSetup.Management(config)) || user.IsInRole(SchoolSetup.Accountant);

    public async Task<ReportSnapshot> BuildAsync(
        DateOnly month,
        long? ageGroupId,
        long? classroomId,
        CancellationToken ct)
    {
        if (month.Day != 1 || month.Year is < 2000 or > 2100)
            throw new AttendanceFailure(400, "Kỳ báo cáo phải theo định dạng năm-tháng.");

        var monthEnd = month.AddMonths(1).AddDays(-1);
        var ageGroups = await db.AgeGroups.AsNoTracking()
            .OrderBy(x => x.MinimumCompletedMonths).ThenBy(x => x.Name)
            .Select(x => new ReportFilterOption(x.Id, x.Name)).ToListAsync(ct);

        var allClassrooms = await (from room in db.Classrooms.AsNoTracking()
                                   join year in db.SchoolYears.AsNoTracking() on room.SchoolYearId equals year.Id
                                   join groupItem in db.AgeGroups.AsNoTracking() on room.AgeGroupId equals groupItem.Id
                                   where year.StartsOn <= monthEnd && year.EndsOn >= month
                                   orderby groupItem.MinimumCompletedMonths, room.Name
                                   select new
                                   {
                                       room.Id,
                                       room.Name,
                                       room.Capacity,
                                       room.AgeGroupId,
                                       AgeGroupName = groupItem.Name
                                   }).ToListAsync(ct);

        var classroomOptions = allClassrooms
            .Select(x => new ReportFilterOption(x.Id, x.Name, x.AgeGroupId))
            .ToList();

        var selectedRooms = allClassrooms
            .Where(x => (ageGroupId is null || x.AgeGroupId == ageGroupId.Value) &&
                        (classroomId is null || x.Id == classroomId.Value))
            .ToList();

        var roomIds = selectedRooms.Select(x => x.Id).ToArray();
        var placements = roomIds.Length == 0
            ? []
            : await db.StudentPlacements.AsNoTracking()
                .Where(p => roomIds.Contains(p.ClassroomId) && p.StartsOn <= monthEnd &&
                            (p.EndsOn == null || p.EndsOn >= month))
                .Select(p => new { p.Id, p.ClassroomId, p.StudentId, p.StartsOn, p.EndsOn })
                .ToListAsync(ct);

        var studentIds = placements.Select(x => x.StudentId).Distinct().ToArray();

        // Load every active placement in the period for these students so mid-month transfers resolve accurately on MeasuredOn.
        var studentPeriodPlacements = studentIds.Length == 0
            ? []
            : await db.StudentPlacements.AsNoTracking()
                .Where(p => studentIds.Contains(p.StudentId) && p.StartsOn <= monthEnd &&
                            (p.EndsOn == null || p.EndsOn >= month))
                .Select(p => new { p.Id, p.ClassroomId, p.StudentId, p.StartsOn, p.EndsOn })
                .ToListAsync(ct);

        var attendance = roomIds.Length == 0
            ? []
            : await db.AttendanceRecords.AsNoTracking()
                .Where(a => roomIds.Contains(a.ClassroomId) && a.SchoolDate >= month && a.SchoolDate <= monthEnd)
                .Select(a => new { a.ClassroomId, a.SchoolDate, a.Status })
                .ToListAsync(ct);

        var closedRosters = roomIds.Length == 0
            ? []
            : await db.MealRosters.AsNoTracking()
                .Where(r => roomIds.Contains(r.ClassroomId) && r.SchoolDate >= month && r.SchoolDate <= monthEnd &&
                            r.ClosedAtUtc != null)
                .Select(r => new { r.ClassroomId, r.SchoolDate })
                .ToListAsync(ct);
        var closedSet = closedRosters.Select(x => (x.ClassroomId, x.SchoolDate)).ToHashSet();

        var invoices = roomIds.Length == 0
            ? []
            : await db.FeeInvoices.AsNoTracking()
                .Where(i => roomIds.Contains(i.ClassroomId) && i.BillingMonth == month &&
                            i.Status != InvoiceStatus.Cancelled)
                .Select(i => new { i.Id, i.ClassroomId, i.Status, i.TotalAmount })
                .ToListAsync(ct);
        var invoiceIds = invoices.Select(x => x.Id).ToArray();
        var paymentsByInvoice = invoiceIds.Length == 0
            ? new Dictionary<long, decimal>()
            : await db.Payments.AsNoTracking()
                .Where(p => invoiceIds.Contains(p.FeeInvoiceId))
                .GroupBy(p => p.FeeInvoiceId)
                .Select(g => new { InvoiceId = g.Key, Amount = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.InvoiceId, x => x.Amount, ct);

        var growthRecords = studentIds.Length == 0
            ? []
            : await db.GrowthRecords.AsNoTracking()
                .Where(g => studentIds.Contains(g.StudentId) && g.MeasuredOn >= month && g.MeasuredOn <= monthEnd)
                .Select(g => new { g.Id, g.StudentId, g.MeasuredOn })
                .ToListAsync(ct);

        var selectedRoomSet = roomIds.ToHashSet();
        var placementsByStudent = studentPeriodPlacements
            .GroupBy(x => x.StudentId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.StartsOn).ThenByDescending(p => p.Id).ToList());

        var growthRoomById = new Dictionary<long, long>();
        foreach (var record in growthRecords)
        {
            if (!placementsByStudent.TryGetValue(record.StudentId, out var history)) continue;
            var active = history.FirstOrDefault(p =>
                p.StartsOn <= record.MeasuredOn && (p.EndsOn == null || p.EndsOn >= record.MeasuredOn));
            if (active is not null && selectedRoomSet.Contains(active.ClassroomId))
                growthRoomById[record.Id] = active.ClassroomId;
        }

        var matchedGrowthIds = growthRoomById.Keys.ToArray();
        var assessments = matchedGrowthIds.Length == 0
            ? []
            : await db.GrowthAssessments.AsNoTracking()
                .Where(a => matchedGrowthIds.Contains(a.GrowthRecordId))
                .Select(a => new { a.GrowthRecordId, a.AlertCategory })
                .ToListAsync(ct);

        var isCurrentOrFutureMonth = month >= new DateOnly(scope.Today.Year, scope.Today.Month, 1);

        var rows = new List<ReportClassRow>(selectedRooms.Count);
        foreach (var room in selectedRooms)
        {
            var enrolled = placements.Where(x => x.ClassroomId == room.Id).Select(x => x.StudentId).Distinct().Count();
            var roomAttendance = attendance.Where(x => x.ClassroomId == room.Id).ToList();
            var present = roomAttendance.Count(x => x.Status is AttendanceStatus.CheckedIn or AttendanceStatus.CheckedOut);
            var excused = roomAttendance.Count(x => x.Status == AttendanceStatus.Excused);
            var unexcused = roomAttendance.Count(x => x.Status == AttendanceStatus.Unexcused);
            var unclosedDays = roomAttendance.Select(x => x.SchoolDate).Distinct()
                .Count(d => !closedSet.Contains((room.Id, d)));

            var roomInvoices = invoices.Where(x => x.ClassroomId == room.Id).ToList();
            var billed = roomInvoices.Sum(x => x.TotalAmount);
            var collected = roomInvoices.Sum(x => paymentsByInvoice.GetValueOrDefault(x.Id));
            var unpaid = roomInvoices.Count(x => x.Status == InvoiceStatus.Unpaid);

            var measured = growthRecords
                .Where(g => growthRoomById.TryGetValue(g.Id, out var rid) && rid == room.Id)
                .Select(g => g.StudentId).Distinct().Count();
            var alerts = assessments.Count(a =>
                HealthService.IsAlertCategory(a.AlertCategory) &&
                growthRoomById.TryGetValue(a.GrowthRecordId, out var rid) && rid == room.Id);

            var roomProvisional = isCurrentOrFutureMonth || unclosedDays > 0 || unpaid > 0 || (enrolled > 0 && measured == 0);
            rows.Add(new ReportClassRow(
                room.Id, room.Name, room.AgeGroupName, enrolled, room.Capacity,
                present, excused, unexcused, unclosedDays,
                collected, billed, unpaid, measured, alerts, roomProvisional));
        }

        var totalEnrolled = studentIds.Length;
        var totalCapacity = rows.Sum(x => x.Capacity);
        var totalPresent = rows.Sum(x => x.PresentDays);
        var totalExcused = rows.Sum(x => x.ExcusedDays);
        var totalUnexcused = rows.Sum(x => x.UnexcusedDays);
        var totalUnclosed = rows.Sum(x => x.UnclosedAttendanceDays);
        var totalCollected = rows.Sum(x => x.CollectedRevenue);
        var totalBilled = rows.Sum(x => x.TotalBilled);
        var totalUnpaid = rows.Sum(x => x.UnpaidInvoices);
        var totalMeasured = growthRecords
            .Where(g => growthRoomById.ContainsKey(g.Id))
            .Select(g => g.StudentId).Distinct().Count();
        var breakdown = assessments
            .GroupBy(a => HealthService.DescribeAlertCategory(a.AlertCategory))
            .OrderByDescending(g => g.Count())
            .ToDictionary(g => g.Key, g => g.Count());
        var totalAlerts = assessments.Count(a => HealthService.IsAlertCategory(a.AlertCategory));

        var attendanceProvisional = isCurrentOrFutureMonth || totalUnclosed > 0 ||
            (totalEnrolled > 0 && totalPresent + totalExcused + totalUnexcused == 0);
        var revenueProvisional = isCurrentOrFutureMonth || totalUnpaid > 0 ||
            (totalEnrolled > 0 && invoices.Count == 0);
        var healthProvisional = totalEnrolled > 0 && totalMeasured < totalEnrolled;

        var reasons = new List<string>();
        if (isCurrentOrFutureMonth)
            reasons.Add($"Kỳ {month:MM/yyyy} chưa kết thúc theo ngày hệ thống.");
        if (totalUnclosed > 0)
            reasons.Add($"Còn {totalUnclosed} lượt ngày-lớp có điểm danh chưa chốt sổ suất ăn.");
        else if (totalEnrolled > 0 && totalPresent + totalExcused + totalUnexcused == 0)
            reasons.Add("Chưa có dữ liệu điểm danh trong kỳ.");
        if (totalUnpaid > 0)
            reasons.Add($"Còn {totalUnpaid} hóa đơn chưa xác nhận thanh toán.");
        else if (totalEnrolled > 0 && invoices.Count == 0)
            reasons.Add("Chưa lập hóa đơn học phí trong kỳ.");
        if (totalEnrolled > 0 && totalMeasured == 0)
            reasons.Add("Chưa có dữ liệu đo thể lực WHO trong kỳ.");
        else if (totalMeasured < totalEnrolled)
            reasons.Add($"Mới đo thể lực {totalMeasured}/{totalEnrolled} trẻ trong kỳ.");

        var ageGroupLabel = ageGroupId is null
            ? "Tất cả khối"
            : ageGroups.FirstOrDefault(x => x.Id == ageGroupId.Value)?.Name ?? $"Khối #{ageGroupId}";
        var classroomLabel = classroomId is null
            ? "Tất cả lớp"
            : selectedRooms.FirstOrDefault(x => x.Id == classroomId.Value)?.Name ?? $"Lớp #{classroomId}";

        return new ReportSnapshot(
            month, ageGroupId, classroomId, ageGroupLabel, classroomLabel,
            totalEnrolled, totalCapacity,
            totalPresent, totalExcused, totalUnexcused, totalUnclosed,
            totalCollected, totalBilled, totalUnpaid,
            totalMeasured, totalAlerts, breakdown,
            attendanceProvisional, revenueProvisional, healthProvisional,
            reasons, rows, ageGroups, classroomOptions);
    }

    public async Task<ExportedReport> ExportExcelAsync(
        long actorId, string actorName, DateOnly month, long? ageGroupId, long? classroomId, CancellationToken ct)
    {
        var snapshot = await BuildAsync(month, ageGroupId, classroomId, ct);
        var nowUtc = scope.UtcNow;
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), SchoolZone);

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Báo cáo kỳ");

        ws.Cell(1, 1).Value = $"BÁO CÁO QUẢN TRỊ KMS · KỲ {snapshot.Month:MM/yyyy}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;

        ws.Cell(2, 1).Value = "Khối:";
        ws.Cell(2, 2).Value = snapshot.AgeGroupLabel;
        ws.Cell(2, 3).Value = "Lớp:";
        ws.Cell(2, 4).Value = snapshot.ClassroomLabel;
        ws.Cell(3, 1).Value = "Trạng thái số liệu:";
        ws.Cell(3, 2).Value = snapshot.IsProvisional ? "Tạm tính" : "Đã chốt";
        ws.Cell(3, 3).Value = "Người xuất:";
        ws.Cell(3, 4).Value = $"{actorName} ({localNow:dd/MM/yyyy HH:mm})";

        ws.Cell(5, 1).Value = "Chỉ tiêu KPI";
        ws.Cell(5, 2).Value = "Giá trị";
        ws.Cell(5, 3).Value = "Tỷ lệ / Chi tiết";
        ws.Cell(5, 4).Value = "Trạng thái";
        ws.Range(5, 1, 5, 4).Style.Font.Bold = true;
        ws.Range(5, 1, 5, 4).Style.Fill.BackgroundColor = XLColor.FromHtml("#EAF4F8");

        ws.Cell(6, 1).Value = "Sĩ số";
        ws.Cell(6, 2).Value = $"{snapshot.EnrolledStudents} trẻ";
        ws.Cell(6, 3).Value = $"{snapshot.Classes.Count} lớp";
        ws.Cell(6, 4).Value = "Từ phân lớp";

        ws.Cell(7, 1).Value = "Chuyên cần";
        ws.Cell(7, 2).Value = $"{snapshot.PresentDays}/{snapshot.TotalAttendanceDays} lượt";
        ws.Cell(7, 3).Value = $"{snapshot.AttendanceRatePercent:0.0}% (Có phép: {snapshot.ExcusedDays}, Không phép: {snapshot.UnexcusedDays})";
        ws.Cell(7, 4).Value = snapshot.AttendanceProvisional ? "Tạm tính" : "Đã chốt";

        ws.Cell(8, 1).Value = "Doanh thu đã thu";
        ws.Cell(8, 2).Value = snapshot.CollectedRevenue;
        ws.Cell(8, 2).Style.NumberFormat.Format = "#,##0";
        ws.Cell(8, 3).Value = $"Tổng lập: {snapshot.TotalBilled:N0} đ · Chưa thu: {snapshot.UnpaidInvoices} hóa đơn";
        ws.Cell(8, 4).Value = snapshot.RevenueProvisional ? "Tạm tính" : "Đã chốt";

        ws.Cell(9, 1).Value = "Tổng hợp thể lực";
        ws.Cell(9, 2).Value = $"{snapshot.MeasuredStudents}/{snapshot.EnrolledStudents} trẻ đã đo";
        ws.Cell(9, 3).Value = snapshot.MeasuredStudents == 0
            ? "Chưa có dữ liệu thể lực WHO trong kỳ"
            : $"Cảnh báo cần theo dõi: {snapshot.HealthAlerts}";
        ws.Cell(9, 4).Value = snapshot.HealthProvisional ? "Tạm tính" : "Đã chốt";

        var row = 11;
        string[] headers =
        [
            "Lớp", "Khối", "Sĩ số", "Chỉ tiêu lớp", "Có mặt", "Vắng (CP/KP)", "Chuyên cần (%)",
            "Đã thu (đ)", "Tổng lập (đ)", "Thể lực (đo/cảnh báo)", "Trạng thái"
        ];
        for (int i = 0; i < headers.Length; i++)
            ws.Cell(row, i + 1).Value = headers[i];
        ws.Range(row, 1, row, headers.Length).Style.Font.Bold = true;
        ws.Range(row, 1, row, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#EAF4F8");

        foreach (var item in snapshot.Classes)
        {
            row++;
            ws.Cell(row, 1).Value = item.ClassroomName;
            ws.Cell(row, 2).Value = item.AgeGroupName;
            ws.Cell(row, 3).Value = item.EnrolledStudents;
            ws.Cell(row, 4).Value = item.Capacity;
            ws.Cell(row, 5).Value = item.PresentDays;
            ws.Cell(row, 6).Value = $"{item.ExcusedDays}/{item.UnexcusedDays}";
            ws.Cell(row, 7).Value = item.AttendanceRatePercent;
            ws.Cell(row, 8).Value = item.CollectedRevenue;
            ws.Cell(row, 8).Style.NumberFormat.Format = "#,##0";
            ws.Cell(row, 9).Value = item.TotalBilled;
            ws.Cell(row, 9).Style.NumberFormat.Format = "#,##0";
            ws.Cell(row, 10).Value = $"{item.MeasuredStudents}/{item.HealthAlerts}";
            ws.Cell(row, 11).Value = item.IsProvisional ? "Tạm tính" : "Đã chốt";
        }

        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        await RecordExportAuditAsync(actorId, "report.export.excel", snapshot, nowUtc, ct);

        return new ExportedReport(
            ms.ToArray(),
            $"bao-cao-kms-{snapshot.Month:yyyy-MM}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    public async Task<ExportedReport> ExportPdfAsync(
        long actorId, string actorName, DateOnly month, long? ageGroupId, long? classroomId, CancellationToken ct)
    {
        var snapshot = await BuildAsync(month, ageGroupId, classroomId, ct);
        var nowUtc = scope.UtcNow;
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), SchoolZone);

        var bytes = Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(10).FontFamily(Fonts.Arial));

                page.Header().Column(col =>
                {
                    col.Item().Text($"BÁO CÁO QUẢN TRỊ KMS · KỲ {snapshot.Month:MM/yyyy}")
                        .Bold().FontSize(15).FontColor("#075975");
                    col.Item().Text($"Khối: {snapshot.AgeGroupLabel}  |  Lớp: {snapshot.ClassroomLabel}  |  Trạng thái: {(snapshot.IsProvisional ? "Tạm tính" : "Đã chốt")}")
                        .FontSize(9.5f).FontColor("#334E5E");
                    col.Item().Text($"Người xuất: {actorName} · Thời điểm: {localNow:dd/MM/yyyy HH:mm} (UTC+7)")
                        .FontSize(8.5f).FontColor("#5E7482");
                });

                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(10);

                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(2);
                            c.RelativeColumn(2);
                            c.RelativeColumn(4);
                            c.RelativeColumn(1.5f);
                        });
                        static IContainer HeaderCell(IContainer c) =>
                            c.Background("#EAF4F8").BorderBottom(1).BorderColor("#B7D3DF").Padding(5);
                        static IContainer BodyCell(IContainer c) =>
                            c.BorderBottom(0.5f).BorderColor("#D6E2E8").Padding(5);

                        table.Header(h =>
                        {
                            h.Cell().Element(HeaderCell).Text("Chỉ tiêu KPI").Bold();
                            h.Cell().Element(HeaderCell).Text("Số liệu").Bold();
                            h.Cell().Element(HeaderCell).Text("Diễn giải").Bold();
                            h.Cell().Element(HeaderCell).Text("Trạng thái").Bold();
                        });

                        table.Cell().Element(BodyCell).Text("Sĩ số");
                        table.Cell().Element(BodyCell).Text($"{snapshot.EnrolledStudents} trẻ");
                        table.Cell().Element(BodyCell).Text($"{snapshot.Classes.Count} lớp");
                        table.Cell().Element(BodyCell).Text("Từ phân lớp");

                        table.Cell().Element(BodyCell).Text("Chuyên cần");
                        table.Cell().Element(BodyCell).Text($"{snapshot.PresentDays}/{snapshot.TotalAttendanceDays} lượt ({snapshot.AttendanceRatePercent:0.0}%)");
                        table.Cell().Element(BodyCell).Text($"Có phép: {snapshot.ExcusedDays} · Không phép: {snapshot.UnexcusedDays} · Chưa chốt sổ: {snapshot.UnclosedAttendanceDays} ngày-lớp");
                        table.Cell().Element(BodyCell).Text(snapshot.AttendanceProvisional ? "Tạm tính" : "Đã chốt");

                        table.Cell().Element(BodyCell).Text("Doanh thu đã thu");
                        table.Cell().Element(BodyCell).Text($"{snapshot.CollectedRevenue:N0} đ");
                        table.Cell().Element(BodyCell).Text($"Tổng lập: {snapshot.TotalBilled:N0} đ ({snapshot.CollectionRatePercent:0.0}%) · Chưa thu: {snapshot.UnpaidInvoices} HĐ");
                        table.Cell().Element(BodyCell).Text(snapshot.RevenueProvisional ? "Tạm tính" : "Đã chốt");

                        table.Cell().Element(BodyCell).Text("Tổng hợp thể lực");
                        table.Cell().Element(BodyCell).Text($"{snapshot.MeasuredStudents}/{snapshot.EnrolledStudents} trẻ đã đo");
                        table.Cell().Element(BodyCell).Text(snapshot.MeasuredStudents == 0
                            ? "Chưa có dữ liệu đo thể lực WHO trong kỳ"
                            : $"Cảnh báo cần theo dõi: {snapshot.HealthAlerts}");
                        table.Cell().Element(BodyCell).Text(snapshot.HealthProvisional ? "Tạm tính" : "Đã chốt");
                    });

                    col.Item().Text("Chi tiết theo lớp").Bold().FontSize(11).FontColor("#075975");

                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(2);
                            c.RelativeColumn(1.5f);
                            c.RelativeColumn(1);
                            c.RelativeColumn(1);
                            c.RelativeColumn(1.4f);
                            c.RelativeColumn(1.8f);
                            c.RelativeColumn(1.8f);
                            c.RelativeColumn(1.4f);
                            c.RelativeColumn(1.2f);
                        });
                        static IContainer HeaderCell(IContainer c) =>
                            c.Background("#EAF4F8").BorderBottom(1).BorderColor("#B7D3DF").Padding(4);
                        static IContainer BodyCell(IContainer c) =>
                            c.BorderBottom(0.5f).BorderColor("#D6E2E8").Padding(4);

                        table.Header(h =>
                        {
                            h.Cell().Element(HeaderCell).Text("Lớp").Bold();
                            h.Cell().Element(HeaderCell).Text("Khối").Bold();
                            h.Cell().Element(HeaderCell).Text("Sĩ số").Bold();
                            h.Cell().Element(HeaderCell).Text("Chỉ tiêu").Bold();
                            h.Cell().Element(HeaderCell).Text("Chuyên cần").Bold();
                            h.Cell().Element(HeaderCell).Text("Đã thu (đ)").Bold();
                            h.Cell().Element(HeaderCell).Text("Tổng lập (đ)").Bold();
                            h.Cell().Element(HeaderCell).Text("Thể lực").Bold();
                            h.Cell().Element(HeaderCell).Text("Trạng thái").Bold();
                        });

                        foreach (var item in snapshot.Classes)
                        {
                            table.Cell().Element(BodyCell).Text(item.ClassroomName);
                            table.Cell().Element(BodyCell).Text(item.AgeGroupName);
                            table.Cell().Element(BodyCell).Text($"{item.EnrolledStudents} trẻ");
                            table.Cell().Element(BodyCell).Text($"{item.Capacity} chỗ");
                            table.Cell().Element(BodyCell).Text($"{item.PresentDays}/{item.TotalAttendanceDays} ({item.AttendanceRatePercent:0.0}%)");
                            table.Cell().Element(BodyCell).Text($"{item.CollectedRevenue:N0}");
                            table.Cell().Element(BodyCell).Text($"{item.TotalBilled:N0}");
                            table.Cell().Element(BodyCell).Text($"{item.MeasuredStudents} đo / {item.HealthAlerts} CB");
                            table.Cell().Element(BodyCell).Text(item.IsProvisional ? "Tạm tính" : "Đã chốt");
                        }
                    });

                    if (snapshot.ProvisionalReasons.Count > 0)
                    {
                        col.Item().Text("Ghi chú số liệu tạm tính: " + string.Join(" ", snapshot.ProvisionalReasons))
                            .FontSize(8.5f).FontColor("#7C4D00");
                    }
                });

                page.Footer().AlignRight().Text(x =>
                {
                    x.Span("SE310 KMS · Nhóm G10 · Trang ");
                    x.CurrentPageNumber();
                    x.Span(" / ");
                    x.TotalPages();
                });
            });
        }).GeneratePdf();

        await RecordExportAuditAsync(actorId, "report.export.pdf", snapshot, nowUtc, ct);

        return new ExportedReport(
            bytes,
            $"bao-cao-kms-{snapshot.Month:yyyy-MM}.pdf",
            "application/pdf");
    }

    private async Task RecordExportAuditAsync(
        long actorId, string action, ReportSnapshot snapshot, DateTime nowUtc, CancellationToken ct)
    {
        var key = FormattableString.Invariant(
            $"{snapshot.Month:yyyy-MM}|g:{snapshot.AgeGroupId?.ToString(CultureInfo.InvariantCulture) ?? "all"}|c:{snapshot.ClassroomId?.ToString(CultureInfo.InvariantCulture) ?? "all"}");
        db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorId,
            Action = action,
            ResourceType = "Report",
            ResourceKey = key,
            Outcome = "Succeeded",
            OccurredAtUtc = nowUtc
        });
        await db.SaveChangesAsync(ct);
    }
}
