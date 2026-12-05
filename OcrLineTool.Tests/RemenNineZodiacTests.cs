using System.Text.Json;
using OcrLineTool;

namespace OcrLineTool.Tests;

// 蜻蜓一套「热门九肖」：卡面只有「339期【猪羊兔鸡蛇龙鼠虎牛】开:? 00」这种历期行，
// 没有标题文字，身份只能靠「热门九肖」子文件夹；同夹里的神话双波卡只有两个波色字，绝不能出值。
public sealed class RemenNineZodiacTests
{
    private static string Config => ResultFilePaths.ConfigurationDirectory(AppContext.BaseDirectory);
    private static IReadOnlyList<OcrRule> Catalog => RuleCatalog.Load(Path.Combine(Config, "蜻蜓一套.json"));
    private static OcrRule Rule => Catalog.Single(rule => rule.Id == "热门九肖");

    private const string NinePath = @"C:\抓图\12.5-蜻蜓一套\热门九肖\20261205_184143_d8cee43c_294497.jpg";
    private const string WavePath = @"C:\抓图\12.5-蜻蜓一套\热门九肖\20261205_184143_d8cee43c_294496.jpg";

    private static string Row(int issue, string zodiacs) => $"{issue}期【{zodiacs}】开:？00";

    // 本机 medium 对真实卡面读出的 20 行（339 行把「虎牛」读成「牛虎」，九个生肖仍各不相同）。
    private static readonly string[] RealLines =
    [
        "314期【虎鸡马狗兔鼠猴龙蛇】开:鼠31",
        "315期【马猴鼠牛龙狗羊鸡猪】开:羊48",
        "316期【羊鸡狗猪马龙兔鼠虎】开:龙03",
        "318期【鼠兔牛蛇虎龙羊猴鸡】开:蛇38",
        "319期【鼠鸡龙虎蛇猪兔牛猴】开:虎05",
        "321期【龙鸡马猴猪兔鼠虎狗】开:虎41",
        "322期【羊蛇牛鸡虎马狗龙鼠】开:鼠07",
        "324期【狗牛蛇猴兔猪羊马鼠】开:鼠43",
        "326期【牛虎狗蛇猪龙猴马鼠】开:猴23",
        "327期【狗马蛇龙猴兔羊猪虎】开:狗45",
        "328期【龙兔猪鼠牛狗虎马鸡】开:牛06",
        "329期【虎兔猪鼠牛猴羊蛇鸡】开:猪44",
        "330期【虎鸡牛猪羊蛇猴鼠龙】开:蛇26",
        "331期【兔马牛蛇鸡猴鼠狗猪】开:马13",
        "332期【猴鸡马鼠牛狗蛇兔羊】开:马13",
        "334期【羊兔猪龙狗鼠蛇猴鸡】开:羊24",
        "336期【狗羊猴牛鸡虎蛇猪鼠】开:蛇02",
        "337期【鸡龙虎兔马狗蛇鼠猴】开:蛇02",
        "338期【猪鼠羊牛狗鸡猴龙兔】开:牛42",
        "339期【猪羊兔鸡蛇龙鼠牛虎】开：？00",
    ];

    // 同一子文件夹里的另一张卡：神话双波，只有两个波色字。
    private static readonly string[] WaveLines =
    [
        "338期:神话双波",
        "【蓝波绿波】开:牛42准",
        "339期:神话双波【蓝波绿波】开:？00准",
    ];

    private static OcrEvidence Evidence(IEnumerable<string> lines)
    {
        OcrLineEvidence[] items = lines
            .Select((line, index) => new OcrLineEvidence(line, new(4, 10 + index * 34, 322, 21), .99))
            .ToArray();
        return new OcrEvidence("source", "input", "hash", "hash", "paddle", items, items);
    }

    [Fact]
    public void RuleKeepsItsNineZodiacContract()
    {
        Assert.Equal("九肖", Rule.Type);
        Assert.Equal("热门九肖", Rule.Keyword);
        Assert.Equal("热门九肖", Rule.OutputLabel);
        Assert.Equal("热门九肖", Rule.Folder);
        Assert.True(Rule.StrictIssueBlock);
        Assert.Null(Rule.Extractor);
    }

    [Theory]
    [InlineData(339, "猪羊兔鸡蛇龙鼠牛虎")]
    [InlineData(338, "猪鼠羊牛狗鸡猴龙兔")]
    [InlineData(337, "鸡龙虎兔马狗蛇鼠猴")]
    [InlineData(314, "虎鸡马狗兔鼠猴龙蛇")]
    public void ReadsTheNineZodiacsOfTheRequestedIssue(int issue, string expected)
    {
        Assert.Equal(expected, RuleEngine.ExtractFinalValue(RealLines, issue, Rule));
        Assert.Equal(expected, RuleEngine.ExtractFinalValue(Evidence(RealLines), issue, Rule));
    }

    [Theory]
    [InlineData(335)]
    [InlineData(340)]
    [InlineData(333)]
    public void IssuesThatAreNotOnTheCardStayMissing(int issue)
    {
        Assert.Null(RuleEngine.ExtractFinalValue(RealLines, issue, Rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(RealLines), issue, Rule));
    }

    [Theory]
    [InlineData("猪羊兔鸡蛇龙鼠牛")]
    [InlineData("猪羊兔鸡蛇龙鼠猪牛")]
    [InlineData("猪羊兔鸡蛇龙鼠牛虎兔")]
    public void IncompleteOrRepeatedZodiacRowsRemainMissing(string zodiacs)
    {
        string[] lines = [Row(338, "猪鼠羊牛狗鸡猴龙兔"), Row(339, zodiacs)];
        Assert.Null(RuleEngine.ExtractFinalValue(lines, 339, Rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(lines), 339, Rule));
    }

    [Fact]
    public void TheWaveCardInTheSameFolderNeverYieldsAValue()
    {
        Assert.Null(RuleEngine.ExtractFinalValue(WaveLines, 339, Rule));
        Assert.Null(RuleEngine.ExtractFinalValue(WaveLines, 338, Rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(WaveLines), 339, Rule));
    }

    [Fact]
    public void OnlyTheRemenSubfolderBelongsToThisRule()
    {
        Assert.Equal(["热门九肖"], RuleEngine.FindMatches(NinePath, RealLines, [Rule]).Select(rule => rule.Id));
        Assert.Equal(["热门九肖"], RuleEngine.FindMatches(NinePath, RealLines, Catalog, Catalog).Select(rule => rule.Id));
        Assert.Empty(RuleEngine.FindMatches(@"C:\抓图\12.5-蜻蜓一套\四条鱼\card.jpg", RealLines, [Rule]));
        Assert.Empty(RuleEngine.FindMatches(@"C:\抓图\12.5-蜻蜓一套\神算子\card.jpg", RealLines, [Rule]));
    }

    [Fact]
    public void TheNineCardWinsTheCandidatePlanOverTheWaveCard()
    {
        var localResults = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [NinePath] = RealLines,
            [WavePath] = WaveLines,
        };
        IReadOnlyList<LocalCandidatePlan> plans = LocalCandidatePlanner.Build([NinePath, WavePath], localResults, [Rule], 339, Catalog);

        LocalCandidatePlan primary = Assert.Single(plans, plan => plan.IsPrimary);
        Assert.Equal(NinePath, primary.Path);
        Assert.Equal(["热门九肖"], primary.Rules.Select(rule => rule.Id));
        // 神话双波卡即使留作备选，也永远取不到值。
        foreach (LocalCandidatePlan plan in plans.Where(plan => !plan.IsPrimary))
            Assert.Null(RuleEngine.ExtractFinalValue(WaveLines, 339, Assert.Single(plan.Rules)));
    }

    [Fact]
    public void TheRuleTravelsWithTheZodiacDistributionSource()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(Config, "生肖分发规则.json")));
        var source = Assert.Single(config.RootElement.GetProperty("sources").EnumerateArray(),
            item => item.GetProperty("sourceGroup").GetString() == "蜻蜓一套");
        Assert.Equal(["红蜻蜓", "热门九肖"],
            source.GetProperty("labels").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal("Shengxiao", config.RootElement.GetProperty("native_ocr_kind").GetString());
    }
}
