using System.Globalization;
using System.Security.Claims;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Camera;

internal static class CameraEndpoints
{
    internal static void MapCamera(this WebApplication app)
    {
        var api = app.MapGroup("/api/camera").RequireAuthorization();
        api.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            if (!long.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) || actor <= 0)
                return Results.Unauthorized();
            try
            {
                if (HttpMethods.IsPost(http.Request.Method) || HttpMethods.IsPut(http.Request.Method) ||
                    HttpMethods.IsDelete(http.Request.Method))
                {
                    if (string.IsNullOrEmpty(http.Request.Headers[AttendanceEndpoints.AntiforgeryHeader]))
                        return Results.BadRequest(new { message = "Hãy tải lại trang rồi gửi biểu mẫu." });
                    await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
                }
                return await next(context);
            }
            catch (CameraFailure failure)
            {
                return Results.Json(new { message = failure.Message }, statusCode: failure.Status);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new { message = "Phiên biểu mẫu không hợp lệ. Hãy tải lại trang." });
            }
        });

        api.MapGet("/workspace", Workspace);
        api.MapGet("/devices", ListDevices);
        api.MapPost("/devices", async (DeviceInput input, HttpContext http, CameraService camera, CancellationToken ct) =>
        {
            var id = await camera.UpsertDevice(Actor(http), null, input.ClassroomId, input.Name,
                input.RecorderKey, input.ChannelKey, input.RetentionDays, input.IsActive, ct);
            return Results.Ok(new { Id = id });
        });
        api.MapPut("/devices/{id:long}", async (long id, DeviceInput input, HttpContext http, CameraService camera, CancellationToken ct) =>
        {
            await camera.UpsertDevice(Actor(http), id, input.ClassroomId, input.Name,
                input.RecorderKey, input.ChannelKey, input.RetentionDays, input.IsActive, ct);
            return Results.NoContent();
        });

        api.MapPost("/requests", SubmitRequest);
        api.MapGet("/requests/{id:long}", RequestDetail);
        api.MapGet("/requests/{id:long}/evidence/{fileId:long}", async (long id, long fileId, HttpContext http,
            CameraService camera, CancellationToken ct) =>
        {
            var file = await camera.ReadEvidence(Actor(http), id, fileId, ct);
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(file.Path, file.ContentType);
        });
        api.MapPut("/requests/{id:long}/approve", async (long id, ApproveInput input, HttpContext http,
            CameraService camera, CancellationToken ct) =>
        {
            var jobId = await camera.ApproveRequest(Actor(http), id, input.ReviewNotes,
                input.AppointmentStartsAtUtc, input.AppointmentLocation, ct);
            return Results.Ok(new { JobId = jobId });
        });
        api.MapPut("/requests/{id:long}/reject", async (long id, RejectInput input, HttpContext http,
            CameraService camera, CancellationToken ct) =>
        {
            await camera.RejectRequest(Actor(http), id, input.ReviewNotes, ct);
            return Results.NoContent();
        });
        api.MapPost("/requests/{id:long}/export/retry", async (long id, HttpContext http,
            CameraService camera, CancellationToken ct) =>
        {
            await camera.RetryExportJob(Actor(http), id, ct);
            return Results.NoContent();
        });
        api.MapGet("/requests/{id:long}/clip", async (long id, HttpContext http,
            CameraService camera, CancellationToken ct) =>
        {
            var file = await camera.ReadExportedClip(Actor(http), id, ct);
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            http.Response.Headers["Content-Disposition"] = $"inline; filename=\"{file.DownloadName}\"";
            return Results.File(file.Path, file.ContentType, enableRangeProcessing: true);
        });
        api.MapPost("/requests/{id:long}/appointments", async (long id, AppointmentInput input, HttpContext http,
            CameraService camera, CancellationToken ct) =>
        {
            var appointmentId = await camera.ScheduleAppointment(Actor(http), id, input.StartsAtUtc, input.Location, ct);
            return Results.Ok(new { Id = appointmentId });
        });
        api.MapPost("/appointments/{appointmentId:long}/cancel", async (long appointmentId, HttpContext http,
            CameraService camera, CancellationToken ct) =>
        {
            await camera.CancelAppointment(Actor(http), appointmentId, ct);
            return Results.NoContent();
        });
        api.MapPost("/requests/{id:long}/minutes", CloseMinutes);
        api.MapGet("/requests/{id:long}/minutes/document", async (long id, HttpContext http,
            CameraService camera, CancellationToken ct) =>
        {
            var file = await camera.ReadMinutesDocument(Actor(http), id, ct);
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            http.Response.Headers["Content-Disposition"] = $"inline; filename=\"{file.DownloadName}\"";
            return Results.File(file.Path, file.ContentType);
        });
        api.MapGet("/audit", AuditLog);
    }

    private static async Task<IResult> SubmitRequest(HttpContext http, CameraService camera, CancellationToken ct)
    {
        var feature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
            feature.MaxRequestBodySize = 26 * 1024 * 1024;
        if (!http.Request.HasFormContentType)
            throw new CameraFailure(400, "Cần gửi biểu mẫu multipart/form-data.");
        var form = await http.Request.ReadFormAsync(ct);
        if (!long.TryParse(form["studentId"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var studentId) ||
            !long.TryParse(form["cameraDeviceId"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var deviceId))
            throw new CameraFailure(400, "Hãy chọn đúng học sinh và camera lớp học.");

        if (!TryParseUtcTimestamp(form["incidentStartsAtUtc"], form["incidentDate"], form["startTime"], out var startsUtc) ||
            !TryParseUtcTimestamp(form["incidentEndsAtUtc"], form["incidentDate"], form["endTime"], out var endsUtc))
            throw new CameraFailure(400, "Hãy nhập đầy đủ ngày và khung giờ sự cố hợp lệ.");

        var evidence = form.Files.GetFiles("evidence").ToList();
        var (id, code) = await camera.SubmitRequest(Actor(http), studentId, deviceId, startsUtc, endsUtc, form["reason"], evidence, ct);
        return Results.Ok(new { Id = id, Code = code });
    }

    private static async Task<IResult> CloseMinutes(long id, HttpContext http, CameraService camera, CancellationToken ct)
    {
        var feature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
            feature.MaxRequestBodySize = 11 * 1024 * 1024;
        if (!http.Request.HasFormContentType)
            throw new CameraFailure(400, "Cần gửi biểu mẫu biên bản multipart/form-data.");
        var form = await http.Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("signedDocument");
        await camera.CloseIncidentMinutes(Actor(http), id, form["conclusion"], file, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Workspace(
        HttpContext http, KmsDbContext db, CameraScope scope, CameraService camera, CancellationToken ct)
    {
        var actor = Actor(http);
        var today = scope.Today;
        var isManagement = await scope.IsManagement(actor, ct);
        var isTechnician = await scope.IsTechnician(actor, ct);

        var teacherClassIds = await scope.Assignments(actor, today).Select(x => x.ClassroomId).Distinct().ToListAsync(ct);
        var guardianStudentIds = await db.GuardianStudents.AsNoTracking()
            .Where(x => x.GuardianUserId == actor).Select(x => x.StudentId).Distinct().ToListAsync(ct);

        var isTeacher = teacherClassIds.Count > 0;
        var isGuardian = guardianStudentIds.Count > 0;

        var guardianStudents = isGuardian
            ? await (from placement in scope.Placements(today)
                     join student in db.Students.AsNoTracking() on placement.StudentId equals student.Id
                     join classroom in db.Classrooms.AsNoTracking() on placement.ClassroomId equals classroom.Id
                     where guardianStudentIds.Contains(student.Id)
                     orderby student.FullName
                     select new { student.Id, student.Code, student.FullName, ClassroomId = classroom.Id, ClassroomName = classroom.Name })
                .ToListAsync(ct)
            : [];

        var teacherStudents = isTeacher
            ? await (from placement in scope.Placements(today)
                     join student in db.Students.AsNoTracking() on placement.StudentId equals student.Id
                     join classroom in db.Classrooms.AsNoTracking() on placement.ClassroomId equals classroom.Id
                     where teacherClassIds.Contains(placement.ClassroomId)
                     orderby classroom.Name, student.FullName
                     select new { student.Id, student.Code, student.FullName, ClassroomId = classroom.Id, ClassroomName = classroom.Name })
                .ToListAsync(ct)
            : [];

        var submitStudents = guardianStudents.Concat(teacherStudents).GroupBy(x => x.Id).Select(g => g.First()).ToList();
        var allowedClassIds = submitStudents.Select(x => x.ClassroomId).Concat(teacherClassIds).Distinct().ToList();

        var availableCameras = (isManagement || isTechnician)
            ? await (from device in db.CameraDevices.AsNoTracking()
                     join classroom in db.Classrooms.AsNoTracking() on device.ClassroomId equals classroom.Id
                     orderby classroom.Name, device.Name
                     select new
                     {
                         device.Id, device.ClassroomId, ClassroomCode = classroom.Code, ClassroomName = classroom.Name,
                         device.Name, device.RecorderKey, device.ChannelKey, device.RetentionDays, device.IsActive
                     }).ToListAsync(ct)
            : await (from device in db.CameraDevices.AsNoTracking()
                     join classroom in db.Classrooms.AsNoTracking() on device.ClassroomId equals classroom.Id
                     where device.IsActive && allowedClassIds.Contains(device.ClassroomId)
                     orderby classroom.Name, device.Name
                     select new
                     {
                         device.Id, device.ClassroomId, ClassroomCode = classroom.Code, ClassroomName = classroom.Name,
                         device.Name, RecorderKey = "", ChannelKey = "", device.RetentionDays, device.IsActive
                     }).ToListAsync(ct);

        var classrooms = (isManagement || isTechnician)
            ? await db.Classrooms.AsNoTracking().OrderBy(x => x.Name)
                .Select(x => new { x.Id, x.Code, x.Name }).ToListAsync(ct)
            : [];

        var requestQuery = from req in db.CameraRequests.AsNoTracking()
                           join student in db.Students.AsNoTracking() on req.StudentId equals student.Id
                           join device in db.CameraDevices.AsNoTracking() on req.CameraDeviceId equals device.Id
                           join classroom in db.Classrooms.AsNoTracking() on device.ClassroomId equals classroom.Id
                           join requester in db.Users.AsNoTracking() on req.RequestedById equals requester.Id
                           join job in db.CameraExportJobs.AsNoTracking() on req.Id equals job.CameraRequestId into jGroup
                           from job in jGroup.DefaultIfEmpty()
                           join minutes in db.IncidentMinutes.AsNoTracking() on req.Id equals minutes.CameraRequestId into mGroup
                           from minutes in mGroup.DefaultIfEmpty()
                           select new { req, student, device, classroom, requester, job, minutes };

        if (!isManagement && !isTechnician)
        {
            requestQuery = requestQuery.Where(x =>
                x.req.RequestedById == actor ||
                guardianStudentIds.Contains(x.req.StudentId) ||
                teacherClassIds.Contains(x.device.ClassroomId));
        }

        var requests = await requestQuery
            .OrderByDescending(x => x.req.RequestedAtUtc)
            .Take(50)
            .Select(x => new
            {
                x.req.Id,
                x.req.Code,
                StudentId = x.student.Id,
                StudentCode = x.student.Code,
                StudentName = x.student.FullName,
                ClassroomId = x.classroom.Id,
                ClassroomName = x.classroom.Name,
                CameraName = x.device.Name,
                RequesterName = x.requester.DisplayName,
                x.req.IncidentStartsAtUtc,
                x.req.IncidentEndsAtUtc,
                x.req.RequestedAtUtc,
                Status = x.minutes != null ? "Closed" : x.req.Status.ToString(),
                ReviewStatus = x.req.Status.ToString(),
                x.req.ReviewNotes,
                ExportStatus = x.job == null ? null : x.job.Status.ToString(),
                ExportAttempts = x.job == null ? 0 : x.job.AttemptCount,
                ExportFailure = x.job == null ? null : x.job.FailureMessage,
                HasClip = x.job != null && x.job.Status == CameraExportStatus.Succeeded && x.job.OutputFileId != null,
                IsClosed = x.minutes != null
            }).ToListAsync(ct);

        var notices = await db.Notifications.AsNoTracking()
            .Where(x => x.RecipientId == actor && x.EventKey.StartsWith("camera-"))
            .OrderByDescending(x => x.Id)
            .Take(15)
            .Select(x => new { x.Title, x.Body, x.CreatedAtUtc, x.RelativeUrl })
            .ToListAsync(ct);

        var summary = (isManagement || isTechnician)
            ? await camera.GetCameraSummary(null, null, ct)
            : null;

        return Results.Ok(new
        {
            Today = today,
            Roles = new { IsManagement = isManagement, IsTechnician = isTechnician, IsTeacher = isTeacher, IsGuardian = isGuardian },
            Summary = summary,
            Classrooms = classrooms,
            Students = submitStudents,
            Cameras = availableCameras,
            Requests = requests,
            Notices = notices
        });
    }

    private static async Task<IResult> ListDevices(
        HttpContext http, KmsDbContext db, CameraScope scope, CancellationToken ct)
    {
        await scope.RequireManagementOrTechnician(Actor(http), ct);
        var items = await (from device in db.CameraDevices.AsNoTracking()
                           join classroom in db.Classrooms.AsNoTracking() on device.ClassroomId equals classroom.Id
                           orderby classroom.Name, device.Name
                           select new
                           {
                               device.Id, device.ClassroomId, ClassroomCode = classroom.Code, ClassroomName = classroom.Name,
                               device.Name, device.RecorderKey, device.ChannelKey, device.RetentionDays, device.IsActive
                           }).ToListAsync(ct);
        return Results.Ok(items);
    }

    private static async Task<IResult> RequestDetail(
        long id, HttpContext http, KmsDbContext db, CameraScope scope, CameraService camera, CancellationToken ct)
    {
        var actor = Actor(http);
        var item = await (from req in db.CameraRequests.AsNoTracking()
                          join student in db.Students.AsNoTracking() on req.StudentId equals student.Id
                          join device in db.CameraDevices.AsNoTracking() on req.CameraDeviceId equals device.Id
                          join classroom in db.Classrooms.AsNoTracking() on device.ClassroomId equals classroom.Id
                          join requester in db.Users.AsNoTracking() on req.RequestedById equals requester.Id
                          where req.Id == id
                          select new { req, student, device, classroom, requester }).SingleOrDefaultAsync(ct)
            ?? throw new CameraFailure(404, "Không tìm thấy đơn yêu cầu trích xuất camera.");

        await camera.RequireRequestReadAccess(actor, item.req, item.device.ClassroomId, allowTechnician: true, ct);
        var isManagement = await scope.IsManagement(actor, ct);
        var isTechnician = await scope.IsTechnician(actor, ct);

        var evidence = await (from ev in db.CameraEvidence.AsNoTracking()
                              join sf in db.StoredFiles.AsNoTracking() on ev.StoredFileId equals sf.Id
                              where ev.CameraRequestId == id
                              select new { sf.Id, sf.OriginalName, sf.ContentType, sf.SizeBytes, sf.UploadedAtUtc })
            .ToListAsync(ct);

        var job = await db.CameraExportJobs.AsNoTracking().SingleOrDefaultAsync(x => x.CameraRequestId == id, ct);
        var outputFile = job?.OutputFileId is long outputId
            ? await db.StoredFiles.AsNoTracking().Where(x => x.Id == outputId)
                .Select(x => new { x.Sha256, x.SizeBytes, x.UploadedAtUtc }).SingleOrDefaultAsync(ct)
            : null;

        var appointments = await db.ViewingAppointments.AsNoTracking()
            .Where(x => x.CameraRequestId == id)
            .OrderByDescending(x => x.StartsAtUtc)
            .Select(x => new { x.Id, x.StartsAtUtc, x.Location, x.CancelledAtUtc })
            .ToListAsync(ct);

        var minutes = await db.IncidentMinutes.AsNoTracking()
            .Where(x => x.CameraRequestId == id)
            .Select(x => new { x.Conclusion, x.ClosedAtUtc, HasSignedDocument = x.SignedDocumentFileId != null })
            .SingleOrDefaultAsync(ct);

        return Results.Ok(new
        {
            item.req.Id,
            item.req.Code,
            StudentName = item.student.FullName,
            StudentCode = item.student.Code,
            ClassroomName = item.classroom.Name,
            CameraName = item.device.Name,
            RequesterName = item.requester.DisplayName,
            item.req.IncidentStartsAtUtc,
            item.req.IncidentEndsAtUtc,
            item.req.Reason,
            Status = minutes is not null ? "Closed" : item.req.Status.ToString(),
            ReviewStatus = item.req.Status.ToString(),
            item.req.RequestedAtUtc,
            item.req.ReviewedAtUtc,
            item.req.ReviewNotes,
            Evidence = isTechnician && !isManagement ? [] : evidence,
            Job = job is null ? null : new
            {
                job.Id,
                Status = job.Status.ToString(),
                job.AttemptCount,
                job.EnqueuedAtUtc,
                job.LastAttemptAtUtc,
                job.CompletedAtUtc,
                job.FailureMessage,
                CanViewClip = (isManagement || isTechnician) && job.Status == CameraExportStatus.Succeeded && job.OutputFileId != null,
                Sha256 = (isManagement || isTechnician) ? outputFile?.Sha256 : null,
                SizeBytes = (isManagement || isTechnician) ? outputFile?.SizeBytes : null
            },
            Appointments = appointments,
            Minutes = minutes
        });
    }

    private static async Task<IResult> AuditLog(
        HttpContext http, KmsDbContext db, CameraScope scope, CancellationToken ct)
    {
        await scope.RequireManagementOrTechnician(Actor(http), ct);
        var entries = await (from ev in db.AuditEvents.AsNoTracking()
                             join user in db.Users.AsNoTracking() on ev.ActorUserId equals (long?)user.Id into uGroup
                             from user in uGroup.DefaultIfEmpty()
                             where ev.Action.StartsWith("camera.")
                             orderby ev.OccurredAtUtc descending
                             select new
                             {
                                 ev.Id,
                                 ActorName = user == null ? "Hệ thống (Worker)" : user.DisplayName,
                                 ev.Action,
                                 ev.ResourceType,
                                 ev.ResourceKey,
                                 ev.Outcome,
                                 ev.OccurredAtUtc
                             }).Take(40).ToListAsync(ct);
        return Results.Ok(entries);
    }

    private static bool TryParseUtcTimestamp(string? isoUtc, string? localDate, string? localTime, out DateTime resultUtc)
    {
        if (!string.IsNullOrWhiteSpace(isoUtc) &&
            DateTimeOffset.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            resultUtc = parsed.UtcDateTime;
            return true;
        }
        if (DateOnly.TryParseExact(localDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) &&
            TimeOnly.TryParseExact(localTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            resultUtc = CameraScope.UtcAt(day, time);
            return true;
        }
        resultUtc = default;
        return false;
    }

    private static long Actor(HttpContext http) =>
        long.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);

    private sealed record DeviceInput(long ClassroomId, string? Name, string? RecorderKey, string? ChannelKey, int RetentionDays, bool IsActive);
    private sealed record ApproveInput(string? ReviewNotes, DateTime? AppointmentStartsAtUtc, string? AppointmentLocation);
    private sealed record RejectInput(string? ReviewNotes);
    private sealed record AppointmentInput(DateTime StartsAtUtc, string? Location);
}
