using System.Globalization;
using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Care;

public sealed class HealthService(KmsDbContext db, CareScope scope)
{
    public const string AlertCategoryNormal = "Normal";

    public const string StatusEvaluated = "Evaluated";
    public const string StatusNotApplicable = "NotApplicable";
    public const string StatusOutOfReferenceRange = "OutOfReferenceRange";
    public const string StatusMissingReference = "MissingReference";

    public const string SeriesKeyWeightForAge = "WeightForAge";
    public const string SeriesKeyHeightForAge = "HeightForAge";
    public const string SeriesKeyWeightForLength = "WeightForLength";
    public const string SeriesKeyWeightForHeight = "WeightForHeight";
    public const string SeriesKeyBodyMassIndexForAge = "BodyMassIndexForAge";

    public const string VerificationOutcomeVerified = "Verified";
    public const string VerificationOutcomeResolved = "Resolved";
    public const string VerificationOutcomeFalsePositive = "FalsePositive";

    public const string AuditActionGrowthRecord = "care.growth.record";
    public const string AuditActionGrowthUpdate = "care.growth.update";
    public const string AuditActionGrowthDelete = "care.growth.delete";
    public const string AuditActionGrowthOutOfRange = "care.growth.out_of_range";
    public const string AuditActionGrowthMissingRef = "care.growth.missing_reference";
    public const string AuditActionGrowthAlertVerify = "care.growth_alert.verify";

    private const string AuditResourceGrowthAssessment = "GrowthAssessment";
    private const decimal MaxReasonableWeightKg = 200m;
    private const decimal MaxReasonableStatureCm = 250m;
    private const decimal StatureMethodAdjustmentCm = 0.7m;

    private static readonly HashSet<string> ValidVerificationOutcomes = new(StringComparer.OrdinalIgnoreCase)
    {
        VerificationOutcomeVerified,
        VerificationOutcomeResolved,
        VerificationOutcomeFalsePositive
    };

    private static readonly HashSet<string> SevereMalnutritionCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "SevereUnderweight", "SevereStunting", "SevereWasting", "SevereThinness"
    };

    private static readonly HashSet<string> ModerateMalnutritionCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Underweight", "Stunting", "Wasting", "Thinness"
    };

    private static readonly HashSet<string> OverweightCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Obesity", "Overweight", "RiskOfOverweight", "HighWeightForAge"
    };

    public async Task<long> AddHealthRecord(
        long actor, long studentId, DateOnly examinedOn, string? notes,
        bool flagAlert = false, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var cleanNotes = CareScope.Text(notes, 2000, "Ghi chú khám sức khỏe");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(studentId, ct);
        var student = await db.Students.AsNoTracking().SingleAsync(x => x.Id == studentId, ct);
        ValidateClinicalDate(examinedOn, student.DateOfBirth, scope.Today, "Ngày khám");

        var record = new HealthRecord
        {
            StudentId = studentId,
            RecordedById = actor,
            ExaminedOn = examinedOn,
            Notes = cleanNotes
        };
        db.HealthRecords.Add(record);
        await db.SaveChangesAsync(ct);

        if (flagAlert)
        {
            var recipients = await CollectHealthAlertRecipients(studentId, scope.Today, ct);
            await scope.NotifyAsync(
                recipients,
                $"health-alert:{studentId}:exam:{record.Id}",
                $"Cảnh báo sức khỏe sau khám · {student.FullName}",
                $"Ngày khám {examinedOn:dd/MM/yyyy}: {cleanNotes}",
                CareScope.HealthPageUrl,
                now, ct);
        }

        scope.Audit(actor, "care.health_record.create", "HealthRecord",
            record.Id.ToString(CultureInfo.InvariantCulture), flagAlert ? "SucceededWithAlert" : "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return record.Id;
    }

    public async Task UpdateHealthRecord(
        long actor, long healthRecordId, DateOnly examinedOn, string? notes,
        bool flagAlert = false, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var cleanNotes = CareScope.Text(notes, 2000, "Ghi chú khám sức khỏe");
        var existing = await db.HealthRecords.AsNoTracking().SingleOrDefaultAsync(x => x.Id == healthRecordId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy bản ghi khám sức khỏe.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(existing.StudentId, ct);
        var student = await db.Students.AsNoTracking().SingleAsync(x => x.Id == existing.StudentId, ct);
        ValidateClinicalDate(examinedOn, student.DateOfBirth, scope.Today, "Ngày khám");

        var record = await db.HealthRecords.SingleAsync(x => x.Id == healthRecordId, ct);
        record.ExaminedOn = examinedOn;
        record.Notes = cleanNotes;

        if (flagAlert)
        {
            var recipients = await CollectHealthAlertRecipients(student.Id, scope.Today, ct);
            await scope.NotifyAsync(
                recipients,
                $"health-alert:{student.Id}:exam:{record.Id}:u{now.Ticks}",
                $"Cập nhật cảnh báo sức khỏe · {student.FullName}",
                $"Ngày khám {examinedOn:dd/MM/yyyy}: {cleanNotes}",
                CareScope.HealthPageUrl,
                now, ct);
        }

        scope.Audit(actor, "care.health_record.update", "HealthRecord",
            record.Id.ToString(CultureInfo.InvariantCulture), flagAlert ? "SucceededWithAlert" : "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteHealthRecord(long actor, long healthRecordId, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var existing = await db.HealthRecords.AsNoTracking().SingleOrDefaultAsync(x => x.Id == healthRecordId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy bản ghi khám sức khỏe.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(existing.StudentId, ct);
        var record = await db.HealthRecords.SingleAsync(x => x.Id == healthRecordId, ct);
        db.HealthRecords.Remove(record);

        scope.Audit(actor, "care.health_record.delete", "HealthRecord",
            healthRecordId.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<long> AddAllergy(
        long actor, long studentId, string? allergen, string? instructions, CancellationToken ct = default)
    {
        var cleanAllergen = CareScope.Text(allergen, 150, "Tác nhân dị ứng");
        var cleanInstructions = CareScope.OptionalText(instructions, 1000, "Hướng dẫn xử trí dị ứng");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(studentId, ct);
        await RequireAllergyWrite(actor, studentId, null, ct);
        var student = await db.Students.AsNoTracking().SingleAsync(x => x.Id == studentId, ct);

        var existingAllergens = await db.StudentAllergies.AsNoTracking()
            .Where(x => x.StudentId == studentId)
            .Select(x => x.Allergen)
            .ToListAsync(ct);
        if (existingAllergens.Any(x => string.Equals(x.Trim(), cleanAllergen, StringComparison.OrdinalIgnoreCase)))
            throw new CareFailure(409, $"Tác nhân dị ứng \"{cleanAllergen}\" đã tồn tại trong hồ sơ của trẻ.");

        var allergy = new StudentAllergy
        {
            StudentId = studentId,
            RecordedById = actor,
            Allergen = cleanAllergen,
            Instructions = cleanInstructions
        };
        db.StudentAllergies.Add(allergy);
        await db.SaveChangesAsync(ct);

        var recipients = await CollectHealthAlertRecipients(studentId, scope.Today, ct);
        var instructionDetail = cleanInstructions is null ? string.Empty : $" Hướng dẫn: {cleanInstructions}";
        await scope.NotifyAsync(
            recipients,
            $"health-allergy:{studentId}:{allergy.Id}",
            $"Cảnh báo dị ứng mới · {student.FullName}",
            $"Ghi nhận dị ứng: {cleanAllergen}.{instructionDetail}",
            CareScope.HealthPageUrl,
            now, ct);

        scope.Audit(actor, "care.allergy.create", "StudentAllergy",
            allergy.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return allergy.Id;
    }

    public async Task UpdateAllergy(
        long actor, long allergyId, string? allergen, string? instructions, CancellationToken ct = default)
    {
        var cleanAllergen = CareScope.Text(allergen, 150, "Tác nhân dị ứng");
        var cleanInstructions = CareScope.OptionalText(instructions, 1000, "Hướng dẫn xử trí dị ứng");
        var existing = await db.StudentAllergies.AsNoTracking().SingleOrDefaultAsync(x => x.Id == allergyId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy thông tin dị ứng.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(existing.StudentId, ct);
        await RequireAllergyWrite(actor, existing.StudentId, existing.RecordedById, ct);
        var otherAllergens = await db.StudentAllergies.AsNoTracking()
            .Where(x => x.StudentId == existing.StudentId && x.Id != allergyId)
            .Select(x => x.Allergen)
            .ToListAsync(ct);
        if (otherAllergens.Any(x => string.Equals(x.Trim(), cleanAllergen, StringComparison.OrdinalIgnoreCase)))
            throw new CareFailure(409, $"Tác nhân dị ứng \"{cleanAllergen}\" đã tồn tại trong hồ sơ của trẻ.");

        var allergy = await db.StudentAllergies.SingleOrDefaultAsync(x => x.Id == allergyId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy thông tin dị ứng.");
        allergy.Allergen = cleanAllergen;
        allergy.Instructions = cleanInstructions;

        scope.Audit(actor, "care.allergy.update", "StudentAllergy",
            allergy.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteAllergy(long actor, long allergyId, CancellationToken ct = default)
    {
        var existing = await db.StudentAllergies.AsNoTracking().SingleOrDefaultAsync(x => x.Id == allergyId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy thông tin dị ứng.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(existing.StudentId, ct);
        var allergy = await db.StudentAllergies.SingleOrDefaultAsync(x => x.Id == allergyId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy thông tin dị ứng.");
        await RequireAllergyWrite(actor, allergy.StudentId, allergy.RecordedById, ct);
        db.StudentAllergies.Remove(allergy);

        scope.Audit(actor, "care.allergy.delete", "StudentAllergy",
            allergyId.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task RequireAllergyWrite(long actor, long studentId, long? recorder, CancellationToken ct)
    {
        if (await scope.IsHealthStaff(actor, ct)) return;
        if ((recorder is null || recorder == actor) && await scope.IsGuardian(actor, studentId, ct)) return;
        throw new CareFailure(403, "Phụ huynh chỉ được khai báo dị ứng cho con và cập nhật thông tin do mình nhập.");
    }

    public async Task<long> AddVaccination(
        long actor, long studentId, string? vaccine, int doseNumber, DateOnly givenOn, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var cleanVaccine = CareScope.Text(vaccine, 150, "Tên vắc-xin");
        if (doseNumber is < 1 or > 20)
            throw new CareFailure(400, "Số mũi tiêm phải từ 1 đến 20.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(studentId, ct);
        var student = await db.Students.AsNoTracking().SingleAsync(x => x.Id == studentId, ct);
        ValidateClinicalDate(givenOn, student.DateOfBirth, scope.Today, "Ngày tiêm chủng");

        var existingDoses = await db.VaccinationRecords.AsNoTracking()
            .Where(x => x.StudentId == studentId && x.DoseNumber == doseNumber)
            .Select(x => x.Vaccine)
            .ToListAsync(ct);
        if (existingDoses.Any(x => string.Equals(x.Trim(), cleanVaccine, StringComparison.OrdinalIgnoreCase)))
            throw new CareFailure(409, $"Mũi tiêm số {doseNumber} của vắc-xin \"{cleanVaccine}\" đã được ghi nhận.");

        var vaccination = new VaccinationRecord
        {
            StudentId = studentId,
            RecordedById = actor,
            Vaccine = cleanVaccine,
            DoseNumber = doseNumber,
            GivenOn = givenOn
        };
        db.VaccinationRecords.Add(vaccination);
        await db.SaveChangesAsync(ct);

        scope.Audit(actor, "care.vaccination.create", "VaccinationRecord",
            vaccination.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return vaccination.Id;
    }

    public async Task UpdateVaccination(
        long actor, long vaccinationId, string? vaccine, int doseNumber, DateOnly givenOn, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var cleanVaccine = CareScope.Text(vaccine, 150, "Tên vắc-xin");
        if (doseNumber is < 1 or > 20)
            throw new CareFailure(400, "Số mũi tiêm phải từ 1 đến 20.");
        var existing = await db.VaccinationRecords.AsNoTracking().SingleOrDefaultAsync(x => x.Id == vaccinationId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy bản ghi tiêm chủng.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(existing.StudentId, ct);
        var student = await db.Students.AsNoTracking().SingleAsync(x => x.Id == existing.StudentId, ct);
        ValidateClinicalDate(givenOn, student.DateOfBirth, scope.Today, "Ngày tiêm chủng");

        var otherDoses = await db.VaccinationRecords.AsNoTracking()
            .Where(x => x.StudentId == existing.StudentId && x.Id != vaccinationId && x.DoseNumber == doseNumber)
            .Select(x => x.Vaccine)
            .ToListAsync(ct);
        if (otherDoses.Any(x => string.Equals(x.Trim(), cleanVaccine, StringComparison.OrdinalIgnoreCase)))
            throw new CareFailure(409, $"Mũi tiêm số {doseNumber} của vắc-xin \"{cleanVaccine}\" đã được ghi nhận.");

        var vaccination = await db.VaccinationRecords.SingleAsync(x => x.Id == vaccinationId, ct);
        vaccination.Vaccine = cleanVaccine;
        vaccination.DoseNumber = doseNumber;
        vaccination.GivenOn = givenOn;

        scope.Audit(actor, "care.vaccination.update", "VaccinationRecord",
            vaccination.Id.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteVaccination(long actor, long vaccinationId, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var existing = await db.VaccinationRecords.AsNoTracking().SingleOrDefaultAsync(x => x.Id == vaccinationId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy bản ghi tiêm chủng.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(existing.StudentId, ct);
        var vaccination = await db.VaccinationRecords.SingleAsync(x => x.Id == vaccinationId, ct);
        db.VaccinationRecords.Remove(vaccination);

        scope.Audit(actor, "care.vaccination.delete", "VaccinationRecord",
            vaccinationId.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<GrowthEvaluationResult> RecordGrowth(
        long actor, long studentId, DateOnly measuredOn, decimal weightKg, decimal statureCm,
        StatureMethod statureMethod, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        ValidateGrowthInputs(weightKg, statureCm, statureMethod);

        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(studentId, ct);
        var student = await db.Students.AsNoTracking().SingleAsync(x => x.Id == studentId, ct);
        ValidateClinicalDate(measuredOn, student.DateOfBirth, scope.Today, "Ngày đo tăng trưởng");

        var record = new GrowthRecord
        {
            StudentId = studentId,
            RecordedById = actor,
            MeasuredOn = measuredOn,
            WeightKg = Math.Round(weightKg, 3, MidpointRounding.AwayFromZero),
            StatureCm = Math.Round(statureCm, 2, MidpointRounding.AwayFromZero),
            StatureMethod = statureMethod
        };
        db.GrowthRecords.Add(record);
        await db.SaveChangesAsync(ct);

        var result = await EvaluateAndPersistAssessmentsAsync(
            actor, student, record, isUpdate: false, now, ct);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<GrowthEvaluationResult> UpdateGrowthRecord(
        long actor, long growthRecordId, DateOnly measuredOn, decimal weightKg, decimal statureCm,
        StatureMethod statureMethod, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        ValidateGrowthInputs(weightKg, statureCm, statureMethod);

        var existing = await db.GrowthRecords.AsNoTracking().SingleOrDefaultAsync(x => x.Id == growthRecordId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy bản ghi đo tăng trưởng.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(existing.StudentId, ct);
        var student = await db.Students.AsNoTracking().SingleAsync(x => x.Id == existing.StudentId, ct);
        ValidateClinicalDate(measuredOn, student.DateOfBirth, scope.Today, "Ngày đo tăng trưởng");

        var record = await db.GrowthRecords.SingleAsync(x => x.Id == growthRecordId, ct);
        record.MeasuredOn = measuredOn;
        record.WeightKg = Math.Round(weightKg, 3, MidpointRounding.AwayFromZero);
        record.StatureCm = Math.Round(statureCm, 2, MidpointRounding.AwayFromZero);
        record.StatureMethod = statureMethod;

        var oldAssessments = await db.GrowthAssessments
            .Where(x => x.GrowthRecordId == growthRecordId)
            .ToListAsync(ct);
        if (oldAssessments.Count > 0)
        {
            db.GrowthAssessments.RemoveRange(oldAssessments);
            await db.SaveChangesAsync(ct);
        }

        var result = await EvaluateAndPersistAssessmentsAsync(
            actor, student, record, isUpdate: true, now, ct);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task DeleteGrowthRecord(long actor, long growthRecordId, CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        var existing = await db.GrowthRecords.AsNoTracking().SingleOrDefaultAsync(x => x.Id == growthRecordId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy bản ghi đo tăng trưởng.");
        var now = scope.UtcNow;

        await using var tx = await scope.LockStudent(existing.StudentId, ct);
        var assessments = await db.GrowthAssessments
            .Where(x => x.GrowthRecordId == growthRecordId)
            .ToListAsync(ct);
        if (assessments.Count > 0)
            db.GrowthAssessments.RemoveRange(assessments);

        var record = await db.GrowthRecords.SingleAsync(x => x.Id == growthRecordId, ct);
        db.GrowthRecords.Remove(record);

        scope.Audit(actor, AuditActionGrowthDelete, "GrowthRecord",
            growthRecordId.ToString(CultureInfo.InvariantCulture), "Succeeded", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<StudentHealthAlertsSummary> GetStudentHealthAlerts(
        long actor, long studentId, CancellationToken ct = default)
    {
        await scope.RequireStudentReadAccess(actor, studentId, ct);
        var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(x => x.Id == studentId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy hồ sơ học sinh.");

        var allergies = await db.StudentAllergies.AsNoTracking()
            .Where(x => x.StudentId == studentId)
            .OrderBy(x => x.Allergen)
            .Select(x => new StudentAllergySummary(x.Id, x.Allergen, x.Instructions))
            .ToListAsync(ct);

        var rawGrowthAlerts = await (from gr in db.GrowthRecords.AsNoTracking()
                                     join ga in db.GrowthAssessments.AsNoTracking() on gr.Id equals ga.GrowthRecordId
                                     join gRef in db.GrowthReferences.AsNoTracking() on ga.GrowthReferenceId equals gRef.Id
                                     where gr.StudentId == studentId
                                           && ga.AlertCategory != null
                                           && ga.AlertCategory != AlertCategoryNormal
                                     orderby gr.MeasuredOn descending, gr.Id descending
                                     select new
                                     {
                                         gr.Id,
                                         gr.MeasuredOn,
                                         ga.Indicator,
                                         gRef.Version,
                                         ga.ZScore,
                                         ga.AlertCategory
                                     })
            .Take(20)
            .ToListAsync(ct);

        var recordIds = rawGrowthAlerts.Select(x => x.Id).Distinct().ToList();
        var keys = rawGrowthAlerts.Select(x => AlertResourceKey(x.Id, x.Indicator)).Distinct().ToList();
        var verifications = await LoadLatestVerificationsAsync(keys, recordIds, ct);

        var growthAlerts = rawGrowthAlerts
            .Select(x =>
            {
                var key = AlertResourceKey(x.Id, x.Indicator);
                var hasVerification = verifications.TryGetValue(key, out var verified);
                return new GrowthAlertItem(
                    x.Id,
                    x.MeasuredOn,
                    x.Indicator,
                    x.Version,
                    x.ZScore,
                    x.AlertCategory!,
                    DescribeAlertCategory(x.AlertCategory),
                    NeedsHealthStaffVerification: !hasVerification,
                    VerificationOutcome: verified?.Outcome,
                    VerifiedByName: verified?.ActorName,
                    VerifiedAtUtc: verified?.OccurredAtUtc);
            })
            .ToList();

        var prefix = $"health-alert:{studentId}:";
        var rawNotices = await db.Notifications.AsNoTracking()
            .Where(x => x.EventKey.StartsWith(prefix))
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Select(x => new HealthAlertNoticeItem(x.EventKey, x.Title, x.Body, x.CreatedAtUtc, x.RelativeUrl))
            .Take(60)
            .ToListAsync(ct);

        var recentNotices = rawNotices
            .DistinctBy(x => x.EventKey)
            .Take(15)
            .ToList();

        return new StudentHealthAlertsSummary(
            StudentId: student.Id,
            StudentCode: student.Code,
            StudentName: student.FullName,
            Allergies: allergies,
            GrowthAlerts: growthAlerts,
            RecentAlertNotifications: recentNotices,
            HasActiveAlerts: allergies.Count > 0 || growthAlerts.Any(x => x.NeedsHealthStaffVerification) || recentNotices.Count > 0);
    }

    public async Task<StudentHealthProfile> GetStudentHealthProfile(
        long actor, long studentId, CancellationToken ct = default)
    {
        await scope.RequireStudentReadAccess(actor, studentId, ct);
        var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(x => x.Id == studentId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy hồ sơ học sinh.");

        var isHealthStaff = await scope.IsHealthStaff(actor, ct);
        var isGuardian = await scope.IsGuardian(actor, studentId, ct);
        var allergies = await (from allergy in db.StudentAllergies.AsNoTracking()
                               join recorder in db.Users.AsNoTracking() on allergy.RecordedById equals recorder.Id
                               where allergy.StudentId == studentId
                               orderby allergy.Allergen
                               select new StudentAllergySummary(allergy.Id, allergy.Allergen, allergy.Instructions,
                                   recorder.DisplayName, isHealthStaff || (isGuardian && allergy.RecordedById == actor)))
            .ToListAsync(ct);

        var vaccinations = await (from vac in db.VaccinationRecords.AsNoTracking()
                                  join recorder in db.Users.AsNoTracking() on vac.RecordedById equals recorder.Id
                                  where vac.StudentId == studentId
                                  orderby vac.GivenOn descending, vac.Id descending
                                  select new VaccinationSummary(vac.Id, vac.Vaccine, vac.DoseNumber, vac.GivenOn, recorder.DisplayName))
            .ToListAsync(ct);

        var healthRecords = await (from hr in db.HealthRecords.AsNoTracking()
                                   join recorder in db.Users.AsNoTracking() on hr.RecordedById equals recorder.Id
                                   where hr.StudentId == studentId
                                   orderby hr.ExaminedOn descending, hr.Id descending
                                   select new HealthRecordSummary(hr.Id, hr.ExaminedOn, hr.Notes, recorder.DisplayName))
            .ToListAsync(ct);

        var growthRows = await db.GrowthRecords.AsNoTracking()
            .Where(x => x.StudentId == studentId)
            .OrderByDescending(x => x.MeasuredOn)
            .ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        var assessmentsByRecord = await LoadAssessmentsByRecordAsync(growthRows.Select(x => x.Id).ToList(), ct);

        var growthRecords = growthRows.Select(row =>
        {
            var age = CalculateAge(student.DateOfBirth, row.MeasuredOn);
            var standardizedCm = StandardizeStatureCm(row.StatureCm, row.StatureMethod, age.CompletedMonths);
            var conversionNote = DescribeStatureConversion(row.StatureCm, standardizedCm, row.StatureMethod, age.CompletedMonths);
            var heightM = standardizedCm / 100m;
            var bmi = Math.Round(row.WeightKg / (heightM * heightM), 4, MidpointRounding.AwayFromZero);
            var version = WhoGrowthReferenceCatalog.SelectVersionForCompletedMonths(age.CompletedMonths);
            var details = assessmentsByRecord.TryGetValue(row.Id, out var list) ? list : [];
            var skipped = ReconstructSkippedIndicators(student.Sex, age, standardizedCm, row.WeightKg, bmi, details);
            return new GrowthRecordSummary(
                row.Id, row.MeasuredOn, row.WeightKg, row.StatureCm, standardizedCm, row.StatureMethod,
                conversionNote, age, bmi, version, details, skipped);
        }).ToList();

        return new StudentHealthProfile(
            student.Id, student.Code, student.FullName, student.DateOfBirth, student.Sex,
            allergies, vaccinations, healthRecords, growthRecords, isGuardian);
    }

    /// <summary>
    /// Trả về chuỗi điểm biểu đồ tăng trưởng của trẻ kèm đường cong tham chiếu WHO (-3SD, -2SD, 0SD, +2SD, +3SD),
    /// nguồn tham chiếu (WHO-2006 / WHO-2007), phương pháp đo chiều cao/chiều dài và ghi chú chuyển đổi 60–61 tháng.
    /// </summary>
    public async Task<StudentGrowthChart> GetStudentGrowthChartAsync(
        long actor, long studentId, GrowthIndicator? indicator = null, CancellationToken ct = default)
    {
        await scope.RequireStudentReadAccess(actor, studentId, ct);
        var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(x => x.Id == studentId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy hồ sơ học sinh.");

        if (indicator.HasValue && !Enum.IsDefined(indicator.Value))
            throw new CareFailure(400, "Chỉ số tăng trưởng không hợp lệ.");

        var currentAge = scope.Today >= student.DateOfBirth
            ? CalculateAge(student.DateOfBirth, scope.Today)
            : new AgeAtMeasurement(0, 0, 0);
        var activeVersion = WhoGrowthReferenceCatalog.SelectVersionForCompletedMonths(currentAge.CompletedMonths);

        var growthRows = await db.GrowthRecords.AsNoTracking()
            .Where(x => x.StudentId == studentId)
            .OrderBy(x => x.MeasuredOn)
            .ThenBy(x => x.Id)
            .ToListAsync(ct);

        var assessmentsByRecord = await LoadAssessmentsByRecordAsync(growthRows.Select(x => x.Id).ToList(), ct);

        var preparedRecords = growthRows.Select(row =>
        {
            var age = CalculateAge(student.DateOfBirth, row.MeasuredOn);
            var standardizedCm = StandardizeStatureCm(row.StatureCm, row.StatureMethod, age.CompletedMonths);
            var conversionNote = DescribeStatureConversion(row.StatureCm, standardizedCm, row.StatureMethod, age.CompletedMonths);
            var heightM = standardizedCm / 100m;
            var bmi = Math.Round(row.WeightKg / (heightM * heightM), 4, MidpointRounding.AwayFromZero);
            var version = WhoGrowthReferenceCatalog.SelectVersionForCompletedMonths(age.CompletedMonths);
            var assessments = assessmentsByRecord.TryGetValue(row.Id, out var list)
                ? list.ToDictionary(x => x.Indicator)
                : new Dictionary<GrowthIndicator, GrowthAssessmentDetail>();
            return (Row: row, Age: age, StandardizedCm: standardizedCm, ConversionNote: conversionNote, Bmi: bmi, Version: version, Assessments: assessments);
        }).ToList();

        var hasWho2006Points = preparedRecords.Any(x => x.Age.CompletedMonths <= WhoGrowthReferenceCatalog.Who2006MaxMonth);
        var hasWho2007Points = preparedRecords.Any(x => x.Age.CompletedMonths >= WhoGrowthReferenceCatalog.Who2007MinMonth);
        var hasTransition60To61 = (hasWho2006Points && hasWho2007Points) || currentAge.CompletedMonths >= WhoGrowthReferenceCatalog.Who2007MinMonth;

        var maxMonthInHistory = preparedRecords.Count > 0
            ? Math.Max(currentAge.CompletedMonths, preparedRecords.Max(x => x.Age.CompletedMonths))
            : currentAge.CompletedMonths;
        var ageChartUpperMonth = Math.Clamp(Math.Max(72, maxMonthInHistory + 6), WhoGrowthReferenceCatalog.Who2006MaxMonth, WhoGrowthReferenceCatalog.Who2007MaxMonth);

        GrowthIndicator[] selectedIndicators = indicator.HasValue
            ? [indicator.Value]
            : [
                GrowthIndicator.WeightForAge,
                GrowthIndicator.HeightForAge,
                GrowthIndicator.WeightForHeight,
                GrowthIndicator.BodyMassIndexForAge
            ];

        var refs = await db.GrowthReferences.AsNoTracking()
            .Where(x => x.Sex == student.Sex && selectedIndicators.Contains(x.Indicator))
            .OrderBy(x => x.Indicator)
            .ThenBy(x => x.AxisValue)
            .ThenBy(x => x.Version)
            .ToListAsync(ct);

        var refsByIndicator = refs
            .GroupBy(x => x.Indicator)
            .ToDictionary(g => g.Key, g => g.ToList());

        var seriesSpecs = new List<(string SeriesKey, GrowthIndicator Indicator, string Label, string? RequiredVersion)>();
        foreach (var ind in selectedIndicators)
        {
            if (ind == GrowthIndicator.WeightForHeight)
            {
                seriesSpecs.Add((SeriesKeyWeightForLength, GrowthIndicator.WeightForHeight, "Cân nặng theo chiều dài (WFL · 0–23 tháng)", WhoGrowthReferenceCatalog.Who2006WflVersion));
                seriesSpecs.Add((SeriesKeyWeightForHeight, GrowthIndicator.WeightForHeight, "Cân nặng theo chiều cao (WFH · 24–60 tháng)", WhoGrowthReferenceCatalog.Who2006Version));
            }
            else
            {
                var key = ind switch
                {
                    GrowthIndicator.WeightForAge => SeriesKeyWeightForAge,
                    GrowthIndicator.HeightForAge => SeriesKeyHeightForAge,
                    GrowthIndicator.BodyMassIndexForAge => SeriesKeyBodyMassIndexForAge,
                    _ => ind.ToString()
                };
                seriesSpecs.Add((key, ind, DescribeIndicator(ind), null));
            }
        }

        var seriesList = new List<GrowthChartIndicatorSeries>(seriesSpecs.Count);
        foreach (var (seriesKey, ind, seriesLabel, requiredVersion) in seriesSpecs)
        {
            var rawRefs = refsByIndicator.TryGetValue(ind, out var rList) ? rList : [];
            var filteredRefs = ind switch
            {
                GrowthIndicator.WeightForAge or GrowthIndicator.HeightForAge =>
                    rawRefs.Where(x => x.Axis == GrowthReferenceAxis.AgeInMonths && x.AxisValue <= ageChartUpperMonth).ToList(),
                GrowthIndicator.WeightForHeight =>
                    rawRefs.Where(x => x.Version == requiredVersion && x.Axis == GrowthReferenceAxis.StatureInMillimeters).ToList(),
                GrowthIndicator.BodyMassIndexForAge =>
                    rawRefs.Where(x => x.Version == WhoGrowthReferenceCatalog.Who2007Version && x.Axis == GrowthReferenceAxis.AgeInMonths && x.AxisValue <= Math.Max(78, ageChartUpperMonth)).ToList(),
                _ => rawRefs
            };

            var axis = ind == GrowthIndicator.WeightForHeight
                ? GrowthReferenceAxis.StatureInMillimeters
                : GrowthReferenceAxis.AgeInMonths;
            var axisUnit = axis == GrowthReferenceAxis.StatureInMillimeters ? "cm" : "tháng";
            var measurementUnit = ind switch
            {
                GrowthIndicator.WeightForAge or GrowthIndicator.WeightForHeight => "kg",
                GrowthIndicator.HeightForAge => "cm",
                GrowthIndicator.BodyMassIndexForAge => "kg/m²",
                _ => string.Empty
            };

            var curvePoints = filteredRefs
                .OrderBy(x => x.AxisValue)
                .Select(r => new WhoCurvePoint(
                    ReferenceVersion: r.Version,
                    AxisValue: r.AxisValue,
                    AxisDisplayValue: ToAxisDisplayValue(r.Axis, r.AxisValue),
                    Sd3Neg: CalculateWhoSdValue(r.L, r.M, r.S, -3m),
                    Sd2Neg: CalculateWhoSdValue(r.L, r.M, r.S, -2m),
                    Sd0: CalculateWhoSdValue(r.L, r.M, r.S, 0m),
                    Sd2Pos: CalculateWhoSdValue(r.L, r.M, r.S, 2m),
                    Sd3Pos: CalculateWhoSdValue(r.L, r.M, r.S, 3m)))
                .ToList();

            var referenceSources = curvePoints
                .Select(x => x.ReferenceVersion)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var dataPoints = new List<GrowthChartDataPoint>(preparedRecords.Count);
            foreach (var item in preparedRecords)
            {
                var axisValue = axis == GrowthReferenceAxis.StatureInMillimeters
                    ? RoundToStep((int)Math.Round(item.StandardizedCm * 10m, MidpointRounding.AwayFromZero), WhoGrowthReferenceCatalog.WfhStepMm)
                    : item.Age.CompletedMonths;
                var measuredValue = ind switch
                {
                    GrowthIndicator.WeightForAge or GrowthIndicator.WeightForHeight => item.Row.WeightKg,
                    GrowthIndicator.HeightForAge => item.StandardizedCm,
                    GrowthIndicator.BodyMassIndexForAge => item.Bmi,
                    _ => 0m
                };

                var isApplicable = (ind, item.Version) switch
                {
                    (GrowthIndicator.WeightForHeight, WhoGrowthReferenceCatalog.Who2007Version) => false,
                    (GrowthIndicator.BodyMassIndexForAge, WhoGrowthReferenceCatalog.Who2006Version) => false,
                    _ => true
                };

                if (!isApplicable)
                {
                    // Skip plotting points on an indicator that does not apply to that age bracket,
                    // except when the user explicitly queried a single indicator so they can see the transition note.
                    if (!indicator.HasValue || (ind == GrowthIndicator.WeightForHeight && seriesKey != SeriesKeyWeightForHeight))
                        continue;

                    var naReason = ind == GrowthIndicator.WeightForHeight
                        ? "WFL/WFH chỉ áp dụng theo WHO-2006 (0–60 tháng); từ 61 tháng chuyển sang BMI theo tuổi (WHO-2007)."
                        : "BMI theo tuổi dùng thay WFH từ 61 tháng theo WHO-2007; giai đoạn 0–60 tháng dùng WFL/WFH (WHO-2006).";
                    dataPoints.Add(new GrowthChartDataPoint(
                        GrowthRecordId: item.Row.Id,
                        MeasuredOn: item.Row.MeasuredOn,
                        Age: item.Age,
                        AxisValue: axisValue,
                        AxisDisplayValue: ToAxisDisplayValue(axis, axisValue),
                        MeasuredValue: measuredValue,
                        RawStatureCm: item.Row.StatureCm,
                        StandardizedStatureCm: item.StandardizedCm,
                        StatureMethod: item.Row.StatureMethod,
                        StatureMethodLabel: DescribeStatureMethod(item.Row.StatureMethod),
                        StatureConversionNote: item.ConversionNote,
                        ReferenceVersion: item.Version,
                        ZScore: null,
                        AlertCategory: null,
                        AlertLabel: "Không áp dụng theo độ tuổi",
                        IsAlert: false,
                        Status: StatusNotApplicable,
                        StatusNote: naReason));
                    continue;
                }

                // Pair WFL (< 24 months, WHO-2006-WFL) and WFH (24–60 months, WHO-2006) points strictly
                // with the matching reference curve version used to calculate their Z-scores.
                if (requiredVersion is not null)
                {
                    var pointVersion = item.Assessments.TryGetValue(ind, out var assessedForVersion)
                        ? assessedForVersion.ReferenceVersion
                        : WhoGrowthReferenceCatalog.SelectVersionForIndicator(item.Age.CompletedMonths, ind);
                    if (!string.Equals(pointVersion, requiredVersion, StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                if (item.Assessments.TryGetValue(ind, out var detail))
                {
                    dataPoints.Add(new GrowthChartDataPoint(
                        GrowthRecordId: item.Row.Id,
                        MeasuredOn: item.Row.MeasuredOn,
                        Age: item.Age,
                        AxisValue: detail.AxisValue,
                        AxisDisplayValue: ToAxisDisplayValue(detail.Axis, detail.AxisValue),
                        MeasuredValue: measuredValue,
                        RawStatureCm: item.Row.StatureCm,
                        StandardizedStatureCm: item.StandardizedCm,
                        StatureMethod: item.Row.StatureMethod,
                        StatureMethodLabel: DescribeStatureMethod(item.Row.StatureMethod),
                        StatureConversionNote: item.ConversionNote,
                        ReferenceVersion: detail.ReferenceVersion,
                        ZScore: detail.ZScore,
                        AlertCategory: detail.AlertCategory,
                        AlertLabel: detail.AlertLabel,
                        IsAlert: detail.IsAlert,
                        Status: StatusEvaluated,
                        StatusNote: null));
                }
                else
                {
                    var effectiveVersion = WhoGrowthReferenceCatalog.SelectVersionForIndicator(item.Age.CompletedMonths, ind);
                    var inBounds = WhoGrowthReferenceCatalog.IsWithinAxisBounds(effectiveVersion, ind, axis, axisValue, out var bounds);
                    var status = inBounds ? StatusMissingReference : StatusOutOfReferenceRange;
                    var note = inBounds
                        ? $"Thiếu dòng tham chiếu {effectiveVersion} trong cơ sở dữ liệu cho mốc {ToAxisDisplayValue(axis, axisValue)} {axisUnit}. Cần nhân viên y tế xác minh."
                        : BuildOutOfRangeReason(effectiveVersion, ind, axis, axisValue, item.StandardizedCm, bounds);

                    dataPoints.Add(new GrowthChartDataPoint(
                        GrowthRecordId: item.Row.Id,
                        MeasuredOn: item.Row.MeasuredOn,
                        Age: item.Age,
                        AxisValue: axisValue,
                        AxisDisplayValue: ToAxisDisplayValue(axis, axisValue),
                        MeasuredValue: measuredValue,
                        RawStatureCm: item.Row.StatureCm,
                        StandardizedStatureCm: item.StandardizedCm,
                        StatureMethod: item.Row.StatureMethod,
                        StatureMethodLabel: DescribeStatureMethod(item.Row.StatureMethod),
                        StatureConversionNote: item.ConversionNote,
                        ReferenceVersion: effectiveVersion,
                        ZScore: null,
                        AlertCategory: null,
                        AlertLabel: inBounds ? "Thiếu dữ liệu chuẩn WHO" : "Ngoài khoảng tham chiếu WHO",
                        IsAlert: false,
                        Status: status,
                        StatusNote: note));
                }
            }

            var refNote = BuildSeriesReferenceNote(seriesKey, ind, referenceSources, curvePoints.Count > 0);
            seriesList.Add(new GrowthChartIndicatorSeries(
                SeriesKey: seriesKey,
                Indicator: ind,
                IndicatorLabel: seriesLabel,
                Axis: axis,
                AxisUnit: axisUnit,
                MeasurementUnit: measurementUnit,
                ReferenceSources: referenceSources,
                ReferenceNote: refNote,
                CurvePoints: curvePoints,
                DataPoints: dataPoints));
        }

        var transitionSummary =
            "Hệ thống áp dụng WHO Child Growth Standards (WHO-2006) cho trẻ 0–60 tháng (WFA, HFA, WFH) " +
            "và chuyển sang WHO Growth Reference 5–19 Years (WHO-2007) từ mốc 61 tháng trở lên (WFA, HFA, BMI theo tuổi thay WFH). " +
            "Chiều cao/chiều dài được chuẩn hóa theo phương pháp đo chuẩn WHO (< 24 tháng đo nằm, ≥ 24 tháng đo đứng, hiệu chỉnh ±0.7 cm khi đo khác phương pháp).";

        return new StudentGrowthChart(
            StudentId: student.Id,
            StudentCode: student.Code,
            StudentName: student.FullName,
            DateOfBirth: student.DateOfBirth,
            Sex: student.Sex,
            CurrentAge: currentAge,
            ActiveReferenceVersion: activeVersion,
            HasTransition60To61: hasTransition60To61,
            TransitionSummary: transitionSummary,
            Series: seriesList);
    }

    /// <summary>
    /// Danh sách cảnh báo tăng trưởng và lỗi thiếu/ngoài khoảng chuẩn WHO toàn trường chờ nhân viên y tế xem xét.
    /// Chỉ Nhân viên Y tế/Dinh dưỡng hoặc Ban Giám Hiệu được truy cập.
    /// </summary>
    public async Task<GrowthAlertQueueResult> GetPendingGrowthAlertsAsync(
        long actor,
        bool includeVerified = false,
        long? classroomId = null,
        long? ageGroupId = null,
        DateOnly? from = null,
        DateOnly? to = null,
        CancellationToken ct = default)
    {
        await scope.RequireSchoolAlertsAccess(actor, ct);
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new CareFailure(400, "Ngày bắt đầu không được lớn hơn ngày kết thúc.");

        var placementsMap = await LoadCurrentStudentClassroomMapAsync(scope.Today, ct);

        HashSet<long>? filteredStudentIds = null;
        if (classroomId.HasValue || ageGroupId.HasValue)
        {
            filteredStudentIds = placementsMap
                .Where(kv =>
                    (!classroomId.HasValue || kv.Value.ClassroomId == classroomId.Value)
                    && (!ageGroupId.HasValue || kv.Value.AgeGroupId == ageGroupId.Value))
                .Select(kv => kv.Key)
                .ToHashSet();
        }

        var alertQuery = from ga in db.GrowthAssessments.AsNoTracking()
                         join gr in db.GrowthRecords.AsNoTracking() on ga.GrowthRecordId equals gr.Id
                         join st in db.Students.AsNoTracking() on gr.StudentId equals st.Id
                         join gRef in db.GrowthReferences.AsNoTracking() on ga.GrowthReferenceId equals gRef.Id
                         where ga.AlertCategory != null && ga.AlertCategory != AlertCategoryNormal
                         select new
                         {
                             GrowthRecordId = gr.Id,
                             gr.StudentId,
                             StudentCode = st.Code,
                             StudentName = st.FullName,
                             gr.MeasuredOn,
                             ga.Indicator,
                             ReferenceVersion = gRef.Version,
                             ga.ZScore,
                             ga.AlertCategory
                         };

        if (from.HasValue)
            alertQuery = alertQuery.Where(x => x.MeasuredOn >= from.Value);
        if (to.HasValue)
            alertQuery = alertQuery.Where(x => x.MeasuredOn <= to.Value);

        var rawAlerts = await alertQuery
            .OrderByDescending(x => x.MeasuredOn)
            .ThenByDescending(x => x.GrowthRecordId)
            .ToListAsync(ct);

        if (filteredStudentIds is not null)
            rawAlerts = rawAlerts.Where(x => filteredStudentIds.Contains(x.StudentId)).ToList();

        var alertRecordIds = rawAlerts.Select(x => x.GrowthRecordId).Distinct().ToList();
        var alertKeys = rawAlerts.Select(x => AlertResourceKey(x.GrowthRecordId, x.Indicator)).Distinct().ToList();
        var verifications = await LoadLatestVerificationsAsync(alertKeys, alertRecordIds, ct);

        var allAlertItems = rawAlerts.Select(x =>
        {
            placementsMap.TryGetValue(x.StudentId, out var placement);
            var key = AlertResourceKey(x.GrowthRecordId, x.Indicator);
            var isVerified = verifications.TryGetValue(key, out var verified);
            return new PendingGrowthAlertItem(
                GrowthRecordId: x.GrowthRecordId,
                StudentId: x.StudentId,
                StudentCode: x.StudentCode,
                StudentName: x.StudentName,
                ClassroomId: placement?.ClassroomId,
                ClassroomName: placement?.ClassroomName,
                AgeGroupId: placement?.AgeGroupId,
                AgeGroupName: placement?.AgeGroupName,
                MeasuredOn: x.MeasuredOn,
                Indicator: x.Indicator,
                IndicatorLabel: DescribeIndicator(x.Indicator),
                ReferenceVersion: x.ReferenceVersion,
                ZScore: x.ZScore,
                AlertCategory: x.AlertCategory!,
                AlertLabel: DescribeAlertCategory(x.AlertCategory),
                IsVerified: isVerified,
                VerificationOutcome: verified?.Outcome,
                VerifiedByName: verified?.ActorName,
                VerifiedAtUtc: verified?.OccurredAtUtc);
        }).ToList();

        var pendingAlertCount = allAlertItems.Count(x => !x.IsVerified);
        var verifiedAlertCount = allAlertItems.Count(x => x.IsVerified);
        var returnedAlerts = includeVerified
            ? allAlertItems
            : allAlertItems.Where(x => !x.IsVerified).ToList();

        // Also surface unverified OutOfReferenceRange / MissingReference events for health staff verification.
        var issueEvents = await db.AuditEvents.AsNoTracking()
            .Where(x => (x.Action == AuditActionGrowthOutOfRange || x.Action == AuditActionGrowthMissingRef)
                        && (x.ResourceType == AuditResourceGrowthAssessment || x.ResourceType == "GrowthRecord"))
            .OrderByDescending(x => x.OccurredAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(200)
            .ToListAsync(ct);

        var parsedIssues = new List<(long RecordId, GrowthIndicator Indicator, string Status, DateTime OccurredAtUtc)>();
        var seenIssueKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ev in issueEvents)
        {
            if (!TryParseAlertResourceKey(ev.ResourceKey, out var recId, out var ind))
                continue;
            var key = AlertResourceKey(recId, ind);
            if (!seenIssueKeys.Add(key))
                continue;
            var status = ev.Action == AuditActionGrowthOutOfRange ? StatusOutOfReferenceRange : StatusMissingReference;
            parsedIssues.Add((recId, ind, status, ev.OccurredAtUtc));
        }

        var issueItems = new List<GrowthReferenceIssueItem>();
        if (parsedIssues.Count > 0)
        {
            var issueRecIds = parsedIssues.Select(x => x.RecordId).Distinct().ToList();
            var issueRecords = await (from gr in db.GrowthRecords.AsNoTracking()
                                      join st in db.Students.AsNoTracking() on gr.StudentId equals st.Id
                                      where issueRecIds.Contains(gr.Id)
                                      select new { gr.Id, gr.StudentId, st.Code, st.FullName, gr.MeasuredOn })
                .ToDictionaryAsync(x => x.Id, ct);

            // Exclude issues that were resolved by a subsequent successful GrowthAssessment on the same (record, indicator)
            var existingAssessmentPairs = (await db.GrowthAssessments.AsNoTracking()
                .Where(x => issueRecIds.Contains(x.GrowthRecordId))
                .Select(x => new { x.GrowthRecordId, x.Indicator })
                .ToListAsync(ct))
                .Select(x => AlertResourceKey(x.GrowthRecordId, x.Indicator))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var issueKeys = parsedIssues.Select(x => AlertResourceKey(x.RecordId, x.Indicator)).Distinct().ToList();
            var issueVerifications = await LoadLatestVerificationsAsync(issueKeys, issueRecIds, ct);

            foreach (var issue in parsedIssues)
            {
                if (!issueRecords.TryGetValue(issue.RecordId, out var rec))
                    continue;
                if (from.HasValue && rec.MeasuredOn < from.Value) continue;
                if (to.HasValue && rec.MeasuredOn > to.Value) continue;
                if (filteredStudentIds is not null && !filteredStudentIds.Contains(rec.StudentId)) continue;

                var key = AlertResourceKey(issue.RecordId, issue.Indicator);
                if (existingAssessmentPairs.Contains(key))
                    continue;

                var isVerified = issueVerifications.TryGetValue(key, out var verified)
                                 && verified!.OccurredAtUtc >= issue.OccurredAtUtc;
                placementsMap.TryGetValue(rec.StudentId, out var placement);

                issueItems.Add(new GrowthReferenceIssueItem(
                    GrowthRecordId: issue.RecordId,
                    StudentId: rec.StudentId,
                    StudentCode: rec.Code,
                    StudentName: rec.FullName,
                    ClassroomId: placement?.ClassroomId,
                    ClassroomName: placement?.ClassroomName,
                    MeasuredOn: rec.MeasuredOn,
                    Indicator: issue.Indicator,
                    IndicatorLabel: DescribeIndicator(issue.Indicator),
                    IssueStatus: issue.Status,
                    OccurredAtUtc: issue.OccurredAtUtc,
                    IsVerified: isVerified,
                    VerificationOutcome: isVerified ? verified?.Outcome : null,
                    VerifiedByName: isVerified ? verified?.ActorName : null,
                    VerifiedAtUtc: isVerified ? verified?.OccurredAtUtc : null));
            }
        }

        var pendingIssueCount = issueItems.Count(x => !x.IsVerified);
        var returnedIssues = includeVerified
            ? issueItems
            : issueItems.Where(x => !x.IsVerified).ToList();

        return new GrowthAlertQueueResult(
            PendingAlertCount: pendingAlertCount,
            VerifiedAlertCount: verifiedAlertCount,
            PendingReferenceIssueCount: pendingIssueCount,
            GrowthAlerts: returnedAlerts,
            ReferenceIssues: returnedIssues);
    }

    /// <summary>
    /// Nhân viên y tế / BGH ghi nhận đã xác minh hoặc xử lý cảnh báo tăng trưởng (lưu vào audit_events, không cần thêm bảng mới).
    /// </summary>
    public async Task<GrowthAlertVerificationResult> VerifyGrowthAlertAsync(
        long actor,
        long growthRecordId,
        GrowthIndicator indicator,
        string? resolutionNote = null,
        string resolutionStatus = VerificationOutcomeVerified,
        bool createFollowUpHealthRecord = false,
        CancellationToken ct = default)
    {
        await scope.RequireHealthStaff(actor, ct);
        if (!Enum.IsDefined(indicator))
            throw new CareFailure(400, "Chỉ số tăng trưởng không hợp lệ.");

        var normalizedStatus = NormalizeVerificationOutcome(resolutionStatus);
        var cleanNote = CareScope.OptionalText(resolutionNote, 1800, "Ghi chú xác minh cảnh báo");
        var recordInfo = await db.GrowthRecords.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == growthRecordId, ct)
            ?? throw new CareFailure(404, "Không tìm thấy bản ghi đo tăng trưởng.");

        var now = scope.UtcNow;
        var resourceKey = AlertResourceKey(growthRecordId, indicator);

        await using var tx = await scope.LockStudent(recordInfo.StudentId, ct);

        var assessment = await db.GrowthAssessments.AsNoTracking()
            .SingleOrDefaultAsync(x => x.GrowthRecordId == growthRecordId && x.Indicator == indicator, ct);

        var hasAlertAssessment = assessment is not null && IsAlertCategory(assessment.AlertCategory);
        var hasReferenceIssue = !hasAlertAssessment && await db.AuditEvents.AsNoTracking()
            .AnyAsync(x =>
                x.ResourceKey == resourceKey
                && (x.Action == AuditActionGrowthOutOfRange || x.Action == AuditActionGrowthMissingRef), ct);

        if (!hasAlertAssessment && !hasReferenceIssue)
            throw new CareFailure(400, "Không có cảnh báo tăng trưởng hoặc lỗi thiếu tham chiếu cần xác minh cho chỉ số này.");

        scope.Audit(actor, AuditActionGrowthAlertVerify, AuditResourceGrowthAssessment, resourceKey, normalizedStatus, now);

        // Mark related unread notifications for the acting health staff as read.
        var eventKeys = new[]
        {
            $"health-alert:{recordInfo.StudentId}:{growthRecordId}:{indicator}",
            $"health-out-of-range:{recordInfo.StudentId}:{growthRecordId}:{indicator}",
            $"health-missing-ref:{recordInfo.StudentId}:{growthRecordId}:{indicator}"
        };
        var actorNotices = await db.Notifications
            .Where(x => x.RecipientId == actor && x.ReadAtUtc == null && eventKeys.Contains(x.EventKey))
            .ToListAsync(ct);
        foreach (var notice in actorNotices)
            notice.ReadAtUtc = now;

        long? followUpId = null;
        if (createFollowUpHealthRecord && cleanNote is not null)
        {
            var prefix = $"[Xác minh cảnh báo · {DescribeIndicator(indicator)} · {DescribeVerificationOutcome(normalizedStatus)}] ";
            var combined = prefix + cleanNote;
            if (combined.Length > 2000)
                combined = combined[..2000];

            var followUp = new HealthRecord
            {
                StudentId = recordInfo.StudentId,
                RecordedById = actor,
                ExaminedOn = scope.Today,
                Notes = combined
            };
            db.HealthRecords.Add(followUp);
            await db.SaveChangesAsync(ct);
            followUpId = followUp.Id;

            scope.Audit(actor, "care.health_record.create", "HealthRecord",
                followUp.Id.ToString(CultureInfo.InvariantCulture), "FromAlertVerification", now);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new GrowthAlertVerificationResult(
            GrowthRecordId: growthRecordId,
            StudentId: recordInfo.StudentId,
            Indicator: indicator,
            ResolutionStatus: normalizedStatus,
            VerifiedById: actor,
            VerifiedAtUtc: now,
            FollowUpHealthRecordId: followUpId);
    }

    /// <summary>
    /// Tổng hợp thể lực phục vụ Dashboard BGH (Issue #16).
    /// Lọc theo khoảng thời gian/kỳ, lớp (classroomId) và khối tuổi (ageGroupId),
    /// trả về số liệu phân nhóm thể lực cùng nguồn dữ liệu và cờ tạm tính (IsProvisional).
    /// </summary>
    public async Task<HealthDashboardSummary> GetHealthDashboardSummaryAsync(
        long actor,
        DateOnly? from = null,
        DateOnly? to = null,
        long? classroomId = null,
        long? ageGroupId = null,
        CancellationToken ct = default)
    {
        await scope.RequireHealthOrManagement(actor, ct);

        var today = scope.Today;
        var periodTo = to ?? today;
        var periodFrom = from ?? new DateOnly(periodTo.Year, periodTo.Month, 1);
        if (periodFrom > periodTo)
            throw new CareFailure(400, "Ngày bắt đầu kỳ thống kê không được lớn hơn ngày kết thúc.");

        string? selectedClassroomName = null;
        string? selectedAgeGroupName = null;

        if (classroomId.HasValue)
        {
            var room = await db.Classrooms.AsNoTracking().SingleOrDefaultAsync(x => x.Id == classroomId.Value, ct)
                ?? throw new CareFailure(404, "Không tìm thấy lớp học được lọc.");
            selectedClassroomName = room.Name;
        }
        if (ageGroupId.HasValue)
        {
            var group = await db.AgeGroups.AsNoTracking().SingleOrDefaultAsync(x => x.Id == ageGroupId.Value, ct)
                ?? throw new CareFailure(404, "Không tìm thấy khối tuổi được lọc.");
            selectedAgeGroupName = group.Name;
        }

        var classroomsQuery = from c in db.Classrooms.AsNoTracking()
                              join ag in db.AgeGroups.AsNoTracking() on c.AgeGroupId equals ag.Id
                              select new
                              {
                                  c.Id,
                                  c.Code,
                                  c.Name,
                                  c.AgeGroupId,
                                  AgeGroupName = ag.Name
                              };
        if (classroomId.HasValue)
            classroomsQuery = classroomsQuery.Where(x => x.Id == classroomId.Value);
        if (ageGroupId.HasValue)
            classroomsQuery = classroomsQuery.Where(x => x.AgeGroupId == ageGroupId.Value);

        var classrooms = await classroomsQuery
            .OrderBy(x => x.Code)
            .ToListAsync(ct);

        var classroomIds = classrooms.Select(x => x.Id).ToList();

        var placements = classroomIds.Count == 0
            ? []
            : await db.StudentPlacements.AsNoTracking()
                .Where(p => classroomIds.Contains(p.ClassroomId)
                            && p.StartsOn <= periodTo
                            && (p.EndsOn == null || p.EndsOn >= periodFrom))
                .OrderByDescending(p => p.StartsOn)
                .ThenByDescending(p => p.Id)
                .Select(p => new { p.StudentId, p.ClassroomId, p.StartsOn })
                .ToListAsync(ct);

        // Deduplicate by StudentId (latest placement overlapping the period) so school totals never double-count transfers.
        var studentToClassroom = placements
            .GroupBy(x => x.StudentId)
            .ToDictionary(g => g.Key, g => g.First().ClassroomId);

        var studentIds = studentToClassroom.Keys.ToList();
        var totalEnrolled = studentIds.Count;

        var periodRecords = studentIds.Count == 0
            ? []
            : await db.GrowthRecords.AsNoTracking()
                .Where(gr => studentIds.Contains(gr.StudentId)
                             && gr.MeasuredOn >= periodFrom
                             && gr.MeasuredOn <= periodTo)
                .OrderByDescending(gr => gr.MeasuredOn)
                .ThenByDescending(gr => gr.Id)
                .Select(gr => new { gr.Id, gr.StudentId, gr.MeasuredOn })
                .ToListAsync(ct);

        var totalMeasurements = periodRecords.Count;
        var latestRecordByStudent = periodRecords
            .GroupBy(x => x.StudentId)
            .ToDictionary(g => g.Key, g => g.First());

        var latestRecordIds = latestRecordByStudent.Values.Select(x => x.Id).ToList();
        var latestAssessments = latestRecordIds.Count == 0
            ? []
            : await (from ga in db.GrowthAssessments.AsNoTracking()
                     join gRef in db.GrowthReferences.AsNoTracking() on ga.GrowthReferenceId equals gRef.Id
                     where latestRecordIds.Contains(ga.GrowthRecordId)
                     select new
                     {
                         ga.GrowthRecordId,
                         ga.Indicator,
                         gRef.Version,
                         ga.ZScore,
                         AlertCategory = ga.AlertCategory ?? AlertCategoryNormal
                     }).ToListAsync(ct);

        var assessmentsByRecord = latestAssessments
            .GroupBy(x => x.GrowthRecordId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var alertRows = latestAssessments.Where(x => IsAlertCategory(x.AlertCategory)).ToList();
        var alertKeys = alertRows.Select(x => AlertResourceKey(x.GrowthRecordId, x.Indicator)).Distinct().ToList();
        var verifications = await LoadLatestVerificationsAsync(alertKeys, latestRecordIds, ct);

        int normalCount = 0;
        int malnutritionCount = 0;
        int severeMalnutritionCount = 0;
        int overweightOrObeseCount = 0;
        int otherAlertCount = 0;
        int incompleteCount = 0;

        var classroomCounters = classrooms.ToDictionary(
            c => c.Id,
            _ => new ClassroomCounter());

        foreach (var (studentId, roomId) in studentToClassroom)
        {
            var counter = classroomCounters[roomId];
            counter.Enrolled++;

            if (!latestRecordByStudent.TryGetValue(studentId, out var latestRec))
                continue;

            counter.Measured++;
            if (!assessmentsByRecord.TryGetValue(latestRec.Id, out var items) || items.Count == 0)
            {
                incompleteCount++;
                counter.Incomplete++;
                continue;
            }

            var categories = items.Select(x => x.AlertCategory).ToList();
            var hasSevereMalnutrition = categories.Any(SevereMalnutritionCategories.Contains);
            var hasModerateMalnutrition = categories.Any(ModerateMalnutritionCategories.Contains);
            var hasOverweight = categories.Any(OverweightCategories.Contains);
            var hasAnyAlert = categories.Any(IsAlertCategory);

            if (hasSevereMalnutrition)
            {
                severeMalnutritionCount++;
                counter.Alerts++;
            }
            else if (hasModerateMalnutrition)
            {
                malnutritionCount++;
                counter.Alerts++;
            }
            else if (hasOverweight)
            {
                overweightOrObeseCount++;
                counter.Alerts++;
            }
            else if (hasAnyAlert)
            {
                otherAlertCount++;
                counter.Alerts++;
            }
            else
            {
                normalCount++;
                counter.Normal++;
            }

            foreach (var item in items.Where(x => IsAlertCategory(x.AlertCategory)))
            {
                if (!verifications.ContainsKey(AlertResourceKey(latestRec.Id, item.Indicator)))
                    counter.PendingAlerts++;
            }
        }

        var measuredCount = latestRecordByStudent.Count;
        var unmeasuredCount = totalEnrolled - measuredCount;
        var coveragePercent = totalEnrolled == 0
            ? 0m
            : Math.Round((decimal)measuredCount * 100m / totalEnrolled, 2, MidpointRounding.AwayFromZero);

        var byIndicator = Enum.GetValues<GrowthIndicator>()
            .Select(ind =>
            {
                var indRows = latestAssessments.Where(x => x.Indicator == ind).ToList();
                var categories = indRows
                    .GroupBy(x => x.AlertCategory, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new HealthCategoryCount(
                        AlertCategory: g.Key,
                        AlertLabel: DescribeAlertCategory(g.Key),
                        Count: g.Count()))
                    .OrderByDescending(x => x.Count)
                    .ThenBy(x => x.AlertCategory, StringComparer.Ordinal)
                    .ToList();
                return new HealthIndicatorBreakdown(
                    Indicator: ind,
                    IndicatorLabel: DescribeIndicator(ind),
                    TotalEvaluated: indRows.Count,
                    AlertCount: indRows.Count(x => IsAlertCategory(x.AlertCategory)),
                    Categories: categories);
            })
            .ToList();

        var byClassroom = classrooms.Select(c =>
        {
            var counter = classroomCounters[c.Id];
            return new ClassroomHealthSummaryItem(
                ClassroomId: c.Id,
                ClassroomCode: c.Code,
                ClassroomName: c.Name,
                AgeGroupId: c.AgeGroupId,
                AgeGroupName: c.AgeGroupName,
                EnrolledStudents: counter.Enrolled,
                MeasuredStudents: counter.Measured,
                NormalStudents: counter.Normal,
                AlertStudents: counter.Alerts,
                IncompleteStudents: counter.Incomplete,
                PendingVerificationAlerts: counter.PendingAlerts);
        }).ToList();

        var totalAlertAssessments = alertRows.Count;
        var verifiedAlertsCount = alertRows.Count(x => verifications.ContainsKey(AlertResourceKey(x.GrowthRecordId, x.Indicator)));
        var pendingVerificationAlertsCount = totalAlertAssessments - verifiedAlertsCount;

        var provisionalReasons = new List<string>();
        if (periodTo >= today)
            provisionalReasons.Add($"Kỳ thống kê đến ngày {periodTo:dd/MM/yyyy} chưa kết thúc.");
        if (unmeasuredCount > 0)
            provisionalReasons.Add($"Còn {unmeasuredCount}/{totalEnrolled} trẻ trong diện phân lớp chưa có lần đo tăng trưởng trong kỳ.");
        if (pendingVerificationAlertsCount > 0)
            provisionalReasons.Add($"Còn {pendingVerificationAlertsCount} cảnh báo tăng trưởng chưa được nhân viên y tế xác minh.");
        if (incompleteCount > 0)
            provisionalReasons.Add($"Có {incompleteCount} trẻ có lần đo thiếu dòng chuẩn WHO hoặc nằm ngoài khoảng trục tham chiếu.");

        var isProvisional = provisionalReasons.Count > 0;
        var referenceVersionsUsed = latestAssessments
            .Select(x => x.Version)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new HealthDashboardSummary(
            PeriodFrom: periodFrom,
            PeriodTo: periodTo,
            ClassroomId: classroomId,
            ClassroomName: selectedClassroomName,
            AgeGroupId: ageGroupId,
            AgeGroupName: selectedAgeGroupName,
            TotalEnrolledStudents: totalEnrolled,
            MeasuredStudentsCount: measuredCount,
            UnmeasuredStudentsCount: unmeasuredCount,
            MeasurementCoveragePercent: coveragePercent,
            TotalMeasurementsInPeriod: totalMeasurements,
            OverallDistribution: new HealthDashboardOverallDistribution(
                NormalCount: normalCount,
                MalnutritionCount: malnutritionCount,
                SevereMalnutritionCount: severeMalnutritionCount,
                OverweightOrObeseCount: overweightOrObeseCount,
                OtherAlertCount: otherAlertCount,
                IncompleteAssessmentCount: incompleteCount),
            ByIndicator: byIndicator,
            ByClassroom: byClassroom,
            TotalAlertAssessments: totalAlertAssessments,
            VerifiedAlertsCount: verifiedAlertsCount,
            PendingVerificationAlertsCount: pendingVerificationAlertsCount,
            IsProvisional: isProvisional,
            DataStatus: isProvisional ? "Provisional" : "Finalized",
            DataStatusLabel: isProvisional ? "Tạm tính" : "Đã đầy đủ & xác minh",
            DataStatusReasons: provisionalReasons,
            DataSources: ["student_placements", "growth_records", "growth_assessments", "growth_references", "audit_events"],
            ReferenceVersionsUsed: referenceVersionsUsed,
            GeneratedAtUtc: scope.UtcNow);
    }

    /// <summary>
    /// Tính tuổi chính xác theo lịch (số ngày, số tháng tròn hoàn tất và số ngày lẻ sau mốc tháng tròn).
    /// Mốc 60–61 tháng:
    /// - Đúng 60 tháng 0 ngày -> CompletedMonths = 60 -> WHO-2006.
    /// - 60 tháng 29 ngày -> CompletedMonths = 60 -> vẫn thuộc WHO-2006.
    /// - Đúng 61 tháng 0 ngày -> CompletedMonths = 61 -> chuyển sang WHO-2007.
    /// </summary>
    public static AgeAtMeasurement CalculateAge(DateOnly dateOfBirth, DateOnly measuredOn)
    {
        if (measuredOn < dateOfBirth)
            throw new CareFailure(400, "Ngày đo không được sớm hơn ngày sinh của trẻ.");

        var ageInDays = measuredOn.DayNumber - dateOfBirth.DayNumber;
        var completedMonths = (measuredOn.Year - dateOfBirth.Year) * 12 + (measuredOn.Month - dateOfBirth.Month);
        if (dateOfBirth.AddMonths(completedMonths) > measuredOn)
            completedMonths--;
        var anchor = dateOfBirth.AddMonths(completedMonths);
        var remainingDays = measuredOn.DayNumber - anchor.DayNumber;
        return new AgeAtMeasurement(ageInDays, completedMonths, remainingDays);
    }

    /// <summary>
    /// Tính Z-score theo công thức LMS chuẩn WHO:
    /// Z = ((X / M)^L - 1) / (L * S), hoặc ln(X / M) / S khi |L| ≈ 0.
    /// Áp dụng hiệu chỉnh đuôi WHO khi |Z| > 3 đối với các chỉ số có phân phối lệch (L != 1).
    /// </summary>
    public static decimal CalculateWhoZScore(decimal measurement, decimal lParam, decimal mParam, decimal sParam)
    {
        var x = (double)measurement;
        var l = (double)lParam;
        var m = (double)mParam;
        var s = (double)sParam;

        if (x <= 0 || m <= 0 || s <= 0)
            throw new CareFailure(400, "Tham số đo hoặc tham chiếu LMS không hợp lệ.");

        double z;
        if (Math.Abs(l) < 1e-9)
        {
            z = Math.Log(x / m) / s;
        }
        else
        {
            z = (Math.Pow(x / m, l) - 1.0) / (l * s);
        }

        // WHO restricted tail adjustment for skewed indicators (L != 1) when |Z| > 3
        if (Math.Abs(l - 1.0) > 1e-9 && Math.Abs(z) > 3.0)
        {
            if (z > 3.0)
            {
                var sd3Pos = SdValue(l, m, s, 3.0);
                var sd2Pos = SdValue(l, m, s, 2.0);
                var sd23Pos = sd3Pos - sd2Pos;
                if (sd23Pos > 0)
                    z = 3.0 + (x - sd3Pos) / sd23Pos;
            }
            else
            {
                var sd3Neg = SdValue(l, m, s, -3.0);
                var sd2Neg = SdValue(l, m, s, -2.0);
                var sd23Neg = sd2Neg - sd3Neg;
                if (sd23Neg > 0)
                    z = -3.0 + (x - sd3Neg) / sd23Neg;
            }
        }

        z = Math.Clamp(z, -999.9999, 999.9999);
        return Math.Round((decimal)z, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Tính giá trị đường cong tham chiếu WHO tương ứng mức Z (ví dụ -3, -2, 0, +2, +3 SD) từ bộ tham số LMS.
    /// </summary>
    public static decimal CalculateWhoSdValue(decimal lParam, decimal mParam, decimal sParam, decimal z)
    {
        var value = SdValue((double)lParam, (double)mParam, (double)sParam, (double)z);
        if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
            return Math.Round(mParam, 3, MidpointRounding.AwayFromZero);
        return Math.Round((decimal)value, 3, MidpointRounding.AwayFromZero);
    }

    public static string ClassifyAlertCategory(GrowthIndicator indicator, decimal zScore) => indicator switch
    {
        GrowthIndicator.WeightForAge => zScore switch
        {
            < -3m => "SevereUnderweight",
            < -2m => "Underweight",
            > 2m => "HighWeightForAge",
            _ => AlertCategoryNormal
        },
        GrowthIndicator.HeightForAge => zScore switch
        {
            < -3m => "SevereStunting",
            < -2m => "Stunting",
            > 3m => "VeryTall",
            _ => AlertCategoryNormal
        },
        GrowthIndicator.WeightForHeight => zScore switch
        {
            < -3m => "SevereWasting",
            < -2m => "Wasting",
            > 3m => "Obesity",
            > 2m => "Overweight",
            > 1m => "RiskOfOverweight",
            _ => AlertCategoryNormal
        },
        GrowthIndicator.BodyMassIndexForAge => zScore switch
        {
            < -3m => "SevereThinness",
            < -2m => "Thinness",
            > 2m => "Obesity",
            > 1m => "Overweight",
            _ => AlertCategoryNormal
        },
        _ => AlertCategoryNormal
    };

    public static bool IsAlertCategory(string? category) =>
        !string.IsNullOrWhiteSpace(category)
        && !string.Equals(category, AlertCategoryNormal, StringComparison.OrdinalIgnoreCase);

    public static string DescribeAlertCategory(string? category) => category switch
    {
        "SevereUnderweight" => "Suy dinh dưỡng thể nhẹ cân nặng",
        "Underweight" => "Nhẹ cân",
        "HighWeightForAge" => "Cân nặng cao theo tuổi",
        "SevereStunting" => "Thấp còi nặng",
        "Stunting" => "Thấp còi",
        "VeryTall" => "Chiều cao rất cao",
        "SevereWasting" => "Gầy còm nặng",
        "Wasting" => "Gầy còm",
        "RiskOfOverweight" => "Nguy cơ thừa cân",
        "Overweight" => "Thừa cân",
        "Obesity" => "Béo phì",
        "SevereThinness" => "Gầy còm nặng theo BMI",
        "Thinness" => "Gầy còm theo BMI",
        _ => "Bình thường"
    };

    public static string DescribeIndicator(GrowthIndicator indicator) => indicator switch
    {
        GrowthIndicator.WeightForAge => "Cân nặng theo tuổi (WFA)",
        GrowthIndicator.HeightForAge => "Chiều cao theo tuổi (HFA)",
        GrowthIndicator.WeightForHeight => "Cân nặng theo chiều cao (WFH)",
        GrowthIndicator.BodyMassIndexForAge => "BMI theo tuổi (BMI-for-age)",
        _ => indicator.ToString()
    };

    public static string DescribeStatureMethod(StatureMethod method) => method switch
    {
        StatureMethod.RecumbentLength => "Đo chiều dài nằm (RecumbentLength)",
        StatureMethod.StandingHeight => "Đo chiều cao đứng (StandingHeight)",
        _ => method.ToString()
    };

    public static string DescribeVerificationOutcome(string outcome) => outcome switch
    {
        VerificationOutcomeVerified => "Đã xác minh & theo dõi",
        VerificationOutcomeResolved => "Đã xử lý",
        VerificationOutcomeFalsePositive => "Không phải bất thường (đo/nhập lại)",
        _ => outcome
    };

    private async Task<GrowthEvaluationResult> EvaluateAndPersistAssessmentsAsync(
        long actor, Student student, GrowthRecord record, bool isUpdate, DateTime now, CancellationToken ct)
    {
        var age = CalculateAge(student.DateOfBirth, record.MeasuredOn);
        var standardizedStatureCm = StandardizeStatureCm(record.StatureCm, record.StatureMethod, age.CompletedMonths);
        var conversionNote = DescribeStatureConversion(record.StatureCm, standardizedStatureCm, record.StatureMethod, age.CompletedMonths);
        var heightMeters = standardizedStatureCm / 100m;
        var bmi = Math.Round(record.WeightKg / (heightMeters * heightMeters), 4, MidpointRounding.AwayFromZero);

        var useWho2007 = age.CompletedMonths >= WhoGrowthReferenceCatalog.Who2007MinMonth;
        var referenceVersion = WhoGrowthReferenceCatalog.SelectVersionForCompletedMonths(age.CompletedMonths);
        var transitionNote = DescribeTransitionNote(age.CompletedMonths, referenceVersion);

        var assessments = new List<GrowthAssessmentDetail>(3);
        var skipped = new List<GrowthIndicatorNote>(3);
        var targets = BuildIndicatorTargets(age, record.WeightKg, standardizedStatureCm, bmi, useWho2007, skipped);

        var verificationRecipients = await CollectHealthVerificationRecipients(ct);
        List<long>? alertRecipients = null;
        var eventSuffix = isUpdate ? $":u{now.Ticks}" : string.Empty;

        foreach (var target in targets)
        {
            var resourceKey = AlertResourceKey(record.Id, target.Indicator);
            var targetVersion = WhoGrowthReferenceCatalog.SelectVersionForIndicator(age.CompletedMonths, target.Indicator);

            // Special case (b): measurement axis is outside the valid WHO reference catalog bounds.
            if (!WhoGrowthReferenceCatalog.IsWithinAxisBounds(
                    targetVersion, target.Indicator, target.Axis, target.AxisValue, out var bounds))
            {
                var outOfRangeReason = BuildOutOfRangeReason(
                    targetVersion, target.Indicator, target.Axis, target.AxisValue, standardizedStatureCm, bounds);
                skipped.Add(new GrowthIndicatorNote(target.Indicator, StatusOutOfReferenceRange, outOfRangeReason));

                scope.Audit(actor, AuditActionGrowthOutOfRange, AuditResourceGrowthAssessment,
                    resourceKey, StatusOutOfReferenceRange, now);
                await scope.NotifyAsync(
                    verificationRecipients,
                    $"health-out-of-range:{student.Id}:{record.Id}:{target.Indicator}{eventSuffix}",
                    $"Số đo ngoài khoảng chuẩn WHO · {student.FullName}",
                    outOfRangeReason,
                    CareScope.HealthPageUrl,
                    now, ct);
                continue;
            }

            var reference = await db.GrowthReferences.AsNoTracking()
                .SingleOrDefaultAsync(x =>
                    x.Version == targetVersion
                    && x.Sex == student.Sex
                    && x.Indicator == target.Indicator
                    && x.Axis == target.Axis
                    && x.AxisValue == target.AxisValue, ct);

            // Special case (c): valid WHO axis value, but the row is missing from growth_references table.
            if (reference is null)
            {
                var missingReason =
                    $"Thiếu dữ liệu chuẩn {targetVersion} trong bảng growth_references cho chỉ số {DescribeIndicator(target.Indicator)} " +
                    $"(giới tính {student.Sex}, trục {target.Axis}={target.AxisValue}). Cần nhân viên y tế kiểm tra nguồn WHO và xác minh.";
                skipped.Add(new GrowthIndicatorNote(target.Indicator, StatusMissingReference, missingReason));

                scope.Audit(actor, AuditActionGrowthMissingRef, AuditResourceGrowthAssessment,
                    resourceKey, StatusMissingReference, now);
                await scope.NotifyAsync(
                    verificationRecipients,
                    $"health-missing-ref:{student.Id}:{record.Id}:{target.Indicator}{eventSuffix}",
                    $"Thiếu dòng tham chiếu WHO · {student.FullName}",
                    missingReason,
                    CareScope.HealthPageUrl,
                    now, ct);
                continue;
            }

            var zScore = CalculateWhoZScore(target.Measurement, reference.L, reference.M, reference.S);
            var category = ClassifyAlertCategory(target.Indicator, zScore);
            var isAlert = IsAlertCategory(category);
            var label = DescribeAlertCategory(category);

            db.GrowthAssessments.Add(new GrowthAssessment
            {
                GrowthRecordId = record.Id,
                Indicator = target.Indicator,
                GrowthReferenceId = reference.Id,
                ZScore = zScore,
                AlertCategory = category
            });

            assessments.Add(new GrowthAssessmentDetail(
                target.Indicator,
                reference.Id,
                reference.Version,
                reference.Axis,
                reference.AxisValue,
                zScore,
                category,
                label,
                isAlert));

            if (isAlert)
            {
                alertRecipients ??= await CollectHealthAlertRecipients(student.Id, scope.Today, ct);
                await scope.NotifyAsync(
                    alertRecipients,
                    $"health-alert:{student.Id}:{record.Id}:{target.Indicator}{eventSuffix}",
                    $"Cảnh báo tăng trưởng ({label}) · {student.FullName}",
                    $"Ngày đo {record.MeasuredOn:dd/MM/yyyy} ({age.CompletedMonths} tháng {age.RemainingDays} ngày) · " +
                    $"{DescribeIndicator(target.Indicator)}: Z = {zScore.ToString("0.00", CultureInfo.InvariantCulture)} ({reference.Version}). " +
                    "Nhân viên y tế cần xác minh và theo dõi.",
                    CareScope.HealthPageUrl,
                    now, ct);
            }
        }

        var hasAlerts = assessments.Any(x => x.IsAlert);
        var hasOutOfRange = skipped.Any(x => x.Status == StatusOutOfReferenceRange);
        var hasMissing = skipped.Any(x => x.Status == StatusMissingReference);
        var outcome = (hasAlerts, hasOutOfRange, hasMissing) switch
        {
            (true, true, _) or (true, _, true) => "AlertsAndRefIssues",
            (true, false, false) => "SucceededWithAlerts",
            (false, true, true) => "OutOfRangeAndMissingRef",
            (false, true, false) => "SucceededOutOfRange",
            (false, false, true) => "SucceededMissingRef",
            _ => "Succeeded"
        };
        scope.Audit(actor, isUpdate ? AuditActionGrowthUpdate : AuditActionGrowthRecord, "GrowthRecord",
            record.Id.ToString(CultureInfo.InvariantCulture), outcome, now);

        return new GrowthEvaluationResult(
            GrowthRecordId: record.Id,
            StudentId: student.Id,
            MeasuredOn: record.MeasuredOn,
            WeightKg: record.WeightKg,
            StatureCm: record.StatureCm,
            StandardizedStatureCm: standardizedStatureCm,
            StatureMethod: record.StatureMethod,
            StatureConversionNote: conversionNote,
            Bmi: bmi,
            Age: age,
            ReferenceVersion: referenceVersion,
            TransitionNote: transitionNote,
            Assessments: assessments,
            SkippedIndicators: skipped);
    }

    private static List<(GrowthIndicator Indicator, GrowthReferenceAxis Axis, int AxisValue, decimal Measurement)> BuildIndicatorTargets(
        AgeAtMeasurement age, decimal weightKg, decimal standardizedStatureCm, decimal bmi, bool useWho2007,
        List<GrowthIndicatorNote> skipped)
    {
        var targets = new List<(GrowthIndicator Indicator, GrowthReferenceAxis Axis, int AxisValue, decimal Measurement)>(3);
        if (!useWho2007)
        {
            var statureMm = RoundToStep(
                (int)Math.Round(standardizedStatureCm * 10m, MidpointRounding.AwayFromZero),
                WhoGrowthReferenceCatalog.WfhStepMm);
            targets.Add((GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, age.CompletedMonths, weightKg));
            targets.Add((GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, age.CompletedMonths, standardizedStatureCm));
            targets.Add((GrowthIndicator.WeightForHeight, GrowthReferenceAxis.StatureInMillimeters, statureMm, weightKg));
        }
        else
        {
            targets.Add((GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, age.CompletedMonths, weightKg));
            targets.Add((GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, age.CompletedMonths, standardizedStatureCm));
            targets.Add((GrowthIndicator.BodyMassIndexForAge, GrowthReferenceAxis.AgeInMonths, age.CompletedMonths, bmi));

            skipped.Add(new GrowthIndicatorNote(
                GrowthIndicator.WeightForHeight,
                StatusNotApplicable,
                "Chỉ số Cân nặng/Chiều cao (WFH) không áp dụng từ 61 tháng tuổi trở lên theo chuẩn WHO-2007; hệ thống chuyển sang sử dụng BMI theo tuổi (BMI-for-age)."));
        }

        return targets;
    }

    private static List<GrowthIndicatorNote> ReconstructSkippedIndicators(
        ChildSex sex, AgeAtMeasurement age, decimal standardizedStatureCm, decimal weightKg, decimal bmi,
        IReadOnlyList<GrowthAssessmentDetail> assessments)
    {
        var evaluated = assessments.Select(x => x.Indicator).ToHashSet();
        var useWho2007 = age.CompletedMonths >= WhoGrowthReferenceCatalog.Who2007MinMonth;
        var referenceVersion = WhoGrowthReferenceCatalog.SelectVersionForCompletedMonths(age.CompletedMonths);
        var skipped = new List<GrowthIndicatorNote>();
        var targets = BuildIndicatorTargets(age, weightKg, standardizedStatureCm, bmi, useWho2007, skipped);

        foreach (var target in targets)
        {
            if (evaluated.Contains(target.Indicator))
                continue;

            var targetVersion = WhoGrowthReferenceCatalog.SelectVersionForIndicator(age.CompletedMonths, target.Indicator);
            if (!WhoGrowthReferenceCatalog.IsWithinAxisBounds(
                    targetVersion, target.Indicator, target.Axis, target.AxisValue, out var bounds))
            {
                skipped.Add(new GrowthIndicatorNote(
                    target.Indicator,
                    StatusOutOfReferenceRange,
                    BuildOutOfRangeReason(targetVersion, target.Indicator, target.Axis, target.AxisValue, standardizedStatureCm, bounds)));
            }
            else
            {
                skipped.Add(new GrowthIndicatorNote(
                    target.Indicator,
                    StatusMissingReference,
                    $"Thiếu dòng tham chiếu {targetVersion} cho chỉ số {DescribeIndicator(target.Indicator)} (giới tính {sex}, trục {target.Axis}={target.AxisValue}). Cần nhân viên y tế xác minh."));
            }
        }

        return skipped;
    }

    private async Task<Dictionary<long, List<GrowthAssessmentDetail>>> LoadAssessmentsByRecordAsync(
        IReadOnlyList<long> growthIds, CancellationToken ct)
    {
        if (growthIds.Count == 0)
            return new Dictionary<long, List<GrowthAssessmentDetail>>();

        var rows = await (from ga in db.GrowthAssessments.AsNoTracking()
                          join gRef in db.GrowthReferences.AsNoTracking() on ga.GrowthReferenceId equals gRef.Id
                          where growthIds.Contains(ga.GrowthRecordId)
                          select new
                          {
                              ga.GrowthRecordId,
                              ga.Indicator,
                              ga.GrowthReferenceId,
                              gRef.Version,
                              gRef.Axis,
                              gRef.AxisValue,
                              ga.ZScore,
                              ga.AlertCategory
                          }).ToListAsync(ct);

        return rows
            .GroupBy(x => x.GrowthRecordId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x =>
                {
                    var cat = x.AlertCategory ?? AlertCategoryNormal;
                    return new GrowthAssessmentDetail(
                        x.Indicator,
                        x.GrowthReferenceId,
                        x.Version,
                        x.Axis,
                        x.AxisValue,
                        x.ZScore,
                        cat,
                        DescribeAlertCategory(cat),
                        IsAlertCategory(cat));
                }).ToList());
    }

    private async Task<Dictionary<string, VerificationRecord>> LoadLatestVerificationsAsync(
        IReadOnlyList<string> resourceKeys, IReadOnlyList<long> growthRecordIds, CancellationToken ct)
    {
        if (resourceKeys.Count == 0)
            return new Dictionary<string, VerificationRecord>(StringComparer.OrdinalIgnoreCase);

        var verifyEvents = await (from ev in db.AuditEvents.AsNoTracking()
                                  join user in db.Users.AsNoTracking() on ev.ActorUserId equals user.Id into users
                                  from actor in users.DefaultIfEmpty()
                                  where ev.ResourceType == AuditResourceGrowthAssessment
                                        && ev.Action == AuditActionGrowthAlertVerify
                                        && resourceKeys.Contains(ev.ResourceKey)
                                  orderby ev.OccurredAtUtc descending, ev.Id descending
                                  select new
                                  {
                                      ev.ResourceKey,
                                      ev.Outcome,
                                      ev.OccurredAtUtc,
                                      ActorName = actor != null ? actor.DisplayName : "Nhân viên y tế"
                                  }).ToListAsync(ct);

        // Find latest update timestamp per GrowthRecord so editing a measurement invalidates earlier verifications.
        var recordKeyStrings = growthRecordIds
            .Distinct()
            .Select(id => id.ToString(CultureInfo.InvariantCulture))
            .ToList();

        var latestEditByRecord = recordKeyStrings.Count == 0
            ? new Dictionary<long, DateTime>()
            : (await db.AuditEvents.AsNoTracking()
                .Where(x => x.ResourceType == "GrowthRecord"
                            && x.Action == AuditActionGrowthUpdate
                            && recordKeyStrings.Contains(x.ResourceKey))
                .GroupBy(x => x.ResourceKey)
                .Select(g => new { Key = g.Key, LastUpdatedAtUtc = g.Max(x => x.OccurredAtUtc) })
                .ToListAsync(ct))
                .Where(x => long.TryParse(x.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                .ToDictionary(
                    x => long.Parse(x.Key, CultureInfo.InvariantCulture),
                    x => x.LastUpdatedAtUtc);

        var map = new Dictionary<string, VerificationRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var ev in verifyEvents)
        {
            if (map.ContainsKey(ev.ResourceKey))
                continue;
            if (TryParseAlertResourceKey(ev.ResourceKey, out var recId, out _)
                && latestEditByRecord.TryGetValue(recId, out var updatedAt)
                && ev.OccurredAtUtc < updatedAt)
            {
                continue;
            }
            map[ev.ResourceKey] = new VerificationRecord(ev.Outcome, ev.ActorName, ev.OccurredAtUtc);
        }

        return map;
    }

    private async Task<Dictionary<long, StudentClassroomInfo>> LoadCurrentStudentClassroomMapAsync(
        DateOnly day, CancellationToken ct)
    {
        var rows = await (from p in scope.Placements(day)
                          join c in db.Classrooms.AsNoTracking() on p.ClassroomId equals c.Id
                          join ag in db.AgeGroups.AsNoTracking() on c.AgeGroupId equals ag.Id
                          orderby p.StartsOn descending, p.Id descending
                          select new
                          {
                              p.StudentId,
                              ClassroomId = c.Id,
                              ClassroomName = c.Name,
                              AgeGroupId = ag.Id,
                              AgeGroupName = ag.Name
                          }).ToListAsync(ct);

        var map = new Dictionary<long, StudentClassroomInfo>();
        foreach (var row in rows)
        {
            map.TryAdd(row.StudentId, new StudentClassroomInfo(
                row.ClassroomId, row.ClassroomName, row.AgeGroupId, row.AgeGroupName));
        }

        return map;
    }

    private async Task<List<long>> CollectHealthVerificationRecipients(CancellationToken ct)
    {
        var healthStaff = await scope.UsersInRole(scope.HealthRole, ct);
        if (healthStaff.Count > 0)
            return healthStaff;
        return await scope.UsersInRole(scope.ManagementRole, ct);
    }

    private async Task<List<long>> CollectHealthAlertRecipients(long studentId, DateOnly day, CancellationToken ct)
    {
        var healthStaff = await scope.UsersInRole(scope.HealthRole, ct);
        var teachers = await scope.CurrentTeachersOfStudent(studentId, day, ct);
        var guardians = await scope.GuardiansOfStudent(studentId, ct);
        return healthStaff.Concat(teachers).Concat(guardians).Distinct().ToList();
    }

    private static void ValidateGrowthInputs(decimal weightKg, decimal statureCm, StatureMethod statureMethod)
    {
        if (weightKg <= 0m || weightKg > MaxReasonableWeightKg)
            throw new CareFailure(400, $"Cân nặng phải lớn hơn 0 và không vượt quá {MaxReasonableWeightKg} kg.");
        if (statureCm <= 0m || statureCm > MaxReasonableStatureCm)
            throw new CareFailure(400, $"Chiều cao/chiều dài phải lớn hơn 0 và không vượt quá {MaxReasonableStatureCm} cm.");
        if (!Enum.IsDefined(statureMethod))
            throw new CareFailure(400, "Phương pháp đo chiều cao/chiều dài không hợp lệ.");
    }

    private static string NormalizeVerificationOutcome(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return VerificationOutcomeVerified;
        if (!ValidVerificationOutcomes.Contains(trimmed))
            throw new CareFailure(400, "Trạng thái xác minh chỉ chấp nhận: Verified, Resolved hoặc FalsePositive.");

        if (string.Equals(trimmed, VerificationOutcomeResolved, StringComparison.OrdinalIgnoreCase))
            return VerificationOutcomeResolved;
        if (string.Equals(trimmed, VerificationOutcomeFalsePositive, StringComparison.OrdinalIgnoreCase))
            return VerificationOutcomeFalsePositive;
        return VerificationOutcomeVerified;
    }

    private static string AlertResourceKey(long growthRecordId, GrowthIndicator indicator) =>
        $"{growthRecordId.ToString(CultureInfo.InvariantCulture)}:{indicator}";

    private static bool TryParseAlertResourceKey(string resourceKey, out long growthRecordId, out GrowthIndicator indicator)
    {
        growthRecordId = 0;
        indicator = default;
        var sep = resourceKey.IndexOf(':');
        if (sep <= 0 || sep >= resourceKey.Length - 1)
            return false;
        return long.TryParse(resourceKey.AsSpan(0, sep), NumberStyles.Integer, CultureInfo.InvariantCulture, out growthRecordId)
               && Enum.TryParse(resourceKey.AsSpan(sep + 1), ignoreCase: true, out indicator)
               && Enum.IsDefined(indicator);
    }

    private static decimal ToAxisDisplayValue(GrowthReferenceAxis axis, int axisValue) =>
        axis == GrowthReferenceAxis.StatureInMillimeters
            ? Math.Round(axisValue / 10m, 1, MidpointRounding.AwayFromZero)
            : axisValue;

    private static decimal StandardizeStatureCm(decimal statureCm, StatureMethod method, int completedMonths)
    {
        // WHO 2006 standard: < 24 months uses recumbent length; >= 24 months uses standing height (±0.7 cm conversion).
        var adjusted = completedMonths < 24 && method == StatureMethod.StandingHeight
            ? statureCm + StatureMethodAdjustmentCm
            : completedMonths >= 24 && method == StatureMethod.RecumbentLength
                ? statureCm - StatureMethodAdjustmentCm
                : statureCm;
        return adjusted > 0m ? Math.Round(adjusted, 2, MidpointRounding.AwayFromZero) : statureCm;
    }

    private static string? DescribeStatureConversion(
        decimal rawStatureCm, decimal standardizedStatureCm, StatureMethod method, int completedMonths)
    {
        if (completedMonths < 24 && method == StatureMethod.StandingHeight)
            return $"Trẻ dưới 24 tháng đo đứng ({rawStatureCm:0.##} cm): đã cộng +{StatureMethodAdjustmentCm:0.0} cm sang chiều dài nằm chuẩn WHO ({standardizedStatureCm:0.##} cm).";
        if (completedMonths >= 24 && method == StatureMethod.RecumbentLength)
            return $"Trẻ từ 24 tháng đo nằm ({rawStatureCm:0.##} cm): đã trừ -{StatureMethodAdjustmentCm:0.0} cm sang chiều cao đứng chuẩn WHO ({standardizedStatureCm:0.##} cm).";
        return null;
    }

    private static string DescribeTransitionNote(int completedMonths, string referenceVersion) =>
        completedMonths switch
        {
            <= 59 => $"Áp dụng bộ chuẩn {referenceVersion} (0–60 tháng): đánh giá WFA, HFA và WFH.",
            60 => $"Mốc chuyển tiếp 60 tháng: vẫn áp dụng {referenceVersion} (WFA, HFA, WFH); từ đúng 61 tháng tuổi hệ thống tự chuyển sang {WhoGrowthReferenceCatalog.Who2007Version} và thay WFH bằng BMI theo tuổi.",
            61 => $"Mốc chuyển tiếp 61 tháng: đã chuyển sang {referenceVersion} (WFA, HFA và BMI theo tuổi thay thế WFH).",
            _ => $"Áp dụng bộ chuẩn {referenceVersion} (từ 61 tháng): đánh giá WFA, HFA và BMI theo tuổi (WFH không áp dụng)."
        };

    private static string BuildOutOfRangeReason(
        string referenceVersion, GrowthIndicator indicator, GrowthReferenceAxis axis, int axisValue,
        decimal standardizedStatureCm, WhoAxisBounds? bounds)
    {
        var rangeText = bounds?.DisplayRange ?? "phạm vi chuẩn WHO";
        if (axis == GrowthReferenceAxis.StatureInMillimeters)
        {
            return $"Chiều cao/chiều dài chuẩn hóa {standardizedStatureCm:0.##} cm (làm tròn {axisValue / 10m:0.0} cm) nằm ngoài khoảng trục tham chiếu {referenceVersion} " +
                   $"cho {DescribeIndicator(indicator)} ({rangeText}). Không tự tính Z-score; cần nhân viên y tế xác minh.";
        }

        return $"Tuổi tại ngày đo ({axisValue} tháng) nằm ngoài khoảng trục tham chiếu {referenceVersion} " +
               $"cho {DescribeIndicator(indicator)} ({rangeText}). Không tự tính Z-score; cần nhân viên y tế xác minh.";
    }

    private static string BuildSeriesReferenceNote(
        string seriesKey, GrowthIndicator indicator, IReadOnlyList<string> referenceSources, bool hasCurveData)
    {
        var baseNote = (seriesKey, indicator) switch
        {
            (_, GrowthIndicator.WeightForAge) =>
                "Nguồn chuẩn: WHO-2006 (0–60 tháng) nối tiếp WHO-2007 (từ 61 tháng) theo tuổi tròn (tháng).",
            (_, GrowthIndicator.HeightForAge) =>
                "Nguồn chuẩn: WHO-2006 (0–23 tháng chiều dài nằm, 24–60 tháng chiều cao đứng, quy đổi ±0.7 cm khi khác phương pháp) nối tiếp WHO-2007 (từ 61 tháng).",
            (SeriesKeyWeightForLength, GrowthIndicator.WeightForHeight) =>
                "Nguồn chuẩn: WHO-2006-WFL (0–23 tháng, chiều dài nằm chuẩn hóa 45.0–110.0 cm). Biểu đồ này chỉ hiển thị các lần đo < 24 tháng được chấm theo chuẩn WFL.",
            (SeriesKeyWeightForHeight, GrowthIndicator.WeightForHeight) =>
                "Nguồn chuẩn: WHO-2006 WFH (24–60 tháng, chiều cao đứng chuẩn hóa 65.0–120.0 cm). Biểu đồ này chỉ hiển thị các lần đo 24–60 tháng được chấm theo chuẩn WFH; từ 61 tháng chuyển sang BMI theo tuổi (WHO-2007).",
            (_, GrowthIndicator.BodyMassIndexForAge) =>
                "Nguồn chuẩn: WHO-2007 (áp dụng từ 61 tháng trở lên, thay thế WFH khi chuyển tiếp qua mốc 60–61 tháng).",
            _ => string.Empty
        };

        if (!hasCurveData)
            return baseNote + " Lưu ý: Bảng growth_references chưa có dữ liệu đường cong tham chiếu cho chỉ số này (cần nạp seed WHO).";

        return referenceSources.Count > 0
            ? $"{baseNote} Phiên bản đã nạp: {string.Join(", ", referenceSources)}."
            : baseNote;
    }

    private static int RoundToStep(int value, int step) =>
        (int)Math.Round(value / (double)step, MidpointRounding.AwayFromZero) * step;

    private static double SdValue(double l, double m, double s, double k)
    {
        if (Math.Abs(l) < 1e-9)
            return m * Math.Exp(s * k);
        var factor = 1.0 + l * s * k;
        return factor > 0 ? m * Math.Pow(factor, 1.0 / l) : double.NaN;
    }

    private static void ValidateClinicalDate(DateOnly date, DateOnly dateOfBirth, DateOnly today, string label)
    {
        if (date < dateOfBirth)
            throw new CareFailure(400, $"{label} không được sớm hơn ngày sinh của trẻ.");
        if (date > today)
            throw new CareFailure(400, $"{label} không được nằm ở tương lai.");
    }

    private sealed record VerificationRecord(string Outcome, string ActorName, DateTime OccurredAtUtc);

    private sealed record StudentClassroomInfo(long ClassroomId, string ClassroomName, long AgeGroupId, string AgeGroupName);

    private sealed class ClassroomCounter
    {
        public int Enrolled;
        public int Measured;
        public int Normal;
        public int Alerts;
        public int Incomplete;
        public int PendingAlerts;
    }
}
