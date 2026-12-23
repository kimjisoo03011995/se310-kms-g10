using System.Globalization;
using System.Reflection;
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

public sealed record WhoReferenceSourceInfo(
    string Version,
    string Title,
    string OfficialUrl,
    string ScopeNote);

/// <summary>
/// Bảng tham chiếu LMS nguyên bản từ nguồn chính thức của WHO (không nội suy tuyến tính),
/// được nạp trực tiếp từ tệp embedded resource Care/Data/who-lms-official.csv:
/// - WHO-2006 (0–60 tháng): WFA (0–60 tháng), LHFA (0–23 tháng đo nằm, 24–60 tháng đo đứng), WFH (24–60 tháng, 65.0–120.0 cm bước 0.5 cm).
/// - WHO-2006-WFL (0–23 tháng): Weight-for-Length (45.0–110.0 cm bước 0.5 cm).
/// - WHO-2007 (61–120 tháng): WFA, HFA và BMI-for-Age (thay thế WFH từ mốc 61 tháng).
/// </summary>
public static class WhoGrowthReferenceCatalog
{
    public const string Who2006Version = "WHO-2006";
    public const string Who2006WflVersion = "WHO-2006-WFL";
    public const string Who2007Version = "WHO-2007";

    public const int Who2006MinMonth = 0;
    public const int Who2006MaxMonth = 60;
    public const int Who2007MinMonth = 61;
    public const int Who2007MaxMonth = 120;

    public const int WflMinStatureMm = 450;
    public const int WflMaxStatureMm = 1100;
    public const decimal WflMinStatureCm = 45.0m;
    public const decimal WflMaxStatureCm = 110.0m;

    public const int WfhMinStatureMm = 650;
    public const int WfhMaxStatureMm = 1200;
    public const decimal WfhMinStatureCm = 65.0m;
    public const decimal WfhMaxStatureCm = 120.0m;
    public const int WfhStepMm = 5;

    private const string EmbeddedCsvResourceName = "Kms.Web.Care.Data.who-lms-official.csv";

    public static IReadOnlyList<WhoReferenceSourceInfo> Sources { get; } =
    [
        new(
            Who2006Version,
            "WHO Child Growth Standards (2006) — WFA, LHFA & WFH (2–5 years)",
            "https://www.who.int/tools/child-growth-standards/standards",
            "Trẻ 0–60 tháng (WFA 0–60t, chiều dài nằm 0–23t / chiều cao đứng 24–60t, WFH 65.0–120.0 cm cho trẻ 24–60t)."),
        new(
            Who2006WflVersion,
            "WHO Child Growth Standards (2006) — Weight-for-Length (0–2 years)",
            "https://www.who.int/tools/child-growth-standards/standards/weight-for-length-height",
            "Trẻ 0–23 tháng (chiều dài nằm 45.0–110.0 cm bước 0.5 cm)."),
        new(
            Who2007Version,
            "WHO Growth Reference Data for 5–19 Years (2007) — WFA, HFA & BMI-for-Age",
            "https://www.who.int/tools/growth-reference-data-for-5to19-years/indicators",
            "Trẻ từ 61–120 tháng (WFA, HFA và BMI-for-Age thay thế WFH).")
    ];

    public static IReadOnlyList<WhoLmsRow> All { get; } = LoadOfficialCatalog();

    public static string SelectVersionForCompletedMonths(int completedMonths) =>
        completedMonths >= Who2007MinMonth ? Who2007Version : Who2006Version;

    public static string SelectVersionForIndicator(int completedMonths, GrowthIndicator indicator) =>
        indicator == GrowthIndicator.WeightForHeight && completedMonths < 24
            ? Who2006WflVersion
            : SelectVersionForCompletedMonths(completedMonths);

    public static WhoAxisBounds? TryGetAxisBounds(string version, GrowthIndicator indicator) => (version, indicator) switch
    {
        (Who2006Version, GrowthIndicator.WeightForAge) =>
            new(GrowthReferenceAxis.AgeInMonths, Who2006MinMonth, Who2006MaxMonth, $"{Who2006MinMonth}–{Who2006MaxMonth} tháng"),
        (Who2006Version, GrowthIndicator.HeightForAge) =>
            new(GrowthReferenceAxis.AgeInMonths, Who2006MinMonth, Who2006MaxMonth, $"{Who2006MinMonth}–{Who2006MaxMonth} tháng"),
        (Who2006WflVersion, GrowthIndicator.WeightForHeight) =>
            new(GrowthReferenceAxis.StatureInMillimeters, WflMinStatureMm, WflMaxStatureMm, $"{WflMinStatureCm:0.0}–{WflMaxStatureCm:0.0} cm (đo nằm < 24 tháng)"),
        (Who2006Version, GrowthIndicator.WeightForHeight) =>
            new(GrowthReferenceAxis.StatureInMillimeters, WfhMinStatureMm, WfhMaxStatureMm, $"{WfhMinStatureCm:0.0}–{WfhMaxStatureCm:0.0} cm (đo đứng 24–60 tháng)"),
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

    private static IReadOnlyList<WhoLmsRow> LoadOfficialCatalog()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(EmbeddedCsvResourceName)
            ?? throw new InvalidOperationException(
                $"Embedded WHO LMS catalog resource '{EmbeddedCsvResourceName}' was not found.");
        using var reader = new StreamReader(stream);

        var rows = new List<WhoLmsRow>(1100);
        var seen = new HashSet<(string, ChildSex, GrowthIndicator, GrowthReferenceAxis, int)>();
        var lineNo = 0;

        while (reader.ReadLine() is { } line)
        {
            lineNo++;
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                continue;
            if (line.StartsWith("Version,", StringComparison.OrdinalIgnoreCase))
                continue;

            var parts = line.Split(',');
            if (parts.Length != 8)
                throw new InvalidOperationException($"Malformed WHO LMS CSV row at line {lineNo}.");

            var version = parts[0].Trim();
            var sex = Enum.Parse<ChildSex>(parts[1].Trim(), ignoreCase: false);
            var indicator = Enum.Parse<GrowthIndicator>(parts[2].Trim(), ignoreCase: false);
            var axis = Enum.Parse<GrowthReferenceAxis>(parts[3].Trim(), ignoreCase: false);
            var axisValue = int.Parse(parts[4].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture);
            var l = decimal.Parse(parts[5].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
            var m = decimal.Parse(parts[6].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
            var s = decimal.Parse(parts[7].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

            if (!seen.Add((version, sex, indicator, axis, axisValue)))
                throw new InvalidOperationException($"Duplicate WHO LMS key at line {lineNo}: {version}/{sex}/{indicator}/{axis}/{axisValue}.");

            rows.Add(new WhoLmsRow(version, sex, indicator, axis, axisValue, l, m, s));
        }

        if (rows.Count == 0)
            throw new InvalidOperationException("WHO LMS CSV catalog is empty.");

        return rows;
    }
}
