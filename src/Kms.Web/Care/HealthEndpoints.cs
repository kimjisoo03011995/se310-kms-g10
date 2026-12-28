using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Care;

internal static class HealthEndpoints
{
    internal static void MapHealth(this WebApplication app)
    {
        app.MapGet("/care", () => Results.Redirect("/suc-khoe")).RequireAuthorization();

        var api = app.MapGroup("/api/care/health").RequireAuthorization();
        api.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            if (!long.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var actor) || actor <= 0)
                return Results.Unauthorized();
            try
            {
                if (HttpMethods.IsPost(http.Request.Method) ||
                    HttpMethods.IsPut(http.Request.Method) ||
                    HttpMethods.IsDelete(http.Request.Method) ||
                    HttpMethods.IsPatch(http.Request.Method))
                {
                    if (string.IsNullOrEmpty(http.Request.Headers[AttendanceEndpoints.AntiforgeryHeader]))
                        return Results.BadRequest(new { message = "Hãy tải lại trang rồi gửi biểu mẫu." });
                    await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
                }
                return await next(context);
            }
            catch (CareFailure failure)
            {
                return Results.Json(new { message = failure.Message }, statusCode: failure.Status);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new { message = "Phiên biểu mẫu không hợp lệ. Hãy tải lại trang." });
            }
            catch (BadHttpRequestException)
            {
                return Results.BadRequest(new { message = "Dữ liệu gửi lên không đúng định dạng." });
            }
        });

        // 1. Overview (role-scoped workspace)
        api.MapGet("/overview", Overview);

        // 2. Student health profile, alerts, and WHO growth chart
        api.MapGet("/students/{studentId:long}", async (
            long studentId, HttpContext http, HealthService health, CancellationToken ct) =>
            Results.Ok(await health.GetStudentHealthProfile(Actor(http), studentId, ct)));

        api.MapGet("/students/{studentId:long}/alerts", async (
            long studentId, HttpContext http, HealthService health, CancellationToken ct) =>
            Results.Ok(await health.GetStudentHealthAlerts(Actor(http), studentId, ct)));

        api.MapGet("/students/{studentId:long}/chart", async (
            long studentId, string? indicator, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            GrowthIndicator? parsedIndicator = null;
            if (!string.IsNullOrWhiteSpace(indicator))
            {
                if (!Enum.TryParse<GrowthIndicator>(indicator.Trim(), ignoreCase: true, out var ind) ||
                    !Enum.IsDefined(ind))
                    throw new CareFailure(400, "Chỉ số tăng trưởng không hợp lệ (WeightForAge, HeightForAge, WeightForHeight, BodyMassIndexForAge).");
                parsedIndicator = ind;
            }

            return Results.Ok(await health.GetStudentGrowthChartAsync(Actor(http), studentId, parsedIndicator, ct));
        });

        // 3. Health examination records CRUD
        api.MapPost("/students/{studentId:long}/records", async (
            long studentId, HealthRecordInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            var id = await health.AddHealthRecord(
                Actor(http), studentId, input.ExaminedOn, input.Notes, input.FlagAlert, ct);
            return Results.Ok(new { Id = id });
        });

        api.MapPut("/records/{recordId:long}", async (
            long recordId, HealthRecordInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            await health.UpdateHealthRecord(
                Actor(http), recordId, input.ExaminedOn, input.Notes, input.FlagAlert, ct);
            return Results.NoContent();
        });

        api.MapDelete("/records/{recordId:long}", async (
            long recordId, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            await health.DeleteHealthRecord(Actor(http), recordId, ct);
            return Results.NoContent();
        });

        // 4. Student allergies CRUD
        api.MapPost("/students/{studentId:long}/allergies", async (
            long studentId, AllergyInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            var id = await health.AddAllergy(Actor(http), studentId, input.Allergen, input.Instructions, ct);
            return Results.Ok(new { Id = id });
        });

        api.MapPut("/allergies/{allergyId:long}", async (
            long allergyId, AllergyInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            await health.UpdateAllergy(Actor(http), allergyId, input.Allergen, input.Instructions, ct);
            return Results.NoContent();
        });

        api.MapDelete("/allergies/{allergyId:long}", async (
            long allergyId, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            await health.DeleteAllergy(Actor(http), allergyId, ct);
            return Results.NoContent();
        });

        // 5. Vaccination records CRUD
        api.MapPost("/students/{studentId:long}/vaccinations", async (
            long studentId, VaccinationInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            var id = await health.AddVaccination(
                Actor(http), studentId, input.Vaccine, input.DoseNumber, input.GivenOn, ct);
            return Results.Ok(new { Id = id });
        });

        api.MapPut("/vaccinations/{vaccinationId:long}", async (
            long vaccinationId, VaccinationInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            await health.UpdateVaccination(
                Actor(http), vaccinationId, input.Vaccine, input.DoseNumber, input.GivenOn, ct);
            return Results.NoContent();
        });

        api.MapDelete("/vaccinations/{vaccinationId:long}", async (
            long vaccinationId, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            await health.DeleteVaccination(Actor(http), vaccinationId, ct);
            return Results.NoContent();
        });

        // 6. Growth measurements CRUD
        api.MapPost("/students/{studentId:long}/growth", async (
            long studentId, GrowthRecordInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            var result = await health.RecordGrowth(
                Actor(http), studentId, input.MeasuredOn, input.WeightKg, input.StatureCm, input.StatureMethod, ct);
            return Results.Ok(result);
        });

        api.MapPut("/growth/{growthRecordId:long}", async (
            long growthRecordId, GrowthRecordInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            var result = await health.UpdateGrowthRecord(
                Actor(http), growthRecordId, input.MeasuredOn, input.WeightKg, input.StatureCm, input.StatureMethod, ct);
            return Results.Ok(result);
        });

        api.MapDelete("/growth/{growthRecordId:long}", async (
            long growthRecordId, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            await health.DeleteGrowthRecord(Actor(http), growthRecordId, ct);
            return Results.NoContent();
        });

        // 7. School-wide growth alerts queue & verification (HealthNutritionStaff / SchoolManagement)
        api.MapGet("/alerts", async (
            bool? includeVerified, long? classroomId, long? ageGroupId, DateOnly? from, DateOnly? to,
            HttpContext http, HealthService health, CancellationToken ct) =>
            Results.Ok(await health.GetPendingGrowthAlertsAsync(
                Actor(http), includeVerified ?? false, classroomId, ageGroupId, from, to, ct)));

        api.MapPost("/alerts/{growthRecordId:long}/verify", async (
            long growthRecordId, VerifyAlertInput input, HttpContext http, HealthService health, CancellationToken ct) =>
        {
            var result = await health.VerifyGrowthAlertAsync(
                Actor(http),
                growthRecordId,
                input.Indicator,
                input.ResolutionNote,
                string.IsNullOrWhiteSpace(input.ResolutionStatus)
                    ? HealthService.VerificationOutcomeVerified
                    : input.ResolutionStatus,
                input.CreateFollowUpHealthRecord,
                ct);
            return Results.Ok(result);
        });

        // 8. Dashboard summary for BGH (Issue #16)
        api.MapGet("/summary", async (
            DateOnly? from, DateOnly? to, long? classroomId, long? ageGroupId,
            HttpContext http, HealthService health, CancellationToken ct) =>
            Results.Ok(await health.GetHealthDashboardSummaryAsync(
                Actor(http), from, to, classroomId, ageGroupId, ct)));
    }

    private static async Task<IResult> Overview(
        long? classroomId, long? ageGroupId,
        HttpContext http, KmsDbContext db, CareScope scope, HealthService health, CancellationToken ct)
    {
        var actor = Actor(http);
        var today = scope.Today;
        var capabilities = await scope.GetActorCapabilitiesAsync(actor, ct);

        // Enforce strict classroom boundary for non-management / non-health actors.
        if (classroomId.HasValue && !capabilities.CanManageHealthRecords)
        {
            if (!await scope.IsTeacherOfClass(actor, classroomId.Value, today, ct))
                throw new CareFailure(403, "Bạn không có quyền xem danh sách học sinh của lớp học này.");
        }

        var accessibleIds = await scope.GetAccessibleStudentIdsAsync(actor, ct);

        // Current placements joined with classroom and age group.
        var activePlacements = await (from p in scope.Placements(today)
                                      join c in db.Classrooms.AsNoTracking() on p.ClassroomId equals c.Id
                                      join ag in db.AgeGroups.AsNoTracking() on c.AgeGroupId equals ag.Id
                                      orderby p.StartsOn descending, p.Id descending
                                      select new
                                      {
                                          p.StudentId,
                                          ClassroomId = c.Id,
                                          ClassroomCode = c.Code,
                                          ClassroomName = c.Name,
                                          AgeGroupId = ag.Id,
                                          AgeGroupName = ag.Name
                                      }).ToListAsync(ct);

        var placementByStudent = activePlacements
            .GroupBy(x => x.StudentId)
            .ToDictionary(g => g.Key, g => g.First());

        var studentQuery = db.Students.AsNoTracking();
        if (accessibleIds is not null)
            studentQuery = studentQuery.Where(x => accessibleIds.Contains(x.Id));

        var rawStudents = await studentQuery
            .OrderBy(x => x.FullName)
            .ThenBy(x => x.Code)
            .Select(x => new { x.Id, x.Code, x.FullName, x.DateOfBirth, x.Sex })
            .ToListAsync(ct);

        var scopedStudents = rawStudents
            .Select(s =>
            {
                placementByStudent.TryGetValue(s.Id, out var pl);
                return new { Student = s, Placement = pl };
            })
            .Where(x =>
                (!classroomId.HasValue || x.Placement?.ClassroomId == classroomId.Value)
                && (!ageGroupId.HasValue || x.Placement?.AgeGroupId == ageGroupId.Value))
            .ToList();

        var scopedStudentIds = scopedStudents.Select(x => x.Student.Id).ToList();

        var allergyCounts = scopedStudentIds.Count == 0
            ? new Dictionary<long, int>()
            : await db.StudentAllergies.AsNoTracking()
                .Where(x => scopedStudentIds.Contains(x.StudentId))
                .GroupBy(x => x.StudentId)
                .Select(g => new { StudentId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.StudentId, x => x.Count, ct);

        var latestGrowthByStudent = scopedStudentIds.Count == 0
            ? new Dictionary<long, DateOnly>()
            : (await db.GrowthRecords.AsNoTracking()
                .Where(x => scopedStudentIds.Contains(x.StudentId))
                .GroupBy(x => x.StudentId)
                .Select(g => new { StudentId = g.Key, LatestMeasuredOn = g.Max(r => r.MeasuredOn) })
                .ToListAsync(ct))
                .ToDictionary(x => x.StudentId, x => x.LatestMeasuredOn);

        // Classrooms & age groups filter options (strictly scoped to actor).
        var classrooms = capabilities.CanManageHealthRecords
            ? await (from c in db.Classrooms.AsNoTracking()
                     join year in db.SchoolYears.AsNoTracking() on c.SchoolYearId equals year.Id
                     join ag in db.AgeGroups.AsNoTracking() on c.AgeGroupId equals ag.Id
                     where year.StartsOn <= today && year.EndsOn >= today
                     orderby c.Code
                     select new { c.Id, c.Code, c.Name, c.AgeGroupId, AgeGroupName = ag.Name })
                .ToListAsync(ct)
            : capabilities.IsAssignedTeacher
                ? await (from a in scope.Assignments(actor, today)
                         join c in db.Classrooms.AsNoTracking() on a.ClassroomId equals c.Id
                         join ag in db.AgeGroups.AsNoTracking() on c.AgeGroupId equals ag.Id
                         orderby c.Code
                         select new { c.Id, c.Code, c.Name, c.AgeGroupId, AgeGroupName = ag.Name })
                    .Distinct()
                    .ToListAsync(ct)
                : [];

        var ageGroups = capabilities.CanManageHealthRecords
            ? await db.AgeGroups.AsNoTracking()
                .OrderBy(x => x.MinimumCompletedMonths)
                .Select(x => new { x.Id, x.Code, x.Name, x.MinimumCompletedMonths, x.MaximumCompletedMonths })
                .ToListAsync(ct)
            : [];

        int? pendingAlertCount = null;
        int? pendingReferenceIssueCount = null;
        bool? hasWhoReferences = null;
        if (capabilities.CanViewSchoolAlerts)
        {
            var queue = await health.GetPendingGrowthAlertsAsync(
                actor, includeVerified: false, classroomId: classroomId, ageGroupId: ageGroupId, ct: ct);
            pendingAlertCount = queue.PendingAlertCount;
            pendingReferenceIssueCount = queue.PendingReferenceIssueCount;
            hasWhoReferences = await db.GrowthReferences.AsNoTracking().AnyAsync(ct);
        }

        var notices = await db.Notifications.AsNoTracking()
            .Where(x => x.RecipientId == actor && x.EventKey.StartsWith("health-"))
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(15)
            .Select(x => new
            {
                x.Id,
                x.EventKey,
                x.Title,
                x.Body,
                x.RelativeUrl,
                x.CreatedAtUtc,
                IsRead = x.ReadAtUtc != null
            }).ToListAsync(ct);

        var studentItems = scopedStudents.Select(x =>
        {
            var age = today >= x.Student.DateOfBirth
                ? HealthService.CalculateAge(x.Student.DateOfBirth, today)
                : new AgeAtMeasurement(0, 0, 0);
            allergyCounts.TryGetValue(x.Student.Id, out var allergyCount);
            latestGrowthByStudent.TryGetValue(x.Student.Id, out var latestMeasuredOn);
            return new
            {
                x.Student.Id,
                x.Student.Code,
                x.Student.FullName,
                x.Student.DateOfBirth,
                Sex = x.Student.Sex.ToString(),
                age.CompletedMonths,
                age.RemainingDays,
                ActiveReferenceVersion = WhoGrowthReferenceCatalog.SelectVersionForCompletedMonths(age.CompletedMonths),
                ClassroomId = x.Placement?.ClassroomId,
                ClassroomCode = x.Placement?.ClassroomCode,
                ClassroomName = x.Placement?.ClassroomName,
                AgeGroupId = x.Placement?.AgeGroupId,
                AgeGroupName = x.Placement?.AgeGroupName,
                AllergyCount = allergyCount,
                LatestMeasuredOn = latestMeasuredOn == default ? (DateOnly?)null : latestMeasuredOn
            };
        }).ToList();

        return Results.Ok(new
        {
            Today = today,
            Roles = capabilities with { CanManageHealthRecords = capabilities.IsHealthStaff },
            PendingAlertCount = pendingAlertCount,
            PendingReferenceIssueCount = pendingReferenceIssueCount,
            HasWhoReferences = hasWhoReferences,
            Classrooms = classrooms,
            AgeGroups = ageGroups,
            Students = studentItems,
            Notifications = notices
        });
    }

    private static long Actor(HttpContext http) =>
        long.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);

    private sealed record HealthRecordInput(DateOnly ExaminedOn, string? Notes, bool FlagAlert = false);

    private sealed record AllergyInput(string? Allergen, string? Instructions);

    private sealed record VaccinationInput(string? Vaccine, int DoseNumber, DateOnly GivenOn);

    private sealed record GrowthRecordInput(
        DateOnly MeasuredOn,
        decimal WeightKg,
        decimal StatureCm,
        [property: JsonConverter(typeof(JsonStringEnumConverter))] StatureMethod StatureMethod);

    private sealed record VerifyAlertInput(
        [property: JsonConverter(typeof(JsonStringEnumConverter))] GrowthIndicator Indicator,
        string? ResolutionNote = null,
        string? ResolutionStatus = null,
        bool CreateFollowUpHealthRecord = false);
}
