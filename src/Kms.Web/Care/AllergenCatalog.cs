using System.Globalization;
using System.Text;

namespace Kms.Web.Care;

public sealed record CanonicalAllergenInfo(
    string Code,
    string DisplayName,
    IReadOnlyList<string> Synonyms);

public sealed record AllergenMatchResult(
    bool IsMatch,
    string MatchSource,
    string MatchSourceLabel,
    string? MatchedCanonicalCode);

/// <summary>
/// Danh mục dị nguyên chuẩn hóa và bộ đối chiếu từ đồng nghĩa tiếng Việt + dị nguyên khai báo cho nguyên liệu hỗn hợp.
/// </summary>
public static class AllergenCatalog
{
    public const string NoneToken = "NONE";

    public const string StatusDeclared = "Declared";
    public const string StatusVerifiedNone = "VerifiedNone";
    public const string StatusNeedsReview = "NeedsReview";

    public const string MatchSourceDeclared = "DeclaredAllergen";
    public const string MatchSourceCanonicalSynonym = "CanonicalSynonym";
    public const string MatchSourceText = "TextMatch";

    private static readonly char[] EntrySeparators = [',', ';', '/', '|'];

    public static IReadOnlyList<CanonicalAllergenInfo> All { get; } =
    [
        new("PEANUT", "Đậu phộng / Lạc",
            ["đậu phộng", "đậu phụng", "lạc", "lạc nhân", "hạt lạc", "bơ lạc", "bơ đậu phộng", "dầu lạc", "dầu đậu phộng", "muối lạc", "peanut", "groundnut"]),
        new("SHELLFISH", "Tôm, cua & Hải sản",
            ["tôm", "tôm biển", "tôm sú", "tôm đồng", "tôm khô", "tép", "cua", "ghẹ", "mực", "nghêu", "sò", "ốc", "hàu", "hải sản", "mắm tôm", "mắm ruốc", "sa tế tôm", "shrimp", "prawn", "crab", "shellfish"]),
        new("COW_MILK", "Sữa bò & Chế phẩm sữa",
            ["sữa bò", "sữa tươi", "sữa đặc", "sữa bột", "đạm sữa bò", "bơ sữa", "bơ động vật", "phô mai", "phomai", "váng sữa", "sữa chua", "kem sữa", "whey", "casein", "lactose", "dairy", "cow milk"]),
        new("EGG", "Trứng",
            ["trứng", "trứng gà", "trứng vịt", "trứng cút", "lòng đỏ trứng", "lòng trắng trứng", "bột trứng", "mayonnaise", "egg"]),
        new("FISH", "Cá & Nước mắm cá",
            ["cá", "cá hồi", "cá thu", "cá basa", "cá lóc", "cá ngừ", "cá cơm", "chả cá", "ruốc cá", "nước mắm", "fish"]),
        new("SOY", "Đậu nành / Đậu tương",
            ["đậu nành", "đậu tương", "đậu phụ", "đậu hũ", "tàu hũ", "nước tương", "xì dầu", "sữa đậu nành", "tương bần", "soy", "soybean", "tofu"]),
        new("WHEAT_GLUTEN", "Lúa mì / Gluten",
            ["lúa mì", "bột mì", "gluten", "mì sợi", "bánh mì", "nui", "mì ý", "mì trứng", "wheat"]),
        new("SESAME", "Mè / Vừng",
            ["mè", "vừng", "hạt mè", "hạt vừng", "dầu mè", "dầu vừng", "muối vừng", "muối mè", "bơ mè", "sesame"]),
        new("TREE_NUT", "Các loại hạt cây",
            ["hạnh nhân", "óc chó", "hạt điều", "hạt dẻ", "mắc ca", "hồ đào", "hạt phỉ", "almond", "walnut", "cashew", "tree nut"])
    ];

    private static readonly Dictionary<string, CanonicalAllergenInfo> ByCode =
        All.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);

    private static readonly List<(string Code, string[] Tokens)> NormalizedSynonymIndex = BuildSynonymIndex();

    private static readonly HashSet<string> NoneAliases = new(StringComparer.Ordinal)
    {
        "none", "khong", "khong co", "khong di nguyen", "khong chua di nguyen"
    };

    public static string? NormalizeDeclaredAllergens(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.Trim();
        var wholeNormalized = NormalizeText(trimmed);
        if (string.IsNullOrEmpty(wholeNormalized))
            return null;

        var rawEntries = trimmed.Split(EntrySeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (rawEntries.Length == 0)
            return null;

        // Only grant VerifiedNone ("NONE") when the input is an explicit confirmation with no invalid/punctuation-only entries.
        if (rawEntries.Length == 1 && NoneAliases.Contains(wholeNormalized))
            return NoneToken;

        var canonical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var custom = new List<string>();
        var customSeen = new HashSet<string>(StringComparer.Ordinal);
        var sawExplicitNone = false;
        var sawInvalidEntry = false;

        foreach (var entry in rawEntries)
        {
            var norm = NormalizeText(entry);
            if (string.IsNullOrEmpty(norm))
            {
                sawInvalidEntry = true;
                continue;
            }

            if (NoneAliases.Contains(norm))
            {
                sawExplicitNone = true;
                continue;
            }

            if (ByCode.TryGetValue(entry.Trim(), out var byCode))
            {
                canonical.Add(byCode.Code);
                continue;
            }

            var resolved = ResolveCanonicalCodes(entry);
            if (resolved.Count > 0)
            {
                foreach (var code in resolved)
                    canonical.Add(code);
            }
            else if (customSeen.Add(norm))
            {
                custom.Add(entry.Trim());
            }
        }

        if (canonical.Count == 0 && custom.Count == 0)
            return sawExplicitNone && !sawInvalidEntry ? NoneToken : null;

        var ordered = canonical
            .OrderBy(c => c, StringComparer.Ordinal)
            .Concat(custom)
            .ToList();
        var joined = string.Join(",", ordered);
        if (joined.Length > 500)
            throw new CareFailure(400, "Danh sách khai báo dị nguyên không vượt quá 500 ký tự.");
        return joined;
    }

    public static string GetDeclarationStatus(string? declaredAllergens)
    {
        if (string.IsNullOrWhiteSpace(declaredAllergens))
            return StatusNeedsReview;
        var trimmed = declaredAllergens.Trim();
        if (string.Equals(trimmed, NoneToken, StringComparison.OrdinalIgnoreCase))
            return StatusVerifiedNone;
        if (string.IsNullOrEmpty(NormalizeText(trimmed)))
            return StatusNeedsReview;
        return StatusDeclared;
    }

    public static string DescribeDeclarationStatus(string status) => status switch
    {
        StatusDeclared => "Đã khai báo dị nguyên",
        StatusVerifiedNone => "Đã xác nhận không có dị nguyên",
        _ => "Chưa khai báo dị nguyên — cần kiểm tra"
    };

    public static IReadOnlyList<string> DescribeDeclaredAllergens(string? declaredAllergens)
    {
        var status = GetDeclarationStatus(declaredAllergens);
        if (status != StatusDeclared || string.IsNullOrWhiteSpace(declaredAllergens))
            return [];

        var labels = new List<string>();
        foreach (var part in declaredAllergens.Split(EntrySeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ByCode.TryGetValue(part, out var info))
                labels.Add($"{info.DisplayName} ({info.Code})");
            else
                labels.Add(part);
        }
        return labels;
    }

    public static HashSet<string> ResolveCanonicalCodes(string? text)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
            return result;

        foreach (var part in text.Split(EntrySeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ByCode.TryGetValue(part, out var byCode))
            {
                result.Add(byCode.Code);
                continue;
            }

            var tokens = Tokenize(part);
            if (tokens.Length == 0)
                continue;

            foreach (var (code, synTokens) in NormalizedSynonymIndex)
            {
                if (ContainsTokenSequence(tokens, synTokens))
                    result.Add(code);
            }
        }

        return result;
    }

    /// <summary>
    /// Đối chiếu một nguyên liệu (kèm danh sách dị nguyên khai báo) với bản ghi dị ứng của học sinh:
    /// 1. Ưu tiên khớp theo danh sách dị nguyên đã khai báo trên nguyên liệu (hỗ trợ nguyên liệu hỗn hợp như "Sốt sa tế").
    /// 2. Khớp theo mã dị nguyên chuẩn hóa & từ đồng nghĩa trên tên nguyên liệu (ví dụ "Đậu phộng" <-> "Lạc nhân rang").
    /// 3. Fallback đối chiếu theo cụm từ chuẩn hóa cho dị nguyên tùy chỉnh ngoài 9 nhóm phổ biến.
    /// </summary>
    public static AllergenMatchResult EvaluateMatch(
        string ingredientName, string? declaredAllergens, string studentAllergen)
    {
        var studentCodes = ResolveCanonicalCodes(studentAllergen);
        var studentCustomTerms = ExtractCustomTokenTerms(studentAllergen);

        // 1. Check explicitly declared allergens on the ingredient (handles compound ingredients!)
        if (GetDeclarationStatus(declaredAllergens) == StatusDeclared && !string.IsNullOrWhiteSpace(declaredAllergens))
        {
            var declaredCodes = ResolveCanonicalCodes(declaredAllergens);
            var matchedCode = studentCodes.FirstOrDefault(declaredCodes.Contains);
            if (matchedCode is not null)
            {
                return new AllergenMatchResult(
                    IsMatch: true,
                    MatchSource: MatchSourceDeclared,
                    MatchSourceLabel: $"Khớp khai báo dị nguyên ({ByCode[matchedCode].DisplayName})",
                    MatchedCanonicalCode: matchedCode);
            }

            var declaredCustomTerms = ExtractCustomTokenTerms(declaredAllergens);
            foreach (var sTerm in studentCustomTerms)
            {
                if (declaredCustomTerms.Any(dTerm => ContainsTokenSequence(dTerm, sTerm) || ContainsTokenSequence(sTerm, dTerm)))
                {
                    return new AllergenMatchResult(
                        IsMatch: true,
                        MatchSource: MatchSourceDeclared,
                        MatchSourceLabel: "Khớp khai báo dị nguyên (thành phần tùy chỉnh)",
                        MatchedCanonicalCode: null);
                }
            }
        }

        // 2. Canonical synonym match on ingredient display name (e.g., "Đậu phộng" <-> "Lạc nhân rang")
        var nameCodes = ResolveCanonicalCodes(ingredientName);
        var synMatch = studentCodes.FirstOrDefault(nameCodes.Contains);
        if (synMatch is not null)
        {
            return new AllergenMatchResult(
                IsMatch: true,
                MatchSource: MatchSourceCanonicalSynonym,
                MatchSourceLabel: $"Khớp dị nguyên chuẩn hóa / đồng nghĩa ({ByCode[synMatch].DisplayName})",
                MatchedCanonicalCode: synMatch);
        }

        // 3. Fallback token-sequence match for custom non-canonical allergens (e.g., "Dâu tây", "Mật ong")
        var ingTokens = Tokenize(ingredientName);
        if (ingTokens.Length > 0 && studentCustomTerms.Count > 0)
        {
            foreach (var sTerm in studentCustomTerms)
            {
                if (ContainsTokenSequence(ingTokens, sTerm) || ContainsTokenSequence(sTerm, ingTokens))
                {
                    return new AllergenMatchResult(
                        IsMatch: true,
                        MatchSource: MatchSourceText,
                        MatchSourceLabel: "Khớp tên nguyên liệu",
                        MatchedCanonicalCode: null);
                }
            }
        }

        return new AllergenMatchResult(false, string.Empty, string.Empty, null);
    }

    public static string NormalizeText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var lastWasSpace = false;

        foreach (var ch in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
                continue;

            var mapped = ch == 'đ' ? 'd' : ch;
            if (char.IsLetterOrDigit(mapped))
            {
                sb.Append(mapped);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    private static string[] Tokenize(string? text)
    {
        var norm = NormalizeText(text);
        return string.IsNullOrEmpty(norm)
            ? []
            : norm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private static List<string[]> ExtractCustomTokenTerms(string raw)
    {
        var terms = new List<string[]>();
        foreach (var part in raw.Split(EntrySeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ByCode.ContainsKey(part))
                continue;
            var tokens = Tokenize(part);
            if (tokens.Length > 0 && ResolveCanonicalCodes(part).Count == 0)
                terms.Add(tokens);
        }
        return terms;
    }

    private static bool ContainsTokenSequence(string[] haystack, string[] needle)
    {
        if (needle.Length == 0 || needle.Length > haystack.Length)
            return false;

        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var allMatch = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (!string.Equals(haystack[i + j], needle[j], StringComparison.Ordinal))
                {
                    allMatch = false;
                    break;
                }
            }
            if (allMatch)
                return true;
        }

        return false;
    }

    private static List<(string Code, string[] Tokens)> BuildSynonymIndex()
    {
        var list = new List<(string, string[])>();
        foreach (var item in All)
        {
            foreach (var syn in item.Synonyms)
            {
                var tokens = Tokenize(syn);
                if (tokens.Length > 0)
                    list.Add((item.Code, tokens));
            }
        }
        return list;
    }
}
