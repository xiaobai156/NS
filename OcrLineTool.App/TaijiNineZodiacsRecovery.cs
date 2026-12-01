using System.Drawing;
using System.Drawing.Imaging;

namespace OcrLineTool;

internal static class TaijiNineZodiacsRecovery
{
    private const string Zodiacs = "鼠牛虎兔龙蛇马羊猴鸡狗猪";
    private static readonly (double X, double Y)[] DiscCenters =
    [
        (0.153, 0.56), (0.385, 0.56), (0.623, 0.56), (0.843, 0.56),
        (0.084, 0.85), (0.296, 0.85), (0.496, 0.85), (0.708, 0.85), (0.932, 0.85)
    ];

    internal static bool Supports(OcrRule rule) => rule.Extractor == "taiji_nine_zodiacs";

    internal static Rectangle DiscBounds(int width, int height, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, DiscCenters.Length);
        int side = (int)Math.Round(height * 0.267);
        int centerX = (int)Math.Round((width - 1) * DiscCenters[index].X);
        int centerY = (int)Math.Round((height - 1) * DiscCenters[index].Y);
        return new Rectangle(centerX - side / 2, centerY - side / 2, side, side);
    }

    internal static OcrEvidence? CombineWithSourceIssueEvidence(
        OcrEvidence sourceEvidence,
        IReadOnlyList<OcrEvidence> discEvidence,
        OcrEvidenceIdentity identity,
        int issue)
    {
        identity.EnsureCurrent();
        if (!StringComparer.OrdinalIgnoreCase.Equals(
                Path.GetFullPath(sourceEvidence.SourcePath), Path.GetFullPath(identity.SourcePath))
            || !StringComparer.OrdinalIgnoreCase.Equals(
                Path.GetFullPath(sourceEvidence.InputPath), Path.GetFullPath(identity.InputPath))
            || !sourceEvidence.SourceHash.Equals(identity.SourceHash, StringComparison.OrdinalIgnoreCase)
            || !sourceEvidence.InputHash.Equals(identity.InputHash, StringComparison.OrdinalIgnoreCase)
            || discEvidence.Count != DiscCenters.Length
            || discEvidence.Any(evidence =>
                !StringComparer.OrdinalIgnoreCase.Equals(
                    Path.GetFullPath(evidence.SourcePath), Path.GetFullPath(identity.SourcePath))
                || !evidence.SourceHash.Equals(identity.SourceHash, StringComparison.OrdinalIgnoreCase)))
            return null;

        OcrLineEvidence[] issueItems = sourceEvidence.Items
            .Where(item => RuleEngine.FindIssues([item.Text]).Contains(issue))
            .Select(item => item with { ViewId = identity.ViewId + "/source-issue" })
            .ToArray();
        if (!RuleEngine.IsTaijiIssue(sourceEvidence.Lines, issue))
            return null;

        var zodiacItems = new List<OcrLineEvidence>(DiscCenters.Length);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (OcrEvidence disc in discEvidence)
        {
            if (ReadDisc(disc) is not { } item || !used.Add(item.Text)) return null;
            zodiacItems.Add(item with { Box = null, ViewId = disc.ViewId + "/" + disc.InputHash });
        }

        identity.EnsureCurrent();
        return new OcrEvidence(identity.SourcePath, identity.InputPath, identity.SourceHash,
            identity.InputHash, identity.ViewId, issueItems.Concat(zodiacItems).ToArray())
        {
            Reader = discEvidence[0].Reader
        };
    }

    // Both group recognition and manual retry use the original card to bind its printed issue to its nine discs.
    internal static async Task<IReadOnlyList<(OcrRule Rule, OcrEvidence Evidence)>> ReadCandidatesAsync(
        PaddleLocalOcrClient client,
        IReadOnlyList<(string Path, OcrRule Rule, OcrEvidenceIdentity Pinned, OcrEvidence? Local)> candidates,
        int issue, string inputFolder, CancellationToken token, IProgress<LocalOcrProgress>? progress = null,
        Action<OcrRule, string>? reportFailure = null)
    {
        var requests = candidates.Where(c => Supports(c.Rule) && RuleCatalog.PathBelongsToGroup(c.Path, "新澳六合彩资料")
            && (string.IsNullOrWhiteSpace(c.Rule.Folder) || RuleEngine.MatchesRuleFolder(c.Path, c.Rule)))
            .Select(c => (c.Rule, Identity: MainForm.RequirePinnedCandidateIdentity(c.Pinned, c.Path, c.Path, "taiji-original"),
                Existing: c.Local?.Reader == "paddle/medium" && StringComparer.OrdinalIgnoreCase.Equals(c.Local.InputPath, c.Path)
                    && StringComparer.OrdinalIgnoreCase.Equals(c.Local.SourcePath, c.Path)
                    && c.Local.SourceHash == c.Pinned.SourceHash ? c.Local : null)).ToArray();
        string[] needed = requests.Where(r => r.Existing is null).Select(r => r.Identity.SourcePath)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (needed.Length > 0)
            await client.RecognizeBatchAsync(needed, progress, titleRatio: 1, model: PaddleOcrModels.LocalPrimary, cancellationToken: token);
        var output = new List<(OcrRule, OcrEvidence)>();
        var incomplete = new List<(string, OcrRule, OcrEvidenceIdentity, OcrEvidence)>();
        foreach (var (rule, identity, existing) in requests)
        {
            token.ThrowIfCancellationRequested();
            var raw = existing ?? client.LastEvidence.GetValueOrDefault(identity.SourcePath);
            if (raw is null) continue;
            var evidence = raw.Bind(identity);
            if (!RuleEngine.IsTaijiIssue(evidence.Lines, issue))
            {
                reportFailure?.Invoke(rule, $"原图未能唯一确认第{issue}期");
                continue;
            }
            if (RuleEngine.ExtractFinalResult(evidence, issue, rule).Status != RuleExtractionStatus.Missing)
                output.Add((rule, evidence));
            else incomplete.Add((identity.SourcePath, rule, identity, evidence));
        }
        output.AddRange(await ReadAsync(client, incomplete, issue, inputFolder, token, progress, reportFailure));
        return output;
    }

    internal static async Task<IReadOnlyList<(OcrRule Rule, OcrEvidence Evidence)>> ReadAsync(
        PaddleLocalOcrClient client,
        IReadOnlyList<(string Path, OcrRule Rule, OcrEvidenceIdentity Identity, OcrEvidence SourceEvidence)> requests,
        int issue,
        string inputFolder,
        CancellationToken cancellationToken,
        IProgress<LocalOcrProgress>? progress = null,
        Action<OcrRule, string>? reportFailure = null)
    {
        requests = requests
            .Where(request => Supports(request.Rule)
                // 太极九肖没有 folder：仅允许在自己的群目录下从“全部图片”根目录补读，
                // 不能把关键字当目录，也不能跨群读取；其他规则仍按显式 folder 精确隔离。
                && RuleCatalog.PathBelongsToGroup(request.Path, "新澳六合彩资料")
                && (string.IsNullOrWhiteSpace(request.Rule.Folder) || RuleEngine.MatchesRuleFolder(request.Path, request.Rule))
                && File.Exists(request.Path)
                && StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(request.Path), Path.GetFullPath(request.Identity.SourcePath))
                && RuleEngine.IsTaijiIssue(request.SourceEvidence.Lines, issue)
                && StringComparer.OrdinalIgnoreCase.Equals(
                    Path.GetFullPath(request.SourceEvidence.SourcePath), Path.GetFullPath(request.Identity.SourcePath))
                && StringComparer.OrdinalIgnoreCase.Equals(
                    Path.GetFullPath(request.SourceEvidence.InputPath), Path.GetFullPath(request.Identity.InputPath))
                && request.SourceEvidence.SourceHash.Equals(request.Identity.SourceHash, StringComparison.OrdinalIgnoreCase)
                && request.SourceEvidence.InputHash.Equals(request.Identity.InputHash, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(request => (request.Path, request.Rule.Id), RequestKeyComparer.Instance)
            .ToArray();
        if (requests.Count == 0)
            return [];

        Directory.CreateDirectory(inputFolder);
        var work = requests.Select(request => (Request: request, Discs: new OcrEvidence?[DiscCenters.Length])).ToArray();
        for (int pass = 0; pass < 2; pass++)
        {
            var batch = new List<(OcrEvidence?[] Discs, int Index, OcrEvidenceIdentity Crop)>();
            foreach (var (request, discs) in work)
            {
                // Two plausible characters in one disc cannot be resolved by discarding the first reading.
                if (pass == 1 && discs.Any(HasCompetingCharacters)) continue;
                int[] pending = Enumerable.Range(0, discs.Length).Where(i => ReadDisc(discs[i]) is null).ToArray();
                if (pending.Length == 0) continue;
                request.Identity.EnsureCurrent();
                using var bitmap = new Bitmap(request.Path);
                foreach (int index in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string path = Path.Combine(inputFolder, Guid.NewGuid().ToString("N") + ".png");
                    SaveDisc(bitmap, index, path, isolateInk: pass == 1);
                    batch.Add((discs, index, new(request.Path, path, request.Identity.SourceHash,
                        LocalOcrIdentity.Image(path), $"taiji-disc-{index + 1}/{(pass == 1 ? "ink" : "original")}")));
                }
            }
            if (batch.Count == 0) break;
            await client.RecognizeBatchAsync(batch.Select(item => item.Crop.InputPath).ToArray(),
                progress, titleRatio: 1.0, detectionMaxSide: 1440, useCache: false,
                model: PaddleOcrModels.LocalPrimary, cancellationToken: cancellationToken);
            foreach (var (discs, index, crop) in batch)
                if (client.LastEvidence.TryGetValue(crop.InputPath, out OcrEvidence? evidence))
                {
                    OcrEvidence observed = evidence.Bind(crop);
                    // A weak first reading cannot be silently replaced by a different zodiac.
                    if (pass == 1 && ReadDisc(observed) is { } found && discs[index] is { } previous
                        && previous.Items.Any(item => RuleEngine.SimplifyFixedCardText(item.Text)
                            .Any(c => Zodiacs.Contains(c) && c != found.Text[0]))) continue;
                    discs[index] = observed;
                }
        }

        var output = new List<(OcrRule, OcrEvidence)>();
        foreach (var (request, discs) in work)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request.Identity.EnsureCurrent();
            if (CombineWithSourceIssueEvidence(request.SourceEvidence, discs.OfType<OcrEvidence>().ToArray(),
                    request.Identity, issue) is { } combined)
                output.Add((request.Rule, combined));
            else
            {
                int[] bad = Enumerable.Range(0, discs.Length).Where(i => ReadDisc(discs[i]) is null).Select(i => i + 1).ToArray();
                reportFailure?.Invoke(request.Rule, bad.Length == 0 ? "九个圆盘读到重复生肖" :
                    $"第 {string.Join("、", bad)} 格未能确认唯一生肖");
            }
        }
        return output;
    }

    private static bool HasCompetingCharacters(OcrEvidence? evidence) => evidence is not null &&
        evidence.Items.SelectMany(item => RuleEngine.SimplifyFixedCardText(item.Text).Where(Zodiacs.Contains))
            .Distinct().Skip(1).Any();

    private static OcrLineEvidence? ReadDisc(OcrEvidence? evidence)
    {
        if (evidence is null) return null;
        var items = evidence.Items.Where(item => !string.IsNullOrWhiteSpace(item.Text)).ToArray();
        if (items.Length != 1 || items[0].Confidence is < 0.80) return null;
        string text = RuleEngine.SimplifyFixedCardText(items[0].Text).Trim();
        return text.Length == 1 && Zodiacs.Contains(text[0]) ? items[0] with { Text = text } : null;
    }

    private static void SaveDisc(Bitmap source, int index, string path, bool isolateInk)
    {
        Rectangle bounds = DiscBounds(source.Width, source.Height, index);
        int margin = isolateInk ? (int)Math.Round(bounds.Width * 0.20) : 0;
        using var crop = new Bitmap(bounds.Width + 2 * margin, bounds.Height + 2 * margin);
        using (var graphics = Graphics.FromImage(crop))
        {
            graphics.Clear(Color.White);
            graphics.DrawImage(source, new Rectangle(margin, margin, bounds.Width, bounds.Height), bounds, GraphicsUnit.Pixel);
        }
        if (isolateInk)
        {
            double radius = bounds.Width * 0.46;
            for (int y = margin; y < margin + bounds.Height; y++)
            for (int x = margin; x < margin + bounds.Width; x++)
            {
                double dx = x - crop.Width / 2d, dy = y - crop.Height / 2d;
                Color c = crop.GetPixel(x, y);
                bool red = c.R >= 150 && c.R - c.G >= 55 && c.R - c.B >= 45;
                crop.SetPixel(x, y, red && dx * dx + dy * dy <= radius * radius ? Color.Black : Color.White);
            }
            using var enlarged = new Bitmap(crop, crop.Width * 3, crop.Height * 3);
            enlarged.Save(path, ImageFormat.Png);
        }
        else
        {
            using var enlarged = new Bitmap(crop.Width * 2, crop.Height * 2);
            using (var graphics = Graphics.FromImage(enlarged))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(crop, new Rectangle(0, 0, enlarged.Width, enlarged.Height));
            }
            enlarged.Save(path, ImageFormat.Png);
        }
    }

    private sealed class RequestKeyComparer : IEqualityComparer<(string Path, string RuleId)>
    {
        internal static readonly RequestKeyComparer Instance = new();

        public bool Equals((string Path, string RuleId) left, (string Path, string RuleId) right) =>
            StringComparer.OrdinalIgnoreCase.Equals(left.Path, right.Path)
            && StringComparer.Ordinal.Equals(left.RuleId, right.RuleId);

        public int GetHashCode((string Path, string RuleId) value) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(value.Path),
                StringComparer.Ordinal.GetHashCode(value.RuleId));
    }
}
