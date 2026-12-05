using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OcrLineTool;

public static partial class RuleEngine
{
    private const string YeziExtractor = "yezi_card";
    private const string YeziElements = "金木水火土";

    private static readonly Regex YeziIssuePrefix = new(
        @"\A[【\[]?第?(?:20[0-9]{2}(?=[0-9]{3}期))?(?<issue>[0-9]{1,3})期[】\]]?[:：]?",
        RegexOptions.CultureInvariant, RegexTimeout);

    private static readonly IReadOnlyDictionary<string, Regex> YeziFields = new Dictionary<string, Regex>(StringComparer.Ordinal)
    {
        ["头"] = YeziField(@"[【\[]?杀[:：\-—]*(?<value>[0-4]头)[\-—]*[】\]]?"),
        ["合"] = YeziField(@"[【\[]?杀[:：\-—]*(?<value>(?:0[1-9]|1[0-3])合)[\-—]*[】\]]?"),
        ["色单双"] = YeziField(@"[【\[]?杀[:：\-—]*(?<value>[红蓝绿][单双])[\-—]*[】\]]?"),
        ["五行"] = YeziField($@"必中四行[【\[]?(?<value>[{YeziElements}]{{4}})[】\]]?"),
        ["九肖"] = YeziField($@"九肖[{{【\[4]?(?<value>[{Zodiac}]{{9}})[}}】\]]?")
    };

    private static Regex YeziField(string pattern) =>
        new(@"\A" + pattern + @"\z", RegexOptions.CultureInvariant, RegexTimeout);

    private static bool IsYeziPath(string path, OcrRule rule) =>
        RuleCatalog.PathBelongsToGroup(path, "新澳高手") && MatchesRuleFolder(path, rule);

    private static string? ExtractYeziValue(IEnumerable<string> lines, int? issue, OcrRule rule, bool allowSplit)
    {
        if (!YeziFields.TryGetValue(rule.Type, out Regex? field))
            return null;

        string[] rows = lines.Select(line => string.Concat(SimplifyFixedCardText(line.Normalize(NormalizationForm.FormKC))
            .Where(character => character is not (' ' or '\t')))).ToArray();
        string? value = null;
        for (int index = 0; index < rows.Length; index++)
        {
            string row = rows[index];
            Match prefix = YeziIssuePrefix.Match(row);
            if (!prefix.Success
                || !int.TryParse(prefix.Groups["issue"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int rowIssue)
                || rowIssue == 0 || (issue is int target && rowIssue != target))
                continue;

            string payload = row[prefix.Length..];
            // Small OCR can return the period heading and prediction as adjacent text blocks.
            // Positioned OCR has already assembled rows and must never join adjacent rows.
            if (allowSplit && index + 1 < rows.Length && (payload is "" or "必中四行")
                && !YeziIssuePrefix.IsMatch(rows[index + 1]))
                payload += rows[index + 1];

            int opening = payload.IndexOf('开');
            if (opening >= 0)
                payload = payload[..opening];
            Match prediction = field.Match(payload);
            if (!prediction.Success)
                continue;

            string candidate = prediction.Groups["value"].Value;
            if (rule.Type is "五行" or "九肖" && candidate.Distinct().Count() != candidate.Length)
                continue;
            if (rule.Type == "五行")
                candidate = YeziElements.Single(element => !candidate.Contains(element)).ToString();
            if (issue is null)
                return candidate;
            if (value is not null && value != candidate)
                return ConflictMarker;
            value = candidate;
        }
        return value;
    }

    private static RuleExtractionResult ExtractYeziEvidence(OcrEvidence evidence, int issue, OcrRule rule)
    {
        if (!IsYeziPath(evidence.SourcePath, rule))
            return RuleExtractionResult.Missing;

        var rows = new List<string>();
        foreach (var region in (evidence.TokenItems ?? evidence.Items).GroupBy(item => (item.ViewId, item.RegionId)))
        {
            OcrLineEvidence[] items = region.Select(item => HasTableConfidence(item)
                ? item : item with { Text = "低置信度" }).ToArray();
            rows.AddRange(items.All(item => item.Box is { Width: > 0, Height: > 0 })
                ? BuildRowMajorReading(items) : items.Select(item => item.Text));
        }
        return ToExtractionResult(ExtractYeziValue(rows, issue, rule, allowSplit: false));
    }
}
