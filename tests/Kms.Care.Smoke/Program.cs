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
var nutrition = new NutritionService(db, scope);
var menus = new MenuPlanningService(db, scope, nutrition);

// =========================================================================
// PART A: ISSUE #12 — HEALTH RECORDS, WHO GROWTH CHARTS, ALERTS & DASHBOARD
// =========================================================================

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
var ageGroupNhaTre = new AgeGroup { Code = "CNTR", Name = "Nhà trẻ bé Smoke", MinimumCompletedMonths = 18, MaximumCompletedMonths = 23, CapacityLimit = 20 };
var ageGroupNho = new AgeGroup { Code = "CNHO", Name = "Nhà trẻ lớn Smoke", MinimumCompletedMonths = 24, MaximumCompletedMonths = 35, CapacityLimit = 20 };
var ageGroupMam = new AgeGroup { Code = "CMAM", Name = "Mầm Care Test", MinimumCompletedMonths = 36, MaximumCompletedMonths = 47, CapacityLimit = 20 };
var ageGroupChoi = new AgeGroup { Code = "CCHOI", Name = "Chồi Smoke", MinimumCompletedMonths = 48, MaximumCompletedMonths = 59, CapacityLimit = 20 };
var ageGroupLa = new AgeGroup { Code = "CLA", Name = "Lá Care Test", MinimumCompletedMonths = 60, MaximumCompletedMonths = 72, CapacityLimit = 20 };

long roomAId = 0, roomA2Id = 0, roomBId = 0;
long studentAId = 0, studentA2Id = 0, studentBId = 0, studentCId = 0;
GrowthReference? temporarilyRemovedRef = null;
var createdIngredientIds = new List<long>();
var createdTargetIds = new List<long>();
var createdMenuIds = new List<long>();

try
{
    db.AddRange(
        healthStaff, principal, teacherA, teacherB, guardianA, guardianB, outsider,
        schoolYear, ageGroupNhaTre, ageGroupNho, ageGroupMam, ageGroupChoi, ageGroupLa);
    await Flush();

    db.UserRoles.AddRange(
        new IdentityUserRole<long> { RoleId = healthRole.Id, UserId = healthStaff.Id },
        new IdentityUserRole<long> { RoleId = mgmtRole.Id, UserId = principal.Id },
        new IdentityUserRole<long> { RoleId = teacherRole.Id, UserId = teacherA.Id },
        new IdentityUserRole<long> { RoleId = teacherRole.Id, UserId = teacherB.Id },
        new IdentityUserRole<long> { RoleId = guardianRole.Id, UserId = guardianA.Id },
        new IdentityUserRole<long> { RoleId = guardianRole.Id, UserId = guardianB.Id });

    var roomA = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroupMam.Id, Code = "CARE-A", Name = "Mầm A Smoke", Capacity = 20 };
    // Second classroom in the SAME age group (Mầm) to verify class-level allergy isolation for teachers & guardians
    var roomA2 = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroupMam.Id, Code = "CARE-A2", Name = "Mầm A2 Smoke", Capacity = 20 };
    var roomB = new Classroom { SchoolYearId = schoolYear.Id, AgeGroupId = ageGroupLa.Id, Code = "CARE-B", Name = "Lá B Smoke", Capacity = 20 };

    // Student A: 36m+ on day.AddDays(-1) and day (WHO-2006), 35m on day.AddDays(-20)
    var studentA = new Student { Code = "HS2026CARE01", FullName = "Bé An Care Smoke", DateOfBirth = day.AddMonths(-36).AddDays(-5), Sex = ChildSex.Female };
    // Student A2: in Mầm A2 (same age group as Student A, different class & different guardian)
    var studentA2 = new Student { Code = "HS2026CARE03", FullName = "Bé Chi Care Smoke", DateOfBirth = day.AddMonths(-38), Sex = ChildSex.Female };
    // Student B: 61 months old on `day` (allows measuring at exact 60m0d and 61m0d)
    var studentB = new Student { Code = "HS2026CARE02", FullName = "Bé Bình Care Smoke", DateOfBirth = day.AddMonths(-61), Sex = ChildSex.Male };

    db.AddRange(roomA, roomA2, roomB, studentA, studentA2, studentB);
    await Flush();
    roomAId = roomA.Id;
    roomA2Id = roomA2.Id;
    roomBId = roomB.Id;
    studentAId = studentA.Id;
    studentA2Id = studentA2.Id;
    studentBId = studentB.Id;

    db.ClassAssignments.AddRange(
        new ClassAssignment { ClassroomId = roomA.Id, StaffUserId = teacherA.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, Role = ClassStaffRole.LeadTeacher },
        new ClassAssignment { ClassroomId = roomA2.Id, StaffUserId = teacherB.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, Role = ClassStaffRole.LeadTeacher },
        new ClassAssignment { ClassroomId = roomB.Id, StaffUserId = teacherB.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, Role = ClassStaffRole.LeadTeacher });
    db.GuardianStudents.AddRange(
        new GuardianStudent { StudentId = studentA.Id, GuardianUserId = guardianA.Id, Relationship = "Mẹ", CanPickUp = true },
        new GuardianStudent { StudentId = studentA2.Id, GuardianUserId = guardianB.Id, Relationship = "Bố", CanPickUp = true },
        new GuardianStudent { StudentId = studentB.Id, GuardianUserId = guardianB.Id, Relationship = "Bố", CanPickUp = true });
    db.StudentPlacements.AddRange(
        new StudentPlacement { StudentId = studentA.Id, ClassroomId = roomA.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, ApprovedById = principal.Id },
        new StudentPlacement { StudentId = studentA2.Id, ClassroomId = roomA2.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, ApprovedById = principal.Id },
        new StudentPlacement { StudentId = studentB.Id, ClassroomId = roomB.Id, StartsOn = schoolYear.StartsOn, EndsOn = schoolYear.EndsOn, ApprovedById = principal.Id });
    await Flush();

    // 2. Clinical CRUD & duplicate guards by HealthNutritionStaff
    var examId = await health.AddHealthRecord(healthStaff.Id, studentA.Id, day.AddDays(-5), "Khám định kỳ ban đầu", flagAlert: true);
    await health.UpdateHealthRecord(healthStaff.Id, examId, day.AddDays(-4), "Khám định kỳ đã cập nhật", flagAlert: false);
    var tempExamId = await health.AddHealthRecord(healthStaff.Id, studentA.Id, day.AddDays(-3), "Bản ghi tạm để xóa");
    await health.DeleteHealthRecord(healthStaff.Id, tempExamId);

    var allergyId = await health.AddAllergy(healthStaff.Id, studentA.Id, "Đậu phộng", "Tránh tuyệt đối trong thực đơn");
    await ExpectStatus(409, () => health.AddAllergy(healthStaff.Id, studentA.Id, "đậu phộng", "Trùng không phân biệt hoa thường"));
    await health.UpdateAllergy(healthStaff.Id, allergyId, "Đậu phộng", "Tránh hoàn toàn dầu đậu phộng và đậu phộng");
    var tempAllergyId = await health.AddAllergy(healthStaff.Id, studentA.Id, "Sữa bò", "Tạm");
    await health.DeleteAllergy(healthStaff.Id, tempAllergyId);

    // Add allergy for Student A2 (in Mầm A2) and Student B (in Lá B) for Issue #13 cross-class allergy checks
    await health.AddAllergy(healthStaff.Id, studentA2.Id, "Tôm biển", "Tránh tôm biển");
    await health.AddAllergy(healthStaff.Id, studentB.Id, "Sữa bò", "Dùng sữa hạt thay thế");

    var vacId = await health.AddVaccination(healthStaff.Id, studentA.Id, "MMR", 1, studentA.DateOfBirth.AddMonths(12));
    await ExpectStatus(409, () => health.AddVaccination(healthStaff.Id, studentA.Id, "mmr", 1, studentA.DateOfBirth.AddMonths(13)));
    await health.UpdateVaccination(healthStaff.Id, vacId, "Sởi - Quai bị - Rubella (MMR)", 1, studentA.DateOfBirth.AddMonths(12));
    var tempVacId = await health.AddVaccination(healthStaff.Id, studentA.Id, "Cúm mùa", 1, day.AddDays(-10));
    await health.DeleteVaccination(healthStaff.Id, tempVacId);

    // 3. Role-based access control & zero cross-account leakage (Issue #12)
    var guardianAProfile = await health.GetStudentHealthProfile(guardianA.Id, studentA.Id);
    Check(guardianAProfile.Allergies.Count == 1 && guardianAProfile.Vaccinations.Count == 1 && guardianAProfile.HealthRecords.Count == 1,
        "Guardian A must see their child's allergies, vaccinations and health records.");

    await ExpectStatus(403, () => health.GetStudentHealthProfile(guardianA.Id, studentB.Id));
    await ExpectStatus(403, () => health.GetStudentHealthAlerts(guardianA.Id, studentB.Id));
    await ExpectStatus(403, () => health.GetStudentGrowthChartAsync(guardianA.Id, studentB.Id));
    await ExpectStatus(403, () => health.AddHealthRecord(guardianA.Id, studentA.Id, day, "Phụ huynh tự ghi"));
    await ExpectStatus(403, () => health.AddAllergy(guardianA.Id, studentB.Id, "Hải sản", null));
    await ExpectStatus(403, () => health.UpdateAllergy(guardianA.Id, allergyId, "Đậu phộng", null));
    await ExpectStatus(403, () => health.DeleteAllergy(guardianA.Id, allergyId));
    var guardianAllergyId = await health.AddAllergy(guardianA.Id, studentA.Id, "Mè", null);
    var guardianProfile = await health.GetStudentHealthProfile(guardianA.Id, studentA.Id);
    Check(guardianProfile.CanDeclareAllergies && guardianProfile.Allergies.Any(x => x.Id == guardianAllergyId && x.CanEdit),
        "A linked guardian can maintain their own allergy declaration.");
    await health.UpdateAllergy(guardianA.Id, guardianAllergyId, "Mè", "Tránh dầu mè");
    await health.DeleteAllergy(guardianA.Id, guardianAllergyId);
    await ExpectStatus(403, () => health.AddVaccination(guardianA.Id, studentA.Id, "Viêm gan B", 1, day));
    await ExpectStatus(403, () => health.RecordGrowth(guardianA.Id, studentA.Id, day, 14m, 95m, StatureMethod.StandingHeight));
    await ExpectStatus(403, () => health.GetPendingGrowthAlertsAsync(guardianA.Id));
    await ExpectStatus(403, () => health.GetHealthDashboardSummaryAsync(guardianA.Id));

    _ = await health.GetStudentHealthProfile(teacherA.Id, studentA.Id);
    await ExpectStatus(403, () => health.GetStudentHealthProfile(teacherA.Id, studentB.Id));
    await ExpectStatus(403, () => health.GetStudentHealthProfile(teacherA.Id, studentA2.Id));
    await ExpectStatus(403, () => health.GetStudentGrowthChartAsync(teacherA.Id, studentB.Id));
    await ExpectStatus(403, () => health.RecordGrowth(teacherA.Id, studentA.Id, day, 14m, 95m, StatureMethod.StandingHeight));
    await ExpectStatus(403, () => health.GetPendingGrowthAlertsAsync(teacherA.Id));
    await ExpectStatus(403, () => health.GetHealthDashboardSummaryAsync(teacherA.Id));

    _ = await health.GetStudentHealthProfile(teacherB.Id, studentB.Id);
    await ExpectStatus(403, () => health.GetStudentHealthProfile(teacherB.Id, studentA.Id));

    await ExpectStatus(403, () => health.GetStudentHealthProfile(outsider.Id, studentA.Id));
    await ExpectStatus(403, () => health.GetStudentHealthProfile(outsider.Id, studentB.Id));

    await ExpectStatus(403, () => health.AddHealthRecord(principal.Id, studentB.Id, day.AddDays(-2), "BGH ghi nhận khám bổ sung"));
    await ExpectStatus(403, () => health.AddAllergy(principal.Id, studentA.Id, "Hải sản", null));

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

    // 5. Out-of-reference-range test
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

    // 6. Missing growth_references row test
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

    // 7. Growth Chart verification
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
    var studentC = new Student { Code = "HS2026CARE04", FullName = "Bé Chi 25m Care Smoke", DateOfBirth = day.AddMonths(-25), Sex = ChildSex.Male };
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

    // 8. Alert queue & health staff verification
    var pendingQueue = await health.GetPendingGrowthAlertsAsync(healthStaff.Id, includeVerified: false);
    Check(pendingQueue.GrowthAlerts.Any(x => x.GrowthRecordId == m61Result.GrowthRecordId && x.Indicator == GrowthIndicator.BodyMassIndexForAge && !x.IsVerified),
        "Pending alert queue must include Student B's 61m Obesity alert.");
    Check(pendingQueue.ReferenceIssues.Any(x => x.GrowthRecordId == outOfRangeResult.GrowthRecordId && x.IssueStatus == HealthService.StatusOutOfReferenceRange) &&
          pendingQueue.ReferenceIssues.Any(x => x.GrowthRecordId == missingRefResult.GrowthRecordId && x.IssueStatus == HealthService.StatusMissingReference),
        "Pending queue must include both OutOfReferenceRange and MissingReference issues.");

    await ExpectStatus(403, () => health.VerifyGrowthAlertAsync(
        principal.Id, m61Result.GrowthRecordId, GrowthIndicator.BodyMassIndexForAge,
        resolutionNote: null, resolutionStatus: HealthService.VerificationOutcomeVerified,
        createFollowUpHealthRecord: false));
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

    clock.Advance(TimeSpan.FromMinutes(2));
    var updated61 = await health.UpdateGrowthRecord(healthStaff.Id, m61Result.GrowthRecordId, m61Date, 25.8m, 110.5m, StatureMethod.StandingHeight);
    Check(updated61.Assessments.Any(x => x.Indicator == GrowthIndicator.BodyMassIndexForAge && x.IsAlert),
        "Updated 61m record should still flag BMI Obesity alert.");
    var queueAfterUpdate = await health.GetPendingGrowthAlertsAsync(healthStaff.Id, includeVerified: false);
    Check(queueAfterUpdate.GrowthAlerts.Any(x => x.GrowthRecordId == m61Result.GrowthRecordId && x.Indicator == GrowthIndicator.BodyMassIndexForAge),
        "Editing a verified measurement should return its alert to pending queue.");

    // 9. Dashboard summary for Issue #16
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

    // =========================================================================
    // PART B: ISSUE #13 — INGREDIENTS, STOCK, NUTRITION TARGETS & WEEKLY MENUS
    // =========================================================================

    // 10. Ingredient CRUD, duplicate check (409), stock-in, stock-out & negative-stock block (409)
    var ingSpecs = new (string Key, string Name, decimal Kcal, decimal P, decimal L, decimal G, decimal Stock, string DeclaredAllergens)[]
    {
        ("rice",     "Gạo tẻ Smoke",            350m,  8.0m,   1.0m, 77.0m, 5000m, AllergenCatalog.NoneToken),
        ("pork",     "Thịt thăn heo Smoke",     143m, 21.0m,   6.5m,  0.0m, 3000m, AllergenCatalog.NoneToken),
        ("chicken",  "Thịt ức gà Smoke",        165m, 23.0m,   8.0m,  0.0m, 3000m, AllergenCatalog.NoneToken),
        ("shrimp",   "Tôm biển tươi Smoke",      90m, 19.0m,   1.5m,  0.0m, 1000m, "SHELLFISH"),
        ("egg",      "Trứng gà Smoke",          155m, 13.0m,  11.0m,  1.0m, 2000m, "EGG"),
        ("milk",     "Sữa bò tươi Smoke",        62m,  3.2m,   3.5m,  4.5m, 4000m, "COW_MILK"),
        ("oil",      "Dầu ăn thực vật Smoke",   900m,  0.0m, 100.0m,  0.0m, 2000m, AllergenCatalog.NoneToken),
        ("peanutoil","Dầu đậu phộng Smoke",     884m,  0.0m,  98.0m,  0.0m,   20m, "PEANUT"), // intentionally low stock to verify shortage detection
        ("pumpkin",  "Bí đỏ Smoke",              26m,  1.0m,   0.1m,  5.5m, 2000m, AllergenCatalog.NoneToken),
        ("carrot",   "Cà rốt Smoke",             41m,  1.0m,   0.2m,  8.8m, 2000m, AllergenCatalog.NoneToken),
        ("greens",   "Rau cải ngọt Smoke",       18m,  2.0m,   0.2m,  2.0m, 2000m, AllergenCatalog.NoneToken),
        ("banana",   "Chuối chín Smoke",         89m,  1.1m,   0.3m, 20.5m, 2000m, AllergenCatalog.NoneToken)
    };

    var ingIds = new Dictionary<string, long>();
    foreach (var spec in ingSpecs)
    {
        var created = await nutrition.CreateIngredientAsync(healthStaff.Id, spec.Name, spec.Kcal, spec.P, spec.L, spec.G, spec.DeclaredAllergens);
        createdIngredientIds.Add(created.Id);
        ingIds[spec.Key] = created.Id;
        await nutrition.RecordIngredientMovementAsync(healthStaff.Id, created.Id, spec.Stock, "Nhập kho đầu kỳ smoke test");
    }

    // Duplicate ingredient name -> 409, negative nutrition -> 400
    await ExpectStatus(409, () => nutrition.CreateIngredientAsync(healthStaff.Id, "gạo tẻ smoke", 350m, 8m, 1m, 77m, AllergenCatalog.NoneToken));
    await ExpectStatus(400, () => nutrition.CreateIngredientAsync(healthStaff.Id, "Nguyên liệu âm", -10m, 1m, 1m, 1m));
    await nutrition.UpdateIngredientAsync(healthStaff.Id, ingIds["rice"], "Gạo tẻ Smoke", 350m, 8.0m, 1.0m, 77.0m, AllergenCatalog.NoneToken);

    // Stock-out within balance succeeds; stock-out exceeding balance -> 409
    var stockOut = await nutrition.RecordIngredientMovementAsync(healthStaff.Id, ingIds["rice"], -500m, "Xuất nấu thử");
    Check(stockOut.PreviousStockGrams == 5000m && stockOut.CurrentStockGrams == 4500m && stockOut.MovementType == NutritionService.MovementTypeStockOut,
        $"Expected stock 5000 -> 4500, got {stockOut.PreviousStockGrams} -> {stockOut.CurrentStockGrams}.");
    await ExpectStatus(409, () => nutrition.RecordIngredientMovementAsync(healthStaff.Id, ingIds["rice"], -5000m, "Xuất vượt tồn"));
    var movHistory = await nutrition.GetIngredientMovementsAsync(healthStaff.Id, ingIds["rice"]);
    Check(movHistory.Ingredient.CurrentStockGrams == 4500m && movHistory.Movements.Count == 2,
        "Movement history should reflect exact stock balance and 2 entries.");
    Check(await db.AuditEvents.AsNoTracking().AnyAsync(x => x.Action == NutritionService.AuditActionStockOut),
        "Stock-out must log audit event.");

    // 11. Nutrition targets for all 5 age groups & validation
    await ExpectStatus(400, () => nutrition.UpsertNutritionTargetAsync(healthStaff.Id, ageGroupMam.Id, schoolYear.StartsOn, 700, 600, 13, 20, 25, 35, 50, 60));
    await ExpectStatus(400, () => nutrition.UpsertNutritionTargetAsync(healthStaff.Id, ageGroupMam.Id, schoolYear.StartsOn, 615, 726, 25, 20, 25, 35, 50, 60));

    createdTargetIds.Add((await nutrition.UpsertNutritionTargetAsync(healthStaff.Id, ageGroupNhaTre.Id, schoolYear.StartsOn, 550, 650, 13, 20, 30, 40, 45, 55)).Id);
    createdTargetIds.Add((await nutrition.UpsertNutritionTargetAsync(healthStaff.Id, ageGroupNho.Id,    schoolYear.StartsOn, 600, 700, 13, 20, 30, 40, 45, 55)).Id);
    createdTargetIds.Add((await nutrition.UpsertNutritionTargetAsync(healthStaff.Id, ageGroupMam.Id,    schoolYear.StartsOn, 615, 726, 13, 20, 25, 35, 50, 60)).Id);
    createdTargetIds.Add((await nutrition.UpsertNutritionTargetAsync(healthStaff.Id, ageGroupChoi.Id,   schoolYear.StartsOn, 650, 760, 13, 20, 25, 35, 50, 60)).Id);
    createdTargetIds.Add((await nutrition.UpsertNutritionTargetAsync(healthStaff.Id, ageGroupLa.Id,     schoolYear.StartsOn, 680, 800, 13, 20, 25, 35, 50, 60)).Id);

    // 12. Weekly menus for ALL 5 age groups & exact hand-calculation verification (docs/dinh-duong-doi-chieu.md)
    var monday = new DateOnly(2026, 12, 21); // Monday
    var tuesday = monday.AddDays(1);
    await ExpectStatus(400, () => menus.CreateWeeklyMenuAsync(healthStaff.Id, ageGroupMam.Id, tuesday)); // non-Monday -> 400

    PortionIngredientInput P(string key, decimal g) => new(ingIds[key], g);

    async Task<WeeklyMenuDetail> SubmitAndApprove(long menuId)
    {
        var draft = await menus.GetWeeklyMenuDetailAsync(healthStaff.Id, menuId);
        foreach (var item in draft.AllergyWarnings.SelectMany(w => w.MatchedItems.Select(i => (w.StudentId, i.PortionId))).Distinct())
            await menus.SaveStudentSubstitutionAsync(healthStaff.Id, menuId, item.StudentId, item.PortionId, "Cháo gà nấu riêng", default);
        await menus.SubmitForApprovalAsync(healthStaff.Id, menuId);
        return await menus.SetPublishStatusAsync(principal.Id, menuId, publish: true);
    }

    async Task<WeeklyMenuDetail> BuildAndVerifyMenu(
        long groupId,
        (DateOnly Date, MealSlot Slot, string Dish, PortionIngredientInput[] Items)[] portions,
        decimal expMonKcal, decimal expMonP, decimal expMonL, decimal expMonG,
        decimal expTueKcal, decimal expTueP, decimal expTueL, decimal expTueG,
        string expTueKcalStatus, string expTueLStatus, string expTueGStatus,
        bool publish)
    {
        var created = await menus.CreateWeeklyMenuAsync(healthStaff.Id, groupId, monday);
        createdMenuIds.Add(created.Id);
        foreach (var p in portions)
            await menus.AddPortionAsync(healthStaff.Id, created.Id, p.Date, p.Slot, p.Dish, p.Items);
        if (publish)
            await SubmitAndApprove(created.Id);

        var detail = await menus.GetWeeklyMenuDetailAsync(healthStaff.Id, created.Id);
        var mon = detail.Days[0];
        var tue = detail.Days[1];

        CheckClose(mon.Totals.Kcal, expMonKcal, $"Group {groupId} Mon Kcal");
        CheckClose(mon.Totals.ProteinPercent, expMonP, $"Group {groupId} Mon %P");
        CheckClose(mon.Totals.FatPercent, expMonL, $"Group {groupId} Mon %L");
        CheckClose(mon.Totals.CarbohydratePercent, expMonG, $"Group {groupId} Mon %G");
        Check(mon.TargetComparison.AllInRange, $"Group {groupId} Mon must be 4/4 InRange, got OutOfRange={mon.TargetComparison.OutOfRangeCount}.");

        CheckClose(tue.Totals.Kcal, expTueKcal, $"Group {groupId} Tue Kcal");
        CheckClose(tue.Totals.ProteinPercent, expTueP, $"Group {groupId} Tue %P");
        CheckClose(tue.Totals.FatPercent, expTueL, $"Group {groupId} Tue %L");
        CheckClose(tue.Totals.CarbohydratePercent, expTueG, $"Group {groupId} Tue %G");
        Check(tue.TargetComparison.EnergyKcal?.Status == expTueKcalStatus, $"Group {groupId} Tue Kcal expected {expTueKcalStatus}, got {tue.TargetComparison.EnergyKcal?.Status}.");
        Check(tue.TargetComparison.FatPercent?.Status == expTueLStatus, $"Group {groupId} Tue %L expected {expTueLStatus}, got {tue.TargetComparison.FatPercent?.Status}.");
        Check(tue.TargetComparison.CarbohydratePercent?.Status == expTueGStatus, $"Group {groupId} Tue %G expected {expTueGStatus}, got {tue.TargetComparison.CarbohydratePercent?.Status}.");
        return detail;
    }

    // 5/5 Age Groups exact hand-calculated verification:
    await BuildAndVerifyMenu(ageGroupNhaTre.Id, [
        (monday, MealSlot.Breakfast, "Cháo thịt heo bí đỏ", [P("rice", 40), P("pork", 35), P("pumpkin", 30), P("oil", 8)]),
        (monday, MealSlot.Lunch, "Cháo ức gà cà rốt", [P("rice", 45), P("chicken", 35), P("carrot", 30), P("oil", 8)]),
        (monday, MealSlot.AfternoonSnack, "Sữa tươi & chuối", [P("milk", 80), P("banana", 30)]),
        (tuesday, MealSlot.Breakfast, "Cháo trắng bí đỏ", [P("rice", 45), P("pumpkin", 30)]),
        (tuesday, MealSlot.Lunch, "Cháo tôm rau cải", [P("rice", 45), P("shrimp", 25), P("greens", 25)]),
        (tuesday, MealSlot.AfternoonSnack, "Chuối chín", [P("banana", 60)])
    ], 645.70m, 15.94m, 34.76m, 49.31m, 403.20m, 13.33m, 3.43m, 83.24m,
       MenuPlanningService.RangeStatusBelowMin, MenuPlanningService.RangeStatusBelowMin, MenuPlanningService.RangeStatusAboveMax, publish: true);

    await BuildAndVerifyMenu(ageGroupNho.Id, [
        (monday, MealSlot.Breakfast, "Cháo thịt heo cà rốt", [P("rice", 45), P("pork", 35), P("carrot", 30), P("oil", 8)]),
        (monday, MealSlot.Lunch, "Cơm nát ức gà bí đỏ", [P("rice", 45), P("chicken", 40), P("pumpkin", 35), P("oil", 8)]),
        (monday, MealSlot.AfternoonSnack, "Sữa tươi & chuối", [P("milk", 100), P("banana", 30)]),
        (tuesday, MealSlot.Breakfast, "Cháo trứng rau cải", [P("rice", 45), P("egg", 30), P("greens", 30)]),
        (tuesday, MealSlot.Lunch, "Cơm nát tôm bí đỏ", [P("rice", 45), P("shrimp", 30), P("pumpkin", 30)]),
        (tuesday, MealSlot.AfternoonSnack, "Chuối chín", [P("banana", 60)])
    ], 685.15m, 16.33m, 34.27m, 49.40m, 455.10m, 16.16m, 9.75m, 74.09m,
       MenuPlanningService.RangeStatusBelowMin, MenuPlanningService.RangeStatusBelowMin, MenuPlanningService.RangeStatusAboveMax, publish: true);

    // GMAM menu (has Student A in Class A allergic to Đậu phộng AND Student A2 in Class A2 allergic to Tôm biển!)
    var mamMenu = await BuildAndVerifyMenu(ageGroupMam.Id, [
        (monday, MealSlot.Breakfast, "Cháo thịt heo rau cải", [P("rice", 45), P("pork", 35), P("greens", 30), P("oil", 6)]),
        (monday, MealSlot.Lunch, "Cơm ức gà kho cà rốt", [P("rice", 55), P("chicken", 40), P("carrot", 35), P("oil", 6)]),
        (monday, MealSlot.AfternoonSnack, "Sữa tươi & chuối", [P("milk", 100), P("banana", 40)]),
        (tuesday, MealSlot.Breakfast, "Cháo tôm biển dầu đậu phộng", [P("rice", 55), P("shrimp", 40), P("peanutoil", 15)]),
        (tuesday, MealSlot.Lunch, "Cơm trứng chiên dầu đậu phộng & canh bí đỏ", [P("rice", 65), P("egg", 60), P("pumpkin", 40), P("peanutoil", 18)]),
        (tuesday, MealSlot.AfternoonSnack, "Sữa tươi & chuối", [P("milk", 120), P("banana", 50)])
    ], 691.40m, 16.89m, 28.98m, 54.13m, 970.02m, 12.30m, 41.93m, 45.77m,
       MenuPlanningService.RangeStatusAboveMax, MenuPlanningService.RangeStatusAboveMax, MenuPlanningService.RangeStatusBelowMin, publish: false);

    // Duplicate menu for same AgeGroup + Monday -> 409; out-of-week ServesOn -> 400
    await ExpectStatus(409, () => menus.CreateWeeklyMenuAsync(healthStaff.Id, ageGroupMam.Id, monday));
    await ExpectStatus(400, () => menus.AddPortionAsync(healthStaff.Id, mamMenu.Id, monday.AddDays(7), MealSlot.Lunch, "Ngoài tuần", [P("rice", 50)]));

    // Draft menu must NOT be readable by Teacher or Guardian (403)
    await ExpectStatus(403, () => menus.GetWeeklyMenuDetailAsync(teacherA.Id, mamMenu.Id));
    await ExpectStatus(403, () => menus.GetWeeklyMenuDetailAsync(guardianA.Id, mamMenu.Id));

    // Publish GMAM menu
    await ExpectStatus(403, () => menus.SetPublishStatusAsync(healthStaff.Id, mamMenu.Id, publish: true));
    await ExpectStatus(409, () => menus.SetPublishStatusAsync(principal.Id, mamMenu.Id, publish: true));
    await ExpectStatus(409, () => menus.SubmitForApprovalAsync(healthStaff.Id, mamMenu.Id));
    mamMenu = await SubmitAndApprove(mamMenu.Id);

    await BuildAndVerifyMenu(ageGroupChoi.Id, [
        (monday, MealSlot.Breakfast, "Cháo thịt heo bí đỏ", [P("rice", 50), P("pork", 35), P("pumpkin", 35), P("oil", 6)]),
        (monday, MealSlot.Lunch, "Cơm ức gà kho cà rốt", [P("rice", 60), P("chicken", 45), P("carrot", 35), P("oil", 6)]),
        (monday, MealSlot.AfternoonSnack, "Sữa tươi & chuối", [P("milk", 100), P("banana", 45)]),
        (tuesday, MealSlot.Breakfast, "Cháo thịt heo rau cải", [P("rice", 45), P("pork", 30), P("greens", 30)]),
        (tuesday, MealSlot.Lunch, "Cơm tôm biển canh bí đỏ", [P("rice", 55), P("shrimp", 35), P("pumpkin", 35)]),
        (tuesday, MealSlot.AfternoonSnack, "Chuối chín", [P("banana", 60)])
    ], 742.80m, 16.66m, 27.56m, 55.78m, 492.30m, 18.37m, 6.87m, 74.76m,
       MenuPlanningService.RangeStatusBelowMin, MenuPlanningService.RangeStatusBelowMin, MenuPlanningService.RangeStatusAboveMax, publish: true);

    var laMenu = await BuildAndVerifyMenu(ageGroupLa.Id, [
        (monday, MealSlot.Breakfast, "Cháo thịt heo bí đỏ", [P("rice", 50), P("pork", 40), P("pumpkin", 40), P("oil", 7)]),
        (monday, MealSlot.Lunch, "Cơm ức gà cà rốt & canh rau cải", [P("rice", 60), P("chicken", 45), P("carrot", 40), P("greens", 30), P("oil", 7)]),
        (monday, MealSlot.AfternoonSnack, "Trứng gà luộc & chuối", [P("egg", 40), P("banana", 60)]),
        (tuesday, MealSlot.Breakfast, "Cháo trứng sữa bò tươi", [P("rice", 55), P("egg", 55), P("milk", 150), P("oil", 12)]),
        (tuesday, MealSlot.Lunch, "Cơm thịt heo chiên & canh cà rốt", [P("rice", 70), P("pork", 60), P("carrot", 40), P("oil", 15)]),
        (tuesday, MealSlot.AfternoonSnack, "Sữa bò tươi & chuối", [P("milk", 150), P("banana", 60)])
    ], 790.05m, 17.66m, 29.74m, 52.61m, 1107.35m, 14.60m, 39.81m, 45.58m,
       MenuPlanningService.RangeStatusAboveMax, MenuPlanningService.RangeStatusAboveMax, MenuPlanningService.RangeStatusBelowMin, publish: true);

    // Verify stock shortage detection on GMAM (peanutoil: 33g/child * 2 children = 66g needed, stock = 20g -> shortage 46g)
    var peanutDemand = mamMenu.IngredientDemands.Single(x => x.IngredientId == ingIds["peanutoil"]);
    Check(!peanutDemand.IsSufficient && peanutDemand.ShortageGrams == 46m,
        $"Expected peanut oil shortage of 46g (66g needed vs 20g stock), got shortage={peanutDemand.ShortageGrams}.");

    // 13. Role-scoped allergy warnings & write protection (Issue #13)
    // HealthStaff & Principal see BOTH Student A (Class A) and Student A2 (Class A2) in GMAM
    var staffMamView = await menus.GetWeeklyMenuDetailAsync(healthStaff.Id, mamMenu.Id);
    var principalMamView = await menus.GetWeeklyMenuDetailAsync(principal.Id, mamMenu.Id);
    Check(staffMamView.AllergenCheckStatus == MenuPlanningService.AllergenCheckVerified && staffMamView.UnverifiedAllergenIngredients.Count == 0,
        $"Expected Verified allergen check status when all ingredients are declared, got {staffMamView.AllergenCheckStatus} ({staffMamView.UnverifiedAllergenIngredients.Count} unverified).");
    Check(staffMamView.AllergyWarnings.Any(w => w.StudentId == studentA.Id && w.Allergen == "Đậu phộng" && w.MatchedItems.All(m => m.MatchSource == AllergenCatalog.MatchSourceDeclared && m.MatchedCanonicalCode == "PEANUT")) &&
          staffMamView.AllergyWarnings.Any(w => w.StudentId == studentA2.Id && w.Allergen == "Tôm biển" && w.MatchedItems.All(m => m.MatchSource == AllergenCatalog.MatchSourceDeclared && m.MatchedCanonicalCode == "SHELLFISH")),
        "Health staff must see canonical declared allergy warnings for BOTH Class A and Class A2 students in GMAM.");
    Check(principalMamView.AllergyWarnings.Count == 2, "Principal must see allergy warnings for both classes.");

    // Teacher A (only assigned to Class A) sees ONLY Student A, NOT Student A2, and gets 403 on GLA menu
    var teacherAMamView = await menus.GetWeeklyMenuDetailAsync(teacherA.Id, mamMenu.Id);
    Check(teacherAMamView.AllergyWarnings.Count == 1 && teacherAMamView.AllergyWarnings[0].StudentId == studentA.Id,
        "Teacher A must see ONLY Class A student's allergy warning (not Class A2).");
    Check(teacherAMamView.IngredientDemands.Count == 0, "Teacher must not receive internal warehouse stock demand.");
    await ExpectStatus(403, () => menus.GetWeeklyMenuDetailAsync(teacherA.Id, laMenu.Id));

    // Guardian A (parent of Student A only) sees ONLY Student A, NOT Student A2; gets 403 on GLA menu & all write ops
    var guardianAMamView = await menus.GetWeeklyMenuDetailAsync(guardianA.Id, mamMenu.Id);
    Check(guardianAMamView.AllergyWarnings.Count == 1 && guardianAMamView.AllergyWarnings[0].StudentId == studentA.Id,
        "Guardian A must see ONLY their own child's allergy warning.");
    Check(guardianAMamView.IngredientDemands.Count == 0, "Guardian must not receive internal warehouse stock demand.");
    await ExpectStatus(403, () => menus.GetWeeklyMenuDetailAsync(guardianA.Id, laMenu.Id));

    // Guardian B (parent of Student B in GLA & Student A2 in GMAM) sees Student B's Sữa bò allergy on GLA
    var guardianBLaView = await menus.GetWeeklyMenuDetailAsync(guardianB.Id, laMenu.Id);
    Check(guardianBLaView.AllergyWarnings.Count == 1 &&
          guardianBLaView.AllergyWarnings[0].StudentId == studentB.Id &&
          guardianBLaView.AllergyWarnings[0].Allergen == "Sữa bò" &&
          guardianBLaView.AllergyWarnings[0].MatchedItems.Count == 2,
        "Guardian B must see Student B's Sữa bò allergy matched in both Breakfast and AfternoonSnack.");

    // Guardian & Teacher blocked (403) from all inventory / target / menu write operations
    await ExpectStatus(403, () => nutrition.ListIngredientsAsync(guardianA.Id));
    await ExpectStatus(403, () => nutrition.CreateIngredientAsync(guardianA.Id, "Unauthorized", 100, 1, 1, 1));
    await ExpectStatus(403, () => nutrition.RecordIngredientMovementAsync(guardianA.Id, ingIds["rice"], 100, "Hack"));
    await ExpectStatus(403, () => nutrition.ListNutritionTargetsAsync(guardianA.Id));
    await ExpectStatus(403, () => nutrition.UpsertNutritionTargetAsync(guardianA.Id, ageGroupMam.Id, day, 600, 700, 13, 20, 25, 35, 50, 60));
    await ExpectStatus(403, () => menus.CreateWeeklyMenuAsync(guardianA.Id, ageGroupMam.Id, monday.AddDays(7)));
    await ExpectStatus(403, () => menus.AddPortionAsync(guardianA.Id, mamMenu.Id, monday, MealSlot.Lunch, "Hack", [P("rice", 50)]));
    await ExpectStatus(403, () => menus.SetPublishStatusAsync(teacherA.Id, mamMenu.Id, publish: false));
    await ExpectStatus(403, () => menus.GetWeeklyMenuDetailAsync(outsider.Id, mamMenu.Id));

    // 14. Standardized allergen synonyms ("lạc" <-> "đậu phộng"), compound ingredients & missing-declaration NeedsReview status (PR #30 review)
    var nextMonday = monday.AddDays(7);
    var allergenTestMenu = await menus.CreateWeeklyMenuAsync(healthStaff.Id, ageGroupMam.Id, nextMonday);
    createdMenuIds.Add(allergenTestMenu.Id);

    // 14a. Synonym match ("Lạc nhân rang Smoke" without declaration matches studentA's "Đậu phộng" allergy via canonical PEANUT AND flags NeedsReview)
    var lacIng = await nutrition.CreateIngredientAsync(healthStaff.Id, "Lạc nhân rang Smoke", 567m, 25.8m, 49.2m, 16.1m, declaredAllergens: null);
    createdIngredientIds.Add(lacIng.Id);
    Check(lacIng.AllergenStatus == AllergenCatalog.StatusNeedsReview,
        $"Expected NeedsReview for undeclared ingredient, got {lacIng.AllergenStatus}.");

    // 14b. Compound ingredient ("Sốt đặc biệt nhà bếp Smoke") whose name hides allergens, declared as "PEANUT,SHELLFISH"
    var compoundIng = await nutrition.CreateIngredientAsync(healthStaff.Id, "Sốt đặc biệt nhà bếp Smoke", 210m, 6m, 14m, 15m, declaredAllergens: "PEANUT,SHELLFISH");
    createdIngredientIds.Add(compoundIng.Id);
    Check(compoundIng.AllergenStatus == AllergenCatalog.StatusDeclared &&
          compoundIng.DeclaredAllergens == "PEANUT,SHELLFISH",
        $"Expected Declared PEANUT,SHELLFISH on compound ingredient, got status={compoundIng.AllergenStatus}, value={compoundIng.DeclaredAllergens}.");

    // 14c. Ingredient with missing allergen info and neutral name ("Bánh quy nhà làm Smoke")
    var unverifiedIng = await nutrition.CreateIngredientAsync(healthStaff.Id, "Bánh quy nhà làm Smoke", 420m, 7m, 12m, 70m, declaredAllergens: null);
    createdIngredientIds.Add(unverifiedIng.Id);

    await menus.AddPortionAsync(healthStaff.Id, allergenTestMenu.Id, nextMonday, MealSlot.Lunch, "Cơm trộn lạc nhân", [new(ingIds["rice"], 50m), new(lacIng.Id, 10m)]);
    await menus.AddPortionAsync(healthStaff.Id, allergenTestMenu.Id, nextMonday.AddDays(1), MealSlot.Lunch, "Bún trộn sốt nhà bếp", [new(ingIds["rice"], 50m), new(compoundIng.Id, 15m)]);
    await menus.AddPortionAsync(healthStaff.Id, allergenTestMenu.Id, nextMonday.AddDays(2), MealSlot.AfternoonSnack, "Bánh quy xế chiều", [new(unverifiedIng.Id, 30m)]);
    await SubmitAndApprove(allergenTestMenu.Id);

    var allergenStaffView = await menus.GetWeeklyMenuDetailAsync(healthStaff.Id, allergenTestMenu.Id);
    Check(allergenStaffView.AllergenCheckStatus == MenuPlanningService.AllergenCheckNeedsReview,
        $"Expected menu AllergenCheckStatus=NeedsReview, got {allergenStaffView.AllergenCheckStatus}.");
    Check(allergenStaffView.UnverifiedAllergenIngredients.Any(u => u.IngredientId == lacIng.Id) &&
          allergenStaffView.UnverifiedAllergenIngredients.Any(u => u.IngredientId == unverifiedIng.Id) &&
          !allergenStaffView.UnverifiedAllergenIngredients.Any(u => u.IngredientId == compoundIng.Id),
        "UnverifiedAllergenIngredients must list exactly the ingredients missing allergen declarations.");

    // Student A ("Đậu phộng") must match BOTH "Lạc nhân rang Smoke" (CanonicalSynonym) AND "Sốt đặc biệt nhà bếp Smoke" (DeclaredAllergen)
    var studentAAllergenWarn = allergenStaffView.AllergyWarnings.Single(w => w.StudentId == studentA.Id);
    Check(studentAAllergenWarn.MatchedItems.Any(m => m.IngredientId == lacIng.Id && m.MatchSource == AllergenCatalog.MatchSourceCanonicalSynonym && m.MatchedCanonicalCode == "PEANUT"),
        "Student A (Đậu phộng) must match 'Lạc nhân rang Smoke' via CanonicalSynonym PEANUT.");
    Check(studentAAllergenWarn.MatchedItems.Any(m => m.IngredientId == compoundIng.Id && m.MatchSource == AllergenCatalog.MatchSourceDeclared && m.MatchedCanonicalCode == "PEANUT"),
        "Student A (Đậu phộng) must match compound ingredient 'Sốt đặc biệt nhà bếp Smoke' via DeclaredAllergen PEANUT.");

    // Student A2 ("Tôm biển") must match compound ingredient via DeclaredAllergen SHELLFISH (even though name doesn't contain 'tôm')
    var studentA2AllergenWarn = allergenStaffView.AllergyWarnings.Single(w => w.StudentId == studentA2.Id);
    Check(studentA2AllergenWarn.MatchedItems.Count == 1 &&
          studentA2AllergenWarn.MatchedItems[0].IngredientId == compoundIng.Id &&
          studentA2AllergenWarn.MatchedItems[0].MatchSource == AllergenCatalog.MatchSourceDeclared &&
          studentA2AllergenWarn.MatchedItems[0].MatchedCanonicalCode == "SHELLFISH",
        "Student A2 (Tôm biển) must match compound ingredient via DeclaredAllergen SHELLFISH.");

    // Role scoping still applies to synonym + compound warnings (Teacher A & Guardian A see ONLY Student A, plus NeedsReview status)
    var teacherAAllergenView = await menus.GetWeeklyMenuDetailAsync(teacherA.Id, allergenTestMenu.Id);
    var guardianAAllergenView = await menus.GetWeeklyMenuDetailAsync(guardianA.Id, allergenTestMenu.Id);
    Check(teacherAAllergenView.AllergyWarnings.Count == 1 && teacherAAllergenView.AllergyWarnings[0].StudentId == studentA.Id &&
          teacherAAllergenView.AllergenCheckStatus == MenuPlanningService.AllergenCheckNeedsReview,
        "Teacher A must see only Class A warnings and still receive NeedsReview status.");
    Check(guardianAAllergenView.AllergyWarnings.Count == 1 && guardianAAllergenView.AllergyWarnings[0].StudentId == studentA.Id &&
          guardianAAllergenView.AllergenCheckStatus == MenuPlanningService.AllergenCheckNeedsReview,
        "Guardian A must see only own child warnings and still receive NeedsReview status.");

    // 14d. Punctuation-only / invalid allergen input ("---") must NEVER be promoted to VerifiedNone; it must stay NeedsReview,
    // while explicit "NONE" (and Vietnamese equivalent) grants VerifiedNone.
    var punctNormalized = AllergenCatalog.NormalizeDeclaredAllergens("---");
    Check(punctNormalized is null &&
          AllergenCatalog.GetDeclarationStatus(punctNormalized) == AllergenCatalog.StatusNeedsReview &&
          AllergenCatalog.GetDeclarationStatus("---") == AllergenCatalog.StatusNeedsReview,
        $"Punctuation-only input '---' must normalize to null / NeedsReview, got '{punctNormalized}' ({AllergenCatalog.GetDeclarationStatus(punctNormalized)}).");
    Check(AllergenCatalog.NormalizeDeclaredAllergens("..., ;;;") is null &&
          AllergenCatalog.NormalizeDeclaredAllergens("NONE, ---") is null,
        "Punctuation-only or mixed invalid 'NONE, ---' inputs must not produce VerifiedNone.");
    Check(AllergenCatalog.NormalizeDeclaredAllergens(AllergenCatalog.NoneToken) == AllergenCatalog.NoneToken &&
          AllergenCatalog.GetDeclarationStatus(AllergenCatalog.NoneToken) == AllergenCatalog.StatusVerifiedNone &&
          AllergenCatalog.NormalizeDeclaredAllergens("không có") == AllergenCatalog.NoneToken,
        "Explicit NONE confirmation must remain VerifiedNone.");

    var updatedPunct = await nutrition.UpdateIngredientAsync(healthStaff.Id, unverifiedIng.Id, "Bánh quy nhà làm Smoke", 420m, 7m, 12m, 70m, declaredAllergens: "---");
    Check(updatedPunct.DeclaredAllergens is null && updatedPunct.AllergenStatus == AllergenCatalog.StatusNeedsReview,
        $"Updating ingredient with '---' must keep NeedsReview, got status={updatedPunct.AllergenStatus}, value={updatedPunct.DeclaredAllergens}.");
    var punctMenuView = await menus.GetWeeklyMenuDetailAsync(healthStaff.Id, allergenTestMenu.Id);
    Check(punctMenuView.AllergenCheckStatus == MenuPlanningService.AllergenCheckNeedsReview &&
          punctMenuView.UnverifiedAllergenIngredients.Any(u => u.IngredientId == unverifiedIng.Id),
        "Menu must still flag NeedsReview and list ingredient when declaredAllergens was '---'.");

    // After declaring valid allergens on the two unverified ingredients ("lạc" -> PEANUT on lacIng, explicit "NONE" on unverifiedIng), menu becomes Verified
    await nutrition.UpdateIngredientAsync(healthStaff.Id, lacIng.Id, "Lạc nhân rang Smoke", 567m, 25.8m, 49.2m, 16.1m, declaredAllergens: "lạc");
    var updatedNone = await nutrition.UpdateIngredientAsync(healthStaff.Id, unverifiedIng.Id, "Bánh quy nhà làm Smoke", 420m, 7m, 12m, 70m, declaredAllergens: AllergenCatalog.NoneToken);
    Check(updatedNone.DeclaredAllergens == AllergenCatalog.NoneToken && updatedNone.AllergenStatus == AllergenCatalog.StatusVerifiedNone,
        $"Explicit NONE update must yield VerifiedNone, got status={updatedNone.AllergenStatus}, value={updatedNone.DeclaredAllergens}.");
    var verifiedAllergenView = await menus.GetWeeklyMenuDetailAsync(healthStaff.Id, allergenTestMenu.Id);
    Check(verifiedAllergenView.AllergenCheckStatus == MenuPlanningService.AllergenCheckVerified &&
          verifiedAllergenView.UnverifiedAllergenIngredients.Count == 0,
        $"Expected Verified status after declaring allergens on all ingredients, got {verifiedAllergenView.AllergenCheckStatus} ({verifiedAllergenView.UnverifiedAllergenIngredients.Count} unverified).");

    Console.WriteLine("Care WHO health, dashboard & nutrition/menu smoke tests passed.");
}
finally
{
    db.ChangeTracker.Clear();
    if (temporarilyRemovedRef is not null)
    {
        db.GrowthReferences.Add(temporarilyRemovedRef);
        await db.SaveChangesAsync();
    }

    if (createdMenuIds.Count > 0)
    {
        var portionIds = await db.MenuPortions.Where(x => createdMenuIds.Contains(x.WeeklyMenuId)).Select(x => x.Id).ToListAsync();
        if (portionIds.Count > 0)
        {
            await db.MenuPortionIngredients.Where(x => portionIds.Contains(x.MenuPortionId)).ExecuteDeleteAsync();
            await db.MenuPortions.Where(x => portionIds.Contains(x.Id)).ExecuteDeleteAsync();
        }
        await db.WeeklyMenus.Where(x => createdMenuIds.Contains(x.Id)).ExecuteDeleteAsync();
    }

    if (createdTargetIds.Count > 0)
        await db.NutritionTargets.Where(x => createdTargetIds.Contains(x.Id)).ExecuteDeleteAsync();

    if (createdIngredientIds.Count > 0)
    {
        await db.IngredientMovements.Where(x => createdIngredientIds.Contains(x.IngredientId)).ExecuteDeleteAsync();
        await db.Ingredients.Where(x => createdIngredientIds.Contains(x.Id)).ExecuteDeleteAsync();
    }

    var studentIds = new[] { studentAId, studentA2Id, studentBId, studentCId }.Where(id => id > 0).ToArray();
    var userIds = new[] { healthStaff.Id, principal.Id, teacherA.Id, teacherB.Id, guardianA.Id, guardianB.Id, outsider.Id }
        .Where(id => id > 0).ToArray();
    var roomIds = new[] { roomAId, roomA2Id, roomBId }.Where(id => id > 0).ToArray();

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

    var agIds = new[] { ageGroupNhaTre.Id, ageGroupNho.Id, ageGroupMam.Id, ageGroupChoi.Id, ageGroupLa.Id }
        .Where(id => id > 0).ToArray();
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

static void CheckClose(decimal actual, decimal expected, string label, decimal tolerance = 0.01m)
{
    if (Math.Abs(actual - expected) > tolerance)
        throw new InvalidOperationException($"{label}: expected {expected:0.00}, got {actual:0.00} (diff={Math.Abs(actual - expected):0.00}).");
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
