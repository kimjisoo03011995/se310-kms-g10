using System.Text.Json.Serialization;
using Kms.Web.Data;

namespace Kms.Web.Care;

public sealed record AgeAtMeasurement(int AgeInDays, int CompletedMonths, int RemainingDays);

public sealed record GrowthAssessmentDetail(
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
    long GrowthReferenceId,
    string ReferenceVersion,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthReferenceAxis Axis,
    int AxisValue,
    decimal ZScore,
    string AlertCategory,
    string AlertLabel,
    bool IsAlert);

public sealed record GrowthIndicatorNote(
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
    string Status,
    string Reason);

public sealed record GrowthEvaluationResult(
    long GrowthRecordId,
    long StudentId,
    DateOnly MeasuredOn,
    decimal WeightKg,
    decimal StatureCm,
    decimal StandardizedStatureCm,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] StatureMethod StatureMethod,
    string? StatureConversionNote,
    decimal Bmi,
    AgeAtMeasurement Age,
    string ReferenceVersion,
    string TransitionNote,
    IReadOnlyList<GrowthAssessmentDetail> Assessments,
    IReadOnlyList<GrowthIndicatorNote> SkippedIndicators);

public sealed record StudentAllergySummary(long Id, string Allergen, string? Instructions,
    string? RecordedByName = null, bool CanEdit = false);

public sealed record GrowthAlertItem(
    long GrowthRecordId,
    DateOnly MeasuredOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
    string ReferenceVersion,
    decimal ZScore,
    string AlertCategory,
    string AlertLabel,
    bool NeedsHealthStaffVerification,
    string? VerificationOutcome = null,
    string? VerifiedByName = null,
    DateTime? VerifiedAtUtc = null);

public sealed record HealthAlertNoticeItem(
    string EventKey,
    string Title,
    string Body,
    DateTime CreatedAtUtc,
    string? RelativeUrl);

public sealed record StudentHealthAlertsSummary(
    long StudentId,
    string StudentCode,
    string StudentName,
    IReadOnlyList<StudentAllergySummary> Allergies,
    IReadOnlyList<GrowthAlertItem> GrowthAlerts,
    IReadOnlyList<HealthAlertNoticeItem> RecentAlertNotifications,
    bool HasActiveAlerts);

public sealed record HealthRecordSummary(long Id, DateOnly ExaminedOn, string Notes, string RecordedByName);

public sealed record VaccinationSummary(long Id, string Vaccine, int DoseNumber, DateOnly GivenOn, string RecordedByName);

public sealed record GrowthRecordSummary(
    long Id,
    DateOnly MeasuredOn,
    decimal WeightKg,
    decimal StatureCm,
    decimal StandardizedStatureCm,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] StatureMethod StatureMethod,
    string? StatureConversionNote,
    AgeAtMeasurement Age,
    decimal Bmi,
    string ReferenceVersion,
    IReadOnlyList<GrowthAssessmentDetail> Assessments,
    IReadOnlyList<GrowthIndicatorNote> SkippedIndicators);

public sealed record StudentHealthProfile(
    long StudentId,
    string StudentCode,
    string StudentName,
    DateOnly DateOfBirth,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] ChildSex Sex,
    IReadOnlyList<StudentAllergySummary> Allergies,
    IReadOnlyList<VaccinationSummary> Vaccinations,
    IReadOnlyList<HealthRecordSummary> HealthRecords,
    IReadOnlyList<GrowthRecordSummary> GrowthRecords,
    bool CanDeclareAllergies);

public sealed record WhoCurvePoint(
    string ReferenceVersion,
    int AxisValue,
    decimal AxisDisplayValue,
    decimal Sd3Neg,
    decimal Sd2Neg,
    decimal Sd0,
    decimal Sd2Pos,
    decimal Sd3Pos);

public sealed record GrowthChartDataPoint(
    long GrowthRecordId,
    DateOnly MeasuredOn,
    AgeAtMeasurement Age,
    int AxisValue,
    decimal AxisDisplayValue,
    decimal MeasuredValue,
    decimal RawStatureCm,
    decimal StandardizedStatureCm,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] StatureMethod StatureMethod,
    string StatureMethodLabel,
    string? StatureConversionNote,
    string ReferenceVersion,
    decimal? ZScore,
    string? AlertCategory,
    string AlertLabel,
    bool IsAlert,
    string Status,
    string? StatusNote);

public sealed record GrowthChartIndicatorSeries(
    string SeriesKey,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
    string IndicatorLabel,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthReferenceAxis Axis,
    string AxisUnit,
    string MeasurementUnit,
    IReadOnlyList<string> ReferenceSources,
    string ReferenceNote,
    IReadOnlyList<WhoCurvePoint> CurvePoints,
    IReadOnlyList<GrowthChartDataPoint> DataPoints);

public sealed record StudentGrowthChart(
    long StudentId,
    string StudentCode,
    string StudentName,
    DateOnly DateOfBirth,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] ChildSex Sex,
    AgeAtMeasurement CurrentAge,
    string ActiveReferenceVersion,
    bool HasTransition60To61,
    string TransitionSummary,
    IReadOnlyList<GrowthChartIndicatorSeries> Series);

public sealed record PendingGrowthAlertItem(
    long GrowthRecordId,
    long StudentId,
    string StudentCode,
    string StudentName,
    long? ClassroomId,
    string? ClassroomName,
    long? AgeGroupId,
    string? AgeGroupName,
    DateOnly MeasuredOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
    string IndicatorLabel,
    string ReferenceVersion,
    decimal ZScore,
    string AlertCategory,
    string AlertLabel,
    bool IsVerified,
    string? VerificationOutcome,
    string? VerifiedByName,
    DateTime? VerifiedAtUtc);

public sealed record GrowthReferenceIssueItem(
    long GrowthRecordId,
    long StudentId,
    string StudentCode,
    string StudentName,
    long? ClassroomId,
    string? ClassroomName,
    DateOnly MeasuredOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
    string IndicatorLabel,
    string IssueStatus,
    DateTime OccurredAtUtc,
    bool IsVerified,
    string? VerificationOutcome,
    string? VerifiedByName,
    DateTime? VerifiedAtUtc);

public sealed record GrowthAlertQueueResult(
    int PendingAlertCount,
    int VerifiedAlertCount,
    int PendingReferenceIssueCount,
    IReadOnlyList<PendingGrowthAlertItem> GrowthAlerts,
    IReadOnlyList<GrowthReferenceIssueItem> ReferenceIssues);

public sealed record GrowthAlertVerificationResult(
    long GrowthRecordId,
    long StudentId,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
    string ResolutionStatus,
    long VerifiedById,
    DateTime VerifiedAtUtc,
    long? FollowUpHealthRecordId);

public sealed record HealthDashboardOverallDistribution(
    int NormalCount,
    int MalnutritionCount,
    int SevereMalnutritionCount,
    int OverweightOrObeseCount,
    int OtherAlertCount,
    int IncompleteAssessmentCount);

public sealed record HealthCategoryCount(
    string AlertCategory,
    string AlertLabel,
    int Count);

public sealed record HealthIndicatorBreakdown(
    [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
    string IndicatorLabel,
    int TotalEvaluated,
    int AlertCount,
    IReadOnlyList<HealthCategoryCount> Categories);

public sealed record ClassroomHealthSummaryItem(
    long ClassroomId,
    string ClassroomCode,
    string ClassroomName,
    long AgeGroupId,
    string AgeGroupName,
    int EnrolledStudents,
    int MeasuredStudents,
    int NormalStudents,
    int AlertStudents,
    int IncompleteStudents,
    int PendingVerificationAlerts);

public sealed record HealthDashboardSummary(
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    long? ClassroomId,
    string? ClassroomName,
    long? AgeGroupId,
    string? AgeGroupName,
    int TotalEnrolledStudents,
    int MeasuredStudentsCount,
    int UnmeasuredStudentsCount,
    decimal MeasurementCoveragePercent,
    int TotalMeasurementsInPeriod,
    HealthDashboardOverallDistribution OverallDistribution,
    IReadOnlyList<HealthIndicatorBreakdown> ByIndicator,
    IReadOnlyList<ClassroomHealthSummaryItem> ByClassroom,
    int TotalAlertAssessments,
    int VerifiedAlertsCount,
    int PendingVerificationAlertsCount,
    bool IsProvisional,
    string DataStatus,
    string DataStatusLabel,
    IReadOnlyList<string> DataStatusReasons,
    IReadOnlyList<string> DataSources,
    IReadOnlyList<string> ReferenceVersionsUsed,
    DateTime GeneratedAtUtc);
