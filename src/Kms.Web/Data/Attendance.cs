using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Data;

public enum AttendanceStatus { CheckedIn, CheckedOut, Excused, Unexcused }
public enum PickupRequestStatus { Pending, Approved, Rejected }
public enum LeaveStatus { Pending, Approved, Rejected }

public sealed class AttendanceRecord
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long ClassroomId { get; set; }
    public DateOnly SchoolDate { get; set; }
    public AttendanceStatus Status { get; set; }
    public DateTime? CheckedInAtUtc { get; set; }
    public long? CheckedInById { get; set; }
    [Precision(4, 1)] public decimal? TemperatureCelsius { get; set; }
    public DateTime? CheckedOutAtUtc { get; set; }
}

public sealed class PickupSession
{
    public long Id { get; set; }
    public long ClassroomId { get; set; }
    public DateOnly SchoolDate { get; set; }
    public long OpenedById { get; set; }
    [MaxLength(64)] public required string TokenHash { get; set; }
    public DateTime OpenedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
}

public sealed class PickupDelegation
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long GuardianUserId { get; set; }
    public long? DelegateUserId { get; set; }
    [MaxLength(150)] public required string DelegateName { get; set; }
    [MaxLength(32)] public required string DelegatePhone { get; set; }
    [MaxLength(512)] public required string IdentityNumberCiphertext { get; set; }
    public long PhotoFileId { get; set; }
    public DateTime AuthorizedAtUtc { get; set; }
    public DateTime ValidFromUtc { get; set; }
    public DateTime ValidUntilUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}

public sealed class PickupRequest
{
    public long Id { get; set; }
    public long AttendanceRecordId { get; set; }
    public long? PickupSessionId { get; set; }
    public long RequestedById { get; set; }
    public long? PickupDelegationId { get; set; }
    public PickupRequestStatus Status { get; set; }
    public DateTime RequestedAtUtc { get; set; }
    public long? ReviewedById { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    [MaxLength(500)] public string? RejectionReason { get; set; }
}

public sealed class PickupHandover
{
    public long AttendanceRecordId { get; set; }
    public long PickupRequestId { get; set; }
    public long ConfirmedById { get; set; }
    [MaxLength(150)] public required string RecipientName { get; set; }
    public DateTime ReleasedAtUtc { get; set; }
}

public sealed class SecurityAlert
{
    public long Id { get; set; }
    public long ClassroomId { get; set; }
    public long? PickupRequestId { get; set; }
    public long RaisedById { get; set; }
    [MaxLength(500)] public required string Reason { get; set; }
    public DateTime RaisedAtUtc { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
}

public sealed class LeaveRequest
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long GuardianUserId { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }
    [MaxLength(1000)] public required string Reason { get; set; }
    public LeaveStatus Status { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public long? ReviewedById { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    [MaxLength(500)] public string? ReviewNotes { get; set; }
}

public sealed class MealRoster
{
    public long Id { get; set; }
    public long ClassroomId { get; set; }
    public DateOnly SchoolDate { get; set; }
    public long? ClosedById { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
}

public sealed class MealRosterEntry
{
    public long MealRosterId { get; set; }
    public long StudentId { get; set; }
    public long? AttendanceRecordId { get; set; }
    public long? LeaveRequestId { get; set; }
    public bool MealsServed { get; set; }
    public bool IsRefundable { get; set; }
}
