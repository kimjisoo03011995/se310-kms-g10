using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace Kms.Web.Data;

public sealed class KmsUser : IdentityUser<long>
{
    [MaxLength(150)] public required string DisplayName { get; set; }
}

public sealed class StoredFile
{
    public long Id { get; set; }
    [MaxLength(255)] public required string StorageKey { get; set; }
    [MaxLength(100)] public required string ContentType { get; set; }
    [MaxLength(255)] public required string OriginalName { get; set; }
    [MaxLength(64)] public required string Sha256 { get; set; }
    public long SizeBytes { get; set; }
    public long UploadedById { get; set; }
    public DateTime UploadedAtUtc { get; set; }
}

public sealed class SchoolYear
{
    public long Id { get; set; }
    [MaxLength(20)] public required string Code { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }
    public string Label => $"{StartsOn.Year}–{EndsOn.Year}";
}

public sealed class AgeGroup
{
    public long Id { get; set; }
    [MaxLength(16)] public required string Code { get; set; }
    [MaxLength(80)] public required string Name { get; set; }
    public int MinimumCompletedMonths { get; set; }
    public int MaximumCompletedMonths { get; set; }
    public int CapacityLimit { get; set; }
}

public sealed class Classroom
{
    public long Id { get; set; }
    public long SchoolYearId { get; set; }
    public long AgeGroupId { get; set; }
    [MaxLength(24)] public required string Code { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    public int Capacity { get; set; }
}

public enum ClassStaffRole { LeadTeacher, Caregiver }

public sealed class ClassAssignment
{
    public long ClassroomId { get; set; }
    public long StaffUserId { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public ClassStaffRole Role { get; set; }
}

public enum ChildSex { Female, Male }
public enum AdmissionChannel { Online, AtSchool }
public enum AdmissionStatus { Submitted, Waitlisted, Approved, Rejected }

public sealed class EnrollmentApplication
{
    public long Id { get; set; }
    public long SchoolYearId { get; set; }
    public long SubmittedById { get; set; }
    public long? GuardianUserId { get; set; }
    public long? BirthCertificateFileId { get; set; }
    [MaxLength(150)] public required string ChildName { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public ChildSex Sex { get; set; }
    public AdmissionChannel Channel { get; set; }
    public AdmissionStatus Status { get; set; }
    public int? WaitlistPosition { get; set; }
    public long? ReviewedById { get; set; }
    [MaxLength(1000)] public string? ReviewNotes { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
}

public sealed class Student
{
    public long Id { get; set; }
    [MaxLength(24)] public required string Code { get; set; }
    [MaxLength(150)] public required string FullName { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public ChildSex Sex { get; set; }
    public long? EnrollmentApplicationId { get; set; }
}

public sealed class GuardianStudent
{
    public long StudentId { get; set; }
    public long GuardianUserId { get; set; }
    [MaxLength(48)] public required string Relationship { get; set; }
    public bool CanPickUp { get; set; }
}

public sealed class StudentPlacement
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long ClassroomId { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public long ApprovedById { get; set; }
}
