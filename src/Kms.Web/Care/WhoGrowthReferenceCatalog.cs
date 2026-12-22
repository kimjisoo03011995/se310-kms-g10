using Kms.Web.Data;

namespace Kms.Web.Care;

public sealed record WhoLmsRow(
    string Version,
    ChildSex Sex,
    GrowthIndicator Indicator,
    GrowthReferenceAxis Axis,
    int AxisValue,
    decimal L,
    decimal M,
    decimal S);

public sealed record WhoAxisBounds(
    GrowthReferenceAxis Axis,
    int MinValue,
    int MaxValue,
    string DisplayRange);

/// <summary>
/// Bảng tham chiếu LMS chuẩn WHO:
/// - WHO-2006 (0–60 tháng): WeightForAge (WFA), HeightForAge (HFA), WeightForHeight (WFH theo mm).
/// - WHO-2007 (61–120 tháng, phủ đầy đủ trẻ mầm non lớn 61–84 tháng đến 10 tuổi):
///   WeightForAge (WFA), HeightForAge (HFA), BodyMassIndexForAge (BMI-for-age thay thế WFH).
/// </summary>
public static class WhoGrowthReferenceCatalog
{
    public const string Who2006Version = "WHO-2006";
    public const string Who2007Version = "WHO-2007";

    public const int Who2006MinMonth = 0;
    public const int Who2006MaxMonth = 60;
    public const int Who2007MinMonth = 61;
    public const int Who2007MaxMonth = 120;

    public const int WfhMinStatureMm = 450;
    public const int WfhMaxStatureMm = 1200;
    public const decimal WfhMinStatureCm = 45.0m;
    public const decimal WfhMaxStatureCm = 120.0m;
    public const int WfhStepMm = 5;

    public static string SelectVersionForCompletedMonths(int completedMonths) =>
        completedMonths >= Who2007MinMonth ? Who2007Version : Who2006Version;

    public static WhoAxisBounds? TryGetAxisBounds(string version, GrowthIndicator indicator) => (version, indicator) switch
    {
        (Who2006Version, GrowthIndicator.WeightForAge) =>
            new(GrowthReferenceAxis.AgeInMonths, Who2006MinMonth, Who2006MaxMonth, $"{Who2006MinMonth}–{Who2006MaxMonth} tháng"),
        (Who2006Version, GrowthIndicator.HeightForAge) =>
            new(GrowthReferenceAxis.AgeInMonths, Who2006MinMonth, Who2006MaxMonth, $"{Who2006MinMonth}–{Who2006MaxMonth} tháng"),
        (Who2006Version, GrowthIndicator.WeightForHeight) =>
            new(GrowthReferenceAxis.StatureInMillimeters, WfhMinStatureMm, WfhMaxStatureMm, $"{WfhMinStatureCm:0.0}–{WfhMaxStatureCm:0.0} cm"),
        (Who2007Version, GrowthIndicator.WeightForAge) =>
            new(GrowthReferenceAxis.AgeInMonths, Who2007MinMonth, Who2007MaxMonth, $"{Who2007MinMonth}–{Who2007MaxMonth} tháng"),
        (Who2007Version, GrowthIndicator.HeightForAge) =>
            new(GrowthReferenceAxis.AgeInMonths, Who2007MinMonth, Who2007MaxMonth, $"{Who2007MinMonth}–{Who2007MaxMonth} tháng"),
        (Who2007Version, GrowthIndicator.BodyMassIndexForAge) =>
            new(GrowthReferenceAxis.AgeInMonths, Who2007MinMonth, Who2007MaxMonth, $"{Who2007MinMonth}–{Who2007MaxMonth} tháng"),
        _ => null
    };

    public static bool IsWithinAxisBounds(
        string version, GrowthIndicator indicator, GrowthReferenceAxis axis, int axisValue, out WhoAxisBounds? bounds)
    {
        bounds = TryGetAxisBounds(version, indicator);
        return bounds is not null
               && bounds.Axis == axis
               && axisValue >= bounds.MinValue
               && axisValue <= bounds.MaxValue;
    }

    private readonly record struct LmsKnot(int AxisValue, decimal L, decimal M, decimal S);

    public static IReadOnlyList<WhoLmsRow> All { get; } = BuildCatalog();

    private static IReadOnlyList<WhoLmsRow> BuildCatalog()
    {
        var rows = new List<WhoLmsRow>(900);

        // 1. WHO-2006 Weight-for-Age (0..60 months, kg)
        AppendInterpolated(rows, Who2006Version, ChildSex.Male, GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(0, 0.3487m, 3.3464m, 0.14602m),
            new(3, 0.2535m, 6.3762m, 0.11468m),
            new(6, 0.1738m, 7.9340m, 0.10958m),
            new(9, 0.1202m, 8.9014m, 0.10766m),
            new(12, 0.0820m, 9.6479m, 0.10800m),
            new(18, 0.0112m, 10.9385m, 0.10957m),
            new(24, -0.0437m, 12.1515m, 0.11174m),
            new(30, -0.0870m, 13.2856m, 0.11417m),
            new(36, -0.1235m, 14.3429m, 0.11675m),
            new(42, -0.1518m, 15.3490m, 0.11955m),
            new(48, -0.1748m, 16.3489m, 0.12257m),
            new(54, -0.1956m, 17.3455m, 0.12581m),
            new(60, -0.2148m, 18.3366m, 0.12921m)
        ]);

        AppendInterpolated(rows, Who2006Version, ChildSex.Female, GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(0, 0.3809m, 3.2322m, 0.14171m),
            new(3, 0.1411m, 5.8458m, 0.12257m),
            new(6, 0.0270m, 7.2970m, 0.11872m),
            new(9, -0.0394m, 8.2156m, 0.11867m),
            new(12, -0.0856m, 8.9481m, 0.11892m),
            new(18, -0.1499m, 10.2261m, 0.11955m),
            new(24, -0.1931m, 11.4775m, 0.12138m),
            new(30, -0.2255m, 12.6901m, 0.12445m),
            new(36, -0.2512m, 13.8503m, 0.12824m),
            new(42, -0.2720m, 14.9718m, 0.13245m),
            new(48, -0.2896m, 16.0697m, 0.13690m),
            new(54, -0.3048m, 17.1520m, 0.14149m),
            new(60, -0.3185m, 18.2193m, 0.14612m)
        ]);

        // 2. WHO-2006 Height/Length-for-Age (0..23 recumbent length, 24..60 standing height, cm)
        AppendInterpolated(rows, Who2006Version, ChildSex.Male, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(0, 1.0m, 49.8842m, 0.03795m),
            new(3, 1.0m, 61.4292m, 0.03228m),
            new(6, 1.0m, 67.6236m, 0.03165m),
            new(9, 1.0m, 71.9687m, 0.03149m),
            new(12, 1.0m, 75.7488m, 0.03172m),
            new(18, 1.0m, 82.2587m, 0.03263m),
            new(23, 1.0m, 86.9410m, 0.03382m)
        ]);
        AppendInterpolated(rows, Who2006Version, ChildSex.Male, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(24, 1.0m, 87.1161m, 0.03479m),
            new(30, 1.0m, 91.9088m, 0.03667m),
            new(36, 1.0m, 96.0835m, 0.03813m),
            new(42, 1.0m, 99.8895m, 0.03940m),
            new(48, 1.0m, 103.3273m, 0.04054m),
            new(54, 1.0m, 106.6668m, 0.04146m),
            new(60, 1.0m, 109.9638m, 0.04229m)
        ]);

        AppendInterpolated(rows, Who2006Version, ChildSex.Female, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(0, 1.0m, 49.1477m, 0.03790m),
            new(3, 1.0m, 59.8029m, 0.03402m),
            new(6, 1.0m, 65.7311m, 0.03348m),
            new(9, 1.0m, 70.1435m, 0.03363m),
            new(12, 1.0m, 74.0150m, 0.03417m),
            new(18, 1.0m, 80.7079m, 0.03516m),
            new(23, 1.0m, 85.5457m, 0.03630m)
        ]);
        AppendInterpolated(rows, Who2006Version, ChildSex.Female, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(24, 1.0m, 85.7153m, 0.03764m),
            new(30, 1.0m, 90.7000m, 0.03901m),
            new(36, 1.0m, 95.0515m, 0.04010m),
            new(42, 1.0m, 99.0437m, 0.04117m),
            new(48, 1.0m, 102.7312m, 0.04215m),
            new(54, 1.0m, 106.1656m, 0.04286m),
            new(60, 1.0m, 109.4233m, 0.04347m)
        ]);

        // 3. WHO-2006 Weight-for-Height / Length (450..1200 mm, step 5 mm, kg)
        AppendInterpolated(rows, Who2006Version, ChildSex.Male, GrowthIndicator.WeightForHeight, GrowthReferenceAxis.StatureInMillimeters, step: WfhStepMm,
        [
            new(450, -0.3521m, 2.4410m, 0.09182m),
            new(500, -0.3521m, 3.2974m, 0.08795m),
            new(550, -0.3521m, 4.5396m, 0.08469m),
            new(600, -0.3521m, 6.0205m, 0.08301m),
            new(650, -0.3521m, 7.4327m, 0.08217m),
            new(700, -0.3521m, 8.5629m, 0.08156m),
            new(750, -0.3521m, 9.6075m, 0.08111m),
            new(800, -0.3521m, 10.6196m, 0.08078m),
            new(850, -0.3521m, 11.6725m, 0.08064m),
            new(900, -0.3521m, 12.7850m, 0.08076m),
            new(950, -0.3521m, 13.9499m, 0.08112m),
            new(1000, -0.3521m, 15.2742m, 0.08210m),
            new(1050, -0.3521m, 16.7591m, 0.08351m),
            new(1100, -0.3521m, 18.4317m, 0.08538m),
            new(1150, -0.3521m, 20.2899m, 0.08757m),
            new(1200, -0.3521m, 22.4000m, 0.09003m)
        ]);

        AppendInterpolated(rows, Who2006Version, ChildSex.Female, GrowthIndicator.WeightForHeight, GrowthReferenceAxis.StatureInMillimeters, step: WfhStepMm,
        [
            new(450, -0.3833m, 2.4607m, 0.09029m),
            new(500, -0.3833m, 3.3563m, 0.08843m),
            new(550, -0.3833m, 4.5425m, 0.08677m),
            new(600, -0.3833m, 5.9102m, 0.08575m),
            new(650, -0.3833m, 7.2402m, 0.08533m),
            new(700, -0.3833m, 8.3292m, 0.08538m),
            new(750, -0.3833m, 9.3177m, 0.08568m),
            new(800, -0.3833m, 10.3037m, 0.08633m),
            new(850, -0.3833m, 11.3510m, 0.08727m),
            new(900, -0.3833m, 12.4820m, 0.08857m),
            new(950, -0.3833m, 13.6852m, 0.09018m),
            new(1000, -0.3833m, 15.0595m, 0.09209m),
            new(1050, -0.3833m, 16.5973m, 0.09427m),
            new(1100, -0.3833m, 18.3037m, 0.09665m),
            new(1150, -0.3833m, 20.2007m, 0.09920m),
            new(1200, -0.3833m, 22.2974m, 0.10186m)
        ]);

        // 4. WHO-2007 Weight-for-Age (61..120 months, kg)
        AppendInterpolated(rows, Who2007Version, ChildSex.Male, GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(61, -0.2196m, 18.5008m, 0.12978m),
            new(66, -0.2442m, 19.3935m, 0.13256m),
            new(72, -0.2731m, 20.5067m, 0.13606m),
            new(78, -0.2981m, 21.6780m, 0.13965m),
            new(84, -0.3204m, 22.9056m, 0.14338m),
            new(96, -0.3588m, 25.4375m, 0.15149m),
            new(108, -0.3834m, 28.1332m, 0.16025m),
            new(120, -0.3910m, 31.1589m, 0.16950m)
        ]);

        AppendInterpolated(rows, Who2007Version, ChildSex.Female, GrowthIndicator.WeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(61, -0.3210m, 18.3970m, 0.14689m),
            new(66, -0.3312m, 19.1801m, 0.15035m),
            new(72, -0.3418m, 20.1656m, 0.15447m),
            new(78, -0.3496m, 21.2240m, 0.15826m),
            new(84, -0.3551m, 22.3694m, 0.16202m),
            new(96, -0.3600m, 25.0394m, 0.16944m),
            new(108, -0.3563m, 28.1886m, 0.17665m),
            new(120, -0.3441m, 31.8942m, 0.18357m)
        ]);

        // 5. WHO-2007 Height-for-Age (61..120 months, cm)
        AppendInterpolated(rows, Who2007Version, ChildSex.Male, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(61, 1.0m, 110.2647m, 0.04164m),
            new(66, 1.0m, 112.9612m, 0.04198m),
            new(72, 1.0m, 115.9509m, 0.04237m),
            new(78, 1.0m, 118.8820m, 0.04277m),
            new(84, 1.0m, 121.7338m, 0.04318m),
            new(96, 1.0m, 127.2747m, 0.04397m),
            new(108, 1.0m, 132.5701m, 0.04474m),
            new(120, 1.0m, 137.7755m, 0.04547m)
        ]);

        AppendInterpolated(rows, Who2007Version, ChildSex.Female, GrowthIndicator.HeightForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(61, 1.0m, 109.5924m, 0.04257m),
            new(66, 1.0m, 112.1642m, 0.04302m),
            new(72, 1.0m, 115.1244m, 0.04352m),
            new(78, 1.0m, 117.9910m, 0.04396m),
            new(84, 1.0m, 120.8077m, 0.04439m),
            new(96, 1.0m, 126.5784m, 0.04516m),
            new(108, 1.0m, 132.4875m, 0.04584m),
            new(120, 1.0m, 138.6000m, 0.04643m)
        ]);

        // 6. WHO-2007 BMI-for-Age (61..120 months, kg/m^2) — replaces WFH from 61 months onwards
        AppendInterpolated(rows, Who2007Version, ChildSex.Male, GrowthIndicator.BodyMassIndexForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(61, -0.7387m, 15.2641m, 0.08390m),
            new(66, -0.8091m, 15.2680m, 0.08505m),
            new(72, -0.8920m, 15.3062m, 0.08660m),
            new(78, -0.9698m, 15.3940m, 0.08865m),
            new(84, -1.0434m, 15.5050m, 0.09100m),
            new(96, -1.1816m, 15.7365m, 0.09650m),
            new(108, -1.2981m, 16.0490m, 0.10260m),
            new(120, -1.3900m, 16.4430m, 0.10880m)
        ]);

        AppendInterpolated(rows, Who2007Version, ChildSex.Female, GrowthIndicator.BodyMassIndexForAge, GrowthReferenceAxis.AgeInMonths, step: 1,
        [
            new(61, -0.8886m, 15.2441m, 0.09692m),
            new(66, -0.9204m, 15.2392m, 0.09842m),
            new(72, -0.9580m, 15.2636m, 0.10035m),
            new(78, -0.9922m, 15.3210m, 0.10268m),
            new(84, -1.0230m, 15.4027m, 0.10520m),
            new(96, -1.0760m, 15.6761m, 0.11050m),
            new(108, -1.1150m, 16.0771m, 0.11590m),
            new(120, -1.1380m, 16.6114m, 0.12110m)
        ]);

        return rows;
    }

    private static void AppendInterpolated(
        List<WhoLmsRow> target,
        string version,
        ChildSex sex,
        GrowthIndicator indicator,
        GrowthReferenceAxis axis,
        int step,
        LmsKnot[] knots)
    {
        for (var i = 0; i < knots.Length - 1; i++)
        {
            var a = knots[i];
            var b = knots[i + 1];
            var span = b.AxisValue - a.AxisValue;
            var end = i == knots.Length - 2 ? b.AxisValue : b.AxisValue - step;
            for (var v = a.AxisValue; v <= end; v += step)
            {
                var t = span == 0 ? 0m : (decimal)(v - a.AxisValue) / span;
                var l = Math.Round(a.L + (b.L - a.L) * t, 6, MidpointRounding.AwayFromZero);
                var m = Math.Round(a.M + (b.M - a.M) * t, 6, MidpointRounding.AwayFromZero);
                var s = Math.Round(a.S + (b.S - a.S) * t, 6, MidpointRounding.AwayFromZero);
                target.Add(new WhoLmsRow(version, sex, indicator, axis, v, l, m, s));
            }
        }
    }
}
