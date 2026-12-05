using OcrLineTool;

namespace OcrLineTool.Tests;

public sealed class PremiumRuleHardeningTests
{
    private static OcrRule Rule(string id) => RuleCatalog.Load(Path.Combine(
        ResultFilePaths.ConfigurationDirectory(AppContext.BaseDirectory), "新澳高级会员.json"))
        .Single(rule => rule.Id == id);

    [Fact]
    public void XiangruigeCandidatesUseThePrintedCardTypeAndTheRequestedPeriod()
    {
        OcrRule[] rules = [Rule("祥瑞阁"), Rule("祥瑞阁二肖")];
        const string path = @"C:\图片\11.22-新澳高级会员\全部图片\card.jpg";
        string[] numberCard = ["祥瑞閣", "祥瑞閣主大包圍36碼", "326期"];
        string[] zodiacCard = ["325期开奖", "326期", "祥瑞阁杀：兔 雞 准！", "开??",
            "325期", "祥瑞阁杀：雞 猴 准！", "龍03中"];
        Assert.Equal("祥瑞阁", Assert.Single(RuleEngine.FindMatches(path, numberCard, rules, rules, issue: 326)).Id);
        Assert.Equal("祥瑞阁二肖", Assert.Single(RuleEngine.FindMatches(path, zodiacCard, rules, rules, issue: 326)).Id);
        Assert.Empty(RuleEngine.FindMatches(path, zodiacCard, rules, rules, issue: 327));
        Assert.Empty(RuleEngine.FindMatches(path, ["祥瑞阁", "326期", "开??", "325期", "祥瑞阁杀：鸡猴 准！"],
            rules, rules, issue: 326));
        Assert.Empty(RuleEngine.FindMatches(path, ["祥瑞阁", "326期 公子杀一肖：兔鸡 准！"], rules, rules, issue: 326));
        Assert.Empty(RuleEngine.FindMatches(path, ["326期", "祥瑞阁杀：兔 兔 准！"], rules, rules, issue: 326));
        Assert.Empty(RuleEngine.FindMatches(path, ["祥瑞阁主大包围36码", .. zodiacCard], [rules[1]], rules, issue: 326));
        Assert.Empty(RuleEngine.FindMatches(@"C:\图片\新澳六合彩资料\card.jpg", zodiacCard, rules, rules, issue: 326));
    }

    public static IEnumerable<object[]> Samples()
    {
        yield return ["会员特供杀十码", "绝杀:05 07 10 16 26 33 35 37 42 49", "05 07 10 16 26 33 35 37 42 49"];
        yield return ["表弟", "36码【02 03 04 05 06 07 08 09 11\n12 13 14 15 19 21 22 24 25 26 27\n28 30 32 33 34 35 36 37 40 41 42\n43 45 46 47 49】", "02 03 04 05 06 07 08 09 11 12 13 14 15 19 21 22 24 25 26 27 28 30 32 33 34 35 36 37 40 41 42 43 45 46 47 49"];
        yield return ["祥瑞阁二肖", "祥瑞阁杀：蛇 鼠 准！", "蛇鼠"];
        yield return ["翩翩公子头", "公子禁止1头：四头 准！", "4头"];
        yield return ["翩翩公子杀十码", "公子神算杀10码：04 05 06\n09 21 24 25 27 40 46 准！", "04 05 06 09 21 24 25 27 40 46"];
        yield return ["翩翩公子半波", "公子秒杀半波：藍波雙 准！", "蓝双"];
        yield return ["翩翩公子五行", "公子4行：金 木 火 土 准！", "金木火土"];
        yield return ["翩翩公子尾", "公子送尾数：0 1 2 3 4 5 6\n7 9 准！", "8尾"];
        yield return ["翩翩公子肖", "公子杀一肖：雞 雞 雞 准！", "鸡"];
        yield return ["祥瑞阁", "01 02 03 04 05 06 07 08 10 11 12 13 14 15 16 17 19\n22 23 25 26 28 30 31 33 34 35 36 37 39 41 42 43 44\n45 47", "01 02 03 04 05 06 07 08 10 11 12 13 14 15 16 17 19 22 23 25 26 28 30 31 33 34 35 36 37 39 41 42 43 44 45 47"];
        yield return ["会员暴打", "会员九肖:狗龍雞馬虎羊鼠猴豬", "狗龙鸡马虎羊鼠猴猪"];
        // 卡面印方位，落库时按属性表还原成九个生肖（东=兔虎龙／西=鸡猴狗／南=马蛇羊）。
        yield return ["藏宝九肖", "藏宝库：东肖 西肖 南肖", "兔虎龙鸡猴狗马蛇羊"];
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void AllConfiguredCardsUseTheSelectedIssueAndOnlyItsWholeBlock(string id, string payload, string expected)
    {
        OcrRule rule = Rule(id);
        foreach (int issue in new[] { 7, 318, 1001 })
        {
            string[] lines = [$"{issue}期开奖", "22 23 14 02 13 38 18", "鸡 猴 蛇 马 牛",
                rule.Keyword, $"{issue + 1}期", "其他内容 开??", $"{issue}期",
                ..payload.Split('\n'), "牛18中", $"{issue - 1}期", "其他内容 开??"];
            Assert.Equal(expected, RuleEngine.ExtractFinalValue(lines, issue, rule));
            Assert.Equal(expected, RuleEngine.ExtractValue(lines, issue, rule));
            Assert.Null(RuleEngine.ExtractFinalValue(lines, issue + 2, rule));
        }
    }

    // Each period has three distinct printed directions.
    private static string[] TreasureCard(int issue, string directions) =>
    [
        "新澳 38 22 33 47 36 07 刷 30",
        "262期开蛇雞狗猴羊鼠",
        "藏宝库【东西南北】付费版",
        "东：兔虎龙/西：鸡猴狗/南：马蛇羊/北：鼠猪牛",
        $"{issue}期",
        $"藏宝库：{directions}",
        "开??",
        $"{issue - 1}期",
        "藏宝库：东肖 南肖 北肖",
        "牛30中",
    ];

    // 方位换算出的九个生肖要能被分发校验接受（否则生肖分发会判格式非法、不分发）。
    [Fact]
    public void TreasureZodiacValuePassesTheDistributionValidation()
    {
        OcrRule rule = Rule("藏宝九肖");
        Assert.True(RuleEngine.IsFormattedOutputValueValid(rule, "兔虎龙鸡猴狗鼠猪牛"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "东西北"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "北肖"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "东东北"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "东西南北"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "东 西 北"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "北"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "兔虎龙"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "东肖 西肖 南肖"));
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "兔虎龙鸡猴狗鼠猪"));   // 只有八个生肖
        Assert.False(RuleEngine.IsFormattedOutputValueValid(rule, "兔虎龙鸡猴狗鼠猪猪"));  // 重复
    }

    [Fact]
    public void TreasureDirectionsExpandToNineZodiacsInThePrintedOrder()
    {        OcrRule rule = Rule("藏宝九肖");
        Assert.Equal("兔虎龙鸡猴狗马蛇羊", RuleEngine.ExtractFinalValue(TreasureCard(263, "东肖 西肖 南肖"), 263, rule));
        Assert.Equal("兔虎龙马蛇羊鼠猪牛", RuleEngine.ExtractFinalValue(TreasureCard(262, "东肖 南肖 北肖"), 262, rule));
        Assert.Equal("鸡猴狗马蛇羊鼠猪牛", RuleEngine.ExtractFinalValue(TreasureCard(260, "西肖 南肖 北肖"), 260, rule));
        Assert.Equal("鼠猪牛兔虎龙鸡猴狗", RuleEngine.ExtractFinalValue(TreasureCard(1001, "北肖 东肖 西肖"), 1001, rule));
        Assert.Equal("兔虎龙鸡猴狗马蛇羊", RuleEngine.ExtractFinalValue(TreasureCard(8, "东肖 西肖 南肖"), 8, rule));
        string[] lines = ["藏宝库【东西南北】付费版", "1002期藏宝库：东肖西肖北肖", "1001期藏宝库：东肖南肖北肖"];
        Assert.Equal("兔虎龙鸡猴狗鼠猪牛", RuleEngine.ExtractFinalValue(lines, 1002, rule));
        Assert.Equal("兔虎龙马蛇羊鼠猪牛", RuleEngine.ExtractFinalValue(lines, 1001, rule));
    }

    [Fact]
    public void TreasureDirectionStaysMissingWhenTheDirectionCountIsInvalid()
    {
        OcrRule rule = Rule("藏宝九肖");
        // 只印两个方位 / 印了四个方位 / 同一方位重复 / 卡上没有本期
        Assert.Null(RuleEngine.ExtractFinalValue(TreasureCard(263, "东肖 西肖"), 263, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(TreasureCard(263, "东肖 西肖 南肖 北肖"), 263, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(TreasureCard(263, "东肖 东肖 南肖"), 263, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(TreasureCard(263, "东肖 西肖 南肖"), 264, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(["藏宝库【东西南北】付费版", "263期", "藏宝库：开??"], 263, rule));
    }

    [Fact]
    public void TreasureDirectionTreatsTwoDifferentAnswersForTheSameIssueAsAConflict()
    {
        string[] lines =
        [
            "藏宝库【东西南北】付费版", "263期", "藏宝库：东肖 西肖 南肖", "开??",
            "263期", "藏宝库：西肖 南肖 北肖", "开??"
        ];

        Assert.Equal(
            RuleExtractionStatus.Conflict,
            RuleEngine.ExtractFinalResult(lines, 263, Rule("藏宝九肖")).Status);
    }

    private static OcrRule DragonKingEastSouthRule() =>
        RuleCatalog.Load(Path.Combine(
            ResultFilePaths.ConfigurationDirectory(AppContext.BaseDirectory), "新澳六合彩资料.json"))
            .Single(item => item.Id == "龙王东南");

    [Theory]
    [InlineData("东肖 南肖 北肖", "兔虎龙马蛇羊鼠猪牛")]
    [InlineData("西肖 南肖 北肖", "鸡猴狗马蛇羊鼠猪牛")]
    [InlineData("东肖 西肖 南肖", "兔虎龙鸡猴狗马蛇羊")]
    [InlineData("东肖 西肖 北肖", "兔虎龙鸡猴狗鼠猪牛")]
    public void DragonKingEastSouthExpandsTheTargetIssueDirections(string directions, string expected)
    {
        string[] lines =
        [
            "新澳327期开奖",
            "龙王庙【东西南北】付费版",
            "东：兔虎龙/西：鸡猴狗/南：马蛇羊/北肖：鼠猪牛",
            "328期",
            $"重砸：{directions}",
            "开??",
            "327期",
            "重砸：西肖 南肖 北肖",
            "狗45错"
        ];

        RuleExtractionResult result = RuleEngine.ExtractFinalResult(
            lines, 328, DragonKingEastSouthRule());

        Assert.Equal(RuleExtractionStatus.Success, result.Status);
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void DragonKingEastSouthRejectsIncompleteDuplicateAndConflictingDirections()
    {
        OcrRule rule = DragonKingEastSouthRule();
        string[] Card(string directions) =>
        [
            "龙王庙【东西南北】付费版",
            "328期",
            $"重砸：{directions}",
            "开??"
        ];

        Assert.Equal(RuleExtractionStatus.Missing,
            RuleEngine.ExtractFinalResult(Card("东肖 南肖"), 328, rule).Status);
        Assert.Equal(RuleExtractionStatus.Missing,
            RuleEngine.ExtractFinalResult(Card("东肖 东肖 北肖"), 328, rule).Status);
        Assert.Equal(RuleExtractionStatus.Missing,
            RuleEngine.ExtractFinalResult(Card("东肖 西肖 南肖 北肖"), 328, rule).Status);
        Assert.Equal(RuleExtractionStatus.Missing,
            RuleEngine.ExtractFinalResult(Card("东肖 南肖 北肖"), 329, rule).Status);
        Assert.Equal(RuleExtractionStatus.Conflict,
            RuleEngine.ExtractFinalResult(
                [
                    "龙王庙【东西南北】付费版",
                    "328期重砸：东肖 南肖 北肖 开??",
                    "328期重砸：西肖 南肖 北肖 开??"
                ],
                328,
                rule).Status);
    }

    [Fact]
    public void DragonKingEastSouthMatchesTheActualPrintedTitleOrder()
    {
        OcrRule rule = DragonKingEastSouthRule();
        const string path = @"C:\图片\12.1-新澳六合彩资料\全部图片\龙王东南.jpg";
        string[] lines =
        [
            "新澳 14 28 41 20 45 29 刷 24",
            "334期开 蛇兔虎猪狗虎新羊",
            "龙王庙【东西南北】付费版",
            "东:兔虎龙/西:鸡猴狗/南:马蛇羊/北肖:鼠猪牛",
            "335期",
            "重砸:东肖 西肖 北肖",
            "开??",
            "334期",
            "重砸:东肖 南肖 北肖",
            "羊24中"
        ];

        Assert.Equal(
            ["龙王东南"],
            RuleEngine.FindMatches(path, lines, [rule], [rule], issue: 335)
                .Select(match => match.Id));
        Assert.Equal("兔虎龙鸡猴狗鼠猪牛", RuleEngine.ExtractFinalValue(lines, 335, rule));
    }

    [Fact]
    public void DragonKingEastSouthRuleIsIsolatedToItsFullPrintedIdentity()
    {
        OcrRule rule = DragonKingEastSouthRule();
        OcrRule[] rules = [rule];
        const string path = @"C:\图片\11.24-新澳六合彩资料\全部图片\龙王东南.jpg";

        Assert.Equal(
            ["龙王东南"],
            RuleEngine.FindMatches(
                path,
                ["龙王庙【东西南北】付费版", "328期", "重砸：东肖 南肖 北肖"],
                rules,
                rules,
                issue: 328).Select(match => match.Id));
        Assert.Null(RuleEngine.ExtractFinalValue(["龙王庙【东西南北】", "328期", "开：东肖南肖北肖", "327期重砸：东肖西肖北肖"], 328, rule));
        Assert.Null(RuleEngine.ExtractFinalValue(["大三巴【东西南北】", "328期重砸：东肖南肖北肖"], 328, rule));
        Assert.Empty(RuleEngine.FindMatches(path, ["龙王庙杀两肖", "大三巴【东西南北】"], rules, rules, issue: 328));
        Assert.Empty(RuleEngine.FindMatches(
            path,
            ["其他卡【东西南北】", "328期", "东肖 南肖 北肖"],
            rules,
            rules,
            issue: 328));
    }

    [Theory]
    [InlineData("翩翩公子头", "公子禁止1头：准！")]
    [InlineData("翩翩公子头", "公子禁止1头：四头 二头 准！")]
    [InlineData("翩翩公子头", "公子禁止1头：五头 准！")]
    [InlineData("翩翩公子肖", "公子杀一肖：兔 鼠 兔 准！")]
    [InlineData("祥瑞阁二肖", "祥瑞阁杀：蛇 鼠 牛 准！")]
    [InlineData("祥瑞阁二肖", "祥瑞阁杀：蛇 蛇 准！")]
    [InlineData("翩翩公子半波", "公子秒杀半波：蓝波双 红波单 准！")]
    [InlineData("翩翩公子五行", "公子4行：金 木 水 准！")]
    [InlineData("翩翩公子五行", "公子4行：金 木 水 火 土 准！")]
    [InlineData("翩翩公子五行", "公子4行：金 木 水 土 土 准！")]
    [InlineData("翩翩公子尾", "公子送尾数：0 1 2 3 4 5 6 7 准！")]
    [InlineData("翩翩公子尾", "公子送尾数：0 1 2 3 4 5 6 7 9 9 准！")]
    [InlineData("翩翩公子尾", "公子送尾数：0 1 2 3 4 5 6 7 8 9 准！")]
    public void RejectsIncompleteOrConflictingTypedValues(string id, string payload)
    {
        Assert.Null(RuleEngine.ExtractFinalValue(["318期", payload, "牛18中", "317期", "其他内容"], 318, Rule(id)));
    }

    [Theory]
    [InlineData("会员特供杀十码", "绝杀:")]
    [InlineData("翩翩公子杀十码", "公子神算杀10码：")]
    public void NumbersCannotBeRepairedWithOpeningDuplicateInvalidOrExcessNumbers(string id, string prefix)
    {
        string nine = "01 02 03 04 05 06 07 08 09";
        foreach (string payload in new[] { nine, nine + " 09", nine + " 00", nine + " 50", nine + " 10 11",
            nine + " 10 10", nine + " 10 00", nine + " 10 50", nine + " 10 X" })
        {
            Assert.Null(RuleEngine.ExtractFinalValue(
                ["318期", prefix + payload, "牛18中", "317期", prefix + "01 02 03 04 05 06 07 08 09 10"], 318, Rule(id)));
        }
    }

    [Theory]
    [InlineData("表弟")]
    [InlineData("祥瑞阁")]
    public void ThirtySixNumbersNeverComeFromThePreviousBlockOrOpening(string id)
    {
        string complete = string.Join(' ', Enumerable.Range(1, 36).Select(n => n.ToString("00")));
        string incomplete = string.Join(' ', Enumerable.Range(1, 35).Select(n => n.ToString("00")));
        OcrRule rule = Rule(id);
        Assert.Null(RuleEngine.ExtractFinalValue([rule.Keyword, "319期", complete, "开??", "318期", incomplete, "鸡36中"], 318, rule));
        Assert.Null(RuleEngine.ExtractFinalValue([rule.Keyword, "318期", incomplete, "317期", "36"], 318, rule));
        Assert.Null(RuleEngine.ExtractFinalValue([rule.Keyword, "318期", complete + " 37"], 318, rule));
        Assert.Null(RuleEngine.ExtractFinalValue([rule.Keyword, "318期", complete + " 36"], 318, rule));
    }

    [Fact]
    public void MissingTailCannotBorrowTheNinthDigitAcrossAnOpeningOrNextIssue()
    {
        OcrRule rule = Rule("翩翩公子尾");
        Assert.Null(RuleEngine.ExtractFinalValue(["318期 公子送尾数：0 1 2 3 4 5 6 7", "狗09中", "317期 公子送尾数：9"], 318, rule));
    }

    [Fact]
    public void FormatsOnlyTheMissingElementAndUsesDifferentSelectedRows()
    {
        OcrRule rule = Rule("翩翩公子五行");
        string[] lines = ["319期 公子4行：金 木 火 土 准！", "318期 公子4行：金 木 水 土 准！"];
        foreach ((int issue, string expected) in new[] { (319, "水"), (318, "火") })
        {
            string? value = RuleEngine.ExtractFinalValue(lines, issue, rule);
            Assert.NotNull(value);
            Assert.Equal(expected + "行 " + rule.Id, Assert.Single(RuleEngine.FormatOutput([rule], new Dictionary<string, string> { [rule.Id] = value })));
        }
    }

    [Fact]
    public void WholeBlockIsValidatedBeforeReturningAPartialSuccess()
    {
        Assert.Null(RuleEngine.ExtractFinalValue(["318期 公子杀一肖：兔", "鼠 兔 准！"], 318, Rule("翩翩公子肖")));
        Assert.Null(RuleEngine.ExtractFinalValue(["318期 绝杀:01 02 03 04 05 06 07 08 09 10", "11 准！"], 318, Rule("会员特供杀十码")));
        Assert.Null(RuleEngine.ExtractFinalValue(["318期 公子4行：金木水土", "火 准！"], 318, Rule("翩翩公子五行")));
    }

    [Fact]
    public void ConflictingCopiesOfTheSameIssueAreNotChosenArbitrarily()
    {
        Assert.Null(RuleEngine.ExtractFinalValue(["318期 公子禁止1头：零头 准！", "318期 公子禁止1头：四头 准！"], 318, Rule("翩翩公子头")));
    }

    [Fact]
    public void StrictModeComesFromCatalogDefaultOrAnExplicitRuleOverride()
    {
        string directory = ResultFilePaths.ConfigurationDirectory(AppContext.BaseDirectory);
        // 「配置文件」目录里还放模板、分发规则、云缓存和界面设置：用程序自己的判定挑规则表
        // （识别过一次的批次会在该目录留下云OCR缓存）。
        foreach (string path in Directory.EnumerateFiles(directory, "*.json")
            .Where(path => RuleCatalog.IsRuleCatalogFile(Path.GetFileName(path))))
        {
            bool hardenedCatalog = Path.GetFileName(path) is "新澳高级会员.json" or "新澳六合彩资料.json" or "黄大仙新澳.json" or "蜻蜓一套.json" or "嫣然六合彩大全.json";
            foreach (OcrRule rule in RuleCatalog.Load(path))
            {
                bool explicitYanranStrict = Path.GetFileName(path) == "嫣然心水.json" && rule.Id == "小骚货";
                bool explicitGaoshouStrict = Path.GetFileName(path) == "新澳高手.json"
                    && rule.Id is "斩杀半波" or "斩杀一行" or "斩杀两尾" or "斩杀两肖" or "斩杀一头" or "天空杀"
                        or "晔子杀头" or "晔子杀合" or "晔子杀行" or "晔子九肖" or "晔子杀半波";
                bool explicitHuangdaxianNonStrict = Path.GetFileName(path) == "黄大仙新澳.json"
                    && rule.Id == "完美两肖";
                // 黄大仙半波每行把标签、重复半波和开奖格挤在同一行，严格期块切不出干净值，按卡面走非严格。
                bool explicitMacauNonStrict = Path.GetFileName(path) == "新澳六合彩资料.json"
                    && rule.Id == "黄大仙半波";
                // 黑色六合彩、嫣然电报：卡面数据行印在期号格上方，目录默认非严格；
                // 只有「天宫杀头」这一条按卡面走严格期块。
                bool explicitNewGroupStrict = Path.GetFileName(path) == "黑色六合彩.json"
                    && rule.Id is "天宫杀头" or "锦囊杀十码" or "红牛四行" or "黑客四行" or "黑客半波" or "红蜻蜓双波";
                Assert.Equal(
                    hardenedCatalog && !explicitHuangdaxianNonStrict && !explicitMacauNonStrict
                        || explicitYanranStrict || explicitGaoshouStrict
                        || explicitNewGroupStrict,
                    rule.StrictIssueBlock);
            }
        }
    }

    [Theory]
    [InlineData("头", "公子禁止1头", "翩翩公子头", "公子禁止1头：零头 准！", "0头")]
    [InlineData("生肖", "公子杀一肖", "翩翩公子肖", "公子杀一肖：龍 龍 龍 准！", "龙")]
    public void SplitAndBarePeriodRowsWorkWithoutChangingTheLegacyDefault(string type, string keyword, string id, string payload, string expected)
    {
        OcrRule rule = Rule(id);
        Assert.Equal(expected, RuleEngine.ExtractFinalValue(["319期 其他内容 开??", "318", payload, "317期 其他内容"], 318, rule));
        Assert.Equal(expected, RuleEngine.ExtractFinalValue([$"999996期 {payload} 999995期 其他内容"], 999996, rule));
        Assert.False(new OcrRule(keyword, type, id).StrictIssueBlock);
    }

    [Fact]
    public void CompactDigitsAreAcceptedOnlyWhenCompleteAndUnambiguous()
    {
        Assert.Equal("8尾", RuleEngine.ExtractFinalValue(["318期", "公子送尾数：0123456", "79准！"], 318, Rule("翩翩公子尾")));
        Assert.Equal("01 02 03 04 05 06 07 08 09 10", RuleEngine.ExtractFinalValue(["318期绝杀:0102030405 0607080910 开??"], 318, Rule("会员特供杀十码")));
        Assert.Null(RuleEngine.ExtractFinalValue(["318期绝杀:01020304050 0607080910 开??"], 318, Rule("会员特供杀十码")));
    }

    [Theory]
    [InlineData("公子送尾数：0 1 2 3 4 6 7\n8 9 准！ 开??", "5尾")]
    [InlineData("公子送尾数：0123467\n89准！ 牛30中", "5尾")]
    public void PrinceTailReadsTheTwoLineFixedCardBeforeOpeningResult(string text, string expected)
    {
        Assert.Equal(expected, RuleEngine.ExtractFinalValue(["251期 " + text], 251, Rule("翩翩公子尾")));
    }

    [Fact]
    public void NonAsciiOcrDigitsFailSafelyRatherThanThrowing()
    {
        Assert.Null(RuleEngine.ExtractFinalValue(["３１８期 绝杀:01 02 03 04 05 06 07 08 09 10"], 318, Rule("会员特供杀十码")));
        Assert.Null(RuleEngine.ExtractFinalValue(["318期 绝杀:０１ 02 03 04 05 06 07 08 09 10"], 318, Rule("会员特供杀十码")));
    }

    [Theory]
    [InlineData(251)]
    [InlineData(318)]
    public void PianpianTenNumbersNeverBorrowOpeningBannerNumbers(int issue)
    {
        string[] lines = [
            "鸡10 牛06 龙39 47 37 17 刷14",
            $"{issue - 1}期开",
            "翩翩公子妙算杀10码",
            $"{issue}期 公子神算杀10码：03 06 07",
            "11 16 20 21 26 39 47 准！ 开??",
            $"{issue - 1}期 公子神算杀10码：03 04 08",
            "24 29 33 34 44 48 49 准！蛇14中"
        ];
        OcrRule rule = Rule("翩翩公子杀十码");
        Assert.Equal("03 06 07 11 16 20 21 26 39 47", RuleEngine.ExtractFinalValue(lines, issue, rule));
        Assert.Equal("03 04 08 24 29 33 34 44 48 49", RuleEngine.ExtractFinalValue(lines, issue - 1, rule));
        lines[4] = "11 16 20 准！ 开??";
        Assert.Null(RuleEngine.ExtractFinalValue(lines, issue, rule));
        lines[4] = "11 16 20 21 26 39 47 48 准！ 开??";
        Assert.Null(RuleEngine.ExtractFinalValue(lines, issue, rule));
    }

    [Fact]
    public void SharedFinalResultEntryRejectsBadValuesAndAcceptsAValidatedRetry()
    {
        OcrRule[] rules = [Rule("翩翩公子头")];
        var values = new Dictionary<string, string>();
        var apply = typeof(MainForm).GetMethod("AddExtractedValues", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        apply.Invoke(null, [new[] { "318期 公子禁止1头：准！", "317期 公子禁止1头：四头 准！" }, rules, 318, values]);
        Assert.Empty(values);
        apply.Invoke(null, [new[] { "318期 公子禁止1头：零头 准！" }, rules, 318, values]);
        Assert.Equal("0头", values[rules[0].Id]);
        Assert.Equal("0头 翩翩公子头", Assert.Single(RuleEngine.FormatOutput(rules, values)));
    }
}
