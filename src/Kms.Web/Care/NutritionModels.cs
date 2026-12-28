using System.Text.Json.Serialization;
using Kms.Web.Data;

namespace Kms.Web.Care;

public sealed record IngredientSummary(
    long Id,
    string Name,
    decimal EnergyKcalPer100G,
    decimal ProteinGramsPer100G,
    decimal FatGramsPer100G,
    decimal CarbohydrateGramsPer100G,
    string? DeclaredAllergens,
    string AllergenStatus,
    string AllergenStatusLabel,
    IReadOnlyList<string> DeclaredAllergenLabels,
    decimal CurrentStockGrams,
    int MovementCount,
    DateTime? LastMovementAtUtc);

public sealed record IngredientMovementItem(
    long Id,
    long IngredientId,
    decimal QuantityChangeGrams,
    string MovementType,
    string Reason,
    string RecordedByName,
    DateTime RecordedAtUtc);

public sealed record IngredientMovementResult(
    long MovementId,
    long IngredientId,
    string IngredientName,
    decimal QuantityChangeGrams,
    string MovementType,
    decimal PreviousStockGrams,
    decimal CurrentStockGrams,
    string Reason,
    DateTime RecordedAtUtc);

public sealed record IngredientMovementHistory(
    IngredientSummary Ingredient,
    IReadOnlyList<IngredientMovementItem> Movements);

public sealed record NutritionTargetSummary(
    long Id,
    long AgeGroupId,
    string AgeGroupCode,
    string AgeGroupName,
    DateOnly EffectiveFrom,
    int MinEnergyKcal,
    int MaxEnergyKcal,
    decimal MinProteinPercent,
    decimal MaxProteinPercent,
    decimal MinFatPercent,
    decimal MaxFatPercent,
    decimal MinCarbohydratePercent,
    decimal MaxCarbohydratePercent,
    bool IsActive);

public sealed record AgeGroupActiveNutritionTarget(
    long AgeGroupId,
    string AgeGroupCode,
    string AgeGroupName,
    int MinimumCompletedMonths,
    int MaximumCompletedMonths,
    NutritionTargetSummary? ActiveTarget);

public sealed record NutritionTargetsOverview(
    DateOnly AsOfDate,
    IReadOnlyList<AgeGroupActiveNutritionTarget> ActiveByAgeGroup,
    IReadOnlyList<NutritionTargetSummary> History);

// --- Weekly Menu Planning, Nutrition Breakdown & Allergy Warnings ---

public sealed record PortionIngredientInput(long IngredientId, decimal GramsPerChild);

public sealed record NutritionTotals(
    decimal Kcal,
    decimal ProteinGrams,
    decimal FatGrams,
    decimal CarbohydrateGrams,
    decimal ProteinPercent,
    decimal FatPercent,
    decimal CarbohydratePercent);

public sealed record MetricRangeEvaluation(
    decimal ActualValue,
    decimal MinValue,
    decimal MaxValue,
    string Status,
    string StatusLabel);

public sealed record NutritionTargetComparison(
    bool HasTarget,
    long? NutritionTargetId,
    DateOnly? EffectiveFrom,
    MetricRangeEvaluation? EnergyKcal,
    MetricRangeEvaluation? ProteinPercent,
    MetricRangeEvaluation? FatPercent,
    MetricRangeEvaluation? CarbohydratePercent,
    bool AllInRange,
    int OutOfRangeCount,
    string? Note);

public sealed record PortionIngredientDetail(
    long IngredientId,
    string IngredientName,
    decimal GramsPerChild,
    decimal Kcal,
    decimal ProteinGrams,
    decimal FatGrams,
    decimal CarbohydrateGrams);

public sealed record MenuPortionDetail(
    long Id,
    DateOnly ServesOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] MealSlot Slot,
    string SlotLabel,
    string DishName,
    IReadOnlyList<PortionIngredientDetail> Ingredients,
    NutritionTotals Totals);

public sealed record DailyMenuNutrition(
    DateOnly Date,
    string DayOfWeekLabel,
    IReadOnlyList<MenuPortionDetail> Portions,
    NutritionTotals Totals,
    NutritionTargetComparison TargetComparison);

public sealed record WeeklyIngredientDemandItem(
    long IngredientId,
    string IngredientName,
    decimal GramsPerChildTotal,
    int ActiveStudentCount,
    decimal EstimatedTotalGrams,
    decimal CurrentStockGrams,
    decimal ShortageGrams,
    bool IsSufficient);

public sealed record MenuAllergyMatchedItem(
    long PortionId,
    DateOnly ServesOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] MealSlot Slot,
    string SlotLabel,
    string DishName,
    long IngredientId,
    string IngredientName,
    decimal GramsPerChild,
    string MatchSource,
    string MatchSourceLabel,
    string? MatchedCanonicalCode);

public sealed record MenuAllergyWarning(
    long StudentId,
    string StudentCode,
    string StudentName,
    long ClassroomId,
    string ClassroomName,
    long AllergyId,
    string Allergen,
    string? Instructions,
    IReadOnlyList<MenuAllergyMatchedItem> MatchedItems);

public sealed record UnverifiedAllergenIngredient(
    long IngredientId,
    string IngredientName,
    IReadOnlyList<string> UsedInDishes);

public sealed record WeeklyMenuListItem(
    long Id,
    long AgeGroupId,
    string AgeGroupCode,
    string AgeGroupName,
    DateOnly WeekStartsOn,
    DateOnly WeekEndsOn,
    bool IsPublished,
    DateTime? PublishedAtUtc,
    string CreatedByName,
    int PortionCount,
    int DaysPlannedCount,
    DateTime? SubmittedAtUtc = null);

public sealed record StudentMenuSubstitution(long PortionId, long StudentId, string DishName);

public sealed record WeeklyMenuDetail(
    long Id,
    long AgeGroupId,
    string AgeGroupCode,
    string AgeGroupName,
    DateOnly WeekStartsOn,
    DateOnly WeekEndsOn,
    bool IsPublished,
    DateTime? PublishedAtUtc,
    string CreatedByName,
    NutritionTargetSummary? ActiveTarget,
    IReadOnlyList<DailyMenuNutrition> Days,
    int DaysWithPortionsCount,
    NutritionTotals WeeklyAverageTotals,
    NutritionTargetComparison WeeklyAverageComparison,
    int ActiveStudentCountInAgeGroup,
    IReadOnlyList<WeeklyIngredientDemandItem> IngredientDemands,
    IReadOnlyList<MenuAllergyWarning> AllergyWarnings,
    string AllergenCheckStatus,
    string AllergenCheckSummary,
    IReadOnlyList<UnverifiedAllergenIngredient> UnverifiedAllergenIngredients,
    DateTime? SubmittedAtUtc,
    IReadOnlyList<StudentMenuSubstitution> Substitutions);
