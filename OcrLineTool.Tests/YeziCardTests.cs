using System.Text;
using System.Text.Json;
using OcrLineTool;

namespace OcrLineTool.Tests;

public sealed class YeziCardTests
{
    private const int Issue = 147;
    private const string Source = @"C:\样例\01.01-新澳高手\晔子\sample.jpg";
    private static readonly string Config = ResultFilePaths.ConfigurationDirectory(AppContext.BaseDirectory);
    private static OcrRule[] Rules() => RuleCatalog.Load(Path.Combine(Config, "新澳高手.json"))
        .Where(rule => rule.Folder == "晔子").ToArray();
    private static OcrRule Rule(string id) => Rules().Single(rule => rule.Id == id);
    private static OcrLineEvidence Token(string text, int x, int y) => new(text, new(x, y, 100, 20), .99);
    private static OcrEvidence Evidence(string source, params OcrLineEvidence[] items) =>
        new(source, source, "sample", "sample", "default", OcrEvidenceLayout.Partition(items), items);

    [Theory]
    [InlineData("晔子杀头", "第2027147期：", "【杀：-1头-】", "开：-4头-错", "1头")]
    [InlineData("晔子杀合", "第2027147期：", "【殺：-03合-】", "开：-00合-对", "03合")]
    [InlineData("晔子杀行", "第2027147期必中四行", "【金水火土】", "开-火-对", "木行")]
    [InlineData("晔子九肖", "【147期】", "九肖{牛虎兔龙蛇马羊猴鸡}", "开猪错", "牛虎兔龙蛇马羊猴鸡")]
    [InlineData("晔子杀半波", "第2027147期：", "【杀：-綠單-】", "开：-红双-对", "绿单")]
    public void DistinguishesSameFolderCardsAndReadsTargetField(
        string id, string issueText, string field, string opening, string expected)
    {
        OcrRule[] rules = Rules();
        Assert.Equal(5, rules.Length);
        OcrRule rule = rules.Single(item => item.Id == id);
        string[] lines = ["晔子原创", issueText, field + opening];
        Assert.Equal(rule, Assert.Single(RuleEngine.FindMatches(Source, lines, rules, rules, issue: Issue)));
        foreach (string path in new[] { Source.Replace("\\晔子\\", "\\晔子备份\\"), Source.Replace("新澳高手", "蜻蜓一套") })
            Assert.Empty(RuleEngine.FindMatches(path, lines, rules, rules, issue: Issue));

        OcrLineEvidence[] tokens = [Token(field + opening, 120, 90), Token(issueText, 0, 90)];
        string? value = RuleEngine.ExtractFinalValue(Evidence(Source, tokens), Issue, rule);
        Assert.NotNull(value);
        Assert.Equal([$"{expected} {id}"], RuleEngine.FormatOutput([rule], new Dictionary<string, string> { [id] = value }));
        Assert.Equal(value, RuleEngine.ExtractFinalValue(lines, Issue, rule));
        Assert.Equal(rule, Assert.Single(RuleEngine.FindMatches(Source, lines, rules, rules, issue: Issue + 1)));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(Source, tokens), Issue + 1, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(Source.Replace("新澳高手", "蜻蜓一套"), tokens), Issue, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(Source, tokens[0] with { Box = new(120, 120, 100, 20) }, tokens[1]), Issue, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(Source, tokens[0] with { RegionId = "other" }, tokens[1]), Issue, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(Source, tokens[0] with { Confidence = .5 }, tokens[1]), Issue, rule));
    }

    [Theory]
    [InlineData("晔子杀头", "第147期：【杀：-5头-】开3头")]
    [InlineData("晔子杀头", "第147期：开3头【杀：-1头-】")]
    [InlineData("晔子杀头", "第147期：【杀：-1头-】【杀：-2头-】")]
    [InlineData("晔子杀合", "第147期：【杀：-00合-】开03合")]
    [InlineData("晔子杀行", "第147期必中四行【金金火土】开水")]
    [InlineData("晔子九肖", "【147期】九肖牛虎兔龙蛇马羊猴猴开鸡")]
    [InlineData("晔子九肖", "【147期】九肖牛虎兔龙蛇马羊猴开鸡")]
    [InlineData("晔子杀半波", "第147期：【杀：-蓝-】开绿双")]
    public void MalformedTargetCannotBorrowOtherRowsOrOpening(string id, string line)
    {
        Assert.Null(RuleEngine.ExtractFinalValue([line, "第148期：【杀：-1头-】"], Issue, Rule(id)));
        Assert.Empty(RuleEngine.FindMatches(Source, [line], [Rule(id)], issue: Issue));
    }

    [Fact]
    public void SplitTargetHeadingNeverBorrowsTheNextIssueRow()
    {
        Assert.Null(RuleEngine.ExtractFinalValue(
            ["第147期：", "第148期：【杀：-2头-】开3头"], Issue, Rule("晔子杀头")));
    }

    [Fact]
    public void SevenTailSiblingIsNotMisclassifiedAsOneOfTheFiveConfiguredCards()
    {
        OcrRule[] rules = Rules();
        string[] lines = ["晔子原创", $"{Issue}期七尾：0235679尾 开29对"];

        Assert.Empty(RuleEngine.FindMatches(Source, lines, rules, rules, issue: Issue));
    }

    [Fact]
    public void ReportsConflictingTargetRowsAndAcceptsConsistentReadings()
    {
        OcrRule rule = Rule("晔子杀头");
        OcrLineEvidence first = Token("第147期：【杀：-1头-】", 0, 30);
        OcrLineEvidence second = Token("第147期：【杀：-2头-】", 0, 30) with { ViewId = "second" };
        Assert.Equal(RuleExtractionStatus.Conflict, RuleEngine.ExtractFinalResult(Evidence(Source, first, second), Issue, rule).Status);
        Assert.Equal("1头", RuleEngine.ExtractFinalValue(Evidence(Source, first, first with { ViewId = "second" }), Issue, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(["第147期：", "第148期：", "【杀：-2头-】"], Issue, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(Source, new("第147期："), new("【杀：-2头-】")), Issue, rule));
    }

    [Fact]
    public async Task UsesAllFiveDistributionRoutesAndMirrorsNineZodiacs()
    {
        string folder = Directory.CreateTempSubdirectory("yezi-distribution-").FullName;
        try
        {
            string store = Path.Combine(folder, "directory-data.json");
            File.WriteAllText(store, """
                { "Shengxiao": { "Directories": [{ "Id": "晔子九肖", "Label": "晔子九肖" }], "Values": {} } }
                """, new UTF8Encoding(false));
            string[] routes = ["头", "合", "五行", "生肖", "半波"];
            string[] lines = ["1头 晔子杀头", "03合 晔子杀合", "木行 晔子杀行", "牛虎兔龙蛇马羊猴鸡 晔子九肖", "绿单 晔子杀半波"];
            foreach (string route in routes)
                File.WriteAllText(Path.Combine(folder, $"{Issue}期-{route}.txt"), route == "合" ? "当前合数排行\n" : "");

            DistributionResult result = await ResultDistributor.DistributeAllAsync(
                @"C:\样例\01.01-新澳高手", Issue, lines, folder, Config, store);
            Assert.Empty(result.Errors);
            Assert.Equal(lines.Length, result.DistributedLines.Count);
            for (int index = 0; index < routes.Length; index++)
                Assert.Contains(lines[index], File.ReadAllText(Path.Combine(folder, $"{Issue}期-{routes[index]}.txt")));
            Assert.Equal(1, result.NativeOcrMirror?.Written);
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(store));
            Assert.Equal("鼠狗猪", document.RootElement.GetProperty("Shengxiao").GetProperty("Values")
                .GetProperty("晔子九肖").GetString());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
