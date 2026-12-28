using System.ComponentModel.DataAnnotations;

namespace Kms.Web.Data;

public enum CameraReviewStatus { PendingReview, Approved, Rejected }
public enum CameraExportStatus { Queued, Running, Succeeded, Failed }

public sealed class CameraDevice
{
    public long Id { get; set; }
    public long ClassroomId { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    [MaxLength(64)] public required string RecorderKey { get; set; }
    [MaxLength(64)] public required string ChannelKey { get; set; }
    public int RetentionDays { get; set; }
    public bool IsActive { get; set; }
}

public sealed class CameraRequest
{
    public long Id { get; set; }
    [MaxLength(64)] public required string Code { get; set; }
    public long StudentId { get; set; }
    public long CameraDeviceId { get; set; }
    public long RequestedById { get; set; }
    public DateTime IncidentStartsAtUtc { get; set; }
    public DateTime IncidentEndsAtUtc { get; set; }
    [MaxLength(2000)] public required string Reason { get; set; }
    public CameraReviewStatus Status { get; set; }
    public DateTime RequestedAtUtc { get; set; }
    public long? ReviewedById { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public DateTime? GuardianAccessApprovedAtUtc { get; set; }
    [MaxLength(1000)] public string? ReviewNotes { get; set; }
}

public sealed class CameraEvidence
{
    public long CameraRequestId { get; set; }
    public long StoredFileId { get; set; }
}

public sealed class CameraExportJob
{
    public long Id { get; set; }
    public long CameraRequestId { get; set; }
    public CameraExportStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public DateTime EnqueuedAtUtc { get; set; }
    public DateTime? LastAttemptAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public long? OutputFileId { get; set; }
    [MaxLength(500)] public string? FailureMessage { get; set; }
}

public sealed class ViewingAppointment
{
    public long Id { get; set; }
    public long CameraRequestId { get; set; }
    public long ScheduledById { get; set; }
    public DateTime StartsAtUtc { get; set; }
    [MaxLength(150)] public required string Location { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
}

public sealed class IncidentMinutes
{
    public long CameraRequestId { get; set; }
    public long RecordedById { get; set; }
    public long? SignedDocumentFileId { get; set; }
    [MaxLength(4000)] public required string Conclusion { get; set; }
    public DateTime ClosedAtUtc { get; set; }
}
