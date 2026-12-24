using System.Globalization;
using System.Security.Claims;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Pages;

[Authorize]
public sealed class BillingModel(KmsDbContext db, BillingService billing, AttendanceScope scope) : PageModel
{
    public bool CanCollect => User.IsInRole(SchoolSetup.Accountant);
    public DateOnly Today => scope.Today;
    private long Actor => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);
    [BindProperty(SupportsGet = true)] public string? Period { get; set; }
    public string MonthValue => (Period ?? scope.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture));
    public DateOnly CurrentMonth => TryMonth(MonthValue, out var m) ? m : new DateOnly(scope.Today.Year, scope.Today.Month, 1);
    public string PrevMonthValue => CurrentMonth.AddMonths(-1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public string NextMonthValue => CurrentMonth.AddMonths(1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public string MonthDisplayLabel => $"Tháng {CurrentMonth.Month}/{CurrentMonth.Year}";
    public IReadOnlyList<AgeGroup> Groups { get; private set; } = [];
    public IReadOnlyList<ScheduleRow> CurrentSchedules { get; private set; } = [];
    public IReadOnlyList<Student> Students { get; private set; } = [];
    public IReadOnlyList<StatementRow> Statements { get; private set; } = [];
    public StatementRow? Selected { get; private set; }
    public IReadOnlyList<InvoiceLine> Lines { get; private set; } = [];
    public ReceiptView? Receipt { get; private set; }
    public string? Qr { get; private set; }
    public sealed record StatementRow(FeeInvoice Invoice, string Student, string Classroom);
    public sealed record ReceiptView(Payment Payment, string Code);
    public sealed record ScheduleRow(string AgeGroupName, DateOnly EffectiveFromMonth, decimal TuitionAmount, decimal DailyMealAmount);

    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken ct)
    {
        if (!TryMonth(MonthValue, out var month)) return BadRequest("Kỳ phải theo định dạng năm-tháng.");
        IQueryable<FeeInvoice> visible = db.FeeInvoices.AsNoTracking();
        if (!CanCollect)
            visible = visible.Where(x => db.GuardianStudents.Any(g => g.StudentId == x.StudentId && g.GuardianUserId == Actor));
        var rows = from invoice in visible
                   join student in db.Students on invoice.StudentId equals student.Id
                   join room in db.Classrooms on invoice.ClassroomId equals room.Id
                   select new { Invoice = invoice, Student = student.FullName, Classroom = room.Name };
        if (id is not null)
        {
            Selected = await rows.Where(x => x.Invoice.Id == id)
                .Select(x => new StatementRow(x.Invoice, x.Student, x.Classroom)).SingleOrDefaultAsync(ct);
            if (Selected is null) return NotFound();
            Period = Selected.Invoice.BillingMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            month = Selected.Invoice.BillingMonth;
            Lines = await db.InvoiceLines.AsNoTracking().Where(x => x.FeeInvoiceId == id)
                .OrderBy(x => x.Id).ToListAsync(ct);
            Receipt = await (from payment in db.Payments.AsNoTracking()
                             join receipt in db.Receipts on payment.Id equals receipt.PaymentId
                             where payment.FeeInvoiceId == id
                             select new ReceiptView(payment, receipt.Code)).SingleOrDefaultAsync(ct);
            Qr = billing.TransferQr(Selected.Invoice);
        }
        Statements = await rows.Where(x => x.Invoice.BillingMonth == month)
            .OrderBy(x => x.Classroom).ThenBy(x => x.Student).Take(200)
            .Select(x => new StatementRow(x.Invoice, x.Student, x.Classroom)).ToListAsync(ct);
        if (CanCollect)
        {
            Groups = await db.AgeGroups.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct);
            var schedules = await db.FeeSchedules.AsNoTracking()
                .Where(x => x.EffectiveFromMonth <= month)
                .OrderByDescending(x => x.EffectiveFromMonth)
                .ThenByDescending(x => x.Id)
                .ToListAsync(ct);
            var latestByGroup = schedules.GroupBy(x => x.AgeGroupId).ToDictionary(g => g.Key, g => g.First());
            CurrentSchedules = Groups
                .Where(g => latestByGroup.ContainsKey(g.Id))
                .Select(g =>
                {
                    var s = latestByGroup[g.Id];
                    return new ScheduleRow(g.Name, s.EffectiveFromMonth, s.TuitionAmount, s.DailyMealAmount);
                })
                .ToList();
            var end = month.AddMonths(1).AddDays(-1);
            Students = await db.Students.AsNoTracking()
                .Where(x => db.StudentPlacements.Any(p => p.StudentId == x.Id && p.StartsOn <= end &&
                    (p.EndsOn == null || p.EndsOn >= month))).OrderBy(x => x.FullName).ToListAsync(ct);
        }
        return Page();
    }

    public Task<IActionResult> OnPostScheduleAsync(long groupId, string? month, decimal tuition, decimal meal,
        CancellationToken ct) => Save(null, async () =>
    {
        if (!TryMonth(month, out var start) || !BillingService.ValidAmount(tuition) || !BillingService.ValidAmount(meal) ||
            !await db.AgeGroups.AnyAsync(x => x.Id == groupId, ct))
            throw new AttendanceFailure(400, "Kiểm tra nhóm tuổi, tháng áp dụng và số tiền nguyên đồng.");
        db.FeeSchedules.Add(new FeeSchedule { AgeGroupId = groupId, EffectiveFromMonth = start,
            TuitionAmount = tuition, DailyMealAmount = meal });
        await db.SaveChangesAsync(ct);
        return (null, "Đã lưu biểu phí.");
    }, ct);

    public Task<IActionResult> OnPostIssueAsync(long studentId, string? month, int? plannedMeals, decimal? surcharge,
        CancellationToken ct) => Save(null, async () =>
    {
        if (!TryMonth(month, out var period) || plannedMeals is null)
            throw new AttendanceFailure(400, "Chọn kỳ và nhập số ngày ăn dự kiến.");
        var id = await billing.Issue(Actor, studentId, period, plannedMeals.Value, surcharge ?? 0, ct);
        return (id, "Đã mở hóa đơn của kỳ.");
    }, ct);

    public Task<IActionResult> OnPostPayAsync(long id, PaymentMethod method, decimal amount, string? bankReference,
        CancellationToken ct) => Save(id, async () =>
    {
        var code = await billing.ConfirmPayment(Actor, id, method, amount, bankReference, ct);
        return (id, $"Đã xác nhận thanh toán và phát hành biên lai {code}.");
    }, ct);

    private async Task<IActionResult> Save(long? id, Func<Task<(long? Id, string Message)>> action, CancellationToken ct)
    {
        if (!CanCollect) return Forbid();
        if (ModelState.IsValid)
        {
            try
            {
                var result = await action();
                TempData["Success"] = result.Message;
                return RedirectToPage(new { id = result.Id, Period });
            }
            catch (AttendanceFailure ex) { ModelState.AddModelError("", ex.Message); }
            catch (DbUpdateException) { ModelState.AddModelError("", "Dữ liệu đã tồn tại hoặc vừa thay đổi. Kiểm tra lại trước khi lưu."); }
        }
        return await OnGetAsync(id, ct);
    }

    private static bool TryMonth(string? value, out DateOnly month) =>
        DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month) &&
        month.Year is >= 2000 and <= 2100;
}
