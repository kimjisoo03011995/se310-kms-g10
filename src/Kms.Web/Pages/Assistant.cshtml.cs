using Kms.Web.Assistant;
using Kms.Web.School;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Kms.Web.Pages;

[Authorize(Roles = SchoolSetup.Guardian)]
public sealed class AssistantModel(
    AssistantService assistant,
    AssistantOptions options,
    IAntiforgery antiforgery) : PageModel
{
    public bool IsModelAvailable => assistant.IsModelAvailable;
    public int MaxMessageLength => options.MaxMessageLength;
    public int SessionTtlMinutes => (int)Math.Ceiling(options.SessionTtl.TotalMinutes);
    public string RequestToken { get; private set; } = string.Empty;
    public IReadOnlyList<PolicyReference> GuideLinks => KmsPolicyCatalog.AllGuideLinks;

    public void OnGet()
    {
        RequestToken = antiforgery.GetAndStoreTokens(HttpContext).RequestToken ?? string.Empty;
    }
}
