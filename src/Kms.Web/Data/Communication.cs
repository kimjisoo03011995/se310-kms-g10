using System.ComponentModel.DataAnnotations;

namespace Kms.Web.Data;

public sealed class DailyJournal
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long ClassroomId { get; set; }
    public DateOnly SchoolDate { get; set; }
    public long AuthorUserId { get; set; }
    [MaxLength(1000)] public string? Meals { get; set; }
    [MaxLength(1000)] public string? Sleep { get; set; }
    [MaxLength(1000)] public string? Hygiene { get; set; }
    [MaxLength(2000)] public string? Activities { get; set; }
    [MaxLength(1000)] public string? HealthNotes { get; set; }
    public bool IsUrgent { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
}

public sealed class JournalAttachment
{
    public long DailyJournalId { get; set; }
    public long StoredFileId { get; set; }
}

public sealed class JournalPushDevice
{
    public long Id { get; set; }
    public long UserId { get; set; }
    [MaxLength(64)] public required string EndpointDigest { get; set; }
    [MaxLength(2048)] public required string Endpoint { get; set; }
    [MaxLength(100)] public required string PublicKey { get; set; }
    [MaxLength(40)] public required string AuthSecret { get; set; }
}

public sealed class JournalPushDelivery
{
    public long Id { get; set; }
    public long DeviceId { get; set; }
    public long NotificationId { get; set; }
    public required Notification Notification { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
}

public sealed class Message
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long SenderId { get; set; }
    public long RecipientId { get; set; }
    [MaxLength(4000)] public required string Body { get; set; }
    public DateTime SentAtUtc { get; set; }
    public DateTime? ReadAtUtc { get; set; }
}

public sealed class Notification
{
    public long Id { get; set; }
    public long RecipientId { get; set; }
    [MaxLength(120)] public required string EventKey { get; set; }
    [MaxLength(160)] public required string Title { get; set; }
    [MaxLength(1000)] public required string Body { get; set; }
    [MaxLength(255)] public string? RelativeUrl { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReadAtUtc { get; set; }
}

public sealed class AuditEvent
{
    public long Id { get; set; }
    public long? ActorUserId { get; set; }
    [MaxLength(80)] public required string Action { get; set; }
    [MaxLength(80)] public required string ResourceType { get; set; }
    [MaxLength(80)] public required string ResourceKey { get; set; }
    [MaxLength(48)] public required string Outcome { get; set; }
    public DateTime OccurredAtUtc { get; set; }
}
