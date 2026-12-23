using System.Globalization;
using System.Security.Claims;
using Kms.Web.Attendance;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Kms.Web.Pages;

[Authorize]
public sealed class ReportsModel(
    ReportService reports,
    AttendanceScope scope,
    IConfiguration config) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Period { get; set; }
    [BindProperty(SupportsGet = true)] public long? AgeGroupId { get; set; }
    [BindProperty(SupportsGet = true)] public long? ClassroomId { get; set; }

    public string MonthValue => Period ?? scope.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    public ReportSnapshot? Snapshot { get; private set; }

    private long Actor => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);
    private string ActorName => User.Identity?.Name ?? $"User #{Actor}";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!ReportService.CanAccess(User, config)) return Forbid();
        if (!TryMonth(MonthValue, out var month)) return BadRequest("Kỳ báo cáo phải theo định dạng năm-tháng.");
        Snapshot = await reports.BuildAsync(month, AgeGroupId, ClassroomId, ct);
        return Page();
    }

    public async Task<IActionResult> OnGetExcelAsync(CancellationToken ct)
    {
        if (!ReportService.CanAccess(User, config)) return Forbid();
        if (!TryMonth(MonthValue, out var month)) return BadRequest("Kỳ báo cáo phải theo định dạng năm-tháng.");
        var exported = await reports.ExportExcelAsync(Actor, ActorName, month, AgeGroupId, ClassroomId, ct);
        Response.Headers.CacheControl = "no-store";
        return File(exported.Content, exported.ContentType, exported.FileName);
    }

    public async Task<IActionResult> OnGetPdfAsync(CancellationToken ct)
    {
        if (!ReportService.CanAccess(User, config)) return Forbid();
        if (!TryMonth(MonthValue, out var month)) return BadRequest("Kỳ báo cáo phải theo định dạng năm-tháng.");
        var exported = await reports.ExportPdfAsync(Actor, ActorName, month, AgeGroupId, ClassroomId, ct);
        Response.Headers.CacheControl = "no-store";
        return File(exported.Content, exported.ContentType, exported.FileName);
    }

    private static bool TryMonth(string? value, out DateOnly month) =>
        DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month) &&
        month.Year is >= 2000 and <= 2100;
}
