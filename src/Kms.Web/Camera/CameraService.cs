using System.Globalization;
using System.Security.Cryptography;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Camera;

public sealed record CameraFileDownload(string Path, string ContentType, string DownloadName);

public sealed record CameraExportOutcome(long JobId, CameraExportStatus Status, int AttemptCount, string? FailureMessage);

public sealed record CameraSummaryMetrics(
    int TotalRequests,
    int PendingReview,
    int ApprovedOpen,
    int Closed,
    int Rejected,
    int FailedExportJobs);

public sealed class CameraService(
    KmsDbContext db,
    CameraScope scope,
    INvrAdapter nvrAdapter,
    IWebHostEnvironment environment)
{
    private const int MaxEvidenceBytes = 5 * 1024 * 1024;
    private const int MaxEvidenceCount = 5;
    private const int MaxMinutesDocumentBytes = 10 * 1024 * 1024;
    private static readonly TimeSpan MaxIncidentDuration = TimeSpan.FromMinutes(60);

    private readonly string evidenceDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "camera-evidence");
    private readonly string exportDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "camera-exports");
    private readonly string minutesDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "camera-minutes");

    public async Task<long> UpsertDevice(
        long actor, long? deviceId, long classroomId, string? name,
        string? recorderKey, string? channelKey, int retentionDays, bool isActive, CancellationToken ct)
    {
        await scope.RequireManagementOrTechnician(actor, ct);
        var cleanName = CameraScope.Text(name, 100, "Tên camera");
        var cleanRecorder = CameraScope.Text(recorderKey, 64, "Mã đầu ghi NVR");
        var cleanChannel = CameraScope.Text(channelKey, 64, "Mã kênh camera");
        if (retentionDays is < 1 or > 365)
            throw new CameraFailure(400, "Chu kỳ lưu trữ NVR phải từ 1 đến 365 ngày (khuyến nghị 30–60 ngày).");
        if (!await db.Classrooms.AsNoTracking().AnyAsync(x => x.Id == classroomId, ct))
            throw new CameraFailure(404, "Không tìm thấy lớp học.");

        var duplicateChannel = await db.CameraDevices.AsNoTracking().AnyAsync(x =>
            x.RecorderKey == cleanRecorder && x.ChannelKey == cleanChannel &&
            (deviceId == null || x.Id != deviceId.Value), ct);
        if (duplicateChannel)
            throw new CameraFailure(409, "Đầu ghi và kênh camera này đã được cấu hình cho thiết bị khác.");

        var now = scope.UtcNow;
        CameraDevice device;
        if (deviceId is null)
        {
            device = new CameraDevice
            {
                ClassroomId = classroomId,
                Name = cleanName,
                RecorderKey = cleanRecorder,
                ChannelKey = cleanChannel,
                RetentionDays = retentionDays,
                IsActive = isActive
            };
            db.CameraDevices.Add(device);
        }
        else
        {
            device = await db.CameraDevices.SingleOrDefaultAsync(x => x.Id == deviceId.Value, ct)
                ?? throw new CameraFailure(404, "Không tìm thấy thiết bị camera.");
            device.ClassroomId = classroomId;
            device.Name = cleanName;
            device.RecorderKey = cleanRecorder;
            device.ChannelKey = cleanChannel;
            device.RetentionDays = retentionDays;
            device.IsActive = isActive;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        scope.Audit(actor, "camera.device.upsert", "CameraDevice", device.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return device.Id;
    }

    public async Task<(long Id, string Code)> SubmitRequest(
        long actor, long studentId, long cameraDeviceId, DateTime incidentStartsAtUtc, DateTime incidentEndsAtUtc,
        string? reason, IReadOnlyList<IFormFile>? evidenceFiles, CancellationToken ct)
    {
        var cleanReason = CameraScope.OptionalText(reason, 2000, "Ghi chú") ?? "";
        var startsUtc = DateTime.SpecifyKind(incidentStartsAtUtc, DateTimeKind.Utc);
        var endsUtc = DateTime.SpecifyKind(incidentEndsAtUtc, DateTimeKind.Utc);
        var now = scope.UtcNow;

        var device = await db.CameraDevices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == cameraDeviceId, ct)
            ?? throw new CameraFailure(404, "Không tìm thấy thiết bị camera của lớp.");
        if (!device.IsActive)
            throw new CameraFailure(409, "Thiết bị camera đang tạm ngưng hoạt động.");

        var incidentDate = CameraScope.LocalDate(startsUtc);
        if (!await scope.IsGuardian(actor, studentId, ct))
            throw new CameraFailure(403, "Chỉ phụ huynh đã liên kết với học sinh mới được gửi yêu cầu xem camera.");

        var placedInClass = await scope.Placements(incidentDate)
            .AnyAsync(x => x.StudentId == studentId && x.ClassroomId == device.ClassroomId, ct);
        if (!placedInClass)
            throw new CameraFailure(409, "Trẻ không thuộc lớp gắn với camera này vào ngày xảy ra sự cố.");

        if (endsUtc <= startsUtc || endsUtc > now.AddMinutes(1) || endsUtc - startsUtc > MaxIncidentDuration)
        {
            scope.Audit(actor, "camera.request.submit", "CameraDevice", device.Id.ToString(CultureInfo.InvariantCulture), "RejectedDuration", now);
            await db.SaveChangesAsync(ct);
            throw new CameraFailure(400, "Khung giờ yêu cầu không hợp lệ: tối đa 60 phút/lần và không nằm ở tương lai.");
        }

        var retentionDays = device.RetentionDays > 0 ? device.RetentionDays : 30;
        if (startsUtc < now.AddDays(-retentionDays))
        {
            scope.Audit(actor, "camera.request.submit", "CameraDevice", device.Id.ToString(CultureInfo.InvariantCulture), "RejectedExpired", now);
            await db.SaveChangesAsync(ct);
            throw new CameraFailure(400,
                $"Dữ liệu video đã tự động ghi đè theo chu kỳ lưu trữ ({retentionDays} ngày). Vui lòng liên hệ trực tiếp Ban Giám Hiệu.");
        }

        var filesToSave = new List<(StoredFile Meta, byte[] Bytes, string DiskPath)>();
        if (evidenceFiles is { Count: > 0 })
        {
            if (evidenceFiles.Count > MaxEvidenceCount)
                throw new CameraFailure(400, $"Chỉ được đính kèm tối đa {MaxEvidenceCount} ảnh bằng chứng.");
            foreach (var upload in evidenceFiles)
            {
                if (upload.Length is < 12 or > MaxEvidenceBytes)
                    throw new CameraFailure(400, "Ảnh bằng chứng phải có định dạng JPEG hoặc PNG và tối đa 5 MB.");
                await using var ms = new MemoryStream((int)upload.Length);
                await upload.CopyToAsync(ms, ct);
                var bytes = ms.ToArray();
                var mime = DetectImageMime(bytes)
                    ?? throw new CameraFailure(400, "Ảnh bằng chứng phải đúng định dạng JPEG hoặc PNG.");
                var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                var safeName = SanitizeFileName(upload.FileName, mime == "image/png" ? "evidence.png" : "evidence.jpg");
                var meta = new StoredFile
                {
                    StorageKey = key,
                    ContentType = mime,
                    OriginalName = safeName,
                    Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                    SizeBytes = bytes.Length,
                    UploadedById = actor,
                    UploadedAtUtc = now
                };
                filesToSave.Add((meta, bytes, Path.Combine(evidenceDirectory, key)));
            }
        }

        var writtenPaths = new List<string>();
        try
        {
            await using var tx = await scope.LockClass(device.ClassroomId, ct);
            var duplicate = await db.CameraRequests.AsNoTracking().Where(x =>
                    x.RequestedById == actor && x.StudentId == studentId && x.CameraDeviceId == cameraDeviceId &&
                    x.IncidentStartsAtUtc == startsUtc && x.IncidentEndsAtUtc == endsUtc &&
                    (x.ReviewNotes == null || x.ReviewNotes != CameraScope.DuplicateRequestNote))
                .OrderBy(x => x.Id).Select(x => new { x.Id, x.Code }).FirstOrDefaultAsync(ct);
            if (duplicate is not null)
                return (duplicate.Id, duplicate.Code);

            if (filesToSave.Count > 0)
            {
                Directory.CreateDirectory(evidenceDirectory);
                foreach (var item in filesToSave)
                {
                    await File.WriteAllBytesAsync(item.DiskPath, item.Bytes, ct);
                    writtenPaths.Add(item.DiskPath);
                }
            }

            var classroom = await db.Classrooms.AsNoTracking().SingleAsync(x => x.Id == device.ClassroomId, ct);
            var dateStamp = CameraScope.LocalDate(now).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var prefix = $"CAM-REQ-{classroom.Code.ToUpperInvariant()}-{dateStamp}-";
            var existingCodes = await db.CameraRequests.AsNoTracking()
                .Where(x => x.Code.StartsWith(prefix))
                .Select(x => x.Code)
                .ToListAsync(ct);
            var nextSeq = existingCodes
                .Select(c => int.TryParse(c[prefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
                .DefaultIfEmpty(0)
                .Max() + 1;
            var code = $"{prefix}{nextSeq:000}";

            var request = new CameraRequest
            {
                Code = code,
                StudentId = studentId,
                CameraDeviceId = device.Id,
                RequestedById = actor,
                IncidentStartsAtUtc = startsUtc,
                IncidentEndsAtUtc = endsUtc,
                Reason = cleanReason,
                Status = CameraReviewStatus.PendingReview,
                RequestedAtUtc = now
            };
            db.CameraRequests.Add(request);
            foreach (var item in filesToSave)
                db.StoredFiles.Add(item.Meta);
            await db.SaveChangesAsync(ct);

            foreach (var item in filesToSave)
            {
                db.CameraEvidence.Add(new CameraEvidence
                {
                    CameraRequestId = request.Id,
                    StoredFileId = item.Meta.Id
                });
            }

            var reviewers = await scope.CameraReviewers(classroom.Id).Where(id => id != actor).ToListAsync(ct);
            await scope.NotifyAsync(
                reviewers,
                $"camera-request:{request.Id}:submitted",
                $"Có yêu cầu trích xuất camera mới {code}",
                $"Lớp {classroom.Name} — khung giờ {CameraScope.ToLocalTime(startsUtc):dd/MM/yyyy HH:mm}–{CameraScope.ToLocalTime(endsUtc):HH:mm}.",
                $"/camera?request={request.Id}",
                now, ct);
            scope.Audit(actor, "camera.request.submit", "CameraRequest", code, "Succeeded", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (request.Id, code);
        }
        catch
        {
            foreach (var path in writtenPaths)
                TryDelete(path);
            throw;
        }
    }

    public async Task<long> ApproveRequest(
        long actor, long requestId, string? reviewNotes, CancellationToken ct)
    {
        var notes = CameraScope.OptionalText(reviewNotes, 1000, "Ghi chú phê duyệt");

        await using var tx = await scope.LockRequest(requestId, ct);
        var now = scope.UtcNow;
        var request = await db.CameraRequests.SingleAsync(x => x.Id == requestId, ct);
        await RequireReviewer(actor, request, ct);
        if (request.Status != CameraReviewStatus.PendingReview)
            throw new CameraFailure(409, "Đơn yêu cầu này đã được thẩm định trước đó.");

        var shareWithRequester = await scope.IsGuardian(request.RequestedById, request.StudentId, ct);
        request.Status = CameraReviewStatus.Approved;
        request.ReviewedById = actor;
        request.ReviewedAtUtc = now;
        request.GuardianAccessApprovedAtUtc = shareWithRequester ? now : null;
        request.ReviewNotes = notes;

        var job = new CameraExportJob
        {
            CameraRequestId = request.Id,
            Status = CameraExportStatus.Queued,
            AttemptCount = 0,
            EnqueuedAtUtc = now
        };
        db.CameraExportJobs.Add(job);

        await db.SaveChangesAsync(ct);

        var body = shareWithRequester
            ? $"Giáo viên lớp đã duyệt yêu cầu {request.Code}. Clip sẽ hiện trong tài khoản của bạn sau khi trích xuất xong."
            : $"Giáo viên lớp đã duyệt yêu cầu {request.Code}. Hệ thống đang trích xuất clip nội bộ.";
        await scope.NotifyAsync(
            [request.RequestedById],
            $"camera-request:{request.Id}:approved",
            $"Đã phê duyệt yêu cầu camera {request.Code}",
            body,
            $"/camera?request={request.Id}",
            now, ct);

        var technicians = await scope.UsersInRole(scope.TechnicianRole, ct);
        await scope.NotifyAsync(
            technicians,
            $"camera-export:{job.Id}:queued",
            $"Có tác vụ trích xuất camera mới {request.Code}",
            "Giáo viên lớp đã duyệt yêu cầu. Tác vụ đang chờ trích xuất.",
            $"/camera?request={request.Id}",
            now, ct);

        scope.Audit(actor, "camera.request.approve", "CameraRequest", request.Code, "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return job.Id;
    }

    public async Task RejectRequest(long actor, long requestId, string? reviewNotes, CancellationToken ct)
    {
        await using var tx = await scope.LockRequest(requestId, ct);
        var now = scope.UtcNow;
        var request = await db.CameraRequests.SingleAsync(x => x.Id == requestId, ct);
        await RequireReviewer(actor, request, ct);
        var notes = CameraScope.Text(reviewNotes, 1000, "Lý do từ chối");
        if (request.Status != CameraReviewStatus.PendingReview)
            throw new CameraFailure(409, "Đơn yêu cầu này đã được thẩm định trước đó.");

        request.Status = CameraReviewStatus.Rejected;
        request.ReviewedById = actor;
        request.ReviewedAtUtc = now;
        request.ReviewNotes = notes;

        await scope.NotifyAsync(
            [request.RequestedById],
            $"camera-request:{request.Id}:rejected",
            $"Từ chối yêu cầu camera {request.Code}",
            $"Lý do: {notes}",
            $"/camera?request={request.Id}",
            now, ct);

        scope.Audit(actor, "camera.request.reject", "CameraRequest", request.Code, "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task RetryExportJob(long actor, long requestId, CancellationToken ct)
    {
        await scope.RequireManagementOrTechnician(actor, ct);
        await using var tx = await scope.LockRequest(requestId, ct);
        var now = scope.UtcNow;
        var request = await db.CameraRequests.AsNoTracking().SingleAsync(x => x.Id == requestId, ct);
        if (request.Status != CameraReviewStatus.Approved)
            throw new CameraFailure(409, "Chỉ được chạy lại tác vụ trích xuất của đơn đã phê duyệt.");
        if (await db.IncidentMinutes.AsNoTracking().AnyAsync(x => x.CameraRequestId == requestId, ct))
            throw new CameraFailure(409, "Hồ sơ sự cố đã đóng biên bản, không thể trích xuất lại.");

        var job = await db.CameraExportJobs.SingleOrDefaultAsync(x => x.CameraRequestId == requestId, ct)
            ?? throw new CameraFailure(404, "Không tìm thấy tác vụ trích xuất cho đơn này.");
        if (job.Status != CameraExportStatus.Failed)
            throw new CameraFailure(409, "Chỉ có thể thử lại tác vụ đang ở trạng thái thất bại.");

        job.Status = CameraExportStatus.Queued;
        job.FailureMessage = null;
        scope.Audit(actor, "camera.export.retry", "CameraExportJob", request.Code, "Queued", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<CameraExportOutcome?> ProcessExportJob(long jobId, CancellationToken ct)
    {
        var claimNow = scope.UtcNow;
        var claimed = await db.CameraExportJobs
            .Where(x => x.Id == jobId && x.Status == CameraExportStatus.Queued)
            .ExecuteUpdateAsync(set => set
                .SetProperty(x => x.Status, CameraExportStatus.Running)
                .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                .SetProperty(x => x.LastAttemptAtUtc, claimNow)
                .SetProperty(x => x.FailureMessage, (string?)null), ct);
        if (claimed == 0)
            return null;

        var info = await (from job in db.CameraExportJobs.AsNoTracking()
                          join request in db.CameraRequests.AsNoTracking() on job.CameraRequestId equals request.Id
                          join device in db.CameraDevices.AsNoTracking() on request.CameraDeviceId equals device.Id
                          join classroom in db.Classrooms.AsNoTracking() on device.ClassroomId equals classroom.Id
                          join student in db.Students.AsNoTracking() on request.StudentId equals student.Id
                          where job.Id == jobId
                          select new { Job = job, Request = request, Device = device, Classroom = classroom, Student = student })
            .SingleAsync(ct);

        NvrClipResult? result = null;
        try
        {
            var clipRequest = new NvrClipRequest(
                info.Job.Id,
                info.Job.AttemptCount,
                info.Request.Code,
                info.Device.RecorderKey,
                info.Device.ChannelKey,
                info.Request.IncidentStartsAtUtc,
                info.Request.IncidentEndsAtUtc,
                info.Student.Code,
                info.Classroom.Code,
                scope.SchoolName,
                claimNow,
                exportDirectory);
            result = await nvrAdapter.ExportWatermarkedClipAsync(clipRequest, ct);

            var doneNow = scope.UtcNow;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var stored = new StoredFile
            {
                StorageKey = result.StorageKey,
                ContentType = result.ContentType,
                OriginalName = $"{info.Request.Code}.mp4",
                Sha256 = result.Sha256,
                SizeBytes = result.SizeBytes,
                UploadedById = info.Request.ReviewedById ?? info.Request.RequestedById,
                UploadedAtUtc = doneNow
            };
            db.StoredFiles.Add(stored);
            await db.SaveChangesAsync(ct);

            var trackedJob = await db.CameraExportJobs.SingleAsync(x => x.Id == jobId, ct);
            trackedJob.Status = CameraExportStatus.Succeeded;
            trackedJob.CompletedAtUtc = doneNow;
            trackedJob.OutputFileId = stored.Id;
            trackedJob.FailureMessage = null;

            var staffRecipients = (await scope.UsersInRole(scope.ManagementRole, ct))
                .Concat(await scope.UsersInRole(scope.TechnicianRole, ct));
            await scope.NotifyAsync(
                staffRecipients,
                $"camera-export:{jobId}:attempt-{info.Job.AttemptCount}:succeeded",
                $"Đã trích xuất clip nội bộ {info.Request.Code}",
                $"Clip đã đóng watermark và có trong kho video (SHA-256: {result.Sha256[..12]}...).",
                $"/camera?request={info.Request.Id}",
                doneNow, ct);
            if (await CanGuardianViewClip(info.Request.RequestedById, info.Request, ct))
                await scope.NotifyAsync(
                    [info.Request.RequestedById],
                    $"camera-export:{jobId}:guardian-ready",
                    "Video camera đã sẵn sàng",
                    $"Mở yêu cầu {info.Request.Code} trong tài khoản để xem video.",
                    $"/camera?request={info.Request.Id}", doneNow, ct);
            scope.Audit(null, "camera.export.attempt", "CameraExportJob", info.Request.Code, "Succeeded", doneNow);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new CameraExportOutcome(jobId, CameraExportStatus.Succeeded, info.Job.AttemptCount, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (result is not null)
                TryDelete(result.FilePath);

            var isTransient = ex is NvrAdapterException nvrEx && nvrEx.IsTransient;
            var failNow = scope.UtcNow;
            var message = ex.Message.Trim();
            if (string.IsNullOrEmpty(message))
                message = "Lỗi không xác định khi trích xuất clip từ NVR.";
            if (message.Length > 500)
                message = message[..500];

            var trackedJob = await db.CameraExportJobs.SingleAsync(x => x.Id == jobId, ct);
            trackedJob.Status = CameraExportStatus.Failed;
            trackedJob.FailureMessage = message;

            var staffRecipients = (await scope.UsersInRole(scope.ManagementRole, ct))
                .Concat(await scope.UsersInRole(scope.TechnicianRole, ct));
            await scope.NotifyAsync(
                staffRecipients,
                $"camera-export:{jobId}:attempt-{info.Job.AttemptCount}:failed",
                $"Trích xuất camera thất bại {info.Request.Code}",
                $"Lần thử #{info.Job.AttemptCount}: {message}",
                $"/camera?request={info.Request.Id}",
                failNow, ct);
            scope.Audit(null, "camera.export.attempt", "CameraExportJob", info.Request.Code,
                isTransient ? "FailedTransient" : "FailedPermanent", failNow);
            await db.SaveChangesAsync(ct);
            return new CameraExportOutcome(jobId, CameraExportStatus.Failed, info.Job.AttemptCount, message);
        }
    }

    public async Task<long> ScheduleAppointment(
        long actor, long requestId, DateTime startsAtUtc, string? location, CancellationToken ct)
    {
        await scope.RequireManagement(actor, ct);
        var cleanLocation = CameraScope.Text(location, 150, "Địa điểm xem tại trường");
        var starts = DateTime.SpecifyKind(startsAtUtc, DateTimeKind.Utc);

        await using var tx = await scope.LockRequest(requestId, ct);
        var now = scope.UtcNow;
        if (starts < now.AddMinutes(-5))
            throw new CameraFailure(400, "Thời gian lịch hẹn phải từ hiện tại trở đi.");

        var request = await db.CameraRequests.AsNoTracking().SingleAsync(x => x.Id == requestId, ct);
        if (request.Status != CameraReviewStatus.Approved)
            throw new CameraFailure(409, "Chỉ lập lịch hẹn cho đơn đã được phê duyệt.");
        if (request.GuardianAccessApprovedAtUtc.HasValue)
            throw new CameraFailure(409, "Phụ huynh xem clip trong tài khoản của mình.");
        if (await db.IncidentMinutes.AsNoTracking().AnyAsync(x => x.CameraRequestId == requestId, ct))
            throw new CameraFailure(409, "Hồ sơ sự cố đã đóng biên bản, không thể tạo lịch hẹn mới.");

        var appointment = new ViewingAppointment
        {
            CameraRequestId = requestId,
            ScheduledById = actor,
            StartsAtUtc = starts,
            Location = cleanLocation
        };
        db.ViewingAppointments.Add(appointment);
        await db.SaveChangesAsync(ct);

        var device = await db.CameraDevices.AsNoTracking().SingleAsync(x => x.Id == request.CameraDeviceId, ct);
        var guardians = await db.GuardianStudents.AsNoTracking()
            .Where(x => x.StudentId == request.StudentId).Select(x => x.GuardianUserId).ToListAsync(ct);
        var teachers = await db.ClassAssignments.AsNoTracking()
            .Where(x => x.ClassroomId == device.ClassroomId && x.StartsOn <= scope.Today && (x.EndsOn == null || x.EndsOn >= scope.Today))
            .Select(x => x.StaffUserId).ToListAsync(ct);

        await scope.NotifyAsync(
            guardians.Concat(teachers).Append(request.RequestedById),
            $"camera-appointment:{appointment.Id}:scheduled",
            $"Giấy mời xem camera tại trường · {request.Code}",
            $"Thời gian: {CameraScope.ToLocalTime(starts):dd/MM/yyyy HH:mm} tại {cleanLocation}. Phụ huynh vui lòng đến trực tiếp trường theo lịch hẹn.",
            $"/camera?request={request.Id}",
            now, ct);
        scope.Audit(actor, "camera.appointment.schedule", "ViewingAppointment", appointment.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return appointment.Id;
    }

    public async Task CancelAppointment(long actor, long appointmentId, CancellationToken ct)
    {
        await scope.RequireManagement(actor, ct);
        var existing = await db.ViewingAppointments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == appointmentId, ct)
            ?? throw new CameraFailure(404, "Không tìm thấy lịch hẹn.");

        await using var tx = await scope.LockRequest(existing.CameraRequestId, ct);
        var now = scope.UtcNow;
        if (await db.IncidentMinutes.AsNoTracking().AnyAsync(x => x.CameraRequestId == existing.CameraRequestId, ct))
            throw new CameraFailure(409, "Hồ sơ sự cố đã đóng biên bản.");

        var appointment = await db.ViewingAppointments.SingleAsync(x => x.Id == appointmentId, ct);
        if (appointment.CancelledAtUtc is not null)
            throw new CameraFailure(409, "Lịch hẹn này đã được hủy trước đó.");
        appointment.CancelledAtUtc = now;

        var request = await db.CameraRequests.AsNoTracking().SingleAsync(x => x.Id == existing.CameraRequestId, ct);
        var guardians = await db.GuardianStudents.AsNoTracking()
            .Where(x => x.StudentId == request.StudentId).Select(x => x.GuardianUserId).ToListAsync(ct);
        await scope.NotifyAsync(
            guardians.Append(request.RequestedById),
            $"camera-appointment:{appointment.Id}:cancelled",
            $"Cập nhật hủy lịch hẹn xem camera · {request.Code}",
            $"Lịch hẹn lúc {CameraScope.ToLocalTime(appointment.StartsAtUtc):dd/MM/yyyy HH:mm} tại {appointment.Location} đã được hủy. Nhà trường sẽ thông báo lịch mới.",
            $"/camera?request={request.Id}",
            now, ct);
        scope.Audit(actor, "camera.appointment.cancel", "ViewingAppointment", appointment.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task CloseIncidentMinutes(
        long actor, long requestId, string? conclusion, IFormFile? signedDocument, CancellationToken ct)
    {
        await scope.RequireManagement(actor, ct);
        var cleanConclusion = CameraScope.Text(conclusion, 4000, "Kết luận biên bản");

        StoredFile? docMeta = null;
        string? writtenPath = null;
        var now = scope.UtcNow;
        if (signedDocument is not null && signedDocument.Length > 0)
        {
            if (signedDocument.Length is < 12 or > MaxMinutesDocumentBytes)
                throw new CameraFailure(400, "Tệp biên bản ký phải là PDF, JPEG hoặc PNG tối đa 10 MB.");
            await using var ms = new MemoryStream((int)signedDocument.Length);
            await signedDocument.CopyToAsync(ms, ct);
            var bytes = ms.ToArray();
            var mime = DetectDocumentMime(bytes)
                ?? throw new CameraFailure(400, "Tệp biên bản ký chỉ hỗ trợ định dạng PDF, JPEG hoặc PNG.");
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var fallbackExt = mime == "application/pdf" ? "minutes.pdf" : mime == "image/png" ? "minutes.png" : "minutes.jpg";
            docMeta = new StoredFile
            {
                StorageKey = key,
                ContentType = mime,
                OriginalName = SanitizeFileName(signedDocument.FileName, fallbackExt),
                Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                SizeBytes = bytes.Length,
                UploadedById = actor,
                UploadedAtUtc = now
            };
            Directory.CreateDirectory(minutesDirectory);
            writtenPath = Path.Combine(minutesDirectory, key);
            await File.WriteAllBytesAsync(writtenPath, bytes, ct);
        }

        try
        {
            await using var tx = await scope.LockRequest(requestId, ct);
            var request = await db.CameraRequests.AsNoTracking().SingleAsync(x => x.Id == requestId, ct);
            if (request.Status != CameraReviewStatus.Approved)
                throw new CameraFailure(409, "Chỉ lập biên bản cho đơn yêu cầu đã phê duyệt.");
            if (await db.IncidentMinutes.AsNoTracking().AnyAsync(x => x.CameraRequestId == requestId, ct))
                throw new CameraFailure(409, "Hồ sơ sự cố này đã có biên bản và đã được đóng.");

            if (docMeta is not null)
            {
                db.StoredFiles.Add(docMeta);
                await db.SaveChangesAsync(ct);
            }

            db.IncidentMinutes.Add(new IncidentMinutes
            {
                CameraRequestId = requestId,
                RecordedById = actor,
                SignedDocumentFileId = docMeta?.Id,
                Conclusion = cleanConclusion,
                ClosedAtUtc = now
            });

            var guardians = await db.GuardianStudents.AsNoTracking()
                .Where(x => x.StudentId == request.StudentId).Select(x => x.GuardianUserId).ToListAsync(ct);
            await scope.NotifyAsync(
                guardians.Append(request.RequestedById),
                $"camera-minutes:{requestId}:closed",
                $"Đã đóng hồ sơ sự cố camera · {request.Code}",
                "Biên bản làm việc đã được lưu vào hồ sơ học sinh và hoàn tất xử lý sự cố.",
                $"/camera?request={request.Id}",
                now, ct);
            scope.Audit(actor, "camera.minutes.close", "CameraRequest", request.Code, "Succeeded", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            if (writtenPath is not null)
                TryDelete(writtenPath);
            throw;
        }
    }

    public async Task<CameraFileDownload> ReadEvidence(long actor, long requestId, long fileId, CancellationToken ct)
    {
        var request = await db.CameraRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == requestId, ct)
            ?? throw new CameraFailure(404, "Không tìm thấy đơn yêu cầu.");
        var device = await db.CameraDevices.AsNoTracking().SingleAsync(x => x.Id == request.CameraDeviceId, ct);
        await RequireRequestReadAccess(actor, request, device.ClassroomId, allowTechnician: false, ct);

        var file = await (from ev in db.CameraEvidence.AsNoTracking()
                          join sf in db.StoredFiles.AsNoTracking() on ev.StoredFileId equals sf.Id
                          where ev.CameraRequestId == requestId && sf.Id == fileId
                          select sf).SingleOrDefaultAsync(ct);
        if (file is null || !IsValidLocalFile(evidenceDirectory, file, "image/jpeg", "image/png"))
            throw new CameraFailure(404, "Ảnh bằng chứng không khả dụng.");
        return new CameraFileDownload(Path.Combine(evidenceDirectory, file.StorageKey), file.ContentType, file.OriginalName);
    }

    public async Task<CameraFileDownload> ReadExportedClip(long actor, long requestId, CancellationToken ct)
    {
        var request = await db.CameraRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == requestId, ct)
            ?? throw new CameraFailure(404, "Không tìm thấy đơn yêu cầu.");
        var now = scope.UtcNow;
        var allowed = await scope.IsManagement(actor, ct) || await scope.IsTechnician(actor, ct) ||
            await CanGuardianViewClip(actor, request, ct) || await CanTeacherViewClip(actor, request, ct);
        if (!allowed)
        {
            scope.Audit(actor, "camera.clip.view", "CameraExportJob", request.Code, "Denied", now);
            await db.SaveChangesAsync(ct);
            throw new CameraFailure(403, "Tài khoản này không có quyền xem clip đã trích xuất.");
        }

        var file = await (from job in db.CameraExportJobs.AsNoTracking()
                          join sf in db.StoredFiles.AsNoTracking() on job.OutputFileId equals (long?)sf.Id
                          where job.CameraRequestId == requestId && job.Status == CameraExportStatus.Succeeded
                          select sf).SingleOrDefaultAsync(ct);
        if (file is null || !IsValidLocalFile(exportDirectory, file, "video/mp4"))
            throw new CameraFailure(404, "Clip trích xuất chưa sẵn sàng.");

        scope.Audit(actor, "camera.clip.view", "CameraExportJob", request.Code, "Succeeded", now);
        await db.SaveChangesAsync(ct);
        return new CameraFileDownload(Path.Combine(exportDirectory, file.StorageKey), file.ContentType, file.OriginalName);
    }

    public async Task<CameraFileDownload> ReadMinutesDocument(long actor, long requestId, CancellationToken ct)
    {
        var request = await db.CameraRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == requestId, ct)
            ?? throw new CameraFailure(404, "Không tìm thấy đơn yêu cầu.");
        var device = await db.CameraDevices.AsNoTracking().SingleAsync(x => x.Id == request.CameraDeviceId, ct);
        await RequireRequestReadAccess(actor, request, device.ClassroomId, allowTechnician: false, ct);

        var file = await (from minutes in db.IncidentMinutes.AsNoTracking()
                          join sf in db.StoredFiles.AsNoTracking() on minutes.SignedDocumentFileId equals (long?)sf.Id
                          where minutes.CameraRequestId == requestId
                          select sf).SingleOrDefaultAsync(ct);
        if (file is null || !IsValidLocalFile(minutesDirectory, file, "application/pdf", "image/jpeg", "image/png"))
            throw new CameraFailure(404, "Tài liệu biên bản không khả dụng.");
        return new CameraFileDownload(Path.Combine(minutesDirectory, file.StorageKey), file.ContentType, file.OriginalName);
    }

    public async Task<CameraSummaryMetrics> GetCameraSummary(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct)
    {
        var requests = db.CameraRequests.AsNoTracking();
        if (fromUtc is not null)
            requests = requests.Where(x => x.RequestedAtUtc >= fromUtc.Value);
        if (toUtc is not null)
            requests = requests.Where(x => x.RequestedAtUtc <= toUtc.Value);

        var rows = await (from req in requests
                          join minutes in db.IncidentMinutes.AsNoTracking() on req.Id equals minutes.CameraRequestId into mGroup
                          from minutes in mGroup.DefaultIfEmpty()
                          join job in db.CameraExportJobs.AsNoTracking() on req.Id equals job.CameraRequestId into jGroup
                          from job in jGroup.DefaultIfEmpty()
                          select new
                          {
                              req.Status,
                              IsClosed = minutes != null,
                              JobStatus = job == null ? (CameraExportStatus?)null : job.Status
                          }).ToListAsync(ct);

        return new CameraSummaryMetrics(
            TotalRequests: rows.Count,
            PendingReview: rows.Count(x => x.Status == CameraReviewStatus.PendingReview),
            ApprovedOpen: rows.Count(x => x.Status == CameraReviewStatus.Approved && !x.IsClosed),
            Closed: rows.Count(x => x.Status == CameraReviewStatus.Approved && x.IsClosed),
            Rejected: rows.Count(x => x.Status == CameraReviewStatus.Rejected),
            FailedExportJobs: rows.Count(x => x.JobStatus == CameraExportStatus.Failed));
    }

    internal async Task<bool> CanReviewRequest(long actor, CameraRequest request, long classroomId, CancellationToken ct) =>
        await scope.CameraReviewers(classroomId).ContainsAsync(actor, ct) &&
        (request.RequestedById != actor || !await scope.IsGuardian(actor, request.StudentId, ct));

    private async Task RequireReviewer(long actor, CameraRequest request, CancellationToken ct)
    {
        var classroomId = await db.CameraDevices.AsNoTracking().Where(x => x.Id == request.CameraDeviceId)
            .Select(x => x.ClassroomId).SingleAsync(ct);
        if (!await CanReviewRequest(actor, request, classroomId, ct))
            throw new CameraFailure(403, "Chỉ giáo viên đang phụ trách lớp mới được duyệt và không được tự duyệt yêu cầu của mình khi gửi với tư cách phụ huynh.");
    }

    internal Task<bool> CanGuardianViewClip(long actor, CameraRequest request, CancellationToken ct) =>
        request.Status == CameraReviewStatus.Approved && request.GuardianAccessApprovedAtUtc.HasValue &&
        request.RequestedById == actor ? scope.IsGuardian(actor, request.StudentId, ct) : Task.FromResult(false);

    internal async Task<bool> CanTeacherViewClip(long actor, CameraRequest request, CancellationToken ct)
    {
        if (request.Status != CameraReviewStatus.Approved) return false;
        var classroomId = await db.CameraDevices.AsNoTracking().Where(x => x.Id == request.CameraDeviceId)
            .Select(x => x.ClassroomId).SingleAsync(ct);
        return await scope.CameraReviewers(classroomId).ContainsAsync(actor, ct);
    }

    internal async Task RequireRequestReadAccess(
        long actor, CameraRequest request, long classroomId, bool allowTechnician, CancellationToken ct)
    {
        if (await scope.IsManagement(actor, ct))
            return;
        if (allowTechnician && await scope.IsTechnician(actor, ct))
            return;
        if (request.RequestedById == actor)
            return;
        if (await scope.IsGuardian(actor, request.StudentId, ct))
            return;
        var incidentDay = CameraScope.LocalDate(request.IncidentStartsAtUtc);
        if (await scope.IsTeacherOfClass(actor, classroomId, incidentDay, ct)
            || await scope.IsTeacherOfClass(actor, classroomId, scope.Today, ct))
            return;
        throw new CameraFailure(403, "Bạn không có quyền truy cập đơn yêu cầu trích xuất camera này.");
    }

    private static bool IsValidLocalFile(string directory, StoredFile file, params string[] allowedTypes) =>
        file.StorageKey.Length == 48
        && file.StorageKey.All(Uri.IsHexDigit)
        && allowedTypes.Contains(file.ContentType)
        && File.Exists(Path.Combine(directory, file.StorageKey));

    private static string? DetectImageMime(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return "image/png";
        if (bytes.StartsWith(new byte[] { 255, 216, 255 }) && bytes.EndsWith(new byte[] { 255, 217 }))
            return "image/jpeg";
        return null;
    }

    private static string? DetectDocumentMime(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("%PDF-"u8))
            return "application/pdf";
        return DetectImageMime(bytes);
    }

    private static string SanitizeFileName(string? original, string fallback)
    {
        var name = Path.GetFileName(original ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
            return fallback;
        return name.Length <= 255 ? name : name[..255];
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}
