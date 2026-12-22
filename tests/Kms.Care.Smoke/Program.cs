using Kms.Web.Care;
using Kms.Web.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Kms")
    ?? throw new InvalidOperationException("Configure ConnectionStrings__Kms for a disposable test database.");
var options = new DbContextOptionsBuilder<KmsDbContext>().UseMySQL(connection).Options;
await using var db = new KmsDbContext(options);
if (!db.Database.GetDbConnection().Database.EndsWith("_ci", StringComparison.Ordinal))
    throw new InvalidOperationException("This smoke test requires a disposable database ending in _ci.");

var day = new DateOnly(2026, 12, 20);
var clock = new TestClock(CareScope.UtcAt(day, new TimeOnly(9, 0)));
var config = new ConfigurationBuilder().Build();
var scope = new CareScope(db, clock, config);
var seeder = new WhoGrowthSeeder(db);
var health = new HealthService(db, scope);

// 1. Seed verbatim official WHO-2006, WHO-2006-WFL & WHO-2007 references idempotently
var firstSeed = await seeder.SeedAsync();
Check(firstSeed.TotalCatalogCount == 1088, $"Expected 1088 official WHO reference rows in catalog, got {firstSeed.TotalCatalogCount}.");
Check(firstSeed.InsertedCount + firstSeed.ExistingCount == 1088, "WHO seed counts should sum to catalog size.");
var secondSeed = await seeder.SeedAsync();
Check(secondSeed.InsertedCount == 0 && secondSeed.UpdatedCount == 0 && secondSeed.ExistingCount == 1088,
    $"WHO seed must be idempotent; second run inserted={secondSeed.InsertedCount}, updated={secondSeed.UpdatedCount}.");

// 1b. Independent verification against official WHO published LMS & Z-score tables (24m, 60-61m, WFL/WFH)
async Task VerifyOfficialWhoRow(
    string version, ChildSex sex, GrowthIndicator ind, GrowthReferenceAxis axis, int axisVal,
    decimal expL, decimal expM, decimal expS,
    decimal expSd3Neg, decimal expSd2Neg, decimal expSd0, decimal expSd2Pos, decimal expSd3Pos, decimal sdTolerance)
{
    var row = await db.GrowthReferences.AsNoTracking().SingleAsync(x =>
        x.Version == version && x.Sex == sex && x.Indicator == ind && x.Axis == axis && x.AxisValue == axisVal);
    Check(row.L == expL && row.M == expM && row.S == expS,
        $"Official WHO LMS mismatch for {version}/{sex}/{ind}/{axisVal}: expected ({expL}, {expM}, {expS}), got ({row.L}, {row.M}, {row.S}).");

    void CheckSd(decimal z, decimal published)
    {
        var computed = HealthService.CalculateWhoSdValue(row.L, row.M, row.S, z);
        Check(Math.Abs(computed - published) <= sdTolerance,
            $"WHO SD mismatch for {version}/{sex}/{ind}/{axisVal} at Z={z}: published={published}, computed={computed}.");
    }
    CheckSd(-3m, expSd3Neg);
    CheckSd(-2m, expSd2Neg);
    CheckSd(0m, expSd0);
    CheckSd(2m, expSd2Pos);
    CheckSd(3m, expSd3Pos);
}

// 24 months (WHO-2006 official tables)
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Male, GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, 24,
    -0.0137m, 12.1515m, 0.11426m, 8.6m, 9.7m, 12.2m, 15.3m, 17.1m, 0.06m);
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Female, GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, 24,
    -0.2941m, 11.4775m, 0.1239m, 8.1m, 9.0m, 11.5m, 14.8m, 17.0m, 0.06m);
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Male, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, 24,
    1m, 87.1161m, 0.03507m, 78.0m, 81.0m, 87.1m, 93.2m, 96.3m, 0.06m);
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Female, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, 24,
    1m, 85.7153m, 0.03764m, 76.0m, 79.3m, 85.7m, 92.2m, 95.4m, 0.06m);

// 24m boys WFA threshold check around published SD2neg = 9.7 kg
var wfa24Boys = await db.GrowthReferences.AsNoTracking().SingleAsync(x =>
    x.Version == "WHO-2006" && x.Sex == ChildSex.Male && x.Indicator == GrowthIndicator.WeightForAge && x.AxisValue == 24);
var zBelow2 = HealthService.CalculateWhoZScore(9.6m, wfa24Boys.L, wfa24Boys.M, wfa24Boys.S);
var zAbove2 = HealthService.CalculateWhoZScore(9.8m, wfa24Boys.L, wfa24Boys.M, wfa24Boys.S);
Check(zBelow2 < -2m && HealthService.ClassifyAlertCategory(GrowthIndicator.WeightForAge, zBelow2) == "Underweight",
    $"Expected 9.6 kg at 24m boy to be Underweight (Z < -2), got Z={zBelow2}.");
Check(zAbove2 > -2m && HealthService.ClassifyAlertCategory(GrowthIndicator.WeightForAge, zAbove2) == HealthService.AlertCategoryNormal,
    $"Expected 9.8 kg at 24m boy to be Normal (Z > -2), got Z={zAbove2}.");

// 60 -> 61 months transition (WHO-2006 vs WHO-2007 official tables)
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Male, GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, 60,
    -0.1506m, 18.3366m, 0.13517m, 12.4m, 14.1m, 18.3m, 24.2m, 27.9m, 0.06m);
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Male, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, 60,
    1m, 109.9638m, 0.04214m, 96.1m, 100.7m, 110.0m, 119.2m, 123.9m, 0.06m);
await VerifyOfficialWhoRow("WHO-2007", ChildSex.Male, GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, 61,
    -0.2026m, 18.5057m, 0.12988m, 12.718m, 14.367m, 18.506m, 24.165m, 27.770m, 0.01m);
await VerifyOfficialWhoRow("WHO-2007", ChildSex.Male, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, 61,
    1m, 110.2647m, 0.04164m, 96.490m, 101.082m, 110.265m, 119.448m, 124.039m, 0.01m);
await VerifyOfficialWhoRow("WHO-2007", ChildSex.Male, GrowthIndicator.BodyMassIndexForAge, GrowthReferenceAxis.AgeInMonths, 61,
    -0.7387m, 15.2641m, 0.0839m, 12.118m, 13.031m, 15.264m, 18.259m, 20.166m, 0.01m);
await VerifyOfficialWhoRow("WHO-2007", ChildSex.Female, GrowthIndicator.BodyMassIndexForAge, GrowthReferenceAxis.AgeInMonths, 61,
    -0.8886m, 15.2441m, 0.09692m, 11.770m, 12.748m, 15.244m, 18.858m, 21.340m, 0.01m);

// Length/Height-based indicators (WHO-2006-WFL 0-2y vs WHO-2006 WFH 2-5y)
await VerifyOfficialWhoRow("WHO-2006-WFL", ChildSex.Male, GrowthIndicator.WeightForHeight, GrowthReferenceAxis.StatureInMillimeters, 850,
    -0.3521m, 11.5007m, 0.08181m, 9.1m, 9.8m, 11.5m, 13.6m, 14.9m, 0.06m);
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Male, GrowthIndicator.WeightForHeight, GrowthReferenceAxis.StatureInMillimeters, 850,
    -0.3521m, 11.6707m, 0.08156m, 9.2m, 10.0m, 11.7m, 13.8m, 15.1m, 0.06m);
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Male, GrowthIndicator.WeightForHeight, GrowthReferenceAxis.StatureInMillimeters, 1100,
    -0.3521m, 18.5158m, 0.088m, 14.4m, 15.6m, 18.5m, 22.2m, 24.4m, 0.06m);
await VerifyOfficialWhoRow("WHO-2006", ChildSex.Female, GrowthIndicator.WeightForHeight, GrowthReferenceAxis.StatureInMillimeters, 950,
    -0.3833m, 13.8914m, 0.08975m, 10.8m, 11.7m, 13.9m, 16.7m, 18.5m, 0.06m);

var healthStaff = User("care-health");
var principal = User("care-principal");
var teacherA = User("care-teacher-a");
var teacherB = User("care-teacher-b");
var guardianA = User("care-guardian-a");
var guardianB = User("care-guardian-b");
var outsider = User("care-outsider");

var createdRoleIds = new List<long>();
var mgmtRole = await EnsureRole("SchoolManagement");
var healthRole = await EnsureRole("HealthNutritionStaff");
var teacherRole = await EnsureRole("Teacher");
var guardianRole = await EnsureRole("Guardian");

var schoolYear = new SchoolYear { Code = "CARE-SMOKE-26", StartsOn = day.AddDays(-120), EndsOn = day.AddDays(120) };
var ageGroupA = new AgeGroup { Code = "CMAM", Name = "Mầm Care Test", MinimumCompletedMonths = 36, MaximumCompletedMonths = 47, CapacityLimit = 20 };
var ageGroupB = new AgeGroup { Code = "CLA", Name = "Lá Care Test", MinimumCompletedMonths = 60, MaximumCompletedMonths = 72, CapacityLimit = 20 };

long roomAId = 0, roomBId = 0, studentAId = 0, studentBId = 0, studentCId = 0;
GrowthReference? temporarilyRemovedRef = null;

try
{
    db.AddRange(healthStaff, principal, teacherA, teacherB, guardianA, guardianB, outsider, schoolYear, ageGroupA, ageGroupB);
    await Flush();

    db.UserRoles.AddRange(
        new IdentityUserRole<long> { RoleId = healthRole.Id, UserId = healthStaff.Id },
        new IdentityUserRole<long> { RoleId = mgmtRole.Id, UserId = principal.Id },
        new IdentityUserRole<long> { RoleId = teacherRole.Id, UserId = teacherA.Id },
        new IdentityUserRole<long> { RoleId = teacherRole.Id, UserId = teacherB.Id },
        new IdentityUserRole<long> { RoleId = guardianRole.Id, UserId = guardianA.Id },
        new IdentityUserRole<long> { RoleId = guardianRole.Id, UserId = guardianB.Id });

    var roomA = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroupA.Id, Code = "CARE-A", Name = "Mầm A Smoke", Capacity = 20 };
    var roomB = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroupB.Id, Code = "CARE-B", Name = "Lá B Smoke", Capacity = 20 };
    // Student A: 36m+ on day.AddDays(-1) and day (WHO-2006), 35m on day.AddDays(-20)
    var studentA = new Student { Code = "HS2026CARE01", FullName = "Bé An Care Smoke", DateOfBirth = day.AddMonths(-36).AddDays(-5), Sex = ChildSex.Female };
    // Student B: 61 months old on `day` (allows measuring at exact 60m0d and 61m0d)
    var studentB = new Student { Code = "HS2026CARE02", FullName = "Bé Bình Care Smoke", DateOfBirth = day.AddMonths(-61), Sex = ChildSex.Male };

    db.AddRange(roomA, roomB, studentA, studentB);
    await Flush();
    roomAId = roomA.Id;
    roomBId = roomB.Id;
    studentAId = studentA.Id;
    studentBId = studentB.Id;

    db.ClassAssignments.AddRange(
        new ClassAssignment { ClassroomId = roomA.Id, StaffUserId = teacherA.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, Role = ClassStaffRole.LeadTeacher },
        new ClassAssignment { ClassroomId = roomB.Id, StaffUserId = teacherB.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, Role = ClassStaffRole.LeadTeacher });
    db.GuardianStudents.AddRange(
        new GuardianStudent { StudentId = studentA.Id, GuardianUserId = guardianA.Id, Relationship = "Mẹ", CanPickUp = true },
        new GuardianStudent { StudentId = studentB.Id, GuardianUserId = guardianB.Id, Relationship = "Bố", CanPickUp = true });
    db.StudentPlacements.AddRange(
        new StudentPlacement { StudentId = studentA.Id, ClassroomId = roomA.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, ApprovedById = principal.Id },
        new StudentPlacement { StudentId = studentB.Id, ClassroomId = roomB.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, ApprovedById = principal.Id });
    await Flush();

    // 2. Clinical CRUD & duplicate guards by HealthNutritionStaff
    var examId = await health.AddHealthRecord(healthStaff.Id, studentA.Id, day.AddDays(-5), "Khám định kỳ ban đầu", flagAlert: true);
    await health.UpdateHealthRecord(healthStaff.Id, examId, day.AddDays(-4), "Khám định kỳ đã cập nhật", flagAlert: false);
    var tempExamId = await health.AddHealthRecord(healthStaff.Id, studentA.Id, day.AddDays(-3), "Bản ghi tạm để xóa");
    await health.DeleteHealthRecord(healthStaff.Id, tempExamId);

    var allergyId = await health.AddAllergy(healthStaff.Id, studentA.Id, "Đậu phộng", "Tránh tuyệt đối trong thực đơn");
    await ExpectStatus(409, () => health.AddAllergy(healthStaff.Id, studentA.Id, "đậu phộng", "Trùng không phân biệt hoa thường"));
    await health.UpdateAllergy(healthStaff.Id, allergyId, "Đậu phộng rang", "Tránh hoàn toàn");
    var tempAllergyId = await health.AddAllergy(healthStaff.Id, studentA.Id, "Sữa bò", "Tạm");
    await health.DeleteAllergy(healthStaff.Id, tempAllergyId);

    var vacId = await health.AddVaccination(healthStaff.Id, studentA.Id, "MMR", 1, studentA.DateOfBirth.AddMonths(12));
    await ExpectStatus(409, () => health.AddVaccination(healthStaff.Id, studentA.Id, "mmr", 1, studentA.DateOfBirth.AddMonths(13)));
    await health.UpdateVaccination(healthStaff.Id, vacId, "Sởi - Quai bị - Rubella (MMR)", 1, studentA.DateOfBirth.AddMonths(12));
    var tempVacId = await health.AddVaccination(healthStaff.Id, studentA.Id, "Cúm mùa", 1, day.AddDays(-10));
    await health.DeleteVaccination(healthStaff.Id, tempVacId);

    // 3. Role-based access control & zero cross-account leakage
    var guardianAProfile = await health.GetStudentHealthProfile(guardianA.Id, studentA.Id);
    Check(guardianAProfile.Allergies.Count == 1 && guardianAProfile.Vaccinations.Count == 1 && guardianAProfile.HealthRecords.Count == 1,
        "Guardian A must see their child's allergies, vaccinations and health records.");

    await ExpectStatus(403, () => health.GetStudentHealthProfile(guardianA.Id, studentB.Id));
    await ExpectStatus(403, () => health.GetStudentHealthAlerts(guardianA.Id, studentB.Id));
    await ExpectStatus(403, () => health.GetStudentGrowthChartAsync(guardianA.Id, studentB.Id));
    await ExpectStatus(403, () => health.AddHealthRecord(guardianA.Id, studentA.Id, day, "Phụ huynh tự ghi"));
    await ExpectStatus(403, () => health.AddAllergy(guardianA.Id, studentA.Id, "Hải sản", null));
    await ExpectStatus(403, () => health.AddVaccination(guardianA.Id, studentA.Id, "Viêm gan B", 1, day));
    await ExpectStatus(403, () => health.RecordGrowth(guardianA.Id, studentA.Id, day, 14m, 95m, StatureMethod.StandingHeight));
    await ExpectStatus(403, () => health.GetPendingGrowthAlertsAsync(guardianA.Id));
    await ExpectStatus(403, () => health.GetHealthDashboardSummaryAsync(guardianA.Id));

    _ = await health.GetStudentHealthProfile(teacherA.Id, studentA.Id);
    await ExpectStatus(403, () => health.GetStudentHealthProfile(teacherA.Id, studentB.Id));
    await ExpectStatus(403, () => health.GetStudentGrowthChartAsync(teacherA.Id, studentB.Id));
    await ExpectStatus(403, () => health.RecordGrowth(teacherA.Id, studentA.Id, day, 14m, 95m, StatureMethod.StandingHeight));
    await ExpectStatus(403, () => health.GetPendingGrowthAlertsAsync(teacherA.Id));
    await ExpectStatus(403, () => health.GetHealthDashboardSummaryAsync(teacherA.Id));

    _ = await health.GetStudentHealthProfile(teacherB.Id, studentB.Id);
    await ExpectStatus(403, () => health.GetStudentHealthProfile(teacherB.Id, studentA.Id));

    await ExpectStatus(403, () => health.GetStudentHealthProfile(outsider.Id, studentA.Id));
    await ExpectStatus(403, () => health.GetStudentHealthProfile(outsider.Id, studentB.Id));

    // Principal (SchoolManagement) has school-wide read/write access
    var principalExamId = await health.AddHealthRecord(principal.Id, studentB.Id, day.AddDays(-2), "BGH ghi nhận khám bổ sung");
    await health.DeleteHealthRecord(principal.Id, principalExamId);

    // 4. WHO 60-61 month transition test on Student B
    var m60Date = studentB.DateOfBirth.AddMonths(60);
    var m60Result = await health.RecordGrowth(healthStaff.Id, studentB.Id, m60Date, 18.34m, 110.0m, StatureMethod.StandingHeight);
    Check(m60Result.Age.CompletedMonths == 60 && m60Result.Age.RemainingDays == 0,
        $"Expected exact 60m0d, got {m60Result.Age.CompletedMonths}m{m60Result.Age.RemainingDays}d.");
    Check(m60Result.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006Version,
        $"60m must use WHO-2006, got {m60Result.ReferenceVersion}.");
    Check(m60Result.Assessments.Count == 3 &&
          m60Result.Assessments.Any(x => x.Indicator == GrowthIndicator.WeightForAge) &&
          m60Result.Assessments.Any(x => x.Indicator == GrowthIndicator.HeightForAge) &&
          m60Result.Assessments.Any(x => x.Indicator == GrowthIndicator.WeightForHeight),
        "60m WHO-2006 must evaluate WFA, HFA and WFH.");
    Check(m60Result.Assessments.All(x => Math.Abs(x.ZScore) < 0.25m && !x.IsAlert),
        "Median 60m measurement should have near-zero Z-scores and no alert.");
    Check(m60Result.SkippedIndicators.Count == 0, "60m valid measurement should have no skipped indicators.");

    var m61Date = studentB.DateOfBirth.AddMonths(61);
    Check(m61Date == day, "Student B 61m0d anchor should equal test day.");
    var m61Result = await health.RecordGrowth(healthStaff.Id, studentB.Id, m61Date, 25.5m, 110.5m, StatureMethod.StandingHeight);
    Check(m61Result.Age.CompletedMonths == 61 && m61Result.Age.RemainingDays == 0,
        $"Expected exact 61m0d, got {m61Result.Age.CompletedMonths}m{m61Result.Age.RemainingDays}d.");
    Check(m61Result.ReferenceVersion == WhoGrowthReferenceCatalog.Who2007Version,
        $"61m must use WHO-2007, got {m61Result.ReferenceVersion}.");
    Check(m61Result.Assessments.Count == 3 &&
          m61Result.Assessments.Any(x => x.Indicator == GrowthIndicator.WeightForAge) &&
          m61Result.Assessments.Any(x => x.Indicator == GrowthIndicator.HeightForAge) &&
          m61Result.Assessments.Any(x => x.Indicator == GrowthIndicator.BodyMassIndexForAge),
        "61m WHO-2007 must evaluate WFA, HFA and BMI-for-Age.");
    Check(m61Result.SkippedIndicators.Any(x => x.Indicator == GrowthIndicator.WeightForHeight && x.Status == HealthService.StatusNotApplicable),
        "61m WHO-2007 must explicitly mark WFH as NotApplicable.");
    var bmiAssess = m61Result.Assessments.Single(x => x.Indicator == GrowthIndicator.BodyMassIndexForAge);
    Check(bmiAssess.IsAlert && bmiAssess.AlertCategory == "Obesity",
        $"Expected Obesity BMI alert at 61m, got {bmiAssess.AlertCategory} (Z={bmiAssess.ZScore}).");

    var m61NoticeKey = $"health-alert:{studentB.Id}:{m61Result.GrowthRecordId}:BodyMassIndexForAge";
    var notifiedRecipients = await db.Notifications.AsNoTracking()
        .Where(x => x.EventKey == m61NoticeKey)
        .Select(x => x.RecipientId)
        .ToListAsync();
    Check(notifiedRecipients.Contains(healthStaff.Id) &&
          notifiedRecipients.Contains(teacherB.Id) &&
          notifiedRecipients.Contains(guardianB.Id),
        "Growth alert must notify health staff, assigned class teacher, and guardian.");

    // 5. Out-of-reference-range test (stature > 120cm for WHO-2006 WFH) — no crash, saved, audited & notified
    var outOfRangeResult = await health.RecordGrowth(healthStaff.Id, studentA.Id, day.AddDays(-20), 14.5m, 135.0m, StatureMethod.StandingHeight);
    Check(outOfRangeResult.GrowthRecordId > 0, "Out-of-range growth record must still be persisted.");
    Check(outOfRangeResult.SkippedIndicators.Any(x =>
            x.Indicator == GrowthIndicator.WeightForHeight && x.Status == HealthService.StatusOutOfReferenceRange),
        "Stature > 120cm in WHO-2006 must mark WFH as OutOfReferenceRange.");
    Check(await db.AuditEvents.AsNoTracking().AnyAsync(x =>
            x.Action == HealthService.AuditActionGrowthOutOfRange &&
            x.ResourceKey == $"{outOfRangeResult.GrowthRecordId}:WeightForHeight"),
        "Out-of-range measurement must log audit event.");
    Check(await db.Notifications.AsNoTracking().AnyAsync(x =>
            x.RecipientId == healthStaff.Id &&
            x.EventKey == $"health-out-of-range:{studentA.Id}:{outOfRangeResult.GrowthRecordId}:WeightForHeight"),
        "Out-of-range measurement must notify health staff.");

    // 6. Missing growth_references row test — no crash, saved, marked MissingReference, audited & notified
    temporarilyRemovedRef = await db.GrowthReferences.SingleAsync(x =>
        x.Version == WhoGrowthReferenceCatalog.Who2006Version &&
        x.Sex == ChildSex.Female &&
        x.Indicator == GrowthIndicator.WeightForAge &&
        x.Axis == GrowthReferenceAxis.AgeInMonths &&
        x.AxisValue == 36);
    var savedRefClone = new GrowthReference
    {
        Version = temporarilyRemovedRef.Version,
        Sex = temporarilyRemovedRef.Sex,
        Indicator = temporarilyRemovedRef.Indicator,
        Axis = temporarilyRemovedRef.Axis,
        AxisValue = temporarilyRemovedRef.AxisValue,
        L = temporarilyRemovedRef.L,
        M = temporarilyRemovedRef.M,
        S = temporarilyRemovedRef.S
    };
    db.GrowthReferences.Remove(temporarilyRemovedRef);
    await Flush();
    temporarilyRemovedRef = savedRefClone;

    var missingRefResult = await health.RecordGrowth(healthStaff.Id, studentA.Id, day.AddDays(-1), 13.85m, 95.0m, StatureMethod.StandingHeight);
    Check(missingRefResult.GrowthRecordId > 0, "Missing-reference growth record must still be persisted.");
    Check(missingRefResult.SkippedIndicators.Any(x =>
            x.Indicator == GrowthIndicator.WeightForAge && x.Status == HealthService.StatusMissingReference),
        "Missing WHO reference row must mark WFA as MissingReference.");
    Check(await db.AuditEvents.AsNoTracking().AnyAsync(x =>
            x.Action == HealthService.AuditActionGrowthMissingRef &&
            x.ResourceKey == $"{missingRefResult.GrowthRecordId}:WeightForAge"),
        "Missing reference must log audit event.");
    Check(await db.Notifications.AsNoTracking().AnyAsync(x =>
            x.RecipientId == healthStaff.Id &&
            x.EventKey == $"health-missing-ref:{studentA.Id}:{missingRefResult.GrowthRecordId}:WeightForAge"),
        "Missing reference must notify health staff.");

    // Restore removed WHO reference row immediately
    db.GrowthReferences.Add(temporarilyRemovedRef);
    await Flush();
    temporarilyRemovedRef = null;

    // Verify < 24 months uses WHO-2006-WFL (Weight-for-Length), while >= 24 months uses WHO-2006 (Weight-for-Height)
    var infant18m = await health.RecordGrowth(healthStaff.Id, studentA.Id, studentA.DateOfBirth.AddMonths(18), 10.2m, 80.5m, StatureMethod.RecumbentLength);
    Check(infant18m.Age.CompletedMonths == 18 &&
          infant18m.Assessments.Any(x => x.Indicator == GrowthIndicator.WeightForHeight && x.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006WflVersion),
        "Child < 24 months must evaluate WeightForHeight using official WHO-2006-WFL table.");

    // Stature conversion (±0.7cm) & normal latest measurement for Student A on `day`
    var normalA = await health.RecordGrowth(healthStaff.Id, studentA.Id, day, 13.85m, 95.8m, StatureMethod.RecumbentLength);
    Check(normalA.StandardizedStatureCm == 95.1m && normalA.StatureConversionNote is not null,
        $"Expected -0.7cm stature conversion for >=24m recumbent length, got {normalA.StandardizedStatureCm}.");
    Check(normalA.Assessments.Count == 3 &&
          normalA.Assessments.All(x => !x.IsAlert) &&
          normalA.Assessments.Any(x => x.Indicator == GrowthIndicator.WeightForHeight && x.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006Version),
        "Student A normal measurement (>= 24m) should evaluate all 3 WHO-2006 indicators without alerts.");

    // 7. Growth Chart verification (curves + points + reference sources)
    var chartB = await health.GetStudentGrowthChartAsync(guardianB.Id, studentB.Id);
    Check(chartB.HasTransition60To61 && chartB.Series.Count == 5,
        "Student B chart should flag 60-61 transition and return 5 indicator series (WFA, HFA, WFL, WFH, BMI).");
    var wfaSeries = chartB.Series.Single(x => x.SeriesKey == HealthService.SeriesKeyWeightForAge);
    Check(wfaSeries.ReferenceSources.Contains(WhoGrowthReferenceCatalog.Who2006Version) &&
          wfaSeries.ReferenceSources.Contains(WhoGrowthReferenceCatalog.Who2007Version),
        "WFA chart series must list both WHO-2006 and WHO-2007 reference sources.");
    Check(wfaSeries.CurvePoints.Count > 60 &&
          wfaSeries.CurvePoints.All(p => p.Sd3Neg < p.Sd2Neg && p.Sd2Neg < p.Sd0 && p.Sd0 < p.Sd2Pos && p.Sd2Pos < p.Sd3Pos),
        "WHO SD curves must be strictly ordered (-3SD < -2SD < 0SD < +2SD < +3SD).");
    Check(wfaSeries.DataPoints.Count == 2 &&
          wfaSeries.DataPoints[0].ReferenceVersion == WhoGrowthReferenceCatalog.Who2006Version &&
          wfaSeries.DataPoints[1].ReferenceVersion == WhoGrowthReferenceCatalog.Who2007Version,
        "WFA data points must include both 60m WHO-2006 and 61m WHO-2007 measurements.");
    var wflSeriesB = chartB.Series.Single(x => x.SeriesKey == HealthService.SeriesKeyWeightForLength);
    var wfhSeriesB = chartB.Series.Single(x => x.SeriesKey == HealthService.SeriesKeyWeightForHeight);
    var bmiSeries = chartB.Series.Single(x => x.SeriesKey == HealthService.SeriesKeyBodyMassIndexForAge);
    Check(wflSeriesB.DataPoints.Count == 0 && wfhSeriesB.DataPoints.Count == 1 && bmiSeries.DataPoints.Count == 1,
        "For 60m/61m child, WFL should have 0 points, WFH should contain 60m point, and BMI-for-Age should contain 61m point.");

    // 7b. Cross-24-month WFL/WFH chart pairing test (25m child with recumbent measurement at 23m AND standing measurement at 25m)
    var studentC = new Student { Code = "HS2026CARE03", FullName = "Bé Chi 25m Care Smoke", DateOfBirth = day.AddMonths(-25), Sex = ChildSex.Male };
    db.Students.Add(studentC);
    await Flush();
    studentCId = studentC.Id;

    // Use 12.1 kg at 87.0 cm for both: WHO-2006-WFL median is 11.9916 kg (Z > 0), while WHO-2006 WFH median is 12.1645 kg (Z < 0).
    // Plotting the 23m point on the WFH curve would contradict its positive Z-score; splitting WFL and WFH guarantees visual & Z-score agreement.
    var m23Eval = await health.RecordGrowth(healthStaff.Id, studentC.Id, studentC.DateOfBirth.AddMonths(23), 12.1m, 87.0m, StatureMethod.RecumbentLength);
    var m25Eval = await health.RecordGrowth(healthStaff.Id, studentC.Id, day, 12.1m, 87.0m, StatureMethod.StandingHeight);
    var m23Wfl = m23Eval.Assessments.Single(x => x.Indicator == GrowthIndicator.WeightForHeight);
    var m25Wfh = m25Eval.Assessments.Single(x => x.Indicator == GrowthIndicator.WeightForHeight);
    Check(m23Wfl.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006WflVersion && m23Wfl.ZScore > 0m,
        $"23m measurement must be scored with WHO-2006-WFL (Z > 0), got {m23Wfl.ReferenceVersion} Z={m23Wfl.ZScore}.");
    Check(m25Wfh.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006Version && m25Wfh.ZScore < 0m,
        $"25m measurement must be scored with WHO-2006 WFH (Z < 0), got {m25Wfh.ReferenceVersion} Z={m25Wfh.ZScore}.");

    var chartC = await health.GetStudentGrowthChartAsync(healthStaff.Id, studentC.Id);
    var wflSeriesC = chartC.Series.Single(x => x.SeriesKey == HealthService.SeriesKeyWeightForLength);
    var wfhSeriesC = chartC.Series.Single(x => x.SeriesKey == HealthService.SeriesKeyWeightForHeight);

    Check(wflSeriesC.ReferenceSources.SequenceEqual([WhoGrowthReferenceCatalog.Who2006WflVersion]) &&
          wflSeriesC.CurvePoints.Count > 0 &&
          wflSeriesC.CurvePoints.All(c => c.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006WflVersion),
        "WFL series curves must come exclusively from WHO-2006-WFL.");
    Check(wflSeriesC.DataPoints.Count == 1 &&
          wflSeriesC.DataPoints[0].GrowthRecordId == m23Eval.GrowthRecordId &&
          wflSeriesC.DataPoints[0].Age.CompletedMonths == 23 &&
          wflSeriesC.DataPoints[0].ReferenceVersion == WhoGrowthReferenceCatalog.Who2006WflVersion &&
          wflSeriesC.DataPoints[0].ZScore == m23Wfl.ZScore,
        "WFL series must contain ONLY the 23m measurement paired with its WHO-2006-WFL Z-score.");
    var wflCurve870 = wflSeriesC.CurvePoints.Single(c => c.AxisValue == 870);
    Check(Math.Sign(wflSeriesC.DataPoints[0].MeasuredValue - wflCurve870.Sd0) == Math.Sign(wflSeriesC.DataPoints[0].ZScore!.Value),
        $"23m point position relative to WFL 0SD ({wflCurve870.Sd0}) must match Z-score sign ({wflSeriesC.DataPoints[0].ZScore}).");

    Check(wfhSeriesC.ReferenceSources.SequenceEqual([WhoGrowthReferenceCatalog.Who2006Version]) &&
          wfhSeriesC.CurvePoints.Count > 0 &&
          wfhSeriesC.CurvePoints.All(c => c.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006Version),
        "WFH series curves must come exclusively from WHO-2006.");
    Check(wfhSeriesC.DataPoints.Count == 1 &&
          wfhSeriesC.DataPoints[0].GrowthRecordId == m25Eval.GrowthRecordId &&
          wfhSeriesC.DataPoints[0].Age.CompletedMonths == 25 &&
          wfhSeriesC.DataPoints[0].ReferenceVersion == WhoGrowthReferenceCatalog.Who2006Version &&
          wfhSeriesC.DataPoints[0].ZScore == m25Wfh.ZScore,
        "WFH series must contain ONLY the 25m measurement paired with its WHO-2006 Z-score.");
    var wfhCurve870 = wfhSeriesC.CurvePoints.Single(c => c.AxisValue == 870);
    Check(Math.Sign(wfhSeriesC.DataPoints[0].MeasuredValue - wfhCurve870.Sd0) == Math.Sign(wfhSeriesC.DataPoints[0].ZScore!.Value),
        $"25m point position relative to WFH 0SD ({wfhCurve870.Sd0}) must match Z-score sign ({wfhSeriesC.DataPoints[0].ZScore}).");

    // Also confirm Student A (36m child with 18m WFL and 36m WFH records) splits WFL vs WFH cleanly
    var chartA = await health.GetStudentGrowthChartAsync(guardianA.Id, studentA.Id);
    var wflSeriesA = chartA.Series.Single(x => x.SeriesKey == HealthService.SeriesKeyWeightForLength);
    var wfhSeriesA = chartA.Series.Single(x => x.SeriesKey == HealthService.SeriesKeyWeightForHeight);
    Check(wflSeriesA.DataPoints.Count == 1 && wflSeriesA.DataPoints[0].Age.CompletedMonths == 18 &&
          wflSeriesA.DataPoints.All(p => p.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006WflVersion),
        "Student A WFL series must contain only the 18m WHO-2006-WFL measurement.");
    Check(wfhSeriesA.DataPoints.Count >= 1 &&
          wfhSeriesA.DataPoints.All(p => p.Age.CompletedMonths >= 24 && p.ReferenceVersion == WhoGrowthReferenceCatalog.Who2006Version),
        "Student A WFH series must contain only >=24m WHO-2006 measurements.");

    // 8. Alert queue & health staff verification + audit trail
    var pendingQueue = await health.GetPendingGrowthAlertsAsync(healthStaff.Id, includeVerified: false);
    Check(pendingQueue.GrowthAlerts.Any(x => x.GrowthRecordId == m61Result.GrowthRecordId && x.Indicator == GrowthIndicator.BodyMassIndexForAge && !x.IsVerified),
        "Pending alert queue must include Student B's 61m Obesity alert.");
    Check(pendingQueue.ReferenceIssues.Any(x => x.GrowthRecordId == outOfRangeResult.GrowthRecordId && x.IssueStatus == HealthService.StatusOutOfReferenceRange) &&
          pendingQueue.ReferenceIssues.Any(x => x.GrowthRecordId == missingRefResult.GrowthRecordId && x.IssueStatus == HealthService.StatusMissingReference),
        "Pending queue must include both OutOfReferenceRange and MissingReference issues.");

    var verification = await health.VerifyGrowthAlertAsync(
        healthStaff.Id,
        m61Result.GrowthRecordId,
        GrowthIndicator.BodyMassIndexForAge,
        resolutionNote: "Đã kiểm tra cân nặng thực tế và trao đổi chế độ dinh dưỡng với phụ huynh.",
        resolutionStatus: HealthService.VerificationOutcomeVerified,
        createFollowUpHealthRecord: true);
    Check(verification.FollowUpHealthRecordId is > 0, "Verification with follow-up should create HealthRecord.");
    Check(await db.AuditEvents.AsNoTracking().AnyAsync(x =>
            x.Action == HealthService.AuditActionGrowthAlertVerify &&
            x.ResourceKey == $"{m61Result.GrowthRecordId}:BodyMassIndexForAge" &&
            x.Outcome == HealthService.VerificationOutcomeVerified),
        "Alert verification must record audit event.");

    var queueAfterVerify = await health.GetPendingGrowthAlertsAsync(healthStaff.Id, includeVerified: false);
    Check(!queueAfterVerify.GrowthAlerts.Any(x => x.GrowthRecordId == m61Result.GrowthRecordId && x.Indicator == GrowthIndicator.BodyMassIndexForAge),
        "Verified alert should no longer appear in pending-only queue.");
    var alertsForB = await health.GetStudentHealthAlerts(healthStaff.Id, studentB.Id);
    Check(alertsForB.GrowthAlerts.Any(x =>
            x.GrowthRecordId == m61Result.GrowthRecordId &&
            x.Indicator == GrowthIndicator.BodyMassIndexForAge &&
            !x.NeedsHealthStaffVerification),
        "Student alerts summary should reflect verified status.");

    // Updating the measurement later invalidates earlier verification
    clock.Advance(TimeSpan.FromMinutes(2));
    var updated61 = await health.UpdateGrowthRecord(healthStaff.Id, m61Result.GrowthRecordId, m61Date, 25.8m, 110.5m, StatureMethod.StandingHeight);
    Check(updated61.Assessments.Any(x => x.Indicator == GrowthIndicator.BodyMassIndexForAge && x.IsAlert),
        "Updated 61m record should still flag BMI Obesity alert.");
    var queueAfterUpdate = await health.GetPendingGrowthAlertsAsync(healthStaff.Id, includeVerified: false);
    Check(queueAfterUpdate.GrowthAlerts.Any(x => x.GrowthRecordId == m61Result.GrowthRecordId && x.Indicator == GrowthIndicator.BodyMassIndexForAge),
        "Editing a verified measurement should return its alert to pending queue.");

    // 9. Dashboard summary for Issue #16 (class & period filters produce distinct results)
    var summaryClassA = await health.GetHealthDashboardSummaryAsync(principal.Id, from: day.AddDays(-30), to: day, classroomId: roomA.Id);
    var summaryClassB = await health.GetHealthDashboardSummaryAsync(principal.Id, from: day.AddDays(-30), to: day, classroomId: roomB.Id);
    var summarySchool = await health.GetHealthDashboardSummaryAsync(principal.Id, from: day.AddDays(-30), to: day, ageGroupId: null);
    var summaryEmptyPeriod = await health.GetHealthDashboardSummaryAsync(principal.Id, from: day.AddYears(-2), to: day.AddYears(-2).AddDays(10), classroomId: roomA.Id);

    Check(summaryClassA.TotalEnrolledStudents == 1 && summaryClassA.MeasuredStudentsCount == 1 && summaryClassA.OverallDistribution.NormalCount == 1,
        $"Expected Class A to have 1 normal student, got enrolled={summaryClassA.TotalEnrolledStudents}, normal={summaryClassA.OverallDistribution.NormalCount}.");
    Check(summaryClassB.TotalEnrolledStudents == 1 && summaryClassB.MeasuredStudentsCount == 1 && summaryClassB.OverallDistribution.OverweightOrObeseCount == 1,
        $"Expected Class B to have 1 overweight/obese student, got obese={summaryClassB.OverallDistribution.OverweightOrObeseCount}.");
    Check(summarySchool.TotalEnrolledStudents >= 2 && summarySchool.MeasuredStudentsCount >= 2 &&
          summarySchool.ReferenceVersionsUsed.Contains(WhoGrowthReferenceCatalog.Who2006Version) &&
          summarySchool.ReferenceVersionsUsed.Contains(WhoGrowthReferenceCatalog.Who2007Version),
        "School dashboard summary must aggregate both classes and report WHO-2006 & WHO-2007 sources.");
    Check(summaryEmptyPeriod.MeasuredStudentsCount == 0 && summaryEmptyPeriod.TotalMeasurementsInPeriod == 0,
        "Historical period with no measurements should report zero measured students.");
    Check(summaryClassB.IsProvisional && summaryClassB.DataStatus == "Provisional" && summaryClassB.DataSources.Count >= 4,
        "Dashboard summary for ongoing period with unverified alerts must be flagged Provisional with DataSources.");

    Console.WriteLine("Care WHO health & dashboard smoke tests passed.");
}
finally
{
    db.ChangeTracker.Clear();
    if (temporarilyRemovedRef is not null)
    {
        db.GrowthReferences.Add(temporarilyRemovedRef);
        await db.SaveChangesAsync();
    }

    var studentIds = new[] { studentAId, studentBId, studentCId }.Where(id => id > 0).ToArray();
    var userIds = new[] { healthStaff.Id, principal.Id, teacherA.Id, teacherB.Id, guardianA.Id, guardianB.Id, outsider.Id }
        .Where(id => id > 0).ToArray();
    var roomIds = new[] { roomAId, roomBId }.Where(id => id > 0).ToArray();

    if (studentIds.Length > 0)
    {
        var growthIds = await db.GrowthRecords.Where(x => studentIds.Contains(x.StudentId)).Select(x => x.Id).ToListAsync();
        if (growthIds.Count > 0)
        {
            await db.GrowthAssessments.Where(x => growthIds.Contains(x.GrowthRecordId)).ExecuteDeleteAsync();
            await db.GrowthRecords.Where(x => growthIds.Contains(x.Id)).ExecuteDeleteAsync();
        }
        await db.HealthRecords.Where(x => studentIds.Contains(x.StudentId)).ExecuteDeleteAsync();
        await db.StudentAllergies.Where(x => studentIds.Contains(x.StudentId)).ExecuteDeleteAsync();
        await db.VaccinationRecords.Where(x => studentIds.Contains(x.StudentId)).ExecuteDeleteAsync();
        await db.StudentPlacements.Where(x => studentIds.Contains(x.StudentId)).ExecuteDeleteAsync();
        await db.GuardianStudents.Where(x => studentIds.Contains(x.StudentId)).ExecuteDeleteAsync();
    }

    if (userIds.Length > 0)
    {
        await db.Notifications.Where(x => userIds.Contains(x.RecipientId)).ExecuteDeleteAsync();
        await db.AuditEvents.Where(x => x.ActorUserId != null && userIds.Contains(x.ActorUserId.Value)).ExecuteDeleteAsync();
    }

    if (roomIds.Length > 0)
    {
        await db.ClassAssignments.Where(x => roomIds.Contains(x.ClassroomId)).ExecuteDeleteAsync();
        await db.Classrooms.Where(x => roomIds.Contains(x.Id)).ExecuteDeleteAsync();
    }

    if (studentIds.Length > 0)
        await db.Students.Where(x => studentIds.Contains(x.Id)).ExecuteDeleteAsync();

    if (schoolYear.Id > 0)
        await db.SchoolYears.Where(x => x.Id == schoolYear.Id).ExecuteDeleteAsync();
    var agIds = new[] { ageGroupA.Id, ageGroupB.Id }.Where(id => id > 0).ToArray();
    if (agIds.Length > 0)
        await db.AgeGroups.Where(x => agIds.Contains(x.Id)).ExecuteDeleteAsync();

    if (userIds.Length > 0)
    {
        await db.UserRoles.Where(x => userIds.Contains(x.UserId)).ExecuteDeleteAsync();
        await db.Users.Where(x => userIds.Contains(x.Id)).ExecuteDeleteAsync();
    }

    if (createdRoleIds.Count > 0)
        await db.Roles.Where(x => createdRoleIds.Contains(x.Id)).ExecuteDeleteAsync();
}

async Task<IdentityRole<long>> EnsureRole(string name)
{
    var normalized = name.ToUpperInvariant();
    var existing = await db.Roles.SingleOrDefaultAsync(x => x.NormalizedName == normalized);
    if (existing is not null) return existing;
    var created = new IdentityRole<long> { Name = name, NormalizedName = normalized };
    db.Roles.Add(created);
    await Flush();
    createdRoleIds.Add(created.Id);
    return created;
}

KmsUser User(string name) => new()
{
    UserName = name,
    NormalizedUserName = name.ToUpperInvariant(),
    DisplayName = name,
    SecurityStamp = Guid.NewGuid().ToString("N")
};

async Task Flush()
{
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static async Task ExpectStatus(int status, Func<Task> action)
{
    try { await action(); }
    catch (CareFailure failure) when (failure.Status == status) { return; }
    throw new InvalidOperationException($"Expected CareFailure with status {status}.");
}

sealed class TestClock(DateTime utcNow) : TimeProvider
{
    private DateTime _utcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    public override DateTimeOffset GetUtcNow() => new(_utcNow, TimeSpan.Zero);
    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}
