using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kms.Web.Attendance;
using Kms.Web.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Care;

internal static class NutritionEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal static void MapNutrition(this WebApplication app)
    {
        app.MapGet("/dinh-duong", () => Results.Redirect("/thuc-don")).RequireAuthorization();

        var api = app.MapGroup("/api/care/nutrition").RequireAuthorization();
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

        // 1. Overview (role-scoped age groups & weekly menus)
        api.MapGet("/overview", Overview);

        // 2. Ingredients & Stock Movements (HealthNutritionStaff / SchoolManagement)
        api.MapGet("/ingredients", async (
            string? search, HttpContext http, NutritionService nutrition, CancellationToken ct) =>
            Results.Ok(await nutrition.ListIngredientsAsync(Actor(http), search, ct)));

        api.MapPost("/ingredients", async (
            IngredientInput input, HttpContext http, NutritionService nutrition, CancellationToken ct) =>
            Results.Ok(await nutrition.CreateIngredientAsync(
                Actor(http),
                input.Name,
                input.EnergyKcalPer100G,
                input.ProteinGramsPer100G,
                input.FatGramsPer100G,
                input.CarbohydrateGramsPer100G,
                input.DeclaredAllergens,
                ct)));

        api.MapPut("/ingredients/{id:long}", async (
            long id, IngredientInput input, HttpContext http, NutritionService nutrition, CancellationToken ct) =>
            Results.Ok(await nutrition.UpdateIngredientAsync(
                Actor(http),
                id,
                input.Name,
                input.EnergyKcalPer100G,
                input.ProteinGramsPer100G,
                input.FatGramsPer100G,
                input.CarbohydrateGramsPer100G,
                input.DeclaredAllergens,
                ct)));

        api.MapPost("/ingredients/{id:long}/movements", async (
            long id, MovementInput input, HttpContext http, NutritionService nutrition, CancellationToken ct) =>
            Results.Ok(await nutrition.RecordIngredientMovementAsync(
                Actor(http), id, input.QuantityChangeGrams, input.Reason, ct)));

        api.MapGet("/ingredients/{id:long}/movements", async (
            long id, int? limit, HttpContext http, NutritionService nutrition, CancellationToken ct) =>
            Results.Ok(await nutrition.GetIngredientMovementsAsync(Actor(http), id, limit ?? 100, ct)));

        // 3. Nutrition Targets per AgeGroup (HealthNutritionStaff / SchoolManagement)
        api.MapGet("/targets", async (
            long? ageGroupId, DateOnly? asOf, HttpContext http, NutritionService nutrition, CancellationToken ct) =>
            Results.Ok(await nutrition.ListNutritionTargetsAsync(Actor(http), ageGroupId, asOf, ct)));

        api.MapPost("/targets", async (
            NutritionTargetInput input, HttpContext http, NutritionService nutrition, CancellationToken ct) =>
            Results.Ok(await nutrition.UpsertNutritionTargetAsync(
                Actor(http),
                input.AgeGroupId,
                input.EffectiveFrom,
                input.MinEnergyKcal,
                input.MaxEnergyKcal,
                input.MinProteinPercent,
                input.MaxProteinPercent,
                input.MinFatPercent,
                input.MaxFatPercent,
                input.MinCarbohydratePercent,
                input.MaxCarbohydratePercent,
                input.TargetId,
                ct)));

        // 4. Weekly Menus & Portions
        api.MapGet("/menus/{id:long}", async (
            long id, HttpContext http, MenuPlanningService menus, CancellationToken ct) =>
            Results.Ok(await menus.GetWeeklyMenuDetailAsync(Actor(http), id, ct)));

        api.MapPost("/menus", async (
            CreateMenuInput input, HttpContext http, MenuPlanningService menus, CancellationToken ct) =>
            Results.Ok(await menus.CreateWeeklyMenuAsync(Actor(http), input.AgeGroupId, input.WeekStartsOn, ct)));

        api.MapPost("/menus/{id:long}/submit", async (
            long id, HttpContext http, MenuPlanningService menus, CancellationToken ct) =>
            Results.Ok(await menus.SubmitForApprovalAsync(Actor(http), id, ct)));

        api.MapPut("/menus/{id:long}/substitutions", async (
            long id, SubstitutionInput input, HttpContext http, MenuPlanningService menus, CancellationToken ct) =>
            Results.Ok(await menus.SaveStudentSubstitutionAsync(Actor(http), id, input.StudentId, input.PortionId, input.DishName, ct)));

        api.MapPost("/menus/{id:long}/publish", async (
            long id, HttpContext http, MenuPlanningService menus, CancellationToken ct) =>
        {
            var publish = true;
            if (http.Request.ContentLength is > 0 || http.Request.HasJsonContentType())
            {
                try
                {
                    var body = await JsonSerializer.DeserializeAsync<PublishMenuInput>(http.Request.Body, JsonOptions, ct);
                    if (body?.Publish is bool explicitFlag)
                        publish = explicitFlag;
                }
                catch (JsonException)
                {
                    throw new CareFailure(400, "Dữ liệu công bố thực đơn không đúng định dạng JSON.");
                }
            }

            return Results.Ok(await menus.SetPublishStatusAsync(Actor(http), id, publish, ct));
        });

        api.MapPost("/menus/{id:long}/portions", async (
            long id, PortionInput input, HttpContext http, MenuPlanningService menus, CancellationToken ct) =>
            Results.Ok(await menus.AddPortionAsync(
                Actor(http), id, input.ServesOn, input.Slot, input.DishName, input.Ingredients ?? [], ct)));

        api.MapPut("/menus/{id:long}/portions/{portionId:long}", async (
            long id, long portionId, PortionInput input, HttpContext http,
            KmsDbContext db, CareScope scope, MenuPlanningService menus, CancellationToken ct) =>
        {
            await scope.RequireHealthOrManagement(Actor(http), ct);
            var belongs = await db.MenuPortions.AsNoTracking()
                .AnyAsync(x => x.Id == portionId && x.WeeklyMenuId == id, ct);
            if (!belongs)
                throw new CareFailure(404, "Không tìm thấy món ăn trong thực đơn tuần này.");

            return Results.Ok(await menus.UpdatePortionAsync(
                Actor(http), portionId, input.ServesOn, input.Slot, input.DishName, input.Ingredients ?? [], ct));
        });

        api.MapDelete("/menus/{id:long}/portions/{portionId:long}", async (
            long id, long portionId, HttpContext http,
            KmsDbContext db, CareScope scope, MenuPlanningService menus, CancellationToken ct) =>
        {
            await scope.RequireHealthOrManagement(Actor(http), ct);
            var belongs = await db.MenuPortions.AsNoTracking()
                .AnyAsync(x => x.Id == portionId && x.WeeklyMenuId == id, ct);
            if (!belongs)
                throw new CareFailure(404, "Không tìm thấy món ăn trong thực đơn tuần này.");

            return Results.Ok(await menus.DeletePortionAsync(Actor(http), portionId, ct));
        });
    }

    private static async Task<IResult> Overview(
        long? ageGroupId, DateOnly? weekStartsOn,
        HttpContext http, KmsDbContext db, CareScope scope, MenuPlanningService menus, CancellationToken ct)
    {
        var actor = Actor(http);
        var today = scope.Today;
        var capabilities = await scope.GetActorCapabilitiesAsync(actor, ct);

        List<AgeGroup> allowedGroups;
        if (capabilities.CanManageHealthRecords)
        {
            allowedGroups = await db.AgeGroups.AsNoTracking()
                .OrderBy(x => x.MinimumCompletedMonths)
                .ThenBy(x => x.Code)
                .ToListAsync(ct);
        }
        else
        {
            var teacherGroupIds = await (from a in scope.Assignments(actor, today)
                                         join c in db.Classrooms.AsNoTracking() on a.ClassroomId equals c.Id
                                         select c.AgeGroupId)
                .Distinct()
                .ToListAsync(ct);

            var guardianStudentIds = await db.GuardianStudents.AsNoTracking()
                .Where(x => x.GuardianUserId == actor)
                .Select(x => x.StudentId)
                .Distinct()
                .ToListAsync(ct);

            var guardianGroupIds = guardianStudentIds.Count == 0
                ? []
                : await (from p in scope.Placements(today)
                         join c in db.Classrooms.AsNoTracking() on p.ClassroomId equals c.Id
                         where guardianStudentIds.Contains(p.StudentId)
                         select c.AgeGroupId)
                    .Distinct()
                    .ToListAsync(ct);

            var allowedIds = teacherGroupIds.Concat(guardianGroupIds).Distinct().ToList();
            allowedGroups = allowedIds.Count == 0
                ? []
                : await db.AgeGroups.AsNoTracking()
                    .Where(x => allowedIds.Contains(x.Id))
                    .OrderBy(x => x.MinimumCompletedMonths)
                    .ThenBy(x => x.Code)
                    .ToListAsync(ct);
        }

        var menuList = await menus.ListWeeklyMenusAsync(actor, ageGroupId, weekStartsOn, ct);

        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7;
        var currentMonday = today.AddDays(-daysSinceMonday);

        var notices = await db.Notifications.AsNoTracking()
            .Where(x => x.RecipientId == actor && x.EventKey.StartsWith("menu-"))
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(10)
            .Select(x => new
            {
                x.Id,
                x.EventKey,
                x.Title,
                x.Body,
                x.RelativeUrl,
                x.CreatedAtUtc
            }).ToListAsync(ct);

        return Results.Ok(new
        {
            Today = today,
            CurrentMonday = currentMonday,
            Roles = capabilities,
            AllergenCatalog = AllergenCatalog.All,
            AgeGroups = allowedGroups.Select(g => new
            {
                g.Id,
                g.Code,
                g.Name,
                g.MinimumCompletedMonths,
                g.MaximumCompletedMonths
            }),
            Menus = menuList,
            Notifications = notices
        });
    }

    private static long Actor(HttpContext http) =>
        long.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture);

    private sealed record IngredientInput(
        string? Name,
        decimal EnergyKcalPer100G,
        decimal ProteinGramsPer100G,
        decimal FatGramsPer100G,
        decimal CarbohydrateGramsPer100G,
        string? DeclaredAllergens = null);

    private sealed record MovementInput(decimal QuantityChangeGrams, string? Reason);

    private sealed record NutritionTargetInput(
        long AgeGroupId,
        DateOnly EffectiveFrom,
        int MinEnergyKcal,
        int MaxEnergyKcal,
        decimal MinProteinPercent,
        decimal MaxProteinPercent,
        decimal MinFatPercent,
        decimal MaxFatPercent,
        decimal MinCarbohydratePercent,
        decimal MaxCarbohydratePercent,
        long? TargetId = null);

    private sealed record CreateMenuInput(long AgeGroupId, DateOnly WeekStartsOn);

    private sealed record PublishMenuInput(bool? Publish);
    private sealed record SubstitutionInput(long StudentId, long PortionId, string? DishName);

    private sealed record PortionInput(
        DateOnly ServesOn,
        [property: JsonConverter(typeof(JsonStringEnumConverter))] MealSlot Slot,
        string? DishName,
        List<PortionIngredientInput>? Ingredients);
}
