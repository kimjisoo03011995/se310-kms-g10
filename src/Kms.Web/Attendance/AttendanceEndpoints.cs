using System.Globalization;
using System.Security.Claims;
using Kms.Web.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace Kms.Web.Attendance;

internal static class AttendanceEndpoints
{
    internal const string AntiforgeryHeader = "X-Kms-Attendance";

    internal static void MapAttendance(this WebApplication app)
    {
        var api = app.MapGroup("/api/attendance").RequireAuthorization();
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
                    if (string.IsNullOrEmpty(http.Request.Headers[AntiforgeryHeader]))
                        return Results.BadRequest(new { message = "Hãy tải lại trang rồi gửi biểu mẫu." });
                    await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
                }
                return await next(context);
            }
            catch (AttendanceFailure failure)
            {
                return Results.Json(new { message = failure.Message }, statusCode: failure.Status);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new { message = "Phiên biểu mẫu không hợp lệ. Hãy tải lại trang." });
            }
        });

        api.MapGet("/dashboard", Dashboard);
        api.MapGet("/classes/{classroom:long}", ClassDashboard);
        api.MapPost("/classes/{classroom:long}/check-in", async (long classroom, TemperatureInput input,
            HttpContext http, ArrivalAndMeals arrival, CancellationToken ct) =>
        {
            var record = await arrival.CheckIn(Actor(http), classroom, input.StudentId, input.Temperature, ct);
            return Results.Ok(new { record.Id, Status = record.Status.ToString() });
        });
        api.MapPost("/classes/{classroom:long}/qr", async (long classroom, HttpContext http, Pickup pickup,
            AttendanceScope scope, IConfiguration config, CancellationToken ct) =>
            DisplayQr(http.Request, await pickup.OpenSession(Actor(http), classroom, ct), scope.UtcNow, config));
        api.MapPost("/classes/{classroom:long}/qr/{previousId:long}/renew", async (long classroom,
            long previousId, HttpContext http, Pickup pickup, AttendanceScope scope, IConfiguration config, CancellationToken ct) =>
            DisplayQr(http.Request, await pickup.RenewSession(Actor(http), classroom, previousId, ct), scope.UtcNow, config));
        api.MapPost("/scan", async (ScanInput input, HttpContext http, Pickup pickup, CancellationToken ct) =>
            Results.Ok(new { Id = await pickup.Scan(Actor(http), input.StudentId, input.Token, input.DelegationId, ct) }));
        api.MapPost("/delegations", AuthorizeDelegate);
        api.MapPost("/classes/{classroom:long}/gate-pickup/{delegationId:long}", async (
            long classroom, long delegationId, HttpContext http, Pickup pickup, CancellationToken ct) =>
        {
            await pickup.BeginGatePickup(Actor(http), classroom, delegationId, ct);
            return Results.NoContent();
        });
        api.MapPost("/classes/{classroom:long}/pickups/{requestId:long}", async (long classroom, long requestId,
            ReviewInput input, HttpContext http, Pickup pickup, CancellationToken ct) =>
        {
            await pickup.Review(Actor(http), classroom, requestId, input.Approve, input.Reason, ct, input.IdentityLastFour);
            return Results.NoContent();
        });
        api.MapGet("/classes/{classroom:long}/pickups/{requestId:long}/portrait", async (long classroom,
            long requestId, HttpContext http, Pickup pickup, CancellationToken ct) =>
        {
            var file = await pickup.ReadPortrait(Actor(http), classroom, requestId, ct);
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(file.Path, file.ContentType);
        });
        api.MapPost("/leave", async (LeaveInput input, HttpContext http, ArrivalAndMeals arrival, CancellationToken ct) =>
            Results.Ok(new { Id = await arrival.SubmitLeave(Actor(http), input.StudentId, input.StartsOn,
                input.EndsOn, input.Reason, ct) }));
        api.MapPost("/classes/{classroom:long}/leave/{leaveId:long}", async (long classroom, long leaveId,
            ReviewInput input, HttpContext http, ArrivalAndMeals arrival, CancellationToken ct) =>
        {
            await arrival.ReviewLeave(Actor(http), classroom, leaveId, input.Approve, input.Reason, ct);
            return Results.NoContent();
        });
        api.MapGet("/classes/{classroom:long}/meals/{day}", async (long classroom, DateOnly day, HttpContext http,
            ArrivalAndMeals arrival, CancellationToken ct) =>
            Results.Ok(await arrival.PreviewMeals(Actor(http), classroom, day, ct)));
        api.MapPost("/classes/{classroom:long}/meals/{day}", async (long classroom, DateOnly day, HttpContext http,
            ArrivalAndMeals arrival, CancellationToken ct) =>
            Results.Ok(new { Id = await arrival.CloseMeals(Actor(http), classroom, day, ct) }));
    }

    private static IResult DisplayQr(HttpRequest request, PickupQr session, DateTime now, IConfiguration config)
    {
        var origin = $"{request.Scheme}://{request.Host}";
        if (config["Attendance:PickupQrPublicOrigin"] is { Length: > 0 } configured)
        {
            if (!Uri.TryCreate(configured, UriKind.Absolute, out var publicOrigin) ||
                publicOrigin.Scheme != Uri.UriSchemeHttps || publicOrigin.AbsolutePath != "/" ||
                publicOrigin.UserInfo.Length != 0 || publicOrigin.Query.Length != 0 || publicOrigin.Fragment.Length != 0)
                throw new InvalidOperationException("Attendance:PickupQrPublicOrigin must be an HTTPS origin.");

            origin = publicOrigin.GetLeftPart(UriPartial.Authority);
        }
        // The token stays in the URL fragment, which the browser does not send in GET requests.
        var url = $"{origin}{request.PathBase}/attend#qr={session.Token}";
        using var generator = new QRCodeGenerator();
        using var qr = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(qr);
        return Results.Ok(new
        {
            session.SessionId, Expires = session.ExpiresAtUtc,
            RemainingMs = Math.Max(0, (session.ExpiresAtUtc - now).TotalMilliseconds),
            Url = url, Png = Convert.ToBase64String(png.GetGraphic(6))
        });
    }

    private static async Task<IResult> AuthorizeDelegate(HttpContext http, Pickup pickup, CancellationToken ct)
    {
        var feature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
            feature.MaxRequestBodySize = 3 * 1024 * 1024;
        if (!http.Request.HasFormContentType || http.Request.ContentLength > 3 * 1024 * 1024)
            throw new AttendanceFailure(400, "Cần biểu mẫu chứa ảnh JPEG hoặc PNG tối đa 2 MB.");
        var form = await http.Request.ReadFormAsync(ct);
        if (!long.TryParse(form["studentId"], out var student) ||
            !DateOnly.TryParseExact(form["day"], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day))
            throw new AttendanceFailure(400, "Hãy chọn đúng trẻ và ngày đón.");
        var id = await pickup.AuthorizeDelegate(Actor(http), student, day, null, form["name"],
            form["phone"], form["identityNumber"], form.Files.GetFile("photo"), ct);
        return Results.Ok(new { Id = id });
    }

    private static async Task<IResult> Dashboard(HttpContext http, KmsDbContext db, AttendanceScope scope,
        ArrivalAndMeals arrival, CancellationToken ct)
    {
        var actor = Actor(http);
        var now = scope.UtcNow;
        var classes = await (from assignment in scope.Assignments(actor, scope.Today)
                             join classroom in db.Classrooms on assignment.ClassroomId equals classroom.Id
                             select new { classroom.Id, classroom.Name }).Distinct().ToListAsync(ct);
        var children = await (from guardian in db.GuardianStudents.AsNoTracking()
                              join student in db.Students on guardian.StudentId equals student.Id
                              where guardian.GuardianUserId == actor
                              orderby student.FullName
                              select new { student.Id, student.FullName, guardian.CanPickUp }).ToListAsync(ct);
        var delegateChildren = await (from delegation in db.PickupDelegations.AsNoTracking()
                                      join child in db.Students on delegation.StudentId equals child.Id
                                      where delegation.DelegateUserId == actor && delegation.RevokedAtUtc == null &&
                                            delegation.ValidFromUtc <= now && delegation.ValidUntilUtc > now
                                      select new { child.Id, child.FullName, DelegationId = delegation.Id }).ToListAsync(ct);
        var leave = await arrival.GuardianLeaves(actor, ct);
        var notices = await db.Notifications.AsNoTracking().Where(x => x.RecipientId == actor &&
                (x.EventKey.StartsWith("pickup.released:") || x.EventKey.StartsWith("pickup.rejected:") ||
                 x.EventKey.StartsWith("pickup.delegated:")))
            .OrderByDescending(x => x.Id).Take(15).Select(x => new { x.Title, x.Body, x.CreatedAtUtc }).ToListAsync(ct);
        var unreadCount = await db.Notifications.AsNoTracking().CountAsync(x => x.RecipientId == actor &&
            x.ReadAtUtc == null && x.RelativeUrl != null && (x.RelativeUrl == "/attend" || x.RelativeUrl.StartsWith("/attend#") ||
                x.RelativeUrl.StartsWith("/attend?")), ct);
        var today = scope.Today;
        var firstDelegationDay = now > scope.DelegationCutoffUtc(today) ? today.AddDays(1) : today;
        return Results.Ok(new
        {
            Today = today, Classes = classes, Children = children, DelegateChildren = delegateChildren, Leave = leave,
            Notices = notices, UnreadCount = unreadCount, FirstDelegationDay = firstDelegationDay,
            LastDelegationDay = today.AddDays(Pickup.MaxDelegationDaysAhead)
        });
    }

    private static async Task<IResult> ClassDashboard(long classroom, HttpContext http, KmsDbContext db,
        AttendanceScope scope, CancellationToken ct)
    {
        var day = scope.Today;
        var actor = Actor(http);
        await scope.RequireTeacher(actor, classroom, day, ct);
        var students = await (from placement in scope.Placements(day)
                              join student in db.Students on placement.StudentId equals student.Id
                              where placement.ClassroomId == classroom
                              orderby student.FullName
                              select new { student.Id, student.FullName }).ToListAsync(ct);
        var attendance = await db.AttendanceRecords.AsNoTracking()
            .Where(x => x.ClassroomId == classroom && x.SchoolDate == day)
            .Select(x => new { x.StudentId, Status = x.Status.ToString(), x.TemperatureCelsius }).ToListAsync(ct);
        var recent = scope.UtcNow.AddMinutes(-10);
        var waiting = await (from request in db.PickupRequests.AsNoTracking()
                             join record in db.AttendanceRecords on request.AttendanceRecordId equals record.Id
                             join student in db.Students on record.StudentId equals student.Id
                             join requester in db.Users on request.RequestedById equals requester.Id
                             join delegation in db.PickupDelegations on request.PickupDelegationId equals
                                 (long?)delegation.Id into delegates
                             from delegation in delegates.DefaultIfEmpty()
                             where request.Status == PickupRequestStatus.Pending && request.RequestedAtUtc > recent &&
                                   record.ClassroomId == classroom && record.SchoolDate == day
                             orderby request.RequestedAtUtc
                             select new
                             {
                                 request.Id, student.FullName, request.PickupDelegationId, AtGate = request.PickupSessionId == null,
                                 Recipient = delegation == null ? requester.DisplayName : delegation.DelegateName
                             }).ToListAsync(ct);
        var pending = await (from leave in db.LeaveRequests.AsNoTracking()
                             join student in db.Students on leave.StudentId equals student.Id
                             where leave.Status == LeaveStatus.Pending &&
                                   db.StudentPlacements.Any(x => x.ClassroomId == classroom && x.StudentId == leave.StudentId &&
                                       x.StartsOn <= leave.StartsOn && (x.EndsOn == null || x.EndsOn >= leave.EndsOn))
                             orderby leave.SubmittedAtUtc
                             select new { leave.Id, student.FullName, leave.StartsOn, leave.EndsOn, leave.Reason }).ToListAsync(ct);
        var now = scope.UtcNow;
        var end = AttendanceScope.UtcAt(day.AddDays(Pickup.MaxDelegationDaysAhead + 1), TimeOnly.MinValue);
        var assignments = await db.ClassAssignments.AsNoTracking().Where(x => x.ClassroomId == classroom &&
            x.StaffUserId == actor).Select(x => new { x.StartsOn, x.EndsOn }).ToListAsync(ct);
        var upcoming = await (from authorization in db.PickupDelegations.AsNoTracking()
            join placement in db.StudentPlacements.AsNoTracking() on authorization.StudentId equals placement.StudentId
            join child in db.Students.AsNoTracking() on authorization.StudentId equals child.Id
            join photo in db.StoredFiles.AsNoTracking() on authorization.PhotoFileId equals photo.Id
            where placement.ClassroomId == classroom &&
                authorization.DelegateUserId == null && authorization.RevokedAtUtc == null &&
                authorization.ValidFromUtc < end && authorization.ValidUntilUtc > now &&
                !db.PickupHandovers.Any(h => db.PickupRequests.Any(r => r.Id == h.PickupRequestId &&
                    r.PickupDelegationId == authorization.Id))
            orderby authorization.ValidFromUtc, authorization.Id
            select new { authorization.Id, authorization.StudentId, child.FullName, authorization.DelegateName,
                authorization.GuardianUserId, authorization.DelegatePhone, PhotoHash = photo.Sha256,
                authorization.ValidFromUtc, placement.StartsOn, placement.EndsOn }).ToListAsync(ct);
        var checkedIn = attendance.Where(x => x.Status == nameof(AttendanceStatus.CheckedIn))
            .Select(x => x.StudentId).ToHashSet();
        var checkedOut = attendance.Where(x => x.Status == nameof(AttendanceStatus.CheckedOut))
            .Select(x => x.StudentId).ToHashSet();
        var pendingGateIds = waiting.Where(x => x.AtGate).Select(x => x.PickupDelegationId).ToHashSet();
        var gateAuthorizations = upcoming.Select(x => new { Entry = x, Day = AttendanceScope.LocalDate(x.ValidFromUtc) })
            .Where(x => x.Entry.StartsOn <= x.Day && (x.Entry.EndsOn == null || x.Entry.EndsOn >= x.Day) &&
                assignments.Any(a => a.StartsOn <= x.Day && (a.EndsOn == null || a.EndsOn >= x.Day)))
            .DistinctBy(x => x.Entry.Id)
            .GroupBy(x => (x.Day, x.Entry.StudentId, x.Entry.GuardianUserId,
                Name: x.Entry.DelegateName.ToUpperInvariant(), Phone: x.Entry.DelegatePhone, x.Entry.PhotoHash))
            .Select(group => group.OrderByDescending(x => x.Entry.Id)
                .FirstOrDefault(x => pendingGateIds.Contains(x.Entry.Id)) ?? group.MaxBy(x => x.Entry.Id)!)
            .Select(x => new
            {
                x.Entry.Id, x.Entry.FullName, x.Entry.DelegateName, x.Day,
                CanCheckAtGate = x.Day == day && checkedIn.Contains(x.Entry.StudentId),
                AlreadyReleased = x.Day == day && checkedOut.Contains(x.Entry.StudentId),
                HasCheckedIn = x.Day == day && checkedIn.Contains(x.Entry.StudentId)
            });
        return Results.Ok(new { Students = students, Attendance = attendance, Waiting = waiting, Pending = pending, GateAuthorizations = gateAuthorizations });
    }

    private static long Actor(HttpContext http) =>
        long.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);

    private sealed record TemperatureInput(long StudentId, decimal Temperature);
    private sealed record ScanInput(long StudentId, string? Token, long? DelegationId);
    private sealed record LeaveInput(long StudentId, DateOnly StartsOn, DateOnly EndsOn, string? Reason);
    private sealed record ReviewInput(bool Approve, string? Reason, string? IdentityLastFour = null);
}
