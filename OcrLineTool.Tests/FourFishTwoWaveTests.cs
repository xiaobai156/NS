using System.Text.Json;
using OcrLineTool;

namespace OcrLineTool.Tests;

// 蜻蜓一套「四条鱼双波」：卡面每行「334期：☆两波中特【蓝波红波】🐬开：發00准」，
// 只按本期这一行方头括号里的两个不同波色反推缺的那个。
public sealed class FourFishTwoWaveTests
{
    private static string Config => ResultFilePaths.ConfigurationDirectory(AppContext.BaseDirectory);
    private static OcrRule Rule => RuleCatalog.Load(Path.Combine(Config, "蜻蜓一套.json"))
        .Single(rule => rule.Id == "四条鱼双波");
    private static string Row(int issue, string pair) => $"{issue}期：☆两波中特【{pair}】🐬开： 發00准";
    private static OcrLineEvidence Cell(string text, int x, int y, int width = 390) => new(text, new(x, y, width, 32), .99);
    private static OcrEvidence Evidence(params OcrLineEvidence[] items) => new("source", "input", "hash", "hash", "default", items, items);

    [Fact]
    public void RuleKeepsItsWaveContract()
    {
        Assert.Equal("波", Rule.Type);
        Assert.Equal("两波中特", Rule.Keyword);
        Assert.Equal("四条鱼双波", Rule.OutputLabel);
        Assert.Equal("four_fish_two_waves", Rule.Extractor);
        Assert.Equal("四条鱼", Rule.Folder);
        Assert.True(Rule.StrictIssueBlock);
    }

    [Theory]
    [InlineData("红波蓝波", "绿波")]
    [InlineData("蓝波红波", "绿波")]
    [InlineData("红波绿波", "蓝波")]
    [InlineData("绿波红波", "蓝波")]
    [InlineData("蓝波绿波", "红波")]
    [InlineData("绿波蓝波", "红波")]
    [InlineData("藍波綠波", "红波")]
    public void InvertsOnlyTheTwoBracketedWaveNames(string pair, string expected)
    {
        Assert.Equal(expected, RuleEngine.ExtractFinalValue([Row(334, pair)], 334, Rule));
        Assert.Equal(expected, RuleEngine.ExtractFinalValue(Evidence(Cell(Row(334, pair), 0, 0, 1200)), 334, Rule));
        Assert.Null(RuleEngine.ExtractFinalValue([Row(334, pair)], 335, Rule));
    }

    [Theory]
    [InlineData("蓝波")]
    [InlineData("蓝波蓝波")]
    [InlineData("蓝波绿波红波")]
    [InlineData("蓝波+绿波")]
    [InlineData("蓝波、绿波")]
    [InlineData("蓝波绿波未知")]
    [InlineData("蓝波黄波")]
    [InlineData("蓝绿")]
    [InlineData("")]
    public void InvalidFieldsRemainMissing(string pair) =>
        Assert.Null(RuleEngine.ExtractFinalValue([Row(334, pair)], 334, Rule));

    [Fact]
    public void BrokenIdentityOrBracketsAndNeighbouringRowsCannotFillTheTarget()
    {
        foreach (string broken in new[]
        {
            Row(334, "蓝波红波").Replace("两波中特", "其他双波"),
            Row(334, "蓝波红波").Replace("【", ""),
            Row(334, "蓝波红波").Replace("】", ""),
            Row(334, "蓝波红波").Replace("】🐬开", "】【红波绿波】🐬开"),
            "334期：☆两波中特【蓝波", "红波】🐬开： 發00准"
        })
            Assert.Null(RuleEngine.ExtractFinalValue([Row(333, "红波绿波"), broken], 334, Rule));
        Assert.Null(RuleEngine.ExtractFinalValue([Row(333, "红波绿波") + Row(334, "蓝波红波")], 334, Rule));
    }

    [Fact]
    public void OnlySamePhysicalRowViewAndRegionCanJoinSplitTokens()
    {
        var title = Cell("334期：☆两波中特", 15, 100);
        var pair = Cell("【蓝波红波】🐬开： 發00准", 480, 100, 530);
        Assert.Equal("绿波", RuleEngine.ExtractFinalValue(Evidence(title, pair), 334, Rule));
        foreach (var other in new[]
        {
            pair with { Box = pair.Box! with { Y = 145 } },
            pair with { Box = pair.Box! with { Y = 45 } },
            pair with { ViewId = "other" },
            pair with { RegionId = "other" },
            pair with { Box = null },
            pair with { Confidence = .3 },
            pair with { Box = pair.Box! with { X = 1400 } }
        })
            Assert.Null(RuleEngine.ExtractFinalValue(Evidence(title, other), 334, Rule));
        Assert.Null(RuleEngine.ExtractFinalValue(Evidence(Cell("333期\n334期", 15, 100), pair), 334, Rule));
    }

    [Fact]
    public void ConflictingCompleteReadingsStayConflicts()
    {
        string[] rows = [Row(334, "蓝波红波"), Row(334, "蓝波绿波")];
        Assert.Equal(RuleExtractionStatus.Conflict, RuleEngine.ExtractFinalResult(rows, 334, Rule).Status);
        Assert.Equal(RuleExtractionStatus.Conflict, RuleEngine.ExtractFinalResult(Evidence(
            Cell(rows[0], 0, 0, 1200), Cell(rows[1], 0, 100, 1200) with { ViewId = "other" }), 334, Rule).Status);
    }

    [Fact]
    public void RealSampleSplitsIntoThreeCellsAndStillReadsTheWave()
    {
        var title = Cell("334期：☆两波中特", 134, 23, 488);
        var pair = Cell("【蓝波红波】", 642, 20, 267);
        var open = Cell("开：發00准", 1014, 20, 291);
        Assert.Equal("绿波", RuleEngine.ExtractFinalValue(Evidence(title, pair, open), 334, Rule));
    }

    [Fact]
    public void OnlyTheFourFishSubfolderBelongsToThisRule()
    {
        Assert.Single(RuleEngine.FindMatches(@"C:\图片\11.30-蜻蜓一套\四条鱼\card.jpg", [Row(334, "蓝波红波")], [Rule]));
        Assert.Empty(RuleEngine.FindMatches(@"C:\图片\11.30-蜻蜓一套\神算子\card.jpg", [Row(334, "蓝波红波")], [Rule]));
        Assert.Empty(RuleEngine.FindMatches(@"C:\图片\其他群\card.jpg", [Row(334, "蓝波红波")], [Rule]));
    }

    [Fact]
    public void TheRuleTravelsWithTheWaveDistributionSource()
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(Config, "波分发规则.json")));
        var source = Assert.Single(config.RootElement.GetProperty("sources").EnumerateArray(),
            item => item.GetProperty("sourceGroup").GetString() == "蜻蜓一套");
        Assert.Equal(["神算子双波", "四条鱼双波"],
            source.GetProperty("labels").EnumerateArray().Select(item => item.GetString()));
    }
}
