using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Data;

public enum GrowthIndicator { WeightForAge, HeightForAge, WeightForHeight, BodyMassIndexForAge }
public enum GrowthReferenceAxis { AgeInDays, AgeInMonths, StatureInMillimeters }
public enum StatureMethod { RecumbentLength, StandingHeight }
public enum MealSlot { Breakfast, Lunch, AfternoonSnack }

public sealed class HealthRecord
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long RecordedById { get; set; }
    public DateOnly ExaminedOn { get; set; }
    [MaxLength(2000)] public required string Notes { get; set; }
}

public sealed class StudentAllergy
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long RecordedById { get; set; }
    [MaxLength(150)] public required string Allergen { get; set; }
    [MaxLength(1000)] public string? Instructions { get; set; }
}

public sealed class VaccinationRecord
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long RecordedById { get; set; }
    [MaxLength(150)] public required string Vaccine { get; set; }
    public int DoseNumber { get; set; }
    public DateOnly GivenOn { get; set; }
}

public sealed class GrowthRecord
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long RecordedById { get; set; }
    public DateOnly MeasuredOn { get; set; }
    [Precision(7, 3)] public decimal WeightKg { get; set; }
    [Precision(6, 2)] public decimal StatureCm { get; set; }
    public StatureMethod StatureMethod { get; set; }
}

public sealed class GrowthReference
{
    public long Id { get; set; }
    [MaxLength(48)] public required string Version { get; set; }
    public ChildSex Sex { get; set; }
    public GrowthIndicator Indicator { get; set; }
    public GrowthReferenceAxis Axis { get; set; }
    public int AxisValue { get; set; }
    [Precision(16, 9)] public decimal L { get; set; }
    [Precision(16, 9)] public decimal M { get; set; }
    [Precision(16, 9)] public decimal S { get; set; }
}

public sealed class GrowthAssessment
{
    public long GrowthRecordId { get; set; }
    public GrowthIndicator Indicator { get; set; }
    public long GrowthReferenceId { get; set; }
    [Precision(8, 4)] public decimal ZScore { get; set; }
    [MaxLength(80)] public string? AlertCategory { get; set; }
}

public sealed class Ingredient
{
    public long Id { get; set; }
    [MaxLength(120)] public required string Name { get; set; }
    [Precision(9, 3)] public decimal EnergyKcalPer100G { get; set; }
    [Precision(8, 3)] public decimal ProteinGramsPer100G { get; set; }
    [Precision(8, 3)] public decimal FatGramsPer100G { get; set; }
    [Precision(8, 3)] public decimal CarbohydrateGramsPer100G { get; set; }
    [MaxLength(500)] public string? DeclaredAllergens { get; set; }
}

public sealed class IngredientMovement
{
    public long Id { get; set; }
    public long IngredientId { get; set; }
    public long RecordedById { get; set; }
    [Precision(14, 3)] public decimal QuantityChangeGrams { get; set; }
    [MaxLength(200)] public required string Reason { get; set; }
    public DateTime RecordedAtUtc { get; set; }
}

public sealed class WeeklyMenu
{
    public long Id { get; set; }
    public long AgeGroupId { get; set; }
    public DateOnly WeekStartsOn { get; set; }
    public long CreatedById { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
}

public sealed class NutritionTarget
{
    public long Id { get; set; }
    public long AgeGroupId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public int MinEnergyKcal { get; set; }
    public int MaxEnergyKcal { get; set; }
    [Precision(5, 2)] public decimal MinProteinPercent { get; set; }
    [Precision(5, 2)] public decimal MaxProteinPercent { get; set; }
    [Precision(5, 2)] public decimal MinFatPercent { get; set; }
    [Precision(5, 2)] public decimal MaxFatPercent { get; set; }
    [Precision(5, 2)] public decimal MinCarbohydratePercent { get; set; }
    [Precision(5, 2)] public decimal MaxCarbohydratePercent { get; set; }
}

public sealed class MenuPortion
{
    public long Id { get; set; }
    public long WeeklyMenuId { get; set; }
    public DateOnly ServesOn { get; set; }
    public MealSlot Slot { get; set; }
    [MaxLength(120)] public required string DishName { get; set; }
}

public sealed class MenuPortionIngredient
{
    public long MenuPortionId { get; set; }
    public long IngredientId { get; set; }
    [Precision(9, 3)] public decimal GramsPerChild { get; set; }
}

public sealed class MenuStudentSubstitution
{
    public long MenuPortionId { get; set; }
    public long StudentId { get; set; }
    [MaxLength(120)] public required string DishName { get; set; }
}
