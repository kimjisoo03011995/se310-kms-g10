using System.Security.Claims;
using Kms.Web.Attendance;
using Kms.Web.School;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Antiforgery;

namespace Kms.Web.Assistant;

internal static class AssistantEndpoints
{
    internal static void MapAssistant(this WebApplication app)
    {
        var api = app.MapGroup("/api/assistant").RequireAuthorization(new AuthorizeAttribute { Roles = SchoolSetup.Guardian });
        api.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            if (!long.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) || actor <= 0)
                return Results.Unauthorized();
            try
            {
                if (HttpMethods.IsPost(http.Request.Method))
                {
                    if (string.IsNullOrEmpty(http.Request.Headers[AttendanceEndpoints.AntiforgeryHeader]))
                        return Results.BadRequest(new { message = "Hãy tải lại trang rồi gửi câu hỏi." });
                    await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
                }
                return await next(context);
            }
            catch (AssistantFailure failure)
            {
                return Results.Json(new { message = failure.Message }, statusCode: failure.Status);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new { message = "Phiên biểu mẫu không hợp lệ. Hãy tải lại trang." });
            }
        });

        api.MapPost("/ask", async (AskInput input, HttpContext http, AssistantService assistant, CancellationToken ct) =>
        {
            var reply = await assistant.AskAsync(Actor(http), input.Message, ct);
            return Results.Ok(reply);
        });

        api.MapPost("/reset", (HttpContext http, AssistantService assistant) =>
        {
            assistant.ResetSession(Actor(http));
            return Results.NoContent();
        });
    }

    private static long Actor(HttpContext http) =>
        long.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private sealed record AskInput(string? Message);
}
