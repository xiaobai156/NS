using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace OcrLineTool;

public sealed class MainForm : Form
{
    // 抓取路径可在“设置”里自定义，保存后立即生效；默认值见 UiSettings.DefaultImageRootDirectory。
    private string imageRootDirectory;
    private readonly Action<ProcessStartInfo> openFile;
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmUseImmersiveDarkModeLegacy = 19;
    internal static readonly Color WindowBackground = Color.FromArgb(24, 25, 24);
    internal static readonly Color CardBackground = Color.FromArgb(33, 35, 32);
    internal static readonly Color InputBackground = Color.FromArgb(46, 48, 43);
    private static readonly Color CanvasBackground = Color.FromArgb(21, 22, 21);
    internal static readonly Color BorderColor = Color.FromArgb(81, 85, 74);
    internal static readonly Color PrimaryText = Color.FromArgb(231, 232, 220);
    internal static readonly Color SecondaryText = Color.FromArgb(180, 184, 166);
    internal static readonly Color AccentAmber = Color.FromArgb(255, 171, 86);
    internal static readonly Color OnAccent = Color.FromArgb(36, 22, 8);
    internal static readonly Color DangerRed = Color.FromArgb(242, 165, 165);
    // 群名绿色：当期有结果 TXT，但一条「（已分流）」都没有（一次都没分流过）。
    private static readonly Color ReadyGreen = Color.FromArgb(146, 208, 128);
    // 群名蓝色：分流过，但后来补抓又来了没分流的行（有新内容等着再分流）。
    private static readonly Color ReadyBlue = Color.FromArgb(126, 178, 236);
    private static readonly Color DangerBorder = Color.FromArgb(96, 64, 68);
    private static readonly Color DisabledBackground = Color.FromArgb(54, 56, 50);
    internal const int CardRadius = 10;
    internal const int DeskRadius = 18;
    internal const string HeadingFontFamily = "SimSun";

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string? subAppName, string? subIdList);

    private readonly Label credentialLabel = new() { AutoSize = true };
    private readonly Label folderNameLabel = new()
    {
        AutoEllipsis = true, Dock = DockStyle.Fill, Text = "尚未选择", TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(12, 0, 12, 0)
    };
    private readonly NumericUpDown issueInput = new DarkNumericUpDown()
    {
        Minimum = 1, Maximum = 999999,
        Value = CredentialSchedule.IssueForDate(CredentialSchedule.TodayInBeijing()), Width = 110,
        Font = new Font("Microsoft YaHei UI", 12F)
    };
    private readonly ComboBox credentialSelector = new DarkComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Width = 150,
        Margin = new Padding(8, 0, 0, 0)
    };
    private readonly ListBox folderList = new()
    {
        Dock = DockStyle.Fill, IntegralHeight = false, FormattingEnabled = true,
        BorderStyle = BorderStyle.FixedSingle, BackColor = InputBackground, ForeColor = PrimaryText,
        DrawMode = DrawMode.OwnerDrawFixed
    };
    private readonly HashSet<string> foldersWithCurrentIssueResult = new(StringComparer.OrdinalIgnoreCase);
    // 当期有结果 TXT、但里面一条「（已分流）」都没有的群：群名显示绿色，提醒还没分流。
    private readonly HashSet<string> foldersWithoutDistribution = new(StringComparer.OrdinalIgnoreCase);
    // 分流过、但还有可分流数据行没带「（已分流）」的群（多半是补抓来了新行）：群名显示蓝色。
    private readonly HashSet<string> foldersWithPendingDistribution = new(StringComparer.OrdinalIgnoreCase);
    // 已经记过日志的读取失败文件，避免每 2 秒刷新时重复刷日志；读成功后移出。
    private readonly HashSet<string> distributionReadFailures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Button recognizeButton = new DarkButton() { Text = "开始识别", AutoSize = true, Padding = new Padding(12, 5, 12, 5), Enabled = false };
    private readonly Button localPrimaryButton = new DarkButton() { Text = "本地主识别", AutoSize = true, Padding = new Padding(12, 5, 12, 5), Enabled = false };
    private readonly Button retryMissingButton = new DarkButton() { Text = "手动复抓缺失", AutoSize = true, Padding = new Padding(12, 5, 12, 5), Enabled = false };
    private readonly Button manualDistributeButton = new DarkButton() { Text = "手动分流", AutoSize = true, Padding = new Padding(12, 5, 12, 5), Enabled = false };
    private readonly Button batchDistributeButton = new DarkButton() { Text = "一键分流", AutoSize = true, Padding = new Padding(12, 5, 12, 5) };
    private readonly Button continueButton = new DarkButton() { Text = "继续云 OCR", AutoSize = true, Padding = new Padding(12, 5, 12, 5), Enabled = false, Visible = false };
    private readonly Button openGroupResultsButton = new DarkButton() { Text = "打开群结果", AutoSize = true, Padding = new Padding(12, 5, 12, 5) };
    private readonly Button clearResultsButton = new DarkButton() { Text = "清除", AutoSize = true, Padding = new Padding(12, 5, 12, 5) };
    private readonly Button missingSummaryButton = new DarkButton() { Text = "统计缺失" };
    private readonly Button settingsButton = new DarkButton() { Text = "设置" };
    private readonly Label recognitionTimingLabel = new()
    {
        AutoSize = false, Visible = false, ForeColor = SecondaryText,
        TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Right,
        AccessibleName = "识别耗时和预计剩余时间",
        Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold)
    };
    private readonly PictureBox preview = new()
    {
        Dock = DockStyle.Fill, BackColor = CanvasBackground,
        SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.None
    };
    private readonly TextBox resultsBox = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
        ScrollBars = ScrollBars.Both, WordWrap = false,
        Font = new Font("Microsoft YaHei UI", 11F), BorderStyle = BorderStyle.None,
        BackColor = InputBackground, ForeColor = PrimaryText
    };
    private readonly Label statusLabel = new SingleLineEllipsisLabel()
    {
        AutoSize = false, AutoEllipsis = false, Dock = DockStyle.Fill,
        Text = "请选择要读取的子文件夹。", ForeColor = SecondaryText,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = new Font("Microsoft YaHei UI", 9F)
    };
    private readonly DarkProgressBar progressBar = new()
    {
        Dock = DockStyle.Fill, Minimum = 0, Maximum = 1, Value = 0,
        Style = ProgressBarStyle.Continuous, Margin = new Padding(0, 5, 0, 0)
    };
    private readonly System.Windows.Forms.Timer dateTimer = new() { Interval = 60_000 };
    private readonly System.Windows.Forms.Timer folderRefreshTimer = new() { Interval = 2_000 };
    private readonly System.Windows.Forms.Timer recognitionTimer = new() { Interval = 1_000 };
    private readonly Stopwatch recognitionWatch = new();
    // 复抓按阶段显示进度：阶段计时独立于总耗时，阶段切换或阶段结束都会让旧阶段的回调失效。
    private readonly RecognitionStageTracker recognitionStage = new();
    private readonly Stopwatch recognitionStageWatch = new();
    // 诊断用阶段耗时：与估算用的 recognitionStageWatch 分开，估算表阶段中途不重启（否则均速失真）。
    private readonly Dictionary<string, double> recognitionStageSeconds = new(StringComparer.Ordinal);
    private readonly Stopwatch recognitionStageSecondsWatch = new();
    private TimeSpan recognitionExcludedWait;
    // 本次任务的本地 OCR 客户端台账：候选筛选 small、主识别 medium、原图复读与补读各自新建客户端，
    // 诊断要按阶段汇总它们的实际启动/缓存/推理计数与 worker 耗时（C4）；同一实例只记一次，
    // 每个任务（StartRecognitionTiming）开头清空，绝不把上一轮任务的累计值带进来。
    private readonly List<(string Stage, PaddleLocalOcrClient Client)> localOcrClients = new();
    private int recognitionCompleted;
    private int recognitionTotal;
    private string[] imagePaths = [];
    private DateOnly issueDate;
    private string? selectedImageDirectory;
    private string? selectedRulePath;
    private TaskCompletionSource<bool>? cloudResume;
    private IReadOnlyList<OcrRule> lastRules = [];
    private ResultValues lastValues = new(StringComparer.Ordinal);
    private Dictionary<string, string> lastMissingReasons = new(StringComparer.Ordinal);
    private HashSet<string> lastTextRecognizedRuleIds = new(StringComparer.Ordinal);
    // 群结果 TXT 里已经有值（多半是手工改过）的规则：复抓要跳过它们。
    private HashSet<string> lastConcludedValueRuleIds = new(StringComparer.Ordinal);
    private Dictionary<string, IReadOnlyList<string>> lastCloudOcrResults = new(StringComparer.OrdinalIgnoreCase);
    // 候选/复抓阶段读不出来的图片：单图读盘失败要留在缺失原因里，不能退化成「未找到对应图片」。
    private readonly Dictionary<string, string> lastLocalImageReadErrors = new(StringComparer.OrdinalIgnoreCase);
    private ResultEvidenceLedger lastEvidenceLedger = new();
    private int lastIssue;
    private bool isBusy;
    private bool showRecognizeButton;
    private bool retryUsesLocalOcr;
    private LocalOcrDevice ocrDevice;
    private bool useDualLocalOcr;
    private TableLayoutPanel? settingsContent;
    private bool closeWhenIdle;
    private bool automaticLocalOcrRunning;
    private bool settingsDialogOpen;
    // 抓图程序抓完一个群就通过命名管道喊一声：这里排队，一次只跑一个群。
    // 收到通知后先等 5 秒再动，留出抓图程序搬运文件的时间，避免读到半个目录。
    private static readonly TimeSpan CaptureCompletionDelay = TimeSpan.FromSeconds(5);
    private readonly List<(string Group, DateTime DueAt)> captureCompletions = new();
    private bool captureCompletionRunning;
    private CaptureNotificationListener? captureNotificationListener;
    private SynchronizationContext? uiSynchronizationContext;
    private CancellationTokenSource? activeCancellation;
    private CancellationToken ActiveToken => activeCancellation?.Token ?? CancellationToken.None;

    public MainForm() : this(UiSettings.ResolveImageRootDirectory(AppContext.BaseDirectory), info => Process.Start(info)) { }

    private static Icon? LoadAppIcon()
    {
        using Stream? stream = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico");
        return stream is null ? null : new Icon(stream);
    }

    internal MainForm(string imageDirectory, Action<ProcessStartInfo> openFile)
    {
        imageRootDirectory = imageDirectory;
        this.openFile = openFile;
        Text = $"OCR 整行提取工具 NVIDIA CUDA版 v{typeof(MainForm).Assembly.GetName().Version?.ToString(3)}";
        Icon = LoadAppIcon();
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1100, 700);
        Size = new Size(1440, 860);
        Font = new Font("Microsoft YaHei UI", 10F);
        BackColor = WindowBackground;
        ForeColor = PrimaryText;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        ConfigureControls();
        credentialSelector.Items.AddRange(["自动轮换", "腾讯 A", "腾讯 B", "腾讯 C", "百度 A", "百度 D", "腾讯 D"]);
        credentialSelector.SelectedIndex = 0;
        credentialSelector.SelectedIndexChanged += (_, _) =>
        {
            RefreshCredentialLabel();
            LogOperation($"选择OCR账号（{credentialSelector.Text}）");
        };
        issueInput.ValueChanged += (_, _) =>
        {
            if (isBusy) return;
            LoadExistingGroupResult();
            manualDistributeButton.Enabled = CanManualDistribute();
            RefreshFolderResultMarkers();
            LogOperation("修改期号");
        };

        var layout = new TableLayoutPanel
        {
            Name = "rootLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            BackColor = WindowBackground, Padding = Padding.Empty, Margin = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        layout.Controls.Add(BuildAppHeader(), 0, 0);
        layout.Controls.Add(BuildWorkspace(), 0, 1);
        layout.Controls.Add(BuildStatusSection(), 0, 2);
        Controls.Add(layout);
        UiSettings initialSettings = UiSettings.Load(AppContext.BaseDirectory);
        ApplyShowRecognizeButton(initialSettings.ShowRecognizeButton);
        retryUsesLocalOcr = initialSettings.RetryUsesLocalOcr;
        ocrDevice = initialSettings.OcrDevice;
        useDualLocalOcr = initialSettings.UseDualLocalOcr;

        folderList.Click += SelectFolderListItem;
        recognizeButton.Click += RecognizeImagesAsync;
        localPrimaryButton.Click += RecognizeLocalPrimaryAsync;
        retryMissingButton.Click += RetryMissingAsync;
        manualDistributeButton.Click += ManualDistributeAsync;
        batchDistributeButton.Click += BatchDistributeAsync;
        continueButton.Click += ContinueCloudOcr;
        openGroupResultsButton.Click += (_, _) => OpenGroupResults();
        clearResultsButton.Click += ClearOutputFiles;
        missingSummaryButton.Click += SummarizeMissingAsync;
        settingsButton.Click += OpenSettings;
        RegisterOperationLogging();
        dateTimer.Tick += (_, _) =>
        {
            OperationLog.ClearIfExpired(AppContext.BaseDirectory);
            RefreshCredentialLabel();
        };
        dateTimer.Start();
        OperationLog.ClearIfExpired(AppContext.BaseDirectory);
        RecognitionStateStore.ClearStaleDays(AppContext.BaseDirectory);
        DistributionStateCleanup.ClearStaleBefore(ResultFilePaths.ConfigurationDirectory(AppContext.BaseDirectory));
        FailureLog.CleanupBefore(AppContext.BaseDirectory, CredentialSchedule.TodayInBeijing());
        PaddleLocalOcrClient.ClearStaleCacheIfNeeded();
        issueDate = CredentialSchedule.TodayInBeijing();
        LogOperation("启动程序");
        RefreshCredentialLabel();
        RefreshFolderList(null, EventArgs.Empty);
        folderRefreshTimer.Tick += RefreshFolderList;
        // 有排队中的抓图通知、而刚才正在忙，就趁这次刷新接着处理。
        folderRefreshTimer.Tick += (_, _) => ProcessPendingCaptureCompletions();
        folderRefreshTimer.Start();
        recognitionTimer.Tick += (_, _) => UpdateRecognitionTiming();
        // 抓图完成由抓图程序通知（命名管道），不再定时扫目录、也不再等图片“稳定一分钟”。
        // 管道的等待在窗口显示后再开（OnShown）：句柄没建好时 InvokeRequired 会误报，通知会跑到后台线程上碰界面。
        uiSynchronizationContext = SynchronizationContext.Current;
        captureNotificationListener = new CaptureNotificationListener(OnGroupCaptureCompleted);
    }

    private static Control BuildAppHeader()
    {
        var header = new Panel
        {
            Name = "appHeader", Dock = DockStyle.Fill, BackColor = WindowBackground,
            Margin = Padding.Empty, Padding = new Padding(24, 12, 24, 12)
        };
        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            BackColor = WindowBackground, Margin = Padding.Empty, Padding = Padding.Empty
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        inner.Controls.Add(new Label
        {
            Text = "ATELIER / 本地识别工作室", Dock = DockStyle.Fill, AutoSize = false,
            ForeColor = SecondaryText, Font = new Font("Microsoft YaHei UI", 9F), TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        inner.Controls.Add(new Label
        {
            Text = "NVIDIA CUDA · 本地工作区", AutoSize = true, ForeColor = AccentAmber,
            Font = new Font("Microsoft YaHei UI", 9F),
            TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Right
        }, 1, 0);
        header.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = BorderColor });
        header.Controls.Add(inner);
        return header;
    }

    private Control BuildWorkspace()
    {
        var desk = new DarkRoundedPanel
        {
            Name = "workspaceDesk", Dock = DockStyle.Fill, BackColor = CardBackground,
            BorderColor = BorderColor, CornerRadius = DeskRadius,
            Padding = new Padding(22, 12, 22, 12), Margin = new Padding(24, 0, 24, 14)
        };
        var workspace = new TableLayoutPanel
        {
            Name = "workspaceLayout", Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
            Padding = Padding.Empty, BackColor = CardBackground,
            Margin = Padding.Empty
        };
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Control laneOne = BuildLaneOne();
        Control laneTwo = BuildLaneTwo();
        Control laneThree = BuildLaneThree();
        laneOne.Margin = new Padding(0, 0, 12, 0);
        laneTwo.Margin = new Padding(12, 0, 12, 0);
        laneThree.Margin = new Padding(12, 0, 0, 0);
        workspace.Controls.Add(laneOne, 0, 0);
        workspace.Controls.Add(laneTwo, 1, 0);
        workspace.Controls.Add(laneThree, 2, 0);
        desk.Controls.Add(workspace);
        return desk;
    }

    private static TableLayoutPanel BuildLane(string number, string title)
    {
        var lane = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = CardBackground, Margin = Padding.Empty, Padding = Padding.Empty
        };
        lane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        lane.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        lane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = CardBackground, Margin = Padding.Empty, Padding = new Padding(0, 0, 0, 12)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var heading = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            BackColor = CardBackground, Margin = Padding.Empty, Padding = Padding.Empty
        };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.Controls.Add(new Label
        {
            Text = number, Dock = DockStyle.Fill, AutoSize = false, ForeColor = AccentAmber,
            Font = new Font(HeadingFontFamily, 14F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        heading.Controls.Add(new Label
        {
            Text = title, Dock = DockStyle.Fill, AutoSize = false, ForeColor = PrimaryText,
            Font = new Font(HeadingFontFamily, 15F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft
        }, 1, 0);
        header.Controls.Add(heading, 0, 0);
        header.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = BorderColor }, 0, 1);
        lane.Controls.Add(header, 0, 0);
        return lane;
    }

    private Control BuildLaneOne()
    {
        TableLayoutPanel lane = BuildLane("01", "选择资料");
        var host = new DarkRoundedPanel
        {
            Name = "sidebarScrollHost", Dock = DockStyle.Fill, AutoScroll = true,
            BackColor = CardBackground, BorderColor = BorderColor, BorderVisible = false,
            CornerRadius = CardRadius,
            Padding = new Padding(20, 8, 20, 8), Margin = Padding.Empty
        };
        var sidebar = new TableLayoutPanel
        {
            Name = "sidebarLayout", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = CardBackground, Margin = Padding.Empty, Padding = Padding.Empty
        };
        sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        sidebar.Controls.Add(FieldLabel("资料群组"), 0, 0);
        folderList.Dock = DockStyle.Fill;
        folderList.Margin = Padding.Empty;
        sidebar.Controls.Add(folderList, 0, 1);
        host.Controls.Add(sidebar);

        var laneContent = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = CardBackground, Margin = Padding.Empty, Padding = Padding.Empty
        };
        laneContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        laneContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        laneContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 300));
        Control tools = BuildToolsSection();
        tools.Margin = new Padding(0, 12, 0, 0);
        laneContent.Controls.Add(host, 0, 0);
        laneContent.Controls.Add(tools, 0, 1);
        lane.Controls.Add(laneContent, 0, 1);
        return lane;
    }

    private Control BuildLaneTwo()
    {
        TableLayoutPanel lane = BuildLane("02", "核对与识别");
        var card = CreateCard("settingsSection");
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 13,
            Padding = new Padding(24, 22, 24, 22), BackColor = CardBackground,
            Margin = Padding.Empty
        };
        settingsContent = content;
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (float height in new[] { 22F, 48F, 18F, 22F, 48F, 18F, 22F, 48F, 20F })
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 16F));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 80F));

        content.Controls.Add(FieldLabel("提取期号"), 0, 0);
        content.Controls.Add(WrapField(issueInput), 0, 1);
        content.Controls.Add(FieldLabel("OCR 配置"), 0, 3);
        credentialSelector.Dock = DockStyle.Fill;
        credentialSelector.Margin = Padding.Empty;
        content.Controls.Add(credentialSelector, 0, 4);
        content.Controls.Add(FieldLabel("资料文件夹"), 0, 6);
        content.Controls.Add(WrapField(folderNameLabel), 0, 7);

        Control previewSection = BuildPreviewSection();
        previewSection.Margin = Padding.Empty;
        content.Controls.Add(previewSection, 0, 9);

        recognizeButton.Dock = DockStyle.Fill;
        recognizeButton.Margin = Padding.Empty;
        content.Controls.Add(recognizeButton, 0, 11);
        localPrimaryButton.Dock = DockStyle.Fill;
        localPrimaryButton.Margin = new Padding(0, 16, 0, 0);
        content.Controls.Add(localPrimaryButton, 0, 12);

        card.Controls.Add(content);
        card.Margin = Padding.Empty;
        lane.Controls.Add(card, 0, 1);
        return lane;
    }

    private Control BuildToolsSection()
    {
        var card = CreateCard("toolsSection");
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
            Padding = new Padding(18, 10, 18, 22), BackColor = CardBackground,
            Margin = Padding.Empty
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // 不显示「工具」标题：这一行留给“一键分流”，按钮组整体也向上提了一点。
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

        settingsButton.Dock = DockStyle.Fill;
        settingsButton.Margin = new Padding(0, 0, 0, 10);
        content.Controls.Add(settingsButton, 0, 1);
        missingSummaryButton.Dock = DockStyle.Fill;
        missingSummaryButton.Margin = new Padding(0, 0, 0, 10);
        content.Controls.Add(missingSummaryButton, 0, 2);
        retryMissingButton.Dock = DockStyle.Fill;
        retryMissingButton.Margin = new Padding(0, 0, 0, 10);
        content.Controls.Add(retryMissingButton, 0, 3);

        var distributeAction = new Panel
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10), BackColor = CardBackground
        };
        manualDistributeButton.Dock = DockStyle.Fill;
        manualDistributeButton.Margin = Padding.Empty;
        continueButton.Dock = DockStyle.Fill;
        continueButton.Margin = Padding.Empty;
        distributeAction.Controls.Add(manualDistributeButton);
        distributeAction.Controls.Add(continueButton);
        content.Controls.Add(distributeAction, 0, 4);

        batchDistributeButton.Dock = DockStyle.Fill;
        batchDistributeButton.Margin = new Padding(0, 10, 0, 0);
        content.Controls.Add(batchDistributeButton, 0, 5);

        card.Controls.Add(content);
        return card;
    }

    private Control BuildPreviewSection()
    {
        var card = CreateCard("previewSection");
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Padding = Padding.Empty, BackColor = CardBackground
        };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.Controls.Add(CardHeader("图片预览"), 0, 0);

        var previewHost = new Panel
        {
            Dock = DockStyle.Fill, Padding = new Padding(14), BackColor = CardBackground,
            Margin = Padding.Empty
        };
        previewHost.Controls.Add(preview);
        content.Controls.Add(previewHost, 0, 1);
        card.Controls.Add(content);
        return card;
    }

    private Control BuildLaneThree()
    {
        TableLayoutPanel lane = BuildLane("03", "结果处理");
        var card = CreateCard("resultsSection");
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Padding = new Padding(24, 22, 24, 22), BackColor = CardBackground,
            Margin = Padding.Empty
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
            BackColor = CardBackground, Margin = Padding.Empty
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Label resultsTitle = CardHeader("识别结果");
        resultsTitle.AutoEllipsis = true;
        header.Controls.Add(resultsTitle, 0, 0);
        recognitionTimingLabel.AutoSize = true;
        recognitionTimingLabel.Anchor = AnchorStyles.Right;
        recognitionTimingLabel.Margin = new Padding(6, 0, 22, 0);
        openGroupResultsButton.Anchor = AnchorStyles.None;
        openGroupResultsButton.Margin = Padding.Empty;
        header.Controls.Add(recognitionTimingLabel, 1, 0);
        header.Controls.Add(openGroupResultsButton, 2, 0);
        content.Controls.Add(header, 0, 0);

        var resultsHost = new DarkRoundedPanel
        {
            Name = "resultsHost", Dock = DockStyle.Fill, BackColor = InputBackground,
            BorderColor = BorderColor, BorderVisible = false, CornerRadius = CardRadius,
            Padding = new Padding(18), Margin = new Padding(0, 12, 0, 0)
        };
        resultsHost.Controls.Add(resultsBox);
        content.Controls.Add(resultsHost, 0, 1);

        clearResultsButton.Dock = DockStyle.Fill;
        clearResultsButton.Margin = new Padding(0, 16, 0, 0);
        content.Controls.Add(clearResultsButton, 0, 2);

        card.Controls.Add(content);
        card.Margin = Padding.Empty;
        lane.Controls.Add(card, 0, 1);
        return lane;
    }

    private Control BuildStatusSection()
    {
        var card = CreateCard("statusSection");
        card.Margin = new Padding(16, 0, 16, 14);
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
            Padding = new Padding(18, 10, 18, 10), BackColor = CardBackground
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var summary = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1,
            BackColor = CardBackground, Margin = new Padding(0, 0, 18, 0)
        };
        summary.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        credentialLabel.AutoSize = false;
        credentialLabel.AutoEllipsis = true;
        credentialLabel.Dock = DockStyle.Fill;
        credentialLabel.ForeColor = SecondaryText;
        credentialLabel.TextAlign = ContentAlignment.MiddleLeft;
        summary.Controls.Add(credentialLabel, 0, 0);
        content.Controls.Add(summary, 0, 0);

        var progress = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = CardBackground, Margin = new Padding(0, 2, 18, 0)
        };
        progress.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        progress.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
        progress.Controls.Add(FieldLabel("处理进度"), 0, 0);
        progressBar.Margin = new Padding(0, 4, 0, 0);
        progress.Controls.Add(progressBar, 0, 1);
        content.Controls.Add(progress, 1, 0);
        statusLabel.Padding = new Padding(4, 0, 0, 0);
        content.Controls.Add(statusLabel, 2, 0);
        card.Controls.Add(content);
        return card;
    }

    private static DarkRoundedPanel CreateCard(string name) => new()
    {
        Name = name, Dock = DockStyle.Fill, BackColor = CardBackground,
        BorderColor = BorderColor, BorderVisible = false, CornerRadius = CardRadius,
        Padding = new Padding(1)
    };

    // All three settings fields share one drawn frame so their borders and text
    // insets line up instead of mixing native and custom chrome.
    private static Control WrapField(Control field)
    {
        field.Dock = DockStyle.Fill;
        field.Margin = Padding.Empty;
        bool isNumeric = field is NumericUpDown;
        if (field is NumericUpDown upDown)
            upDown.BorderStyle = BorderStyle.None;
        else if (field is Label label)
            label.BorderStyle = BorderStyle.None;
        field.BackColor = InputBackground;
        var frame = new DarkRoundedPanel
        {
            Name = field.Name + "Frame", Dock = DockStyle.Fill, BackColor = InputBackground,
            BorderColor = BorderColor, CornerRadius = 6, Padding = new Padding(1),
            Margin = Padding.Empty
        };
        if (isNumeric)
            frame.Padding = new Padding(1, 12, 1, 12);
        frame.Controls.Add(field);
        return frame;
    }

    private static Label SectionTitle(string text) => new()
    {
        Text = text, Dock = DockStyle.Fill, AutoSize = false, ForeColor = PrimaryText,
        Font = new Font(HeadingFontFamily, 13F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft
    };

    private static Label CardHeader(string text) => new()
    {
        Text = text, Dock = DockStyle.Fill, AutoSize = false, ForeColor = PrimaryText,
        Font = new Font(HeadingFontFamily, 13F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(18, 0, 0, 0)
    };

    private static Label FieldLabel(string text) => new()
    {
        Text = text, Dock = DockStyle.Fill, AutoSize = false, ForeColor = SecondaryText,
        Font = new Font("Microsoft YaHei UI", 9F), TextAlign = ContentAlignment.BottomLeft
    };

    private void ConfigureControls()
    {
        issueInput.Name = "issueInput";
        issueInput.AccessibleName = "提取期号";
        issueInput.TabIndex = 0;
        issueInput.BackColor = InputBackground;
        issueInput.ForeColor = PrimaryText;
        issueInput.BorderStyle = BorderStyle.None;
        issueInput.Font = new Font("Microsoft YaHei UI", 11F);

        credentialSelector.Name = "credentialSelector";
        credentialSelector.AccessibleName = "OCR 配置";
        credentialSelector.TabIndex = 1;
        credentialSelector.BackColor = InputBackground;
        credentialSelector.ForeColor = PrimaryText;
        credentialSelector.FlatStyle = FlatStyle.Flat;
        credentialSelector.DrawMode = DrawMode.OwnerDrawFixed;
        credentialSelector.ItemHeight = 28;
        credentialSelector.DrawItem += DrawCredentialItem;

        foreach (Control child in issueInput.Controls)
        {
            child.BackColor = InputBackground;
            child.ForeColor = PrimaryText;
        }

        folderNameLabel.Name = "selectedFolder";
        folderNameLabel.AccessibleName = "当前资料文件夹";
        folderNameLabel.BackColor = InputBackground;
        folderNameLabel.ForeColor = PrimaryText;
        folderNameLabel.BorderStyle = BorderStyle.None;
        folderNameLabel.Padding = new Padding(12, 0, 12, 0);

        folderList.Name = "folderList";
        folderList.AccessibleName = "可选资料群";
        folderList.TabIndex = 4;
        folderList.DisplayMember = nameof(DirectoryInfo.Name);
        folderList.Font = new Font("Microsoft YaHei UI", 10F);
        folderList.ItemHeight = folderList.Font.Height + 10;
        folderList.DrawItem += DrawFolderItem;

        preview.Name = "imagePreview";
        preview.AccessibleName = "图片预览";
        resultsBox.Name = "recognitionResults";
        resultsBox.AccessibleName = "识别结果";
        progressBar.Name = "ocrProgress";
        progressBar.AccessibleName = "OCR 处理进度";
        progressBar.BackColor = InputBackground;
        progressBar.ForeColor = AccentAmber;

        ConfigureButton(recognizeButton, "开始识别", CardBackground, AccentAmber, AccentAmber, 3);
        ConfigureButton(localPrimaryButton, "本地主识别", AccentAmber, OnAccent, AccentAmber, 4);
        localPrimaryButton.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
        localPrimaryButton.Height = 64;
        ConfigureButton(clearResultsButton, "清除结果", CardBackground, DangerRed, DangerBorder, 9);
        ConfigureButton(missingSummaryButton, "统计缺失", CardBackground, PrimaryText, BorderColor, 13);
        ConfigureButton(retryMissingButton, "手动复抓缺失", CardBackground, PrimaryText, BorderColor, 10);
        ConfigureButton(manualDistributeButton, "手动分流", CardBackground, PrimaryText, BorderColor, 12);
        ConfigureButton(batchDistributeButton, "一键分流", CardBackground, PrimaryText, BorderColor, 15);
        ConfigureButton(continueButton, "继续云 OCR", CardBackground, AccentAmber, AccentAmber, 11);
        ConfigureButton(openGroupResultsButton, "打开群结果", CardBackground, PrimaryText, BorderColor, 6);
        ConfigureButton(settingsButton, "设置", CardBackground, PrimaryText, BorderColor, 14);

        // The result-header button shares an auto-sized column, so it must size
        // to its caption instead of the default control width.
        openGroupResultsButton.AutoSize = true;
        openGroupResultsButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        openGroupResultsButton.MinimumSize = new Size(0, 48);
        openGroupResultsButton.Padding = new Padding(12, 0, 12, 0);
    }

    private static void ConfigureButton(
        Button button,
        string accessibleName,
        Color enabledBackground,
        Color enabledForeground,
        Color enabledBorder,
        int tabIndex)
    {
        button.Name = accessibleName;
        button.AccessibleName = accessibleName;
        button.TabIndex = tabIndex;
        button.AutoSize = false;
        button.Height = 48;
        button.Padding = Padding.Empty;
        button.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.MouseOverBackColor = enabledBackground == AccentAmber
            ? Color.FromArgb(255, 191, 121)
            : Color.FromArgb(61, 65, 57);
        button.FlatAppearance.MouseDownBackColor = enabledBackground == AccentAmber
            ? Color.FromArgb(216, 138, 62)
            : Color.FromArgb(74, 79, 69);

        void RefreshStyle(object? _, EventArgs __)
        {
            button.BackColor = button.Enabled ? enabledBackground : DisabledBackground;
            button.ForeColor = button.Enabled ? enabledForeground : Color.FromArgb(140, 144, 132);
            button.FlatAppearance.BorderColor = button.Enabled ? enabledBorder : BorderColor;
        }

        button.EnabledChanged += RefreshStyle;
        RefreshStyle(null, EventArgs.Empty);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int enabled = 1;
            int result = DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref enabled, sizeof(int));
            if (result != 0)
                _ = DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkModeLegacy, ref enabled, sizeof(int));
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // 窗口句柄这时才建好，管道监听也从这里开始，避免通知在没句柄时跑到后台线程。
        captureNotificationListener?.Start();
        ApplyDarkNativeTheme(issueInput, string.Empty);
        ApplyDarkNativeTheme(credentialSelector, string.Empty);
        ApplyDarkNativeTheme(folderList, "DarkMode_Explorer");
        ApplyDarkNativeTheme(resultsBox, "DarkMode_Explorer");
    }

    private static void ApplyDarkNativeTheme(Control control, string theme)
    {
        try
        {
            if (!control.IsHandleCreated)
                control.CreateControl();
            _ = SetWindowTheme(control.Handle, theme, null);
            foreach (Control child in control.Controls)
            {
                child.BackColor = InputBackground;
                child.ForeColor = PrimaryText;
                ApplyDarkNativeTheme(child, theme);
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    private static void DrawCredentialItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox comboBox)
            return;

        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color background = selected ? Color.FromArgb(74, 62, 46) : InputBackground;
        using var brush = new SolidBrush(background);
        e.Graphics.FillRectangle(brush, e.Bounds);
        if (e.Index >= 0)
        {
            string text = comboBox.GetItemText(comboBox.Items[e.Index]) ?? string.Empty;
            TextRenderer.DrawText(
                e.Graphics,
                text,
                comboBox.Font,
                e.Bounds with { X = e.Bounds.X + 12, Width = Math.Max(0, e.Bounds.Width - 16) },
                PrimaryText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        e.DrawFocusRectangle();
    }

    private void DrawFolderItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= folderList.Items.Count)
            return;

        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color background = selected ? Color.FromArgb(74, 62, 46) : InputBackground;
        using var brush = new SolidBrush(background);
        e.Graphics.FillRectangle(brush, e.Bounds);

        bool hasResult = folderList.Items[e.Index] is DirectoryInfo folder
            && foldersWithCurrentIssueResult.Contains(folder.FullName);
        // 一次都没分流 → 绿色；分流过但补抓又来了没分流的行 → 蓝色；全分流完 → 原来的红色；没结果 → 正常色。
        bool undistributed = hasResult
            && folderList.Items[e.Index] is DirectoryInfo pendingFolder
            && foldersWithoutDistribution.Contains(pendingFolder.FullName);
        bool pendingDistribution = hasResult
            && folderList.Items[e.Index] is DirectoryInfo pendingDistributionFolder
            && foldersWithPendingDistribution.Contains(pendingDistributionFolder.FullName);
        // 抓取设置里关掉的群：置灰表示不抓取、也不能识别；仍然列出来，方便看清目录还在。
        bool captureDisabled = folderList.Items[e.Index] is DirectoryInfo captureFolder
            && !captureSettings.IsGroupEnabled(GroupNameForFolderItem(captureFolder));
        Color foreground = GetFolderForeground(hasResult, undistributed, pendingDistribution, captureDisabled);
        TextRenderer.DrawText(
            e.Graphics,
            folderList.GetItemText(folderList.Items[e.Index]),
            folderList.Font,
            e.Bounds with { X = e.Bounds.X + 6, Width = Math.Max(0, e.Bounds.Width - 10) },
            foreground,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis);
        if (selected)
            e.DrawFocusRectangle();
    }

    // 群名颜色只由这四个状态决定，单独抽出来方便测试优先级：灰 > 蓝 > 绿 > 红 > 正常。
    internal static Color GetFolderForeground(bool hasResult, bool undistributed, bool pendingDistribution, bool captureDisabled)
    {
        if (captureDisabled)
            return SecondaryText;
        if (pendingDistribution)
            return ReadyBlue;
        if (undistributed)
            return ReadyGreen;
        return hasResult ? DangerRed : PrimaryText;
    }

    private void RefreshCredentialLabel()
    {
        CloudOcrCacheStore.ClearExpired(AppContext.BaseDirectory);
        DateOnly date = CredentialSchedule.TodayInBeijing();
        if (issueDate != date && !isBusy)
        {
            PaddleLocalOcrClient.ClearStaleCacheIfNeeded();
            RecognitionStateStore.ClearAll(AppContext.BaseDirectory);
            DistributionStateCleanup.ClearStaleBefore(ResultFilePaths.ConfigurationDirectory(AppContext.BaseDirectory), date);
            FailureLog.CleanupBefore(AppContext.BaseDirectory, date);
            issueInput.Value = CredentialSchedule.IssueForDate(date);
            issueDate = date;
        }
        if (credentialSelector.SelectedIndex <= 0)
        {
            credentialLabel.Text = $"云账号：{CredentialSchedule.DescribeDate(date).DisplayName}（每日 00:00 自动轮换）";
            return;
        }

        credentialLabel.Text = $"云账号：{CredentialSchedule.DescribeSlot(credentialSelector.SelectedIndex - 1).DisplayName}（临时使用，不改变自动轮换）";
    }

    private void RefreshFolderList(object? sender, EventArgs e)
    {
        string[] folders;
        try
        {
            folders = ImageFolderScanner.ListSubfolders(imageRootDirectory);
        }
        catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException)
        {
            // A transient polling failure must not clear the list or interrupt OCR with a dialog.
            if (sender is null)
                statusLabel.Text = "群目录暂不可用，恢复后会自动更新。";
            return;
        }
        if (statusLabel.Text == "群目录暂不可用，恢复后会自动更新。")
            statusLabel.Text = "请在列表中选择群组。";
        if (!folderList.Items.Cast<DirectoryInfo>().Select(folder => folder.FullName)
            .SequenceEqual(folders, StringComparer.OrdinalIgnoreCase))
        {
            int topIndex = folderList.TopIndex;
            folderList.BeginUpdate();
            try
            {
                folderList.Items.Clear();
                folderList.Items.AddRange(folders.Select(folder => new DirectoryInfo(folder)).ToArray());
                folderList.SelectedIndex = Array.FindIndex(folders,
                    folder => string.Equals(folder, selectedImageDirectory, StringComparison.OrdinalIgnoreCase));
                if (folders.Length > 0)
                    folderList.TopIndex = Math.Clamp(topIndex, 0, folders.Length - 1);
            }
            finally { folderList.EndUpdate(); }
        }
        // 群名快照每轮都重算：规则 JSON 新增/改 group 名后必须当轮生效（不能等群目录变化）。
        // 读盘开销由 RuleCatalog 的“文件名+长度+修改时间”签名缓存兜住，目录没变时不重复解析。
        folderGroupNames = RuleCatalog.GroupNamesForFolders(AppContext.BaseDirectory, folders);
        // 抓取设置跟着同一节拍刷新：“抓取设置”窗口勾完立即落盘，主界面 2 秒内就按新设置置灰和拦截。
        CurrentCaptureSettings();
        // 封存状态也跟着刷新：新图到了要立刻解封，攒满三天要立刻封存。
        RefreshFolderArchive();
        // 当前选中的群刚被关掉：直接清掉选择，别让按钮靠抛异常兜底。
        // 识别过程中不动选择，等这一轮跑完再说。
        if (!isBusy && selectedImageDirectory is not null)
        {
            string selectedGroup = folderGroupNames.TryGetValue(selectedImageDirectory, out string? currentGroup)
                ? currentGroup
                : RuleCatalog.BaseGroupName(Path.GetFileName(Path.TrimEndingDirectorySeparator(selectedImageDirectory)));
            if (!captureSettings.IsGroupEnabled(selectedGroup))
            {
                folderList.SelectedIndex = -1;
                selectedImageDirectory = null;
                selectedRulePath = null;
                imagePaths = [];
                folderNameLabel.Text = "尚未选择";
                resultsBox.Clear();
                ClearPreview();
                recognizeButton.Enabled = false;
                localPrimaryButton.Enabled = false;
                ClearRetryState();
                statusLabel.Text = $"「{selectedGroup}」在抓取设置里已关闭：不抓取，也不识别。";
            }
        }
        RefreshFolderResultMarkers();
    }

    // 群目录 → 基础群名 的快照；每轮刷新时重算，靠 RuleCatalog 的签名缓存避免重复解析。
    private IReadOnlyDictionary<string, string> folderGroupNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    // 抓取设置（哪些群、哪些条目不抓取/不识别）。按“文件长度＋修改时间”签名缓存：
    // 群列表每 2 秒刷新一次，签名没变就不重复读盘解析。
    private CaptureSettings captureSettings = new();
    private string captureSettingsSignature = string.Empty;

    private CaptureSettings CurrentCaptureSettings()
    {
        string path = CaptureSettings.PathFor(AppContext.BaseDirectory);
        string signature;
        try
        {
            var info = new FileInfo(path);
            signature = info.Exists ? $"{info.Length}\u001e{info.LastWriteTimeUtc.Ticks}" : "missing";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return captureSettings;
        }
        if (string.Equals(signature, captureSettingsSignature, StringComparison.Ordinal))
            return captureSettings;
        captureSettings = CaptureSettings.Load(AppContext.BaseDirectory);
        captureSettingsSignature = signature;
        return captureSettings;
    }

    // 目录封存（某些子目录连续三天没新图就临时不识别）。同样按“文件长度＋修改时间”签名缓存；
    // 每 2 秒的群列表刷新顺带重新核对一遍封存状态，有变化才写盘。
    private FolderArchive folderArchive = new();
    private string folderArchiveSignature = string.Empty;

    private FolderArchive CurrentFolderArchive()
    {
        string path = FolderArchive.PathFor(AppContext.BaseDirectory);
        string signature;
        try
        {
            var info = new FileInfo(path);
            signature = info.Exists ? $"{info.Length}\u001e{info.LastWriteTimeUtc.Ticks}" : "missing";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return folderArchive;
        }
        if (string.Equals(signature, folderArchiveSignature, StringComparison.Ordinal))
            return folderArchive;
        folderArchive = FolderArchive.Load(AppContext.BaseDirectory);
        folderArchiveSignature = signature;
        return folderArchive;
    }

    private void SaveFolderArchive(FolderArchive changed)
    {
        try
        {
            changed.Save(AppContext.BaseDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 封存状态写不进去就当这轮没变：识别照常，下一轮刷新再试。
            return;
        }
        var info = new FileInfo(FolderArchive.PathFor(AppContext.BaseDirectory));
        folderArchiveSignature = info.Exists ? $"{info.Length}\u001e{info.LastWriteTimeUtc.Ticks}" : "missing";
    }

    // 封存判定要扫全部图片的文件名，比“读一个设置文件”贵得多；而它的最小粒度是“天”，
    // 所以最多每分钟核对一次，界面刷新（每 2 秒）不会跟着扫盘。
    private DateTime folderArchiveCheckedAt = DateTime.MinValue;

    private void RefreshFolderArchive()
    {
        DateTime now = CredentialSchedule.NowInBeijing();
        if (folderArchiveCheckedAt != DateTime.MinValue && now - folderArchiveCheckedAt < TimeSpan.FromMinutes(1))
            return;
        folderArchiveCheckedAt = now;
        FolderArchive archive = CurrentFolderArchive();
        var notices = new List<string>();
        bool changed;
        try
        {
            changed = FolderArchive.Refresh(archive, AppContext.BaseDirectory, imageRootDirectory,
                DateOnly.FromDateTime(now), notices.Add);
        }
        catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException
            or JsonException or ArgumentException)
        {
            // 封存核对失败不能打断识别或界面：下一分钟再试。
            return;
        }
        if (!changed)
            return;
        SaveFolderArchive(archive);
        if (notices.Count > 0)
        {
            statusLabel.Text = notices[^1];
            OperationLog.Append(AppContext.BaseDirectory, notices[^1], null, Decimal.ToInt32(issueInput.Value));
        }
        // 封存范围变了：当前选中的图、按钮的可用状态都要跟着重算。
        if (selectedImageDirectory is not null && !isBusy)
            RefreshImagesForRetry();
        if (!isBusy)
        {
            bool hasRules = selectedRulePath is not null && File.Exists(selectedRulePath);
            recognizeButton.Enabled = imagePaths.Length > 0 && hasRules;
            localPrimaryButton.Enabled = imagePaths.Length > 0 && hasRules;
            retryMissingButton.Enabled = CanRetryMissing();
            manualDistributeButton.Enabled = CanManualDistribute();
        }
        RefreshFolderResultMarkers();
    }

    // 存下来的目录名用于判断“没有 folder 的规则”是否也失去来源：
    // 全群目录都封了，这些条目就不该再冒出来写缺失。
    private IReadOnlyCollection<string> ArchivedCandidateFolders(string groupName, string? groupFolder)
    {
        string? folder = groupFolder ?? FindGroupImageFolder(AppContext.BaseDirectory, imageRootDirectory, groupName);
        return folder is null ? [] : CurrentFolderArchive().KnownFolders(folder, groupName);
    }

    // 真正参与识别的规则：抓取设置里关掉的、以及所在目录已被临时封存的，都要剔除。
    // 只读路径（复抓按钮、恢复旧结果、候选复核）用这个，不抛异常。
    private IReadOnlyList<OcrRule> EffectiveRules(string? groupName, string? groupFolder,
        IReadOnlyList<OcrRule> rules)
    {
        IReadOnlyList<OcrRule> enabled = CurrentCaptureSettings().EnabledRules(groupName, rules);
        if (string.IsNullOrWhiteSpace(groupName))
            return enabled;
        FolderArchive archive = CurrentFolderArchive();
        if (archive.SealedCount(groupName) == 0)
            return enabled;
        return archive.FilterRules(groupName, enabled, ArchivedCandidateFolders(groupName, groupFolder));
    }

    private string GroupNameForFolderItem(DirectoryInfo folder) =>
        folderGroupNames.TryGetValue(folder.FullName, out string? group)
            ? group
            : RuleCatalog.BaseGroupName(folder.Name);

    // 抓取设置生效后的规则：整群关闭、或条目全部关闭时明确报错，不空跑一轮。
    private IReadOnlyList<OcrRule> EnabledRulesOrThrow(string groupName, IReadOnlyList<OcrRule> catalogRules)
    {
        CaptureSettings capture = CurrentCaptureSettings();
        if (!capture.IsGroupEnabled(groupName))
            throw new OcrException($"「{groupName}」在抓取设置里已关闭：不抓取，也不识别。");
        IReadOnlyList<OcrRule> rules = capture.EnabledRules(groupName, catalogRules);
        // 目录封存：某个子目录连续三天没新图，就先不收它的条目——不识别、也不写缺失。
        FolderArchive archive = CurrentFolderArchive();
        if (archive.IsSelectedFolderSealed(groupName, selectedImageDirectory))
            throw new OcrException($"「{groupName}」的目录「{Path.GetFileName(Path.TrimEndingDirectorySeparator(selectedImageDirectory!))}」" +
                $"连续 {FolderArchive.IdleDaysBeforeSealing} 天没有新图，已临时封存：不识别，等它出现新图会自动解封。");
        if (archive.SealedCount(groupName) > 0)
        {
            rules = archive.FilterRules(groupName, rules, ArchivedCandidateFolders(groupName, selectedImageDirectory));
            if (rules.Count == 0)
                throw new OcrException($"「{groupName}」的资料所在目录都已被临时封存，没有要识别的资料。");
        }
        if (rules.Count == 0)
            throw new OcrException($"「{groupName}」的资料在抓取设置里已全部关闭，没有要识别的资料。");
        return rules;
    }

    private void RefreshFolderResultMarkers()
    {
        int issue = Decimal.ToInt32(issueInput.Value);
        string[] folders = folderList.Items.Cast<DirectoryInfo>().Select(folder => folder.FullName).ToArray();
        HashSet<string> updated;
        HashSet<string> undistributed;
        HashSet<string> pendingDistribution;
        try
        {
            if (folderGroupNames.Count == 0 && folders.Length > 0)
                folderGroupNames = RuleCatalog.GroupNamesForFolders(AppContext.BaseDirectory, folders);
            var withResult = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var withoutDistribution = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var withPendingDistribution = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folders)
            {
                if (!folderGroupNames.TryGetValue(folder, out string? groupName))
                    continue;
                string path = ResultFilePaths.ForGroupName(AppContext.BaseDirectory, groupName, issue);
                if (!File.Exists(path))
                    continue;
                withResult.Add(folder);
                // 一条「（已分流）」都没有 → 一次都没分流过，群名绿色提醒。
                // 分流过、但还有可分流数据行没带「（已分流）」→ 补抓来了新行，群名蓝色提醒。
                (bool anyDistributed, bool anyUndistributed, Exception? readFailure) = CountDistributionLines(path);
                if (readFailure is not null)
                {
                    // 读不到就按「一次都没分流」处理（绿色提醒），但要留一次日志，别把权限/占用问题吞掉。
                    if (distributionReadFailures.Add(path))
                        OperationLog.AppendException(AppContext.BaseDirectory, "刷新群列表颜色", groupName, issue, readFailure);
                }
                else
                {
                    distributionReadFailures.Remove(path);
                }
                if (!anyDistributed)
                    withoutDistribution.Add(folder);
                else if (anyUndistributed)
                    withPendingDistribution.Add(folder);
            }
            updated = withResult;
            undistributed = withoutDistribution;
            pendingDistribution = withPendingDistribution;
        }
        catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return;
        }
        if (foldersWithCurrentIssueResult.SetEquals(updated)
            && foldersWithoutDistribution.SetEquals(undistributed)
            && foldersWithPendingDistribution.SetEquals(pendingDistribution))
        {
            // 结果集没变也要重画：抓取设置刚改过群开关时，置灰必须立刻生效。
            folderList.Invalidate();
            return;
        }
        foldersWithCurrentIssueResult.Clear();
        foldersWithCurrentIssueResult.UnionWith(updated);
        foldersWithoutDistribution.Clear();
        foldersWithoutDistribution.UnionWith(undistributed);
        foldersWithPendingDistribution.Clear();
        foldersWithPendingDistribution.UnionWith(pendingDistribution);
        folderList.Invalidate();
    }

    // 统计群结果 TXT 里的可分流数据行：是否有已分流的、是否还有没分流的。
    // 空行、分类标题【…】、「来源：…」行、旧版「—— 子文件夹=…」后缀和「缺失…」行都不算可分流数据行。
    // 读不到时返回 failure，调用方按「没有」处理（群名保持绿色提醒）并记一次日志。
    private static (bool AnyDistributed, bool AnyUndistributed, Exception? Failure) CountDistributionLines(string path)
    {
        bool anyDistributed = false;
        bool anyUndistributed = false;
        try
        {
            foreach (string rawLine in File.ReadLines(path))
            {
                string line = GroupResultFormatter.RemoveLegacySourceSuffix(rawLine).Trim();
                if (line.Length == 0
                    || line.StartsWith("来源：", StringComparison.Ordinal)
                    || line.StartsWith("缺失", StringComparison.Ordinal)
                    || line.StartsWith("【", StringComparison.Ordinal) && line.EndsWith("】", StringComparison.Ordinal))
                    continue;
                if (line.EndsWith("（已分流）", StringComparison.Ordinal))
                    anyDistributed = true;
                else
                    anyUndistributed = true;
            }
        }
        catch (IOException exception)
        {
            return (false, false, exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            return (false, false, exception);
        }
        return (anyDistributed, anyUndistributed, null);
    }

    private void SelectFolderListItem(object? sender, EventArgs e)
    {
        if (folderList.SelectedItem is DirectoryInfo folder)
        {
            SelectImageDirectory(folder.FullName);
            if (string.Equals(selectedImageDirectory, folder.FullName, StringComparison.OrdinalIgnoreCase))
                LogOperation("选择群组");
        }
    }

    private void RegisterOperationLogging()
    {
        (Button Button, string Action)[] actions =
        [
            (recognizeButton, "开始识别"),
            (localPrimaryButton, "本地主识别"),
            (retryMissingButton, "手动复抓缺失"),
            (manualDistributeButton, "手动分流"),
            (batchDistributeButton, "一键分流"),
            (continueButton, "继续云OCR"),
            (openGroupResultsButton, "打开群结果"),
            (clearResultsButton, "清除"),
            (missingSummaryButton, "统计缺失"),
            (settingsButton, "设置"),
        ];
        foreach ((Button button, string action) in actions)
            button.Click += (_, _) => LogOperation(action);
    }

    private void LogOperation(string action)
    {
        string? group = selectedImageDirectory is null
            ? null
            : RuleCatalog.BaseGroupName(selectedImageDirectory);
        OperationLog.Append(AppContext.BaseDirectory, action, group, Decimal.ToInt32(issueInput.Value));
    }

    // 只记异常类型/HResult/方法名/MVID/IL 偏移，不记 Message、路径或 OCR 原文。
    private void LogUnexpected(Exception exception, string action)
    {
        string? group = selectedImageDirectory is null
            ? null
            : RuleCatalog.BaseGroupName(selectedImageDirectory);
        OperationLog.AppendException(
            AppContext.BaseDirectory, action, group, Decimal.ToInt32(issueInput.Value), exception);
    }

    /// <summary>
    /// 清理本轮临时目录：占用、路径过长、权限不足都只记一条未预期异常日志后继续，
    /// 不再静默全吞，避免 %TEMP% 下的临时副本长期堆积却毫无记录。
    /// </summary>
    private void TryDeleteTemporaryFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LogUnexpected(exception, "清理临时目录");
        }
    }

    private void SelectImageDirectory(string directory)
    {
        string directoryGroup = folderGroupNames.TryGetValue(directory, out string? knownGroup)
            ? knownGroup
            : RuleCatalog.BaseGroupName(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)));
        // 抓取设置里关掉的群不可选：保留上一次有效选择，只在状态栏说明原因。
        if (!CurrentCaptureSettings().IsGroupEnabled(directoryGroup))
        {
            statusLabel.Text = $"「{directoryGroup}」在抓取设置里已关闭：不抓取，也不识别。";
            folderList.SelectedIndex = selectedImageDirectory is null
                ? -1
                : Array.FindIndex(
                    folderList.Items.Cast<DirectoryInfo>().Select(item => item.FullName).ToArray(),
                    path => path.Equals(selectedImageDirectory, StringComparison.OrdinalIgnoreCase));
            return;
        }
        try
        {
            imagePaths = ImageFolderScanner.Scan(directory);
        }
        catch (OcrException exception)
        {
            statusLabel.Text = "固定目录不可用。";
            MessageBox.Show(this, exception.Message, "扫描失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        selectedImageDirectory = directory;
        folderNameLabel.Text = Path.GetFileName(directory);
        selectedRulePath = RuleCatalog.PathForFolder(AppContext.BaseDirectory, selectedImageDirectory);
        ClearRetryState();
        LoadExistingGroupResult();
        // 点进被封存的子目录时也不许识别：它的图整块不参与，硬跑只会一路写缺失。
        bool sealedFolder = CurrentFolderArchive().IsSelectedFolderSealed(directoryGroup, directory);
        bool hasRules = File.Exists(selectedRulePath);
        recognizeButton.Enabled = imagePaths.Length > 0 && hasRules && !sealedFolder;
        localPrimaryButton.Enabled = imagePaths.Length > 0 && hasRules && !sealedFolder;
        manualDistributeButton.Enabled = CanManualDistribute();
        if (imagePaths.Length > 0)
            ShowPreview(imagePaths[0]);
        else
            ClearPreview();
        statusLabel.Text = sealedFolder
            ? $"「{Path.GetFileName(directory)}」连续 {FolderArchive.IdleDaysBeforeSealing} 天没有新图，已临时封存：不识别，出现新图会自动解封。"
            : imagePaths.Length == 0
                ? "所选子文件夹中没有支持的图片。"
                : hasRules
                    ? "图片和对应规则已就绪，点击“开始识别”或“本地主识别”。"
                    : $"未找到对应规则文件：{Path.GetFileName(selectedRulePath)}";
        SetProgress(0, imagePaths.Length);
    }

    private async void RecognizeLocalPrimaryAsync(object? sender, EventArgs e)
    {
        await RunLocalPrimaryRecognitionAsync();
    }

    private async Task<bool> RunLocalPrimaryRecognitionAsync(bool allowCloudFallback = true, bool automatic = false)
    {
        int issue = Decimal.ToInt32(issueInput.Value);
        string? temporaryCropFolder = null;
        string recoveryInputFolder = Path.Combine(Path.GetTempPath(), "OcrLineTool-NVIDIA-CUDA", "recovery", Guid.NewGuid().ToString("N"));
        // 诊断用任务标识与开始时间：让诊断能区分“哪一轮、什么模式、是否完成”。
        string taskId = Guid.NewGuid().ToString("N");
        DateTimeOffset startedAt = DateTimeOffset.Now;
        ClearRetryState();
        SetBusy(true);
        StartRecognitionTiming();
        resultsBox.Clear();

        try
        {
            RefreshImagesForRetry();
            if (imagePaths.Length == 0) throw new OcrException("所选目录没有可识别图片。");
            var localClient = CreateLocalOcrClient();
            TrackLocalOcrClient("本地主识别（medium）", localClient);
            if (ocrDevice == LocalOcrDevice.Gpu)
                await localClient.EnsureCudaAvailableAsync(ActiveToken);

            string groupName = RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, selectedImageDirectory!);
            // 抓取设置里关掉的群/条目在这里就被过滤：不抓取、不识别，也不算缺失。
            IReadOnlyList<OcrRule> rules = EnabledRulesOrThrow(groupName, RuleCatalog.Load(selectedRulePath
                ?? throw new OcrException("请先选择要读取的子文件夹。")));

            // 复用旧模式的候选筛选、模板裁剪和目录约束；新模式只替换最终识别模型。
            CandidateSelection selection = await SelectCandidatesAsync(
                rules,
                issue,
                allowTemplateSubset: false,
                completeRuleIds: rules.Select(rule => rule.Id).ToHashSet(StringComparer.Ordinal));
            IReadOnlyList<RecognitionCandidate> selectedCandidates = selection.Candidates;
            temporaryCropFolder = selection.TemporaryCropFolder;

            string[] mediumPaths = selectedCandidates
                .Select(candidate => candidate.OcrPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var localWatch = Stopwatch.StartNew();
            CancellationToken runToken = ActiveToken;
            var localProgress = new Progress<LocalOcrProgress>(item =>
            {
                if (!IsCurrentRun(runToken))
                    return;
                if (string.IsNullOrEmpty(item.Path))
                {
                    SetIndeterminateProgress();
                    statusLabel.Text = $"本地主识别：{item.Stage} · 已用 {FormatDuration(localWatch.Elapsed)}";
                    return;
                }

                SetProgress(item.Completed, item.Total);
                int percent = item.Total == 0 ? 0 : item.Completed * 100 / item.Total;
                statusLabel.Text = $"本地主识别：本地 OCR {item.Completed}/{item.Total}（{percent}%） · 当前：{ShortPath(item.Path)}";
            });

            var mediumResults = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (mediumPaths.Length > 0)
                {
                    IReadOnlyDictionary<string, IReadOnlyList<string>> results =
                        await localClient.RecognizeBatchAsync(
                            mediumPaths,
                            localProgress,
                            titleRatio: 1.0,
                            detectionMaxSide: null,
                            model: PaddleOcrModels.LocalPrimary, cancellationToken: ActiveToken);
                    foreach ((string path, IReadOnlyList<string> lines) in results)
                        mediumResults[path] = lines;
                }
            }
            catch (OcrException exception) when (PaddleLocalOcrClient.IsCudaUnavailable(exception))
            {
                // N 卡版本没有 CUDA 时必须停止，不能把整批任务伪装成云 OCR 完成。
                throw;
            }
            catch (OcrException exception) when (allowCloudFallback)
            {
                statusLabel.Text = $"本地主识别失败，准备云 OCR 兜底：{exception.Message}";
            }

            IReadOnlyList<RecognitionCandidate> candidates = selectedCandidates
                .Select(candidate => candidate with
                {
                    LocalLines = mediumResults.TryGetValue(candidate.OcrPath, out IReadOnlyList<string>? lines)
                        ? lines
                        : [],
                    LocalEvidence = BindPaddleEvidence(localClient, candidate, "local-primary/medium")
                })
                .ToArray();
            IReadOnlyList<OcrEvidence> verifiedStatistics = await PrepareStatisticsEvidenceBatchAsync(
                candidates.Where(c => c.LocalEvidence is not null).Select(c => c.LocalEvidence!).ToArray(), rules, issue);
            candidates = candidates.Select(c => c with { LocalEvidence = verifiedStatistics.FirstOrDefault(e =>
                e.SourcePath == c.SourcePath && e.InputPath == c.OcrPath) ?? c.LocalEvidence }).ToArray();
            var values = new ResultValues(StringComparer.Ordinal);
            var evidenceLedger = new ResultEvidenceLedger();
            var recognizedRuleIds = new HashSet<string>(StringComparer.Ordinal);

            void ApplyLocalValues(IEnumerable<RecognitionCandidate> source)
            {
                foreach (RecognitionCandidate candidate in source)
                {
                    OcrEvidence? evidence = candidate.LocalEvidence;
                    if (evidence is null)
                        continue;
                    if (evidence.Items.Any(item => !string.IsNullOrWhiteSpace(item.Text)))
                        recognizedRuleIds.UnionWith(candidate.Rules.Select(rule => rule.Id));
                    AddExtractedEvidenceValues(
                        evidence, candidate.Rules, issue, values, evidenceLedger);
                }
            }

            ApplyLocalValues(candidates);
            if (RuleCatalog.IsGroupFolder(selectedImageDirectory!, "新澳六合彩资料"))
                await RecoverMacauCandidateValuesAsync(candidates, issue, values, evidenceLedger, recognizedRuleIds);
            else
                await ApplyLocalSourceRetryAsync(
                    candidates, rules, issue, values, evidenceLedger, recognizedRuleIds, localClient);

            IReadOnlyList<IReadOnlyList<string>> localSamples = candidates
                .Where(candidate => candidate.IsPrimary)
                .Select(candidate => candidate.LocalEvidence?.Lines ?? [])
                .Take(10)
                .ToArray();
            int? detectedIssue = localSamples.Count == 10
                ? RuleEngine.DetectIssueMismatch(localSamples, issue)
                : null;
            if (detectedIssue is not null)
            {
                statusLabel.Text = $"已停止：图片主要为 {detectedIssue}期，软件当前选择 {issue}期。";
                if (!automatic)
                {
                    MessageBox.Show(
                        this,
                        $"软件当前选择：{issue}期{Environment.NewLine}本地 OCR 前10张图片主要识别到：{detectedIssue}期{Environment.NewLine}图片期数与软件期数不一致，已停止本地主识别。请修改期数后重新开始。",
                        "期数不一致",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                return false;
            }

            var cloudRulesByPath = new Dictionary<(string SourcePath, string OcrPath), List<OcrRule>>();
            var discFailures = new Dictionary<string, string>(StringComparer.Ordinal);
            // Confirmed tables reread their current physical row before cloud fallback.
            await RecoverSummaryRowValuesAsync(
                rules.Where(SummaryRowRecovery.RecoversBeforeCloud).ToArray(), values, evidenceLedger,
                discFailures, candidates, issue, recoveryInputFolder, ActiveToken);
            void AddCloudRule(string sourcePath, string ocrPath, OcrRule rule)
            {
                var key = (sourcePath, ocrPath);
                if (!cloudRulesByPath.TryGetValue(key, out List<OcrRule>? list))
                    cloudRulesByPath[key] = list = [];
                if (!list.Any(item => item.Id == rule.Id))
                    list.Add(rule);
            }

            foreach (RecognitionCandidate candidate in candidates)
            {
                foreach (OcrRule rule in RulesForAlreadyRequestedCloudFallback(candidate.Rules, values))
                    AddCloudRule(candidate.SourcePath, candidate.OcrPath, rule);
            }

            var cloudCandidates = allowCloudFallback
                ? cloudRulesByPath
                .Select(item =>
                {
                    IReadOnlyList<OcrRule> candidateRules = item.Value;
                    string sourcePath = item.Key.SourcePath;
                    string ocrPath = item.Key.OcrPath;
                    mediumResults.TryGetValue(ocrPath, out IReadOnlyList<string>? lines);
                    RecognitionCandidate original = candidates.First(candidate =>
                        candidate.SourcePath.Equals(sourcePath, StringComparison.OrdinalIgnoreCase)
                        && candidate.OcrPath.Equals(ocrPath, StringComparison.OrdinalIgnoreCase));
                    return original with
                    {
                        Rules = candidateRules,
                        IsPrimary = true,
                        SelectionMode = "本地主识别云兜底",
                        TemplateDistance = null,
                        LocalLines = lines ?? []
                    };
                })
                .ToArray()
                : [];

            // 新模式的兜底必须按本模式的原图/杰少压缩图重新请求，不能复用旧模式的裁剪云缓存。
            lastCloudOcrResults = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            var localPrimaryCloudEvidence = new Dictionary<string, OcrEvidence>(StringComparer.OrdinalIgnoreCase);
            var cloudDeduplicators = new Dictionary<OcrProvider, CloudImageDeduplicator>();
            var providerPacers = new Dictionary<OcrProvider, CloudRequestPacer>();
            OcrCredential selectedCredential = credentialSelector.SelectedIndex <= 0
                ? CredentialSchedule.DescribeDate(CredentialSchedule.TodayInBeijing())
                : CredentialSchedule.DescribeSlot(credentialSelector.SelectedIndex - 1);
            int cloudRequests = 0;
            int completed = 0;
            SetProgress(0, cloudCandidates.Length);

            async Task<OcrEvidence> RequestCloudFallbackAsync(RecognitionCandidate candidate)
            {
                OcrException? lastError = null;
                OcrCredential[] cloudFallbackRotation = CredentialSchedule.RotationFrom(selectedCredential)
                    .Take(3).ToArray();
                if (cloudFallbackRotation.Length == 0)
                    cloudFallbackRotation = [selectedCredential];
                foreach (OcrCredential credential in cloudFallbackRotation)
                {
                    if (string.IsNullOrWhiteSpace(credential.Id) || string.IsNullOrWhiteSpace(credential.Secret))
                        continue;

                    IOcrClient client;
                    try
                    {
                        client = OcrClientFactory.CreateDeferred(credential);
                    }
                    catch (OcrException exception)
                    {
                        lastError = exception;
                        continue;
                    }

                    if (!cloudDeduplicators.TryGetValue(credential.Provider, out CloudImageDeduplicator? deduplicator))
                        cloudDeduplicators[credential.Provider] = deduplicator = new CloudImageDeduplicator();
                    OcrEvidenceIdentity identity = RequirePinnedCandidateIdentity(
                        candidate.PinnedIdentity,
                        candidate.SourcePath,
                        candidate.OcrPath,
                        $"local-primary/cloud/{credential.Provider}/{candidate.SelectionMode}");
                    try
                    {
                        OcrEvidence evidence = await deduplicator.RecognizeEvidenceAsync(
                            selectedImageDirectory!,
                            candidate.OcrPath,
                            candidate.Rules,
                            async () =>
                            {
                                if (!providerPacers.TryGetValue(credential.Provider, out CloudRequestPacer? pacer))
                                    providerPacers[credential.Provider] = pacer = new CloudRequestPacer
                                    {
                                        MinimumInterval = CloudOcrPolicy.MinimumInterval(credential.Provider)
                                    };
                                await pacer.WaitAsync(delay => Task.Delay(delay, ActiveToken));
                                pacer.MarkRequested();
                                cloudRequests++;
                                statusLabel.Text = $"本地主识别：云 OCR 兜底 {credential.DisplayName} · {completed + 1}/{cloudCandidates.Length} · 当前：{ShortPath(candidate.SourcePath)}";
                                return await client.RecognizeEvidenceAsync(candidate.OcrPath, ActiveToken);
                            });
                        return evidence.Bind(identity) with { Reader = "cloud" };
                    }
                    catch (OcrException exception) when (CloudOcrPolicy.IsRateLimit(credential.Provider, exception))
                    {
                        lastError = exception;
                        statusLabel.Text = $"本地主识别：{credential.DisplayName} 没有额度，切换下一个账号……";
                    }
                    catch (OcrException exception) when (CloudOcrPolicy.IsCredentialProblem(credential.Provider, exception))
                    {
                        lastError = exception;
                        statusLabel.Text = $"本地主识别：{credential.DisplayName} 无权限/无额度，切换下一个账号……";
                    }
                    catch (OcrException exception)
                    {
                        lastError = exception;
                        break;
                    }
                }

                throw lastError ?? new OcrException("没有可用的云 OCR 账号。");
            }

            var diagnostics = candidates.Select(candidate => (object)new
            {
                file = Path.GetFileName(candidate.SourcePath),
                mode = "本地主识别",
                model = "medium",
                selection = candidate.SelectionMode,
                template_distance = candidate.TemplateDistance,
                rules = candidate.Rules.Select(rule => rule.Id),
                lines = candidate.LocalLines,
                error = localClient.LastImageErrors.GetValueOrDefault(candidate.OcrPath)
            }).ToList();
            var cloudEvidenceByCandidate = new Dictionary<string, OcrEvidence>(StringComparer.OrdinalIgnoreCase);
            foreach (RecognitionCandidate candidate in cloudCandidates)
            {
                // The candidate list was frozen while these rules were missing. Do not
                // drop a rule merely because an earlier competing candidate succeeded;
                // 三怪肖肖 is the exception: accept the first valid card only.
                OcrRule[] evidenceRules = candidate.Rules
                    .Where(rule => ShouldProcessCandidateRule(rule, values)).ToArray();
                if (evidenceRules.Length == 0)
                    continue;
                RecognitionCandidate observationCandidate = candidate with { Rules = evidenceRules };

                OcrEvidence? cloudEvidence = null;
                string? cloudProvider = null;
                string? cloudError = null;
                if (candidate.OcrPath.Equals(candidate.SourcePath, StringComparison.OrdinalIgnoreCase) &&
                    localPrimaryCloudEvidence.TryGetValue(candidate.SourcePath, out OcrEvidence? cachedEvidence) &&
                    IsEvidenceCurrent(cachedEvidence))
                {
                    cloudEvidence = cachedEvidence;
                    cloudProvider = "本次运行证据复用";
                }
                else
                {
                    try
                    {
                        cloudEvidence = await RequestCloudFallbackAsync(observationCandidate);
                        cloudProvider = "云 OCR";
                    }
                    catch (OcrException exception)
                    {
                        cloudError = exception.Message;
                    }
                }

                if (cloudEvidence is not null)
                    cloudEvidence = await PrepareStatisticsEvidenceAsync(cloudEvidence, evidenceRules, issue);
                IReadOnlyList<string> cloudLines = cloudEvidence?.Lines ?? [];
                if (cloudEvidence is not null)
                {
                    AddExtractedEvidenceValues(
                        cloudEvidence, evidenceRules, issue, values, evidenceLedger);
                    recognizedRuleIds.UnionWith(evidenceRules.Select(rule => rule.Id));
                    cloudEvidenceByCandidate[candidate.SourcePath] = cloudEvidence;
                }

                if (cloudEvidence is not null && cloudLines.Count > 0)
                {
                    lastCloudOcrResults[candidate.SourcePath] = cloudLines;
                    if (candidate.OcrPath.Equals(candidate.SourcePath, StringComparison.OrdinalIgnoreCase))
                        localPrimaryCloudEvidence[candidate.SourcePath] = cloudEvidence;
                    CloudOcrCacheStore.SaveEntry(
                        AppContext.BaseDirectory, groupName, issue, cloudEvidence);
                }
                diagnostics.Add(new
                {
                    file = Path.GetFileName(candidate.SourcePath),
                    ocr_path = candidate.OcrPath.Equals(candidate.SourcePath, StringComparison.OrdinalIgnoreCase)
                        ? null
                        : Path.GetFileName(candidate.OcrPath),
                    rules = evidenceRules.Select(rule => rule.Id),
                    provider = cloudProvider,
                    lines = cloudLines,
                    source_hash = cloudEvidence?.SourceHash,
                    input_hash = cloudEvidence?.InputHash,
                    view = cloudEvidence?.ViewId,
                    regions = cloudEvidence?.Items.Select(item => item.ViewId + "/" + item.RegionId).Distinct(),
                    minimum_confidence = cloudEvidence?.MinimumConfidence,
                    error = cloudError
                });
                completed++;
                SetProgress(completed, cloudCandidates.Length);
            }

            // 本机 medium 与云兜底两路都跑完后，对仍缺失的固定海报规则做单缺格
            // 邻位补读（本机视图 + 云视图同时在手）。
            var gapFillNotes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (RecognitionCandidate candidate in candidates)
            {
                if (!cloudEvidenceByCandidate.TryGetValue(candidate.SourcePath, out OcrEvidence? cloudView))
                    continue;
                foreach ((string ruleId, string note) in TryFillSingleMissingNumberCells(
                    rules, issue, values, evidenceLedger, candidate.LocalEvidence, cloudView))
                    gapFillNotes.TryAdd(ruleId, note);
            }

            var missingReasons = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (OcrRule rule in rules.Where(rule => !values.ContainsKey(rule.Id)))
            {
                RecognitionCandidate? failedCandidate = candidates
                    .Concat(cloudCandidates)
                    .FirstOrDefault(item => item.Rules.Any(candidateRule => candidateRule.Id == rule.Id));
                IReadOnlyList<string> failedLines = failedCandidate is null
                    ? []
                    : lastCloudOcrResults.TryGetValue(failedCandidate.SourcePath, out IReadOnlyList<string>? failedCloudLines)
                        ? failedCloudLines
                        : failedCandidate.LocalLines ?? [];
                missingReasons[rule.Id] = !recognizedRuleIds.Contains(rule.Id)
                    ? (failedCandidate is null && selection.NoCandidateReason is not null
                        ? selection.NoCandidateReason
                        : failedCandidate is null
                            ? NoCandidateReasonFor(rule, imagePaths)
                            : RuleEngine.DescribeMissing(foundImage: true, recognizedText: false))
                    : rule.Type == "统计生肖"
                        ? RuleEngine.DescribeExtractionFailure(failedCandidate is not null
                            && cloudEvidenceByCandidate.TryGetValue(failedCandidate.SourcePath, out var failedEvidence)
                                ? failedEvidence : failedCandidate?.LocalEvidence, issue, rule)
                        : RuleEngine.DescribeExtractionFailure(failedLines, issue, rule);
            }
            foreach (var (id, detail) in discFailures)
                if (missingReasons.TryGetValue(id, out string? reason)) missingReasons[id] = $"{reason}；{detail}";
            ApplyGapFillNotes(gapFillNotes, missingReasons);

            await RecoverSummaryRowValuesAsync(
                rules.Where(rule => !SummaryRowRecovery.RecoversBeforeCloud(rule)).ToArray(), values, evidenceLedger, missingReasons,
                candidates.Concat(cloudCandidates).ToArray(), issue, recoveryInputFolder, ActiveToken);

            ActiveToken.ThrowIfCancellationRequested();
            using IDisposable publishGuard = RecognitionStateStore.LockValidEvidenceForPublish(
                rules, values, evidenceLedger, missingReasons);
            string[] outputLines = RuleEngine.FormatOutput(rules, values, missingReasons);
            ResultFilePaths.EnsureOutputDirectories(AppContext.BaseDirectory);
            string groupOutputPath = ResultFilePaths.ForGroup(AppContext.BaseDirectory, selectedImageDirectory!, issue);
            string diagnosticPath = ResultFilePaths.ForDiagnostic(
                AppContext.BaseDirectory, selectedImageDirectory!, issue);
            RecognitionStateStore.RecognitionStateSaveOutcome saveOutcome =
                await RecognitionStateStore.SaveAsync(
                    AppContext.BaseDirectory, selectedImageDirectory!, issue, rules, values, evidenceLedger, ActiveToken);
            if (saveOutcome.FailedSuccesses.Count > 0)
            {
                // A success whose evidence could not be persisted is no longer
                // a trusted success: rebuild the output before writing and
                // distributing it.
                foreach ((string failedRuleId, string failureReason) in saveOutcome.FailedSuccesses)
                    missingReasons[failedRuleId] = failureReason;
                outputLines = RuleEngine.FormatOutput(rules, values, missingReasons);
            }
            IReadOnlyDictionary<string, string> concludedLines = RefreshConcludedValueLines(groupOutputPath);
            string[] groupLines = GroupResultFormatter.Format(
                rules,
                PreserveDistributedMarkers(
                    groupOutputPath,
                    GroupResultFormatter.ReapplyConcludedValueLines(outputLines, rules, concludedLines)));
            await AtomicFile.WriteAllLinesAsync(groupOutputPath, groupLines, new UTF8Encoding(true));
            string? diagnosticError = await OcrDiagnostics.TryWriteAsync(
                diagnosticPath,
                new
                {
                    group = groupName,
                    issue,
                    mode = "本地主识别",
                    device = LocalDeviceName,
                    local_model = "PP-OCRv6_medium_det + PP-OCRv6_medium_rec",
                    task_id = taskId,
                    started_at = startedAt,
                    finished_at = DateTimeOffset.Now,
                    status = "完成",
                    published = true,
                    image_count = imagePaths.Length,
                    cloud_request_count = cloudRequests,
                    matched_rule_count = values.Count,
                    missing_rules = rules.Select(rule => rule.Id).Where(id => !values.ContainsKey(id)),
                    missing_reasons = missingReasons,
                    images = diagnostics
                });
            LogMissingDetails("本地主识别", groupName, issue, rules, values, candidates, missingReasons);
            resultsBox.Text = string.Join(Environment.NewLine, groupLines);
            lastRules = rules;
            lastValues = new ResultValues(values, StringComparer.Ordinal);
            lastMissingReasons = new Dictionary<string, string>(missingReasons, StringComparer.Ordinal);
            lastTextRecognizedRuleIds = new HashSet<string>(recognizedRuleIds, StringComparer.Ordinal);
            lastEvidenceLedger = evidenceLedger;
            lastIssue = issue;
            SetProgress(1, 1);
            string fallbackText = allowCloudFallback
                ? $"云 OCR 兜底 {cloudRequests} 次"
                : "未调用云 OCR";
            statusLabel.Text = $"本地主识别完成{(rules.Count == values.Count ? "" : "，但有缺失")}：目录 {imagePaths.Length} 张，本地优先，{fallbackText}，提取 {values.Count} 条，缺失 {rules.Count - values.Count} 条，已写群结果（未自动分流）。群TXT：{groupOutputPath}；{OcrDiagnostics.StatusSuffix(diagnosticPath, diagnosticError)}";
            return rules.Count == values.Count && saveOutcome.FailedSuccesses.Count == 0;
        }
        catch (OperationCanceledException)
        {
            statusLabel.Text = "识别已取消；未完成结果不会自动分流。";
            return false;
        }
        catch (OcrException exception) when (PaddleLocalOcrClient.IsCudaUnavailable(exception))
        {
            statusLabel.Text = "GPU 本地 OCR 不可用，请在“设置”中手动切换 CPU。";
            if (!automatic)
                MessageBox.Show(this, exception.Message, "GPU 不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        catch (OcrException exception)
        {
            statusLabel.Text = "本地主识别失败。";
            if (!automatic)
                MessageBox.Show(this, exception.Message, "本地主识别失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        catch (Exception exception)
        {
            OperationLog.AppendException(AppContext.BaseDirectory, "本地主识别", RuleCatalog.BaseGroupName(selectedImageDirectory ?? ""), issue, exception);
            statusLabel.Text = "本地主识别失败。";
            if (!automatic)
                MessageBox.Show(this, "发生未预期错误，请关闭软件后重试。", "本地主识别失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally
        {
            if (temporaryCropFolder is not null)
            {
                TryDeleteTemporaryFolder(temporaryCropFolder);
            }
            TryDeleteTemporaryFolder(recoveryInputFolder);
            StopRecognitionTiming();
            SetBusy(false);
            RefreshCredentialLabel();
        }
    }

    // 抓图程序抓完一个群后会喊一声（命名管道）。这里只处理被点到名的群：
    // 当天还没有群结果就整群识别；已经有结果但还有缺失就只补缺失。每群每天只自动跑一次。
    private void OnGroupCaptureCompleted(string group)
    {
        if (IsDisposed)
            return;
        // 通知从管道线程过来：统一投回界面线程，不依赖 InvokeRequired（句柄没建好时它会误报 false）。
        if (uiSynchronizationContext is not null &&
            !ReferenceEquals(SynchronizationContext.Current, uiSynchronizationContext))
        {
            try
            {
                uiSynchronizationContext.Post(_ => OnGroupCaptureCompleted(group), null);
            }
            catch (InvalidOperationException)
            {
                // 窗口正在销毁：这条通知丢掉即可，按约定不做启动补跑。
            }
            return;
        }
        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action<string>(OnGroupCaptureCompleted), group);
            }
            catch (InvalidOperationException)
            {
                // 窗口正在销毁：这条通知丢掉即可，按约定不做启动补跑。
            }
            return;
        }

        // 同一个群连着来几条通知只留一条：把到期时间刷新到最新的一次，避免同一个群排好几次。
        DateTime dueAt = DateTime.UtcNow + CaptureCompletionDelay;
        int existing = captureCompletions.FindIndex(item =>
            string.Equals(item.Group, group, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
            captureCompletions[existing] = (group, dueAt);
        else
            captureCompletions.Add((group, dueAt));
        ProcessPendingCaptureCompletions();
    }

    private void ProcessPendingCaptureCompletions()
    {
        if (captureCompletions.Count == 0)
            return;
        _ = ProcessPendingCaptureCompletionsAsync();
    }

    private async Task ProcessPendingCaptureCompletionsAsync()
    {
        if (captureCompletionRunning || IsDisposed)
            return;

        captureCompletionRunning = true;
        try
        {
            while (captureCompletions.Count > 0)
            {
                // 正在手工识别或别的群还没跑完：先不动，等空闲后由 2 秒刷新再叫一次。
                if (isBusy || automaticLocalOcrRunning || settingsDialogOpen)
                    return;

                (string pendingGroup, DateTime dueAt) = captureCompletions[0];
                TimeSpan wait = dueAt - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    // 抓图刚结束，先等几秒再读目录：文件可能还在搬运。
                    await Task.Delay(wait);
                    if (IsDisposed)
                        return;
                    continue;
                }

                captureCompletions.RemoveAt(0);
                try
                {
                    await HandleCaptureCompletedAsync(pendingGroup);
                }
                catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException or JsonException)
                {
                    statusLabel.Text = $"抓图完成通知处理失败：{pendingGroup}；{exception.Message}";
                }
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            // 窗口在等待期间被销毁：丢掉剩下的通知，按约定不做启动补跑。
        }
        finally
        {
            captureCompletionRunning = false;
        }
    }

    // 收到“抓图完成”通知后要干什么：图片跟上次一样就跳过；当天第一次跑整群；
    // 当天已经跑过、抓图又抓来新图时，有群结果就只补缺失，没有群结果就整群重跑。
    // 抽成纯函数是为了能单独测。
    internal enum AutomaticRunAction
    {
        SkipUnchanged,
        FullRun,
        MissingRetry,
    }

    internal static AutomaticRunAction DecideAutomaticRun(
        bool firstRunToday, bool hasGroupResult, string previousSignature, string currentSignature)
    {
        if (!firstRunToday && !string.IsNullOrEmpty(previousSignature) &&
            string.Equals(previousSignature, currentSignature, StringComparison.Ordinal))
            return AutomaticRunAction.SkipUnchanged;
        return firstRunToday || !hasGroupResult ? AutomaticRunAction.FullRun : AutomaticRunAction.MissingRetry;
    }

    private async Task HandleCaptureCompletedAsync(string notifiedGroup)
    {
        string group = RuleCatalog.NormalizeGroupName(notifiedGroup);
        AutoLocalOcrSettings settings = AutoLocalOcrSettings.Load(AppContext.BaseDirectory);
        if (!settings.IsSelectedGroup(group))
        {
            statusLabel.Text = $"抓图完成：{group}（“自动识别”里没勾选，未执行）";
            return;
        }

        CaptureSettings capture = CurrentCaptureSettings();
        if (!capture.IsGroupEnabled(group))
        {
            statusLabel.Text = $"抓图完成：{group}（抓取设置里已关闭，未执行）";
            return;
        }

        string? folder = FindGroupImageFolder(AppContext.BaseDirectory, imageRootDirectory, group);
        if (folder is null)
        {
            statusLabel.Text = $"抓图完成：{group}（没找到对应的图片目录）";
            return;
        }

        DateTime now = CredentialSchedule.NowInBeijing();
        DateOnly executionDate = AutoLocalOcrSettings.DateForFolder(folder, DateOnly.FromDateTime(now));

        // 当天第一次收到通知：跑整群；之后再收到（说明抓图又抓完一轮）：只补缺失。
        bool firstRunToday = settings.CanAttemptVisibleGroup(folder, group, executionDate, now);

        // 图片没变就不用再跑：指纹与上次自动执行时一致，说明没有新图。
        string signature = ImageSignatureForFolder(folder);
        AutoLocalOcrExecution? previous = settings.FindExecution(group, executionDate);

        // 没有群结果就整群识别；有群结果就只补缺失。
        bool hasGroupResult = File.Exists(ResultFilePaths.ForGroup(
            AppContext.BaseDirectory, folder, Decimal.ToInt32(issueInput.Value)));

        AutomaticRunAction action = DecideAutomaticRun(
            firstRunToday, hasGroupResult, previous?.Signature ?? string.Empty, signature);
        if (action == AutomaticRunAction.SkipUnchanged)
        {
            statusLabel.Text = $"抓图完成：{group}（图片没有变化，跳过）";
            return;
        }

        bool fullRun = action == AutomaticRunAction.FullRun;
        try
        {
            settings.BeginVisibleGroupRun(folder, group, executionDate, now);
            settings.Save(AppContext.BaseDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            statusLabel.Text = "抓图完成通知的执行记录保存失败，已跳过本次任务。";
            return;
        }

        automaticLocalOcrRunning = true;
        try
        {
            if (fullRun)
                await RunAutomaticLocalOcrAsync(folder, group, executionDate, signature);
            else
                await RunAutomaticMissingRetryAsync(folder, group, executionDate, signature);
        }
        finally
        {
            automaticLocalOcrRunning = false;
        }
    }

    // 群目录的图片指纹：文件数、大小、时间任一变化都算“有新图”。
    private static string ImageSignatureForFolder(string folder)
    {
        try
        {
            return BuildImageSignature(ImageFolderScanner.Scan(folder));
        }
        catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException or JsonException)
        {
            return string.Empty;
        }
    }

    // 抓图通知只说群名；图片目录按当前目录名对回群（兼容“11.2-群名”这种带日期/期号的目录）。
    internal static string? FindGroupImageFolder(string appDirectory, string imageRootDirectory, string groupName)
    {
        string[] folders;
        try
        {
            folders = ImageFolderScanner.ListSubfolders(imageRootDirectory);
        }
        catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }

        IReadOnlyDictionary<string, string> groups;
        try
        {
            groups = RuleCatalog.GroupNamesForFolders(appDirectory, folders);
        }
        catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }

        string normalized = RuleCatalog.NormalizeGroupName(groupName);
        string? best = null;
        DateTime bestTime = DateTime.MinValue;
        foreach (string folder in folders)
        {
            if (!groups.TryGetValue(folder, out string? matched) ||
                !RuleCatalog.NormalizeGroupName(matched).Equals(normalized, StringComparison.OrdinalIgnoreCase))
                continue;

            DateTime written;
            try
            {
                written = Directory.GetLastWriteTimeUtc(folder);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (best is not null && written <= bestTime)
                continue;
            best = folder;
            bestTime = written;
        }
        return best;
    }

    internal static IReadOnlyList<(string Folder, string Group, string Signature)> FindVisibleAutomaticGroups(
        string appDirectory,
        string imageRootDirectory,
        AutoLocalOcrSettings settings,
        Action<string>? onSkip = null,
        CaptureSettings? capture = null)
    {
        string[] folders;
        try
        {
            folders = ImageFolderScanner.ListSubfolders(imageRootDirectory);
        }
        catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }

        IReadOnlyDictionary<string, string> groups;
        try
        {
            groups = RuleCatalog.GroupNamesForFolders(appDirectory, folders);
        }
        catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }

        var visible = new List<(string Folder, string Group, string Signature)>();
        foreach (string folder in folders)
        {
            string? matchedGroup = null;
            try
            {
                string group = groups[folder];
                matchedGroup = group;
                if (!settings.IsSelectedGroup(group))
                    continue;
                // “抓取设置”里整群关掉的，自动识别也跳过；自动识别的勾选不改抓取设置。
                if (capture is not null && !capture.IsGroupEnabled(group))
                {
                    onSkip?.Invoke($"自动本地 OCR 已跳过 {group}：抓取设置里已关闭。");
                    continue;
                }

                string rulePath = RuleCatalog.PathForFolder(appDirectory, folder);
                string[] imagePaths = ImageFolderScanner.Scan(folder);
                if (imagePaths.Length == 0 || !File.Exists(rulePath))
                    continue;

                // 群在、但条目被全关，等于这个群没有要识别的资料：跳过，不能记成失败锁掉当天。
                IReadOnlyList<OcrRule> catalog = RuleCatalog.Load(rulePath);
                IReadOnlyList<OcrRule> enabled = capture is null ? catalog : capture.EnabledRules(group, catalog);
                if (capture is not null && enabled.Count == 0)
                {
                    onSkip?.Invoke($"自动本地 OCR 已跳过 {group}：抓取设置里条目已全部关闭。");
                    continue;
                }

                // 目录封存：可用条目全在被封存的目录里，这一轮就没有要识别的资料，跳过而不是跑空。
                FolderArchive archive = FolderArchive.Load(appDirectory);
                if (archive.SealedCount(group) > 0
                    && archive.FilterRules(group, enabled, archive.KnownFolders(folder, group)).Count == 0)
                {
                    onSkip?.Invoke($"自动本地 OCR 已跳过 {group}：资料所在目录都已被临时封存。");
                    continue;
                }

                visible.Add((folder, group, BuildImageSignature(imagePaths)));
            }
            catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException or JsonException or ArgumentException or KeyNotFoundException or FormatException)
            {
                onSkip?.Invoke($"自动本地 OCR 已跳过 {matchedGroup ?? Path.GetFileName(folder)}：图片或规则不可用。健康群仍会继续检查。");
            }
        }
        return visible;
    }

    private static string BuildImageSignature(IEnumerable<string> imagePaths)
    {
        var builder = new StringBuilder();
        foreach (string path in imagePaths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            FileInfo info = new(path);
            builder.Append(path).Append('|')
                .Append(info.Length).Append('|')
                .Append(info.LastWriteTimeUtc.Ticks).Append('\n');
        }
        return builder.ToString();
    }

    private async Task RunAutomaticLocalOcrAsync(string folder, string group, DateOnly executionDate, string signature)
    {
        bool succeeded = false;
        // 指纹必须取“开跑那一刻扫描到的图片”：跑的过程中再有新图进来，不能算进这一次，
        // 否则下次通知一比“没变化”就把这批新图永久跳过。
        string recordSignature = signature;
        try
        {
            string[] paths = ImageFolderScanner.Scan(folder);
            recordSignature = BuildImageSignature(paths);
            selectedImageDirectory = folder;
            selectedRulePath = RuleCatalog.PathForFolder(AppContext.BaseDirectory, folder);
            imagePaths = paths;
            folderNameLabel.Text = Path.GetFileName(folder);
            folderList.SelectedIndex = Array.FindIndex(
                folderList.Items.Cast<DirectoryInfo>().Select(item => item.FullName).ToArray(),
                path => path.Equals(folder, StringComparison.OrdinalIgnoreCase));
            ClearRetryState();
            LoadExistingGroupResult();
            if (paths.Length == 0 || !File.Exists(selectedRulePath))
            {
                statusLabel.Text = $"自动本地 OCR 已跳过：{group} 没有可识别图片或规则文件。";
                return;
            }

            ShowPreview(paths[0]);
            SetProgress(0, paths.Length);
            statusLabel.Text = $"自动本地 OCR：{group}";
            succeeded = await RunLocalPrimaryRecognitionAsync(allowCloudFallback: true, automatic: true);
        }
        catch (OcrException exception)
        {
            statusLabel.Text = $"自动本地 OCR 失败：{group}；{exception.Message}";
        }
        catch (Exception exception)
        {
            OperationLog.AppendException(AppContext.BaseDirectory, "自动本地 OCR", group,
                Decimal.ToInt32(issueInput.Value), exception);
            statusLabel.Text = $"自动本地 OCR 失败：{group}。";
        }
        finally
        {
            RecordAutomaticExecution(folder, group, executionDate, succeeded, recordSignature);
        }
    }

    // 当天已经有群结果：只补缺失，不整群重跑。
    private async Task RunAutomaticMissingRetryAsync(string folder, string group, DateOnly executionDate, string signature)
    {
        bool succeeded = false;
        string recordSignature = signature;
        try
        {
            string[] paths = ImageFolderScanner.Scan(folder);
            recordSignature = BuildImageSignature(paths);
            selectedImageDirectory = folder;
            selectedRulePath = RuleCatalog.PathForFolder(AppContext.BaseDirectory, folder);
            imagePaths = paths;
            folderNameLabel.Text = Path.GetFileName(folder);
            folderList.SelectedIndex = Array.FindIndex(
                folderList.Items.Cast<DirectoryInfo>().Select(item => item.FullName).ToArray(),
                path => path.Equals(folder, StringComparison.OrdinalIgnoreCase));
            ClearRetryState();
            LoadExistingGroupResult();
            if (paths.Length == 0 || !File.Exists(selectedRulePath))
            {
                statusLabel.Text = $"抓图完成：{group} 没有可识别图片或规则文件。";
                return;
            }

            if (!CanRetryMissing())
            {
                statusLabel.Text = $"抓图完成：{group} 的结果里已经没有缺失，无需复抓。";
                succeeded = true;
                return;
            }

            ShowPreview(paths[0]);
            SetProgress(0, paths.Length);
            statusLabel.Text = $"自动复抓：{group}";
            succeeded = await RetryMissingCoreAsync();
        }
        catch (OcrException exception)
        {
            statusLabel.Text = $"自动复抓失败：{group}；{exception.Message}";
        }
        catch (Exception exception)
        {
            OperationLog.AppendException(AppContext.BaseDirectory, "自动复抓", group,
                Decimal.ToInt32(issueInput.Value), exception);
            statusLabel.Text = $"自动复抓失败：{group}。";
        }
        finally
        {
            RecordAutomaticExecution(folder, group, executionDate, succeeded, recordSignature);
        }
    }

    // 状态栏里那些“说了具体原因”的自动执行提示，记完账不要再拿笼统的“未完成”盖掉。
    private static readonly string[] AutomaticStatusReasons =
    [
        "自动本地 OCR 已跳过：",
        "自动本地 OCR 失败：",
        "自动复抓失败：",
        "抓图完成：",
        "GPU 本地 OCR 不可用",
    ];

    private bool StatusShowsAutomaticReason(string group)
    {
        string text = statusLabel.Text;
        foreach (string reason in AutomaticStatusReasons)
        {
            if (text.StartsWith(reason, StringComparison.Ordinal) &&
                text.Contains(group, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // 自动执行（整群识别或复抓）都记一笔当天记录，并把“开跑那一刻”的图片指纹一起存下；
    // 抓图再抓完一轮、指纹变了才会再跑一次，失败也不再锁死当天。
    private void RecordAutomaticExecution(
        string folder, string group, DateOnly executionDate, bool succeeded, string signature)
    {
        try
        {
            AutoLocalOcrSettings settings = AutoLocalOcrSettings.Load(AppContext.BaseDirectory);
            settings.RecordVisibleGroupResult(
                folder,
                group,
                executionDate,
                succeeded,
                CredentialSchedule.NowInBeijing(),
                // 只记开跑那一刻的指纹：空串就不写（下次通知指纹一变自然重跑），
                // 不能在这里现算，否则跑完之后才搬进来的新图会被当成“已处理”。
                signature);
            settings.Save(AppContext.BaseDirectory);
            if (!succeeded && !StatusShowsAutomaticReason(group))
                statusLabel.Text = $"自动本地 OCR 未完成：{group}；抓图再抓来新图片时会自动再补一次，也可以手动复抓。";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            statusLabel.Text = "自动本地 OCR 执行记录保存失败。";
        }
        automaticLocalOcrRunning = false;
        RefreshFolderResultMarkers();
    }

    private static bool IsUnderDirectory(string path, string directoryName)
    {
        string? directory = Path.GetDirectoryName(path);
        while (!string.IsNullOrWhiteSpace(directory))
        {
            if (Path.GetFileName(directory).Equals(directoryName, StringComparison.OrdinalIgnoreCase))
                return true;
            directory = Path.GetDirectoryName(directory);
        }
        return false;
    }

    private async void RecognizeImagesAsync(object? sender, EventArgs e)
    {
        int issue = Decimal.ToInt32(issueInput.Value);
        string? temporaryCropFolder = null;
        // 诊断用任务标识与开始时间：让诊断能区分“哪一轮、什么模式、是否完成”。
        string taskId = Guid.NewGuid().ToString("N");
        DateTimeOffset startedAt = DateTimeOffset.Now;
        ClearRetryState();
        SetBusy(true);
        StartRecognitionTiming();
        resultsBox.Clear();

        try
        {
            RefreshImagesForRetry();
            if (imagePaths.Length == 0) throw new OcrException("所选目录没有可识别图片。");
            string groupName = RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, selectedImageDirectory!);
            IReadOnlyList<OcrRule> rules = EnabledRulesOrThrow(groupName, RuleCatalog.Load(selectedRulePath
                ?? throw new OcrException("请先选择要读取的子文件夹。")));
            lastCloudOcrResults = CloudOcrCacheStore.Load(AppContext.BaseDirectory, groupName, issue);
            CandidateSelection selection = await SelectCandidatesAsync(
                rules,
                issue,
                allowTemplateSubset: false,
                completeRuleIds: rules.Select(rule => rule.Id).ToHashSet(StringComparer.Ordinal));
            IReadOnlyList<RecognitionCandidate> candidates = selection.Candidates;
            temporaryCropFolder = selection.TemporaryCropFolder;

            OcrCredential credential = credentialSelector.SelectedIndex <= 0
                ? CredentialSchedule.DescribeDate(CredentialSchedule.TodayInBeijing())
                : CredentialSchedule.DescribeSlot(credentialSelector.SelectedIndex - 1);
            IOcrClient cloudClient = OcrClientFactory.CreateDeferred(credential);
            // 主云遇到权限/欠费/无效凭据/无额度时，按顺序换下一个账号，最多 3 个。
            var primaryRotation = new CloudAccountRotation(
                CredentialSchedule.RotationFrom(credential).Take(3).DefaultIfEmpty(credential).ToArray());
            OcrCredential fallbackCredential = CredentialSchedule.DescribeFallback(credential);
            IOcrClient fallbackClient = OcrClientFactory.CreateDeferred(fallbackCredential);
            var values = new ResultValues(StringComparer.Ordinal);
            var evidenceLedger = new ResultEvidenceLedger();
            var missingReasons = new Dictionary<string, string>(StringComparer.Ordinal);
            var textRecognizedRuleIds = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> candidateRuleIds = candidates
                .SelectMany(candidate => candidate.Rules)
                .Select(rule => rule.Id)
                .ToHashSet(StringComparer.Ordinal);
            foreach (OcrRule rule in rules.Where(rule => !candidateRuleIds.Contains(rule.Id)))
                missingReasons[rule.Id] = selection.NoCandidateReason
                    ?? NoCandidateReasonFor(rule, imagePaths);
            var diagnostics = new List<object>();
            int cloudRequests = 0;
            var primaryImageDeduplicator = new CloudImageDeduplicator();
            var fallbackImageDeduplicator = new CloudImageDeduplicator();
            var cloudWatch = Stopwatch.StartNew();
            var primaryPacer = new CloudRequestPacer { MinimumInterval = CloudOcrPolicy.MinimumInterval(credential.Provider) };
            var fallbackPacer = new CloudRequestPacer { MinimumInterval = CloudOcrPolicy.MinimumInterval(fallbackCredential.Provider) };
            // 进度分母必须遍历前一次算定：备选候选也是真正要问云的图，遍历中再自增
            // 会让进度条回退、剩余时间跳变。这里按“确实有规则要处理”的候选计数。
            int plannedCloudImages = candidates.Count(candidate => candidate.Rules.Count > 0);

            bool TryAdvancePrimaryAccount()
            {
                if (!primaryRotation.TryAdvance())
                    return false;
                credential = primaryRotation.Current;
                cloudClient = OcrClientFactory.CreateDeferred(credential);
                primaryPacer.MinimumInterval = CloudOcrPolicy.MinimumInterval(credential.Provider);
                fallbackCredential = CredentialSchedule.DescribeFallback(credential);
                fallbackClient = OcrClientFactory.CreateDeferred(fallbackCredential);
                fallbackPacer.MinimumInterval = CloudOcrPolicy.MinimumInterval(fallbackCredential.Provider);
                return true;
            }

            async Task<OcrEvidence> RecognizePrimaryAsync(
                RecognitionCandidate candidate,
                int displayIndex,
                int displayTotal,
                string stage)
            {
                OcrEvidenceIdentity identity = RequirePinnedCandidateIdentity(
                    candidate.PinnedIdentity,
                    candidate.SourcePath,
                    candidate.OcrPath,
                    $"cloud-primary/{candidate.SelectionMode}");
                var automaticRetries = new CloudRateLimitRetries();
                while (true)
                {
                    await primaryPacer.WaitAsync(
                        delay => Task.Delay(delay, ActiveToken),
                        delay => statusLabel.Text = $"{stage}：按免费额度限速，{delay.TotalMilliseconds:0} 毫秒后处理 {displayIndex}/{displayTotal} · 当前：{ShortPath(candidate.SourcePath)}");

                    int completedBeforeCall = displayIndex - 1;
                    TimeSpan remaining = completedBeforeCall == 0
                        ? TimeSpan.Zero
                        : TimeSpan.FromSeconds(cloudWatch.Elapsed.TotalSeconds / completedBeforeCall * (displayTotal - completedBeforeCall));
                    string remainingText = completedBeforeCall == 0 ? "计算中" : FormatDuration(remaining);
                    statusLabel.Text = $"{stage}：正在处理 {displayIndex}/{displayTotal} · 当前：{ShortPath(candidate.SourcePath)} · 已用 {FormatDuration(cloudWatch.Elapsed)} · 预计剩余 {remainingText}";
                    primaryPacer.MarkRequested();
                    cloudRequests++;
                    try
                    {
                        OcrEvidence evidence = await cloudClient.RecognizeEvidenceAsync(candidate.OcrPath, ActiveToken);
                        return evidence.Bind(identity) with { Reader = "cloud" };
                    }
                    catch (OcrException exception) when (CloudOcrPolicy.IsRateLimit(credential.Provider, exception))
                    {
                        if (automaticRetries.TryBeginRetry(out TimeSpan retryDelay))
                        {
                            statusLabel.Text = $"{stage}触发限流：停在 {displayIndex}/{displayTotal}，{retryDelay.TotalSeconds:0} 秒后自动重试（{automaticRetries.Count}/{CloudOcrPolicy.MaxAutomaticRetries}）";
                            await Task.Delay(retryDelay, ActiveToken);
                            continue;
                        }

                        resultsBox.Text = string.Join(Environment.NewLine, RuleEngine.FormatOutput(rules, values, missingReasons));
                        await WaitForCloudResumeAsync(displayIndex, displayTotal, candidate.SourcePath);
                        automaticRetries.Reset();
                    }
                    catch (OcrException exception) when (CloudOcrPolicy.IsCredentialProblem(credential.Provider, exception))
                    {
                        if (!TryAdvancePrimaryAccount())
                            throw;
                        statusLabel.Text = $"{stage}：{credential.DisplayName} 无权限/无额度，切换下一个账号……";
                    }
                }
            }

            const int issueCheckCount = 10;
            RecognitionCandidate[] issueCheckCandidates = candidates
                .Where(candidate => candidate.IsPrimary)
                .Take(issueCheckCount)
                .ToArray();
            var checkedCloudEvidence = new Dictionary<string, OcrEvidence>(StringComparer.Ordinal);
            var issueCheckEvidence = new List<OcrEvidence>();
            async Task<OcrEvidence> RecognizePrimaryDeduplicatedAsync(
                RecognitionCandidate candidate, int displayIndex, int displayTotal, string stage)
                => await primaryImageDeduplicator.RecognizeEvidenceAsync(
                    selectedImageDirectory!, candidate.OcrPath, candidate.Rules,
                    () => RecognizePrimaryAsync(candidate, displayIndex, displayTotal, stage));

            async Task<OcrEvidence?> RecognizeFallbackAsync(
                RecognitionCandidate candidate,
                int cloudIndex,
                Action<string> setError)
            {
                OcrEvidenceIdentity identity = RequirePinnedCandidateIdentity(
                    candidate.PinnedIdentity,
                    candidate.SourcePath,
                    candidate.SourcePath,
                    "cloud-fallback/original");
                var fallbackRetries = new CloudRateLimitRetries();
                while (true)
                {
                    await fallbackPacer.WaitAsync(
                        delay => Task.Delay(delay, ActiveToken),
                        delay => statusLabel.Text = $"备用 {fallbackCredential.DisplayName}：等待 {delay.TotalMilliseconds:0} 毫秒 · {cloudIndex}/{plannedCloudImages} · 当前：{ShortPath(candidate.SourcePath)}");

                    fallbackPacer.MarkRequested();
                    cloudRequests++;
                    statusLabel.Text = $"主云结果不完整，正在用 {fallbackCredential.DisplayName} 整图补识别 {cloudIndex}/{plannedCloudImages} · 当前：{ShortPath(candidate.SourcePath)}";
                    try
                    {
                        OcrEvidence evidence = await fallbackClient.RecognizeEvidenceAsync(candidate.SourcePath, ActiveToken);
                        return evidence.Bind(identity) with { Reader = "cloud" };
                    }
                    catch (OcrException exception) when (CloudOcrPolicy.IsRateLimit(fallbackCredential.Provider, exception))
                    {
                        if (fallbackRetries.TryBeginRetry(out TimeSpan retryDelay))
                        {
                            statusLabel.Text = $"备用 {fallbackCredential.DisplayName} 触发限流，{retryDelay.TotalSeconds:0} 秒后重试（{fallbackRetries.Count}/{CloudOcrPolicy.MaxAutomaticRetries}）";
                            await Task.Delay(retryDelay, ActiveToken);
                            continue;
                        }

                        resultsBox.Text = string.Join(Environment.NewLine, RuleEngine.FormatOutput(rules, values, missingReasons));
                        await WaitForCloudResumeAsync(cloudIndex, plannedCloudImages, candidate.SourcePath);
                        fallbackRetries.Reset();
                    }
                    catch (OcrException exception)
                    {
                        setError(exception.Message);
                        return null;
                    }
                }
            }

            if (issueCheckCandidates.Length == issueCheckCount)
            {
                SetProgress(0, issueCheckCount);
                for (int index = 0; index < issueCheckCandidates.Length; index++)
                {
                    RecognitionCandidate candidate = issueCheckCandidates[index];
                    OcrEvidence precheckEvidence = await RecognizePrimaryDeduplicatedAsync(
                        candidate, index + 1, issueCheckCount, "云 OCR 期数检查");
                    checkedCloudEvidence[CloudEvidenceKey(precheckEvidence)] = precheckEvidence;
                    issueCheckEvidence.Add(precheckEvidence);
                    SetProgress(index + 1, issueCheckCount);
                }

                int? detectedIssue = RuleEngine.DetectIssueMismatch(
                    issueCheckEvidence.Select(evidence => evidence.Lines),
                    issue);
                if (detectedIssue is not null)
                {
                    string message = $"软件当前选择：{issue}期{Environment.NewLine}前10张图片主要识别到：{detectedIssue}期{Environment.NewLine}图片期数与软件期数不一致，已停止云 OCR。请修改期数后重新开始。";
                    statusLabel.Text = $"已停止：图片主要为 {detectedIssue}期，软件当前选择 {issue}期。";
                    MessageBox.Show(this, message, "期数不一致", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            SetProgress(0, plannedCloudImages);
            int candidateImages = 0;
            foreach (RecognitionCandidate candidate in candidates)
            {
                OcrRule[] activeRules = candidate.Rules
                    .Where(rule => ShouldProcessCandidateRule(rule, values)).ToArray();
                if (activeRules.Length == 0)
                    continue;
                RecognitionCandidate observationCandidate = candidate with { Rules = activeRules };

                candidateImages++;
                int cloudIndex = candidateImages;
                OcrEvidence cloudEvidence;
                OcrEvidenceIdentity currentPrimaryIdentity = RequirePinnedCandidateIdentity(
                    candidate.PinnedIdentity,
                    candidate.SourcePath,
                    candidate.OcrPath,
                    $"cloud-primary/{candidate.SelectionMode}");
                if (!checkedCloudEvidence.TryGetValue(CloudEvidenceKey(currentPrimaryIdentity), out cloudEvidence!))
                {
                    cloudEvidence = await RecognizePrimaryDeduplicatedAsync(
                        observationCandidate, cloudIndex, plannedCloudImages, "云 OCR");
                }
                cloudEvidence = await PrepareStatisticsEvidenceAsync(cloudEvidence, activeRules, issue);
                IReadOnlyList<string> cloudLines = cloudEvidence.Lines;

                SetProgress(cloudIndex, plannedCloudImages);
                var matchedValues = new List<string>();
                var missingRules = new List<OcrRule>();
                foreach (OcrRule rule in activeRules)
                {
                    RuleExtractionResult result = RuleEngine.ExtractFinalResult(cloudEvidence, issue, rule);
                    if (result.Status == RuleExtractionStatus.Conflict)
                    {
                        evidenceLedger.ObserveConflict(values, rule, cloudEvidence);
                        matchedValues.Add($"冲突 {rule.OutputLabel}");
                    }
                    else if (result.Status == RuleExtractionStatus.Success)
                    {
                        evidenceLedger.Observe(values, rule, result.Value!, cloudEvidence);
                        matchedValues.Add($"{result.Value} {rule.OutputLabel}");
                    }
                    else if (!values.ContainsKey(rule.Id) && !ResultValues.IsConflict(values, rule.Id))
                    {
                        missingRules.Add(rule);
                    }
                }

                OcrEvidence? fallbackEvidence = null;
                string? fallbackError = null;
                if (missingRules.Count > 0)
                {
                    fallbackEvidence = await fallbackImageDeduplicator.RecognizeEvidenceAsync(
                        selectedImageDirectory!, candidate.SourcePath, activeRules,
                        async () => await RecognizeFallbackAsync(observationCandidate, cloudIndex, error => fallbackError = error)
                            ?? OcrEvidence.FromLines(candidate.SourcePath, [], "fallback-empty"));

                    fallbackEvidence = await PrepareStatisticsEvidenceAsync(fallbackEvidence, activeRules, issue);
                    if (fallbackEvidence.Items.Count > 0)
                    {
                        foreach (OcrRule rule in activeRules)
                        {
                            RuleExtractionResult result = RuleEngine.ExtractFinalResult(fallbackEvidence, issue, rule);
                            if (result.Status == RuleExtractionStatus.Conflict)
                            {
                                evidenceLedger.ObserveConflict(values, rule, fallbackEvidence);
                                matchedValues.Add($"冲突 {rule.OutputLabel}");
                            }
                            else if (result.Status == RuleExtractionStatus.Success)
                            {
                                evidenceLedger.Observe(values, rule, result.Value!, fallbackEvidence);
                                matchedValues.Add($"{result.Value} {rule.OutputLabel}");
                            }
                        }
                    }
                }
                IReadOnlyList<string>? fallbackLines = fallbackEvidence?.Lines;

                bool recognizedText = cloudEvidence.Items.Any(item => !string.IsNullOrWhiteSpace(item.Text))
                    || fallbackEvidence?.Items.Any(item => !string.IsNullOrWhiteSpace(item.Text)) == true;
                lastCloudOcrResults[candidate.SourcePath] = cloudLines;
                CloudOcrCacheStore.SaveEntry(
                    AppContext.BaseDirectory, groupName, issue, cloudEvidence);
                if (recognizedText)
                    textRecognizedRuleIds.UnionWith(activeRules.Select(rule => rule.Id));
                foreach (OcrRule rule in activeRules)
                {
                    if (values.ContainsKey(rule.Id))
                        missingReasons.Remove(rule.Id);
                    else
                        missingReasons[rule.Id] = textRecognizedRuleIds.Contains(rule.Id)
                            ? RuleEngine.DescribeExtractionFailure(cloudEvidence, issue, rule)
                            : RuleEngine.DescribeMissing(foundImage: true, recognizedText: false);
                }

                diagnostics.Add(new
                {
                    file = Path.GetFileName(candidate.SourcePath),
                    ocr_crop = candidate.OcrPath.Equals(candidate.SourcePath, StringComparison.OrdinalIgnoreCase)
                        ? null
                        : Path.GetFileName(candidate.OcrPath),
                    selection = candidate.SelectionMode,
                    template_distance = candidate.TemplateDistance,
                    rules = activeRules.Select(rule => rule.Id),
                    matches = matchedValues,
                    primary_provider = credential.DisplayName,
                    primary_lines = cloudLines,
                    primary_source_hash = cloudEvidence.SourceHash,
                    primary_input_hash = cloudEvidence.InputHash,
                    primary_view = cloudEvidence.ViewId,
                    primary_regions = cloudEvidence.Items.Select(item => item.ViewId + "/" + item.RegionId).Distinct(),
                    primary_minimum_confidence = cloudEvidence.MinimumConfidence,
                    fallback_provider = fallbackEvidence is null ? null : fallbackCredential.DisplayName,
                    fallback_lines = fallbackLines,
                    fallback_source_hash = fallbackEvidence?.SourceHash,
                    fallback_input_hash = fallbackEvidence?.InputHash,
                    fallback_view = fallbackEvidence?.ViewId,
                    fallback_regions = fallbackEvidence?.Items.Select(item => item.ViewId + "/" + item.RegionId).Distinct(),
                    fallback_minimum_confidence = fallbackEvidence?.MinimumConfidence,
                    fallback_error = fallbackError
                });
            }

            ActiveToken.ThrowIfCancellationRequested();
            using IDisposable publishGuard = RecognitionStateStore.LockValidEvidenceForPublish(
                rules, values, evidenceLedger, missingReasons);
            string[] outputLines = RuleEngine.FormatOutput(rules, values, missingReasons);
            ResultFilePaths.EnsureOutputDirectories(AppContext.BaseDirectory);
            string groupOutputPath = ResultFilePaths.ForGroup(AppContext.BaseDirectory, selectedImageDirectory!, issue);
            string diagnosticPath = ResultFilePaths.ForDiagnostic(
                AppContext.BaseDirectory, selectedImageDirectory!, issue);
            RecognitionStateStore.RecognitionStateSaveOutcome saveOutcome =
                await RecognitionStateStore.SaveAsync(
                    AppContext.BaseDirectory, selectedImageDirectory!, issue, rules, values, evidenceLedger, ActiveToken);
            if (saveOutcome.FailedSuccesses.Count > 0)
            {
                // A success whose evidence could not be persisted is no longer
                // a trusted success: rebuild the output before writing and
                // distributing it.
                foreach ((string failedRuleId, string failureReason) in saveOutcome.FailedSuccesses)
                    missingReasons[failedRuleId] = failureReason;
                outputLines = RuleEngine.FormatOutput(rules, values, missingReasons);
            }
            IReadOnlyDictionary<string, string> concludedLines = RefreshConcludedValueLines(groupOutputPath);
            string[] groupLines = GroupResultFormatter.Format(
                rules,
                PreserveDistributedMarkers(
                    groupOutputPath,
                    GroupResultFormatter.ReapplyConcludedValueLines(outputLines, rules, concludedLines)));
            await AtomicFile.WriteAllLinesAsync(groupOutputPath, groupLines, new UTF8Encoding(true));
            string? diagnosticError = await OcrDiagnostics.TryWriteAsync(
                diagnosticPath,
                new
                {
                    group = groupName,
                    issue,
                    mode = "开始识别（云 OCR）",
                    device = LocalDeviceName,
                    task_id = taskId,
                    started_at = startedAt,
                    finished_at = DateTimeOffset.Now,
                    status = "完成",
                    published = true,
                    image_count = imagePaths.Length,
                    candidate_selection = selection.DisplayName,
                    candidate_image_count = candidateImages,
                    cloud_request_count = cloudRequests,
                    matched_rule_count = values.Count,
                    missing_rules = rules.Select(rule => rule.Id).Where(id => !values.ContainsKey(id)),
                    missing_reasons = rules
                        .Where(rule => !values.ContainsKey(rule.Id))
                        .ToDictionary(rule => rule.Id, rule => missingReasons[rule.Id]),
                    images = diagnostics
                });
            LogMissingDetails("开始识别", groupName, issue, rules, values, candidates, missingReasons);
            resultsBox.Text = string.Join(Environment.NewLine, groupLines);
            lastRules = rules;
            lastValues = new ResultValues(values, StringComparer.Ordinal);
            lastMissingReasons = new Dictionary<string, string>(missingReasons, StringComparer.Ordinal);
            lastTextRecognizedRuleIds = new HashSet<string>(textRecognizedRuleIds, StringComparer.Ordinal);
            lastEvidenceLedger = evidenceLedger;
            lastIssue = issue;
            SetProgress(1, 1);
            statusLabel.Text = $"完成{(rules.Count == values.Count ? "" : "，但有缺失")}：目录 {imagePaths.Length} 张，候选 {candidateImages} 张，云 OCR 请求 {cloudRequests} 次，提取 {values.Count} 条，缺失 {rules.Count - values.Count} 条，已写群结果（未自动分流）。群TXT：{groupOutputPath}；{OcrDiagnostics.StatusSuffix(diagnosticPath, diagnosticError)}";
        }
        catch (OperationCanceledException)
        {
            statusLabel.Text = "识别已取消；未完成结果不会自动分流。";
        }
        catch (OcrException exception) when (PaddleLocalOcrClient.IsCudaUnavailable(exception))
        {
            statusLabel.Text = "GPU 本地 OCR 不可用，请在“设置”中手动切换 CPU。";
            MessageBox.Show(this, exception.Message, "GPU 不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (OcrException exception)
        {
            statusLabel.Text = "识别失败。";
            MessageBox.Show(this, exception.Message, "识别失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception exception)
        {
            OperationLog.AppendException(AppContext.BaseDirectory, "开始识别", RuleCatalog.BaseGroupName(selectedImageDirectory ?? ""), issue, exception);
            statusLabel.Text = "识别失败。";
            MessageBox.Show(this, "发生未预期错误，请关闭软件后重试。", "识别失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (temporaryCropFolder is not null)
            {
                TryDeleteTemporaryFolder(temporaryCropFolder);
            }
            StopRecognitionTiming();
            SetBusy(false);
            RefreshCredentialLabel();
        }
    }

    private async void ManualDistributeAsync(object? sender, EventArgs e)
    {
        if (!CanManualDistribute())
        {
            statusLabel.Text = "请先选择资料文件夹，并确认当前群已有结果。";
            return;
        }

        int issue = Decimal.ToInt32(issueInput.Value);
        SetBusy(true);
        try
        {
            string groupOutputPath = ResultFilePaths.ForGroup(AppContext.BaseDirectory, selectedImageDirectory!, issue);
            string[] editedLines = File.ReadAllLines(groupOutputPath, Encoding.UTF8)
                .Select(GroupResultFormatter.RemoveLegacySourceSuffix)
                .ToArray();
            string[] baseLines = editedLines.Select(RemoveDistributedSuffix).ToArray();
            DistributionResult distribution = await ResultDistributor.DistributeAllAsync(
                selectedImageDirectory!, issue, baseLines,
                nativeOcrStorePath: NativeOcrDirectoryMirror.DefaultStorePath);
            string[] updatedLines = editedLines
                .Select((line, index) => line.EndsWith("（已分流）", StringComparison.Ordinal)
                    || !distribution.DistributedLines.Contains(baseLines[index])
                        ? line
                        : line + "（已分流）")
                .ToArray();
            ResultFilePaths.EnsureOutputDirectories(AppContext.BaseDirectory);
            await AtomicFile.WriteAllLinesAsync(groupOutputPath, updatedLines, new UTF8Encoding(true));
            resultsBox.Text = string.Join(Environment.NewLine, updatedLines);
            statusLabel.Text = $"手动分流完成：成功 {distribution.DistributedLines.Count} 条{DistributionErrorText(distribution)}{NativeOcrMirrorText(distribution)}。群TXT：{groupOutputPath}";
            ShowUndistributedLinesReport(distribution);
        }
        catch (OcrException exception)
        {
            statusLabel.Text = $"手动分流失败：{exception.Message}";
        }
        catch (Exception exception)
        {
            OperationLog.AppendException(AppContext.BaseDirectory, "手动分流", RuleCatalog.BaseGroupName(selectedImageDirectory ?? ""), (int)issueInput.Value, exception);
            statusLabel.Text = "手动分流失败，请稍后重试。";
        }
        finally
        {
            SetBusy(false);
            // 分流刚写完盘：立刻重算群名标记，绿色要马上变回红色，不等 2 秒轮询。
            RefreshFolderResultMarkers();
        }
    }

    // 「一键分流」：按当前期号把所有群的结果各分流一遍，没有当期结果的群跳过。
    private async void BatchDistributeAsync(object? sender, EventArgs e)
    {
        if (isBusy)
            return;

        int issue = Decimal.ToInt32(issueInput.Value);
        SetBusy(true);
        try
        {
            CaptureSettings capture = CurrentCaptureSettings();
            string[] groupFolders = ImageFolderScanner.ListSubfolders(imageRootDirectory);
            int groupCount = 0;
            int lineCount = 0;
            int skipped = 0;
            int failed = 0;
            var problems = new List<string>();
            foreach (string folder in groupFolders)
            {
                string groupName = RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, folder);
                if (!capture.IsGroupEnabled(groupName))
                    continue;

                string groupOutputPath = ResultFilePaths.ForGroup(AppContext.BaseDirectory, folder, issue);
                if (!File.Exists(groupOutputPath))
                {
                    skipped++;
                    continue;
                }

                groupCount++;
                try
                {
                    string[] editedLines = File.ReadAllLines(groupOutputPath, Encoding.UTF8)
                        .Select(GroupResultFormatter.RemoveLegacySourceSuffix)
                        .ToArray();
                    string[] baseLines = editedLines.Select(RemoveDistributedSuffix).ToArray();
                    DistributionResult distribution = await ResultDistributor.DistributeAllAsync(
                        folder, issue, baseLines,
                        nativeOcrStorePath: NativeOcrDirectoryMirror.DefaultStorePath);
                    string[] updatedLines = editedLines
                        .Select((line, index) => line.EndsWith("（已分流）", StringComparison.Ordinal)
                            || !distribution.DistributedLines.Contains(baseLines[index])
                                ? line
                                : line + "（已分流）")
                        .ToArray();
                    await AtomicFile.WriteAllLinesAsync(groupOutputPath, updatedLines, new UTF8Encoding(true));
                    lineCount += distribution.DistributedLines.Count;
                    if (distribution.UndistributedLines.Count > 0 || distribution.Errors.Count > 0)
                    {
                        problems.Add($"{groupName}：未分发 {distribution.UndistributedLines.Count} 行，错误 {distribution.Errors.Count} 个");
                    }
                }
                catch (Exception exception) when (exception is OcrException or IOException or UnauthorizedAccessException)
                {
                    failed++;
                    problems.Add($"{groupName}：{exception.Message}");
                }
            }

            statusLabel.Text = $"一键分流完成：处理 {groupCount} 个群，成功 {lineCount} 条，{skipped} 个群没有当期结果，{failed} 个群失败。";
            if (problems.Count > 0)
            {
                MessageBox.Show(
                    this,
                    string.Join(Environment.NewLine, problems.Take(20)),
                    "一键分流：部分群未完成",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        catch (Exception exception)
        {
            OperationLog.AppendException(AppContext.BaseDirectory, "一键分流", string.Empty, issue, exception);
            statusLabel.Text = "一键分流失败，请稍后重试。";
        }
        finally
        {
            SetBusy(false);
            RefreshFolderResultMarkers();
        }
    }

    private static string RemoveDistributedSuffix(string line) =>
        line.EndsWith("（已分流）", StringComparison.Ordinal) ? line[..^5] : line;

    internal static string[] PreserveDistributedMarkers(string groupOutputPath, IEnumerable<string> outputLines)
    {
        var marked = new HashSet<string>(StringComparer.Ordinal);
        if (File.Exists(groupOutputPath))
        {
            try
            {
                foreach (string line in File.ReadAllLines(groupOutputPath, Encoding.UTF8))
                {
                    string cleaned = GroupResultFormatter.RemoveLegacySourceSuffix(line);
                    if (cleaned.EndsWith("（已分流）", StringComparison.Ordinal))
                        marked.Add(cleaned[..^5]);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // 旧结果不可读时按“无标记”处理，不阻断本次识别写盘。
            }
        }
        return ResultDistributor.MarkDistributedLines(outputLines, marked);
    }

    private void ShowUndistributedLinesReport(DistributionResult distribution)
    {
        if (distribution.UndistributedLines.Count == 0 && distribution.Errors.Count == 0)
            return;

        var report = new List<string>();
        if (distribution.UndistributedLines.Count > 0)
        {
            report.Add($"以下 {distribution.UndistributedLines.Count} 行未分发：");
            report.Add(string.Empty);
            foreach (DistributionLineIssue issue in distribution.UndistributedLines)
            {
                report.Add($"《{issue.Line}》");
                report.Add($"  原因：{issue.Reason}");
            }
        }
        if (distribution.Errors.Count > 0)
        {
            if (report.Count > 0)
                report.Add(string.Empty);
            report.Add("分发目标错误：");
            report.AddRange(distribution.Errors.Select(error => "· " + error));
        }
        MessageBox.Show(
            this,
            string.Join(Environment.NewLine, report),
            "手动分流：部分行未写入目标",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    // “手动复抓缺失（本机优先）”：与本地主识别同序——先读候选识别图（模板群=
    // 裁剪图），仍缺失的规则再用原图复读一次；这两轮都取不到的规则才由调用方
    // 走云兜底。失败保持缺失，尾部与云模式共用补读和写盘。
    // 每轮各自只调用一次本机 OCR：每起一次进程都要重新加载模型（实测固定约 4 秒），
    // 逐张调用会把这笔开销乘以张数；识别视图、参数与校验完全不变。
    private async Task RetryMissingByLocalOcrAsync(
        IReadOnlyList<RecognitionCandidate> candidates,
        int issue,
        CancellationToken cancellationToken)
    {
        var client = CreateLocalOcrClient();
        TrackLocalOcrClient("复抓本机 OCR（medium，裁剪图→原图）", client);
        string[] retryRuleIds = candidates
            .SelectMany(candidate => candidate.Rules)
            .Select(rule => rule.Id)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        double titleRatio = PaddleLocalOcrClient.TitleRatioFor(selectedImageDirectory!, retryRuleIds);
        int? detectionMaxSide = PaddleLocalOcrClient.DetectionMaxSideFor(selectedImageDirectory!);
        int total = Math.Max(1, candidates.Count);
        int completed = 0;
        int localStageToken = BeginRecognitionStage("复抓本机 OCR：准备候选");
        ReportRecognitionStage(localStageToken, "复抓本机 OCR：准备候选", 0, total, 0, 0);

        // 复抓本机 OCR 按阶段显示真实进度：加载模型/缓存校验不参与本阶段均速（stageTotal = 0 时只显示“无法估算”），
        // 识别阶段只把真正推理的图片算进均速：非缓存工作量由客户端随每次调用上报（BatchCompleted/BatchTotal），
        // 缓存命中与加载耗时都不算。定位原图、裁剪重读、参数重试各自是独立的一次调用，基线随之逐批重置；
        // 阶段名与批次基线按调用传入，不用可变局部量跨批复用，上一批的延迟回调不会套上新批次的标签。
        Progress<LocalOcrProgress> BatchProgress(string phase, int baseCount, int batchCount) =>
            new(item =>
            {
                (string status, string stageName, int batchDone, int batchSize, int workDone, int workTotal) =
                    RetryBatchStageReport(phase, baseCount, batchCount, item, imageRootDirectory);
                SetStageStatus(localStageToken, status);
                ReportRecognitionStage(localStageToken, stageName, batchDone, batchSize, workDone, workTotal);
            });

        var verifiedRetryInputs = new Dictionary<string, OcrEvidence>(StringComparer.OrdinalIgnoreCase);

        async Task RecognizeRetryBatchAsync(IReadOnlyList<string> inputs, IProgress<LocalOcrProgress> progress)
        {
            if (inputs.Count == 0)
                return;
            cancellationToken.ThrowIfCancellationRequested();
            verifiedRetryInputs.Clear();
            try
            {
                await client.RecognizeBatchAsync(
                    inputs,
                    progress,
                    titleRatio: titleRatio,
                    detectionMaxSide: detectionMaxSide,
                    useCache: true,
                    cancellationToken: cancellationToken,
                    model: PaddleOcrModels.LocalPrimary);
                var bound = client.LastEvidence.Select(pair =>
                {
                    var candidate = candidates.First(c => c.OcrPath == pair.Key || c.SourcePath == pair.Key);
                    return pair.Value.Bind(RequirePinnedCandidateIdentity(candidate.PinnedIdentity,
                        candidate.SourcePath, pair.Key, "retry/local-medium"));
                }).ToArray();
                foreach (var evidence in await PrepareStatisticsEvidenceBatchAsync(bound,
                    candidates.SelectMany(c => RetryEvidenceRules(c, lastRules)).Distinct().ToArray(), issue))
                    verifiedRetryInputs[evidence.InputPath] = evidence;
            }
            catch (OcrException exception) when (PaddleLocalOcrClient.IsCudaUnavailable(exception)
                || exception.Code == "OCR_IMAGE_CHANGED")
            {
                throw;
            }
            catch (OcrException)
            {
                // 本地识别失败保留缺失，原因在下方统一记录。
            }
        }

        int phaseCompleted = 0;
        void ApplyRetryEvidence(RecognitionCandidate candidate, string inputPath, string phase, int phaseTotal)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SetStageStatus(localStageToken, $"复抓本机 OCR：{phase}结果应用 {Math.Min(phaseCompleted + 1, phaseTotal)}/{phaseTotal} · {ShortPath(candidate.SourcePath)}");
            verifiedRetryInputs.TryGetValue(inputPath, out OcrEvidence? evidence);
            IReadOnlyDictionary<string, string>? gapFillNotes = null;
            if (evidence is not null)
            {
                AddExtractedEvidenceValues(
                    evidence, RetryEvidenceRules(candidate, lastRules), issue, lastValues, lastEvidenceLedger,
                    manualRetry: true);
                // 本地复抓同样走统一规则：候选扫描视图 + 本次 medium 视图。
                gapFillNotes = TryFillSingleMissingNumberCells(
                    lastRules, issue, lastValues, lastEvidenceLedger, candidate.LocalEvidence, evidence);
            }
            if (evidence?.Items.Any(item => !string.IsNullOrWhiteSpace(item.Text)) == true)
                lastTextRecognizedRuleIds.UnionWith(candidate.Rules.Select(rule => rule.Id));
            foreach (OcrRule rule in candidate.Rules)
            {
                if (lastValues.ContainsKey(rule.Id))
                    lastMissingReasons.Remove(rule.Id);
                else
                    lastMissingReasons[rule.Id] = UnreadImageReason(rule, client.LastImageErrors)
                        ?? (lastTextRecognizedRuleIds.Contains(rule.Id)
                            ? RuleEngine.DescribeExtractionFailure(evidence, issue, rule)
                            : RuleEngine.DescribeMissing(foundImage: true, recognizedText: false));
            }
            if (gapFillNotes is not null)
                ApplyGapFillNotes(gapFillNotes, lastMissingReasons);

            completed++;
            phaseCompleted++;
            ReportRecognitionStage(
                localStageToken, $"复抓本机 OCR：{phase}结果应用", completed, total, phaseCompleted, phaseTotal);
            resultsBox.Text = string.Join(
                Environment.NewLine,
                RuleEngine.FormatOutput(lastRules, lastValues, lastMissingReasons));
        }

        await RecognizeRetryBatchAsync(
            RetryBatchInputs(candidates.Select(candidate => candidate.OcrPath)),
            BatchProgress("提取候选", 0, total));
        foreach (RecognitionCandidate candidate in candidates)
            ApplyRetryEvidence(candidate, candidate.OcrPath, "提取候选", candidates.Count);

        RecognitionCandidate[] secondary = candidates
            .Where(candidate => NeedsSourceRetry(
                candidate.OcrPath,
                candidate.SourcePath,
                candidate.Rules.Select(rule => !lastValues.ContainsKey(rule.Id) && !TaijiNineZodiacsRecovery.Supports(rule))))
            .ToArray();
        if (secondary.Length > 0)
        {
            total = candidates.Count + secondary.Length;
            await RecognizeRetryBatchAsync(
                RetryBatchInputs(secondary.Select(candidate => candidate.SourcePath)),
                BatchProgress("原图复读", completed, total));
            phaseCompleted = 0;
            foreach (RecognitionCandidate candidate in secondary)
                ApplyRetryEvidence(candidate, candidate.SourcePath, "原图复读", secondary.Length);
        }
    }

    // 单图读盘失败（被删除/被占用/无权限）必须留在缺失原因里，不能统一记成「未找到对应图片」。
    // 归属判断复用程序自己的资料夹判定（与复抓范围缩小同一套）；规则没有资料夹身份时不猜，返回 null。
    // 张数按实际失败图片路径算（Windows 路径不区分大小写），错误文字去重只用于合并提示，不再当张数。
    internal static string? UnreadImageReason(OcrRule rule, IReadOnlyDictionary<string, string> imageReadErrors)
    {
        if (imageReadErrors.Count == 0 || string.IsNullOrWhiteSpace(rule.Folder))
            return null;

        string[] failedPaths = imageReadErrors.Keys
            .Where(path => RuleCatalog.PathBelongsToGroup(path, rule.Folder!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (failedPaths.Length == 0)
            return null;

        string[] errors = failedPaths
            .Select(path => imageReadErrors[path])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return failedPaths.Length switch
        {
            1 => $"图片读取失败：{errors[0]}",
            _ => $"图片读取失败（本资料夹 {failedPaths.Length} 张）：{string.Join("；", errors)}"
        };
    }

    // 复抓失败原因刷新：本轮已重新查过这些规则，必须覆盖上一轮的旧原因，否则界面与失败记录会一直
    // 显示过期结论（上次「未找到对应图片」、这次图片已存在但读不出来）。已有值或已标记冲突的条目
    // 不是「缺失」，保持原结论；不在本次范围内、不传进来的规则原因为「不参与本次复抓」而保留。
    internal static void RefreshRetryMissingReasons(
        IReadOnlyList<OcrRule> noCandidateRules,
        IDictionary<string, string> missingReasons,
        IReadOnlyDictionary<string, string> imageReadErrors,
        IReadOnlyCollection<string> rulesWithValues,
        IReadOnlyCollection<string> conflictedRules,
        IReadOnlyList<string>? imagePaths = null)
    {
        var values = new HashSet<string>(rulesWithValues, StringComparer.Ordinal);
        var conflicts = new HashSet<string>(conflictedRules, StringComparer.Ordinal);
        foreach (OcrRule rule in noCandidateRules)
        {
            if (values.Contains(rule.Id) || conflicts.Contains(rule.Id))
                continue;

            missingReasons[rule.Id] = UnreadImageReason(rule, imageReadErrors)
                ?? (imagePaths is null
                    ? RuleEngine.DescribeMissing(foundImage: false, recognizedText: false)
                    : NoCandidateReasonFor(rule, imagePaths));
        }
    }

    // 一轮复抓只把去重后的图片路径交给本机 OCR 一次（空路径与重复路径直接去掉）。
    internal static string[] RetryBatchInputs(IEnumerable<string> paths) => paths
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    // 复抓只把「缺失资料自己的文件夹」交给本机 OCR，避免缺失项很少却扫描整目录。
    // 目录身份用 RuleCatalog.PathBelongsToGroup 判定（允许日期/期号包装目录），
    // 不按文件名或图片顺序猜目标图：只要有缺失规则没有 folder（身份无法确认）
    // 或按 folder 一张都筛不出来，就退回完整列表，绝不缩小到猜出来的范围。
    internal static IReadOnlyList<string> RetryImageScope(
        IReadOnlyList<string> imagePaths,
        IReadOnlyList<OcrRule> missingRules)
    {
        string[] folders = missingRules
            .Select(rule => rule.Folder)
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (imagePaths.Count == 0 || folders.Length == 0 ||
            missingRules.Any(rule => string.IsNullOrWhiteSpace(rule.Folder)))
            return imagePaths;

        string[] scoped = imagePaths
            .Where(path => !string.IsNullOrWhiteSpace(path) &&
                folders.Any(folder => RuleCatalog.PathBelongsToGroup(path, folder)))
            .ToArray();
        return scoped.Length == 0 ? imagePaths : scoped;
    }

    // 第二轮（原图复读）只在“原图与候选识别图不是同一张”且“该候选确实还有缺失规则”时才跑。
    internal static bool NeedsSourceRetry(
        string ocrPath,
        string sourcePath,
        IEnumerable<bool> ruleStillMissing) =>
        !ocrPath.Equals(sourcePath, StringComparison.OrdinalIgnoreCase)
        && ruleStillMissing.Any(missing => missing);

    // 手动按钮和“抓图完成后自动复抓”共用同一套流程。
    private async void RetryMissingAsync(object? sender, EventArgs e)
    {
        await RetryMissingCoreAsync();
    }

    private async Task<bool> RetryMissingCoreAsync()
    {
        if (!CanRetryMissing())
            return false;

        bool succeeded = false;
        string? temporaryCropFolder = null;
        string recoveryInputFolder = Path.Combine(Path.GetTempPath(), "OcrLineTool-NVIDIA-CUDA", "recovery", Guid.NewGuid().ToString("N"));
        // 诊断用：任务标识、开始时间与云请求计数在 try 外声明，取消/GPU 故障/失败路径同样能记录真实状态。
        string retryTaskId = Guid.NewGuid().ToString("N");
        DateTimeOffset retryStartedAt = DateTimeOffset.Now;
        int cloudRequests = 0;
        SetBusy(true);
        StartRecognitionTiming();
        try
        {
            RefreshImagesForRetry();
            string groupOutputPath = ResultFilePaths.ForGroup(AppContext.BaseDirectory, selectedImageDirectory!, lastIssue);
            string diagnosticPath = ResultFilePaths.ForDiagnostic(
                AppContext.BaseDirectory, selectedImageDirectory!, lastIssue);
            // 你手工改过的条目（TXT 里已经是值、不再是"缺失"）本轮完全不碰。
            IReadOnlyDictionary<string, string> concludedLines = RefreshConcludedValueLines(groupOutputPath);
            // 手动复抓也要守抓取设置：关掉的群整群不抓，关掉的条目不抓也不回写。
            string groupName = RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, selectedImageDirectory!);
            CaptureSettings capture = CurrentCaptureSettings();
            if (!capture.IsGroupEnabled(groupName))
            {
                statusLabel.Text = $"「{groupName}」在抓取设置里已关闭：不抓取，也不复抓。";
                return false;
            }
            IReadOnlyList<OcrRule> retryRules = EffectiveRules(groupName, selectedImageDirectory, lastRules);
            OcrRule[] missingRules = GroupResultFormatter.MissingRetryRules(retryRules, lastValues.Keys, concludedLines);
            if (missingRules.Length == 0)
            {
                statusLabel.Text = "没有需要复抓的条目：TXT 里的缺失行都已被手动改过，或已在抓取设置里关闭，本次未改动任何文件。";
                return false;
            }
            // 复抓候选范围：只按缺失资料的文件夹缩小（见 RetryImageScope），
            // 缩小后的张数直接显示在状态栏，方便核对有没有漏掉目标资料。
            IReadOnlyList<string> retryScope = RetryImageScope(imagePaths, missingRules);
            statusLabel.Text = $"复抓候选范围：{retryScope.Count}/{imagePaths.Length} 张";
            // Revalidate disk/image identity; structured cache entries retain the
            // exact source hash and OCR evidence. Known conflicts stay sticky.
            Dictionary<string, OcrEvidence> retryCloudEvidence =
                CloudOcrCacheStore.LoadEvidence(AppContext.BaseDirectory, groupName, lastIssue);
            lastCloudOcrResults = retryCloudEvidence.ToDictionary(
                pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value.Lines.ToArray(),
                StringComparer.OrdinalIgnoreCase);
            lastLocalImageReadErrors.Clear();
            // 阶段化进度：筛选候选阶段无法估算剩余，只说明正在做什么。
            BeginRecognitionStage("复抓：筛选候选");
            CandidateSelection selection = await SelectCandidatesAsync(
                missingRules,
                lastIssue,
                allowTemplateSubset: true,
                completeRuleIds: retryRules.Select(rule => rule.Id).ToHashSet(StringComparer.Ordinal),
                localLimitedRuleIds: LimitedLocalRetryRuleIds(missingRules),
                localImagePathsOverride: retryScope);
            temporaryCropFolder = selection.TemporaryCropFolder;
            HashSet<string> retryCandidateRuleIds = selection.Candidates
                .SelectMany(candidate => candidate.Rules)
                .Select(rule => rule.Id)
                .ToHashSet(StringComparer.Ordinal);
            // 复抓范围内的规则重新给失败原因：上一次的旧原因（例如「未找到对应图片」）会被本次
            // 实测结果覆盖；已有值/冲突的规则保持原结论，范围外的规则原因不动。
            RefreshRetryMissingReasons(
                missingRules.Where(rule => !retryCandidateRuleIds.Contains(rule.Id)).ToArray(),
                lastMissingReasons,
                lastLocalImageReadErrors,
                lastValues.Keys.ToArray(),
                lastValues.Conflicts.ToArray(),
                retryScope);

            // 复抓默认“本机优先”：先按本地主识别的顺序用本机 medium 出值
            //（裁剪图 → 原图），仍缺失的规则再走云兜底。
            var discFailures = new Dictionary<string, string>(StringComparer.Ordinal);
            if (retryUsesLocalOcr)
            {
                await RetryMissingByLocalOcrAsync(selection.Candidates, lastIssue, ActiveToken);
                await RecoverSummaryRowValuesAsync(
                    missingRules.Where(SummaryRowRecovery.RecoversBeforeCloud).ToArray(), lastValues,
                    lastEvidenceLedger, lastMissingReasons, selection.Candidates, lastIssue, recoveryInputFolder, ActiveToken, discFailures);
            }

            OcrCredential initialCredential = credentialSelector.SelectedIndex <= 0
                ? CredentialSchedule.DescribeDate(CredentialSchedule.TodayInBeijing())
                : CredentialSchedule.DescribeSlot(credentialSelector.SelectedIndex - 1);
            // 云请求遇到权限/欠费/无效凭据/无额度时，按顺序换下一个账号，最多 3 个。
            var retryRotation = new CloudAccountRotation(
                CredentialSchedule.RotationFrom(initialCredential).Take(3).DefaultIfEmpty(initialCredential).ToArray());
            OcrCredential credential = retryRotation.Current;
            IOcrClient cloudClient = OcrClientFactory.CreateDeferred(credential);
            var primaryPacer = new CloudRequestPacer { MinimumInterval = CloudOcrPolicy.MinimumInterval(credential.Provider) };
            var fallbackPacer = new CloudRequestPacer();
            var primaryImageDeduplicator = new CloudImageDeduplicator();
            var fallbackImageDeduplicator = new CloudImageDeduplicator();

            int completed = 0;

            // 只对本机仍未取到值的规则请求云（本机优先的统一顺序）。
            RecognitionCandidate[] cloudRetryCandidates = selection.Candidates
                .Select(candidate => candidate with
                {
                    Rules = candidate.Rules
                        .Where(rule => !lastValues.ContainsKey(rule.Id))
                        .ToArray()
                })
                .Where(candidate => candidate.Rules.Count > 0)
                .ToArray();

            // 云阶段的进度分母是本轮真正要问云的候选数，而不是全部候选；
            // 云请求次数单独计数，缓存命中的图片不计入本阶段工作单位（不能混成每图均速）。
            int cloudTotal = cloudRetryCandidates.Length;
            int cloudWorkDone = 0;
            int cloudWorkTotal = cloudTotal;
            int cloudStageToken = BeginRecognitionStage("复抓：云兜底");
            ReportRecognitionStage(cloudStageToken, "复抓：云兜底", 0, cloudTotal, 0, cloudWorkTotal);

            foreach (RecognitionCandidate candidate in cloudRetryCandidates)
            {
                // Selection contains the rules missing at retry start, but an already
                // obtained whole-image response must also be compared against sibling rules
                // that share the same configured source folder.
                OcrRule[] candidateMissing = candidate.Rules.ToArray();
                if (candidateMissing.Length == 0)
                    continue;
                OcrRule[] evidenceRules = RetryEvidenceRules(candidate, lastRules);
                int cloudRequestsBeforeCandidate = cloudRequests;

                OcrEvidence? primaryEvidence = null;
                retryCloudEvidence.TryGetValue(candidate.SourcePath, out OcrEvidence? cachedEvidence);
                if (cachedEvidence is not null)
                    cachedEvidence = await PrepareStatisticsEvidenceAsync(cachedEvidence, evidenceRules, lastIssue);
                bool reusedCache = cachedEvidence is not null
                    && CanReuseRetryCloudEvidence(lastValues, candidateMissing, cachedEvidence, lastIssue);
                if (reusedCache)
                {
                    primaryEvidence = cachedEvidence!;
                    AddExtractedEvidenceValues(primaryEvidence, evidenceRules, lastIssue, lastValues,
                        lastEvidenceLedger, manualRetry: true);
                    // 缓存命中没有云推理：从本阶段的工作单位里移除，避免把它算进每图均速。
                    cloudWorkTotal = Math.Max(cloudWorkDone, cloudWorkTotal - 1);
                }
                else
                {
                    primaryPacer.MinimumInterval = CloudOcrPolicy.MinimumInterval(credential.Provider);
                    await primaryPacer.WaitAsync(delay => ExcludeStageWaitAsync(Task.Delay(delay, ActiveToken)));
                    primaryPacer.MarkRequested();
                    while (true)
                    {
                        try
                        {
                            statusLabel.Text = CloudRetryStatusText(
                                $"主云 {credential.DisplayName}", completed + 1, cloudTotal, cloudRequests,
                                candidate.SourcePath, imageRootDirectory);
                            string primaryInputPath = retryUsesLocalOcr
                                ? candidate.OcrPath
                                : RetryPrimaryImage(
                                    selectedImageDirectory!, candidate.SourcePath, candidate.OcrPath, candidateMissing);
                            primaryEvidence = await primaryImageDeduplicator.RecognizeEvidenceAsync(
                                selectedImageDirectory!, primaryInputPath, candidateMissing,
                                async () =>
                                {
                                    cloudRequests++;
                                    OcrEvidenceIdentity retryIdentity = RequirePinnedCandidateIdentity(
                                        candidate.PinnedIdentity,
                                        candidate.SourcePath,
                                        primaryInputPath,
                                        $"retry/{credential.Provider}");
                                    return await RecognizeRetryEvidenceAsync(
                                        cloudClient, credential, retryIdentity,
                                        completed + 1, cloudTotal);
                                });
                            primaryEvidence = await PrepareStatisticsEvidenceAsync(primaryEvidence, evidenceRules, lastIssue);
                            AddExtractedEvidenceValues(primaryEvidence, evidenceRules, lastIssue, lastValues,
                                lastEvidenceLedger, manualRetry: true);
                            break;
                        }
                        catch (OcrException exception) when (CloudOcrPolicy.IsCredentialProblem(credential.Provider, exception))
                        {
                            if (!retryRotation.TryAdvance())
                            {
                                statusLabel.Text = $"复抓主云 {credential.DisplayName} 无权限/无额度，且已无更多账号：{exception.Message}";
                                break;
                            }
                            credential = retryRotation.Current;
                            cloudClient = OcrClientFactory.CreateDeferred(credential);
                            statusLabel.Text = $"复抓主云 {credential.DisplayName} 无权限/无额度，切换下一个账号…";
                        }
                        catch (OcrException exception) when (PaddleLocalOcrClient.IsCudaUnavailable(exception)
                            || exception.Code == "OCR_IMAGE_CHANGED")
                        {
                            throw;
                        }
                        catch (OcrException exception)
                        {
                            statusLabel.Text = $"复抓主云失败，改用 {CredentialSchedule.DescribeFallback(credential).DisplayName}：{exception.Message}";
                            break;
                        }
                    }
                }

                OcrCredential fallbackCredential = CredentialSchedule.DescribeFallback(credential);
                IOcrClient fallbackClient = OcrClientFactory.CreateDeferred(fallbackCredential);

                OcrRule[] fallbackMissing = candidateMissing
                    .Where(rule => !lastValues.ContainsKey(rule.Id))
                    .ToArray();
                OcrEvidence? fallbackEvidence = null;
                if (fallbackMissing.Length > 0)
                {
                    fallbackPacer.MinimumInterval = CloudOcrPolicy.MinimumInterval(fallbackCredential.Provider);
                    await fallbackPacer.WaitAsync(delay => ExcludeStageWaitAsync(Task.Delay(delay, ActiveToken)));
                    fallbackPacer.MarkRequested();
                    try
                    {
                        statusLabel.Text = CloudRetryStatusText(
                            $"备用 {fallbackCredential.DisplayName}", completed + 1, cloudTotal, cloudRequests,
                            candidate.SourcePath, imageRootDirectory);
                        fallbackEvidence = await fallbackImageDeduplicator.RecognizeEvidenceAsync(
                            selectedImageDirectory!, candidate.SourcePath, fallbackMissing,
                            async () =>
                            {
                                cloudRequests++;
                                OcrEvidenceIdentity retryIdentity = RequirePinnedCandidateIdentity(
                                    candidate.PinnedIdentity,
                                    candidate.SourcePath,
                                    candidate.SourcePath,
                                    $"retry/{fallbackCredential.Provider}");
                                return await RecognizeRetryEvidenceAsync(
                                    fallbackClient, fallbackCredential, retryIdentity,
                                    completed + 1, cloudTotal);
                            });
                        fallbackEvidence = await PrepareStatisticsEvidenceAsync(fallbackEvidence, evidenceRules, lastIssue);
                        AddExtractedEvidenceValues(fallbackEvidence, evidenceRules, lastIssue, lastValues,
                            lastEvidenceLedger, manualRetry: true);
                    }
                    catch (OcrException exception) when (PaddleLocalOcrClient.IsCudaUnavailable(exception)
                        || exception.Code == "OCR_IMAGE_CHANGED")
                    {
                        throw;
                    }
                    catch (OcrException)
                    {
                        // 保留“缺失”，允许用户再次复抓。
                    }
                }

                if (!reusedCache && primaryEvidence is not null)
                {
                    lastCloudOcrResults[candidate.SourcePath] = primaryEvidence.Lines;
                    CloudOcrCacheStore.SaveEntry(
                        AppContext.BaseDirectory, groupName, lastIssue, primaryEvidence);
                }

                // 复抓的规则也统一：候选扫描视图 + 云视图齐了就对仍缺失的宝典
                // 尝试单缺格邻位补读。
                IReadOnlyDictionary<string, string> gapFillNotes = TryFillSingleMissingNumberCells(
                    lastRules, lastIssue, lastValues, lastEvidenceLedger, candidate.LocalEvidence,
                    primaryEvidence, fallbackEvidence);

                bool recognizedText = primaryEvidence?.Items.Any(item => !string.IsNullOrWhiteSpace(item.Text)) == true
                    || fallbackEvidence?.Items.Any(item => !string.IsNullOrWhiteSpace(item.Text)) == true;
                if (recognizedText)
                    lastTextRecognizedRuleIds.UnionWith(candidate.Rules.Select(rule => rule.Id));
                foreach (OcrRule rule in candidate.Rules)
                {
                    if (lastValues.ContainsKey(rule.Id))
                        lastMissingReasons.Remove(rule.Id);
                    else
                        lastMissingReasons[rule.Id] = lastTextRecognizedRuleIds.Contains(rule.Id)
                            ? RuleEngine.DescribeExtractionFailure(
                                primaryEvidence ?? fallbackEvidence, lastIssue, rule)
                            : RuleEngine.DescribeMissing(foundImage: true, recognizedText: false);
                }
                ApplyGapFillNotes(gapFillNotes, lastMissingReasons);

                completed++;
                if (cloudRequests > cloudRequestsBeforeCandidate)
                    cloudWorkDone++;
                ReportRecognitionStage(
                    cloudStageToken, "复抓：云兜底", completed, cloudTotal, cloudWorkDone, cloudWorkTotal);
                resultsBox.Text = string.Join(
                    Environment.NewLine,
                    RuleEngine.FormatOutput(lastRules, lastValues, lastMissingReasons));
            }

            // The retry flow works from cloud text, which can drop whole columns
            // (for example the period column of a number card). Best-effort local
            // row recovery runs here exactly like in the main recognition flow.
            await RecoverSummaryRowValuesAsync(
                lastRules.Where(rule => !SummaryRowRecovery.SupportsHeikeTailRecovery(rule)
                    && !RuiErTeamRecovery.Supports(rule) && !TaijiNineZodiacsRecovery.Supports(rule)
                    && (!retryUsesLocalOcr || !SummaryRowRecovery.RecoversBeforeCloud(rule))).ToArray(), lastValues, lastEvidenceLedger, lastMissingReasons,
                selection.Candidates, lastIssue, recoveryInputFolder, ActiveToken);

            ActiveToken.ThrowIfCancellationRequested();
            foreach (var (id, detail) in discFailures)
                if (!lastValues.ContainsKey(id) && lastMissingReasons.TryGetValue(id, out string? reason))
                    lastMissingReasons[id] = $"{reason}；{detail}";
            int saveStageToken = BeginRecognitionStage("复抓：保存结果");
            ReportRecognitionStage(saveStageToken, "复抓：保存结果", 0, 0, 0, 0);
            statusLabel.Text = "复抓：正在校验证据并保存结果…";
            using IDisposable publishGuard = RecognitionStateStore.LockValidEvidenceForPublish(
                lastRules, lastValues, lastEvidenceLedger, lastMissingReasons);
            string[] outputLines = RuleEngine.FormatOutput(lastRules, lastValues, lastMissingReasons);
            ResultFilePaths.EnsureOutputDirectories(AppContext.BaseDirectory);
            RecognitionStateStore.RecognitionStateSaveOutcome saveOutcome =
                await RecognitionStateStore.SaveAsync(
                    AppContext.BaseDirectory, selectedImageDirectory!, lastIssue, lastRules, lastValues, lastEvidenceLedger, ActiveToken);
            if (saveOutcome.FailedSuccesses.Count > 0)
            {
                foreach ((string failedRuleId, string failureReason) in saveOutcome.FailedSuccesses)
                    lastMissingReasons[failedRuleId] = failureReason;
                outputLines = RuleEngine.FormatOutput(lastRules, lastValues, lastMissingReasons);
            }
            string[] groupLines = GroupResultFormatter.Format(
                lastRules,
                PreserveDistributedMarkers(
                    groupOutputPath,
                    GroupResultFormatter.ReapplyConcludedValueLines(outputLines, lastRules, concludedLines)));
            await AtomicFile.WriteAllLinesAsync(groupOutputPath, groupLines, new UTF8Encoding(true));
            LogMissingDetails(
                "手动复抓缺失",
                groupName,
                lastIssue,
                lastRules.Where(rule => !concludedLines.ContainsKey(rule.Id)).ToArray(),
                lastValues,
                selection.Candidates,
                lastMissingReasons);
            resultsBox.Text = string.Join(Environment.NewLine, groupLines);
            int remaining = lastRules.Count(rule =>
                !lastValues.ContainsKey(rule.Id) && !concludedLines.ContainsKey(rule.Id));
            // 复抓同样刷新当前群/当前期的诊断：状态、计数和阶段耗时都取最终发布之后的状态，
            // 中途被撤销的成功不计入补回数；写失败只提示本轮诊断未更新，不改写结果。
            // 本地 OCR 计数按本次任务的各阶段客户端汇总（候选筛选 small、本机复抓 medium、补读），
            // 客户端自身的累计值只算一次，避免同一个客户端被重复累计（C4）。
            LocalOcrStageStat[] localOcrStages = LocalOcrStageStats();
            string? diagnosticError = await OcrDiagnostics.TryWriteAsync(
                diagnosticPath,
                new
                {
                    group = groupName,
                    issue = lastIssue,
                    mode = RetryDiagnosticMode,
                    device = LocalDeviceName,
                    image_mode = retryUsesLocalOcr ? "候选识别图（模板群为裁剪图）" : "原图",
                    task_id = retryTaskId,
                    started_at = retryStartedAt,
                    finished_at = DateTimeOffset.Now,
                    status = "完成",
                    published = true,
                    image_count = imagePaths.Length,
                    retry_scope_image_count = retryScope.Count,
                    candidate_count = selection.Candidates.Count,
                    cloud_candidate_count = cloudTotal,
                    missing_before = missingRules.Length,
                    recovered = missingRules.Length - remaining,
                    missing_after = remaining,
                    manual_confirmed_rules = concludedLines.Keys.ToArray(),
                    conflicts = lastValues.Conflicts.ToArray(),
                    missing_reasons = lastMissingReasons,
                    cloud_request_count = cloudRequests,
                    excluded_wait_seconds = Math.Round(
                        (recognitionExcludedWait + recognitionStage.ExcludedWait).TotalSeconds, 3),
                    total_seconds = Math.Round(recognitionWatch.Elapsed.TotalSeconds, 3),
                    stage_seconds = StageSecondsSnapshot(),
                    local_ocr_stages = localOcrStages,
                    cache_hit_count = localOcrStages.Sum(stat => stat.CacheHitCount),
                    inference_count = localOcrStages.Sum(stat => stat.InferenceCount),
                    inference_planned_count = localOcrStages.Sum(stat => stat.PlannedInferenceCount),
                    inference_incomplete = localOcrStages.Any(
                        stat => stat.InferenceCount < stat.PlannedInferenceCount),
                    python_start_count = localOcrStages.Sum(stat => stat.PythonStartCount),
                    worker_timings = WorkerTimingSnapshot()
                });
            statusLabel.Text = (selection.Candidates.Count == 0
                ? $"复抓未找到 {missingRules.Length} 条缺失项对应的图片，缺失原因已更新；已写群结果（未自动分流）。TXT：{groupOutputPath}"
                : retryUsesLocalOcr
                    ? $"复抓完成（本地 OCR）：补回 {missingRules.Length - remaining} 条，仍缺失 {remaining} 条，已写群结果（未自动分流）。TXT：{groupOutputPath}"
                    : $"复抓完成：云 OCR 请求 {cloudRequests} 次，补回 {missingRules.Length - remaining} 条，仍缺失 {remaining} 条，已写群结果（未自动分流）。TXT：{groupOutputPath}")
                + "；" + OcrDiagnostics.StatusSuffix(diagnosticPath, diagnosticError);
            succeeded = true;
        }
        catch (OperationCanceledException)
        {
            statusLabel.Text = "识别已取消；未完成结果不会自动分流。";
            await ReportRetryAbortAsync("已取消", retryTaskId, retryStartedAt, cloudRequests,
                RetryAbortReason.Cancelled);
        }
        catch (OcrException exception) when (PaddleLocalOcrClient.IsCudaUnavailable(exception))
        {
            statusLabel.Text = "GPU 本地 OCR 不可用，请在“设置”中手动切换 CPU。";
            await ReportRetryAbortAsync("GPU 不可用", retryTaskId, retryStartedAt, cloudRequests,
                RetryAbortReason.FromException(exception));
        }
        catch (OcrException exception)
        {
            statusLabel.Text = $"复抓失败：{exception.Message}";
            await ReportRetryAbortAsync("失败", retryTaskId, retryStartedAt, cloudRequests,
                RetryAbortReason.FromException(exception));
        }
        catch (Exception exception)
        {
            OperationLog.AppendException(AppContext.BaseDirectory, "手动复抓", RuleCatalog.BaseGroupName(selectedImageDirectory ?? ""), lastIssue, exception);
            statusLabel.Text = "复抓失败，请稍后重试。";
            await ReportRetryAbortAsync("失败", retryTaskId, retryStartedAt, cloudRequests,
                RetryAbortReason.FromException(exception));
        }
        finally
        {
            if (temporaryCropFolder is not null)
            {
                TryDeleteTemporaryFolder(temporaryCropFolder);
            }
            if (DiscardUnpersistedRecoveryValues(recoveryInputFolder, lastValues, lastEvidenceLedger, lastMissingReasons) > 0)
                resultsBox.Text = string.Join(Environment.NewLine, RuleEngine.FormatOutput(lastRules, lastValues, lastMissingReasons));
            TryDeleteTemporaryFolder(recoveryInputFolder);
            StopRecognitionTiming();
            SetBusy(false);
            RefreshCredentialLabel();
        }

        return succeeded;
    }

    private void RefreshImagesForRetry()
    {
        string[] all = ImageFolderScanner.Scan(selectedImageDirectory!);
        // 被封存的子目录整块不参与识别，也不进“候选范围”统计。
        // 直接点进被封存的子目录时这里不动它——留给规则过滤给出明确原因（否则只会报“没有可识别图片”）。
        string groupName = RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, selectedImageDirectory!);
        FolderArchive archive = CurrentFolderArchive();
        imagePaths = archive.SealedCount(groupName) == 0
            ? all
            : archive.FilterImages(groupName, selectedImageDirectory!, all).ToArray();
    }

    private async Task<OcrEvidence> RecognizeRetryEvidenceAsync(
        IOcrClient client,
        OcrCredential credential,
        OcrEvidenceIdentity identity,
        int current,
        int total)
    {
        identity.EnsureCurrent();
        string sourcePath = identity.SourcePath;
        string inputPath = identity.InputPath;
        OcrEvidence evidence = await RecognizeWithCloudRetryAsync(
            credential, current, total, sourcePath,
            () => client.RecognizeEvidenceAsync(inputPath, ActiveToken));
        return evidence.Bind(identity) with { Reader = "cloud" };
    }

    private async Task<IReadOnlyList<string>> RecognizeRetryAsync(
        IOcrClient client,
        OcrCredential credential,
        string imagePath,
        int current,
        int total,
        IReadOnlyList<OcrRule> rules,
        int issue,
        IDictionary<string, string> values)
    {
        IReadOnlyList<string> lines = await RecognizeWithCloudRetryAsync(
            credential, current, total, imagePath,
            () => client.RecognizeAsync(imagePath, ActiveToken));
        AddExtractedValues(lines, rules, issue, values);
        return lines;
    }

    private async Task<T> RecognizeWithCloudRetryAsync<T>(
        OcrCredential credential,
        int current,
        int total,
        string sourcePath,
        Func<Task<T>> request)
    {
        var retries = new CloudRateLimitRetries();
        while (true)
        {
            try
            {
                return await request();
            }
            catch (OcrException exception) when (CloudOcrPolicy.IsRateLimit(credential.Provider, exception))
            {
                if (retries.TryBeginRetry(out TimeSpan delay))
                {
                    statusLabel.Text = $"复抓触发限流：{delay.TotalSeconds:0} 秒后重试 {current}/{total}";
                    // 自动退避与手动继续、节流等待同一口径：墙钟照走，但不算进识别均速（等待期间不给精确倒计时）。
                    await ExcludeStageWaitAsync(Task.Delay(delay, ActiveToken));
                    continue;
                }

                await WaitForCloudResumeAsync(current, total, sourcePath);
                retries.Reset();
            }
        }
    }

    // 限流等待、等待手动继续都不属于识别速度：单独累计扣除，等待期间界面不显示精确倒计时。
    private async Task ExcludeStageWaitAsync(Task wait)
    {
        recognitionStage.BeginWait();
        UpdateRecognitionTiming();
        var elapsed = Stopwatch.StartNew();
        try
        {
            await wait;
        }
        finally
        {
            recognitionStage.AddExcludedWait(elapsed.Elapsed);
            recognitionStage.EndWait();
        }
    }

    // 云阶段状态：图片完成数与真实云请求次数分开显示，避免把候选总数当成云任务数。
    internal static string CloudRetryStatusText(
        string phase, int imageIndex, int imageTotal, int cloudRequests, string sourcePath, string? root = null) =>
        $"复抓缺失：{phase} 第 {imageIndex}/{imageTotal} 张，已发云请求 {cloudRequests} 次 · "
        + ShortenPath(sourcePath, root ?? UiSettings.DefaultImageRootDirectory);

    private string RetryDiagnosticMode => retryUsesLocalOcr ? "复抓（本机优先 → 云兜底）" : "复抓（云 OCR）";

    private string LocalDeviceName => ocrDevice == LocalOcrDevice.Gpu ? "GPU" : "CPU";

    private PaddleLocalOcrClient CreateLocalOcrClient() => new(ocrDevice, useDualLocalOcr);

    /// <summary>
    /// 中止诊断只写安全错误分类：异常原文可能带外部请求正文、路径或凭据，一律不写入。
    /// 类型与 HResult 由 OperationLog.AppendException 单独记录。
    /// </summary>
    internal sealed record RetryAbortReason(string Category, string? Code)
    {
        public static readonly RetryAbortReason Cancelled = new("取消", null);

        // 只放行本程序自己定义的错误码；外部/未知错误码一律并入通用分类。
        private static readonly HashSet<string> KnownCodes = new(StringComparer.Ordinal)
        {
            PaddleLocalOcrClient.CudaUnavailableCode,
            "OCR_IMAGE_IDENTITY_ERROR",
            "OCR_IMAGE_CHANGED",
            "OCR_STATE_REQUIRED",
            "OCR_STATE_WRITE_ERROR"
        };

        internal static RetryAbortReason FromException(Exception exception) => exception switch
        {
            OcrException ocr when PaddleLocalOcrClient.IsCudaUnavailable(ocr) => new("GPU 不可用", CodeFor(ocr)),
            OcrException ocr => new("OCR 失败", CodeFor(ocr)),
            _ => new("未预期异常", null)
        };

        private static string? CodeFor(OcrException exception) =>
            exception.Code is not null && KnownCodes.Contains(exception.Code) ? exception.Code : null;
    }

    internal static object RetryAbortDiagnosticPayload(
        string group,
        int issue,
        string mode,
        string device,
        string taskId,
        DateTimeOffset startedAt,
        string status,
        RetryAbortReason reason,
        int cloudRequests,
        double excludedWaitSeconds,
        double totalSeconds,
        IReadOnlyDictionary<string, double> stageSeconds,
        LocalOcrStageStat[] localOcrStages,
        PaddleTiming[] workerTimings) => new
        {
            group,
            issue,
            mode,
            device,
            task_id = taskId,
            started_at = startedAt,
            finished_at = DateTimeOffset.Now,
            status,
            published = false,
            error = reason.Category,
            error_code = reason.Code,
            cloud_request_count = cloudRequests,
            excluded_wait_seconds = excludedWaitSeconds,
            total_seconds = totalSeconds,
            stage_seconds = stageSeconds,
            local_ocr_stages = localOcrStages,
            cache_hit_count = localOcrStages.Sum(stat => stat.CacheHitCount),
            inference_count = localOcrStages.Sum(stat => stat.InferenceCount),
            inference_planned_count = localOcrStages.Sum(stat => stat.PlannedInferenceCount),
            inference_incomplete = localOcrStages.Any(
                stat => stat.InferenceCount < stat.PlannedInferenceCount),
            python_start_count = localOcrStages.Sum(stat => stat.PythonStartCount),
            worker_timings = workerTimings
        };

    private async Task ReportRetryAbortAsync(
        string status, string taskId, DateTimeOffset startedAt, int cloudRequests, RetryAbortReason reason)
    {
        if (selectedImageDirectory is null)
            return;
        string path = ResultFilePaths.ForDiagnostic(AppContext.BaseDirectory, selectedImageDirectory, lastIssue);
        string? writeError = await OcrDiagnostics.TryWriteAsync(path, RetryAbortDiagnosticPayload(
            RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, selectedImageDirectory),
            lastIssue,
            RetryDiagnosticMode,
            LocalDeviceName,
            taskId,
            startedAt,
            status,
            reason,
            cloudRequests,
            Math.Round((recognitionExcludedWait + recognitionStage.ExcludedWait).TotalSeconds, 3),
            Math.Round(recognitionWatch.Elapsed.TotalSeconds, 3),
            StageSecondsSnapshot(),
            LocalOcrStageStats(),
            WorkerTimingSnapshot()));
        statusLabel.Text = $"{statusLabel.Text}；{OcrDiagnostics.StatusSuffix(path, writeError)}";
    }

    private static void AddExtractedValues(
        IReadOnlyList<string> lines,
        IEnumerable<OcrRule> rules,
        int issue,
        IDictionary<string, string> values)
    {
        foreach (OcrRule rule in rules)
        {
            RuleExtractionResult result = RuleEngine.ExtractFinalResult(lines, issue, rule);
            if (result.Status == RuleExtractionStatus.Conflict)
                ResultValues.MarkConflict(values, rule.Id);
            else if (result.Status == RuleExtractionStatus.Success)
                ResultValues.AddTo(values, rule.Id, result.Value!);
        }
    }

    private async Task RecoverMacauCandidateValuesAsync(IReadOnlyList<RecognitionCandidate> candidates,
        int issue, ResultValues values, ResultEvidenceLedger ledger, HashSet<string> recognized)
    {
        // Keep retrying missing cards, but never merge separate 三怪肖肖 cards into one conflict.
        var pending = candidates.SelectMany(c => c.Rules.Where(rule =>
            !TaijiNineZodiacsRecovery.Supports(rule) && ShouldProcessCandidateRule(rule, values) && (c.LocalEvidence is null ||
            RuleEngine.ExtractFinalResult(c.LocalEvidence, issue, rule).Status == RuleExtractionStatus.Missing))
            .Select(rule => (Candidate: c, Rule: rule))).ToList();
        foreach (var (model, original) in new[] { (PaddleOcrModel.Medium, true),
            (PaddleOcrModel.Small, false), (PaddleOcrModel.Small, true) })
        {
            pending.RemoveAll(item => !ShouldProcessCandidateRule(item.Rule, values)
                || (model == PaddleOcrModel.Small && item.Rule.Id == "龙王东南"));
            if (pending.Count == 0) return;
            string Input(RecognitionCandidate c) => original ? c.SourcePath : c.OcrPath;
            var client = CreateLocalOcrClient();
            TrackLocalOcrClient("本地补读当前资料", client);
            await client.RecognizeBatchAsync(pending.Select(item => Input(item.Candidate))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), model: model, cancellationToken: ActiveToken);
            foreach (var (candidate, rule) in pending.ToArray())
            {
                ActiveToken.ThrowIfCancellationRequested();
                if (!ShouldProcessCandidateRule(rule, values)) continue;
                if (!client.LastEvidence.TryGetValue(Input(candidate), out var raw)) continue;
                var pinned = candidate.PinnedIdentity;
                if (pinned is null) continue;
                string view = $"local-recovery/{model}/{(original ? "original" : "crop")}";
                var evidence = raw.Bind(new(candidate.SourcePath, Input(candidate), pinned.SourceHash,
                    original ? pinned.SourceHash : pinned.InputHash, view));
                if (evidence.Items.Count > 0) recognized.Add(rule.Id);
                var result = RuleEngine.ExtractFinalResult(evidence, issue, rule);
                if (result.Status == RuleExtractionStatus.Missing) continue;
                if (result.Status == RuleExtractionStatus.Conflict) ledger.ObserveConflict(values, rule, evidence);
                else ledger.Observe(values, rule, result.Value!, evidence);
                pending.Remove((candidate, rule));
            }
        }
    }

    private async Task ApplyLocalSourceRetryAsync(
        IReadOnlyList<RecognitionCandidate> candidates,
        IReadOnlyList<OcrRule> rules,
        int issue,
        ResultValues values,
        ResultEvidenceLedger ledger,
        HashSet<string> recognizedRuleIds,
        PaddleLocalOcrClient client)
    {
        OcrRule[] pending = rules
            .Where(rule => !values.ContainsKey(rule.Id) && !ResultValues.IsConflict(values, rule.Id))
            .ToArray();
        if (pending.Length == 0)
            return;

        string[] sources = candidates
            .Where(candidate => !candidate.SourcePath.Equals(candidate.OcrPath, StringComparison.OrdinalIgnoreCase))
            .Where(candidate => candidate.Rules.Any(rule => pending.Any(item => item.Id == rule.Id)))
            .Select(candidate => candidate.SourcePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (sources.Length == 0)
            return;

        try
        {
            await client.RecognizeBatchAsync(
                sources,
                null,
                titleRatio: 1.0,
                detectionMaxSide: null,
                model: PaddleOcrModels.LocalPrimary,
                cancellationToken: ActiveToken);
        }
        catch (OcrException exception) when (PaddleLocalOcrClient.IsCudaUnavailable(exception))
        {
            throw;
        }
        catch (OcrException)
        {
            return;
        }

        var verifiedSources = await PrepareStatisticsEvidenceBatchAsync(sources
            .Select(source => BindPaddleEvidence(client, source, source, "local-primary/source"))
            .Where(e => e is not null).Cast<OcrEvidence>().ToArray(), pending, issue);
        foreach (string source in sources)
        {
            OcrEvidence? evidence = verifiedSources.FirstOrDefault(e => e.SourcePath == source);
            if (evidence is null)
                continue;
            OcrRule[] needed = pending
                .Where(rule => candidates.Any(candidate =>
                    candidate.SourcePath.Equals(source, StringComparison.OrdinalIgnoreCase)
                    && candidate.Rules.Any(item => item.Id == rule.Id)))
                .ToArray();
            if (needed.Length == 0)
                continue;
            if (evidence.Items.Any(item => !string.IsNullOrWhiteSpace(item.Text)))
                recognizedRuleIds.UnionWith(needed.Select(rule => rule.Id));
            AddExtractedEvidenceValues(evidence, needed, issue, values, ledger);
        }
    }

    // 补读进度分类：SummaryRowRecovery 会把「定位…/裁剪重读…」前缀拼在消息前面，所以必须先按
    // 消息本身的实际状态判断加载模型与缓存校验（仅准备动作），再回落到阶段说明；否则被前缀包着的
    // 加载/缓存消息会被当成推理进度，提前推进进度条与剩余时间（C5）。
    internal static (string Detail, bool Countable) ClassifyRecoveryProgress(string stage)
    {
        if (stage.Contains("加载", StringComparison.Ordinal))
            return ("加载模型", false);
        if (stage.Contains("缓存", StringComparison.Ordinal))
            return ("缓存校验", false);
        return (stage.Contains("裁剪重读", StringComparison.Ordinal) ? "裁剪重读"
            : stage.Contains("定位", StringComparison.Ordinal) ? "定位"
            : "识别", true);
    }

    // 补读估速工作量：整批进度 9/10 里含缓存命中，只有本次 RecognizeBatchAsync 真正处理的非缓存图片
    // （1/2）才是速度样本；加载模型、缓存校验等准备动作不是识别速度，一律不给样本（界面显示“无法估算”）。
    internal static (int Completed, int Total) RecoveryStageWorkload(LocalOcrProgress item, bool countable)
        => countable ? (item.BatchCompleted, item.BatchTotal) : (0, 0);

    // Shared summary sheets can drop a single author cell while other authors
    // stay readable. Recover the missing row from a strip cropped around that
    // author's own line; the strip never contains a neighbouring row's value.
    private async Task RecoverSummaryRowValuesAsync(
        IReadOnlyList<OcrRule> rules,
        ResultValues values,
        ResultEvidenceLedger evidenceLedger,
        IDictionary<string, string> missingReasons,
        IReadOnlyList<RecognitionCandidate> candidates,
        int issue,
        string recoveryInputFolder,
        CancellationToken cancellationToken,
        IDictionary<string, string>? discFailures = null)
    {
        if (selectedImageDirectory is null)
            return;
        var taijiRequests = candidates
            .SelectMany(candidate => rules
                .Where(rule => TaijiNineZodiacsRecovery.Supports(rule)
                    && candidate.Rules.Any(item => item.Id == rule.Id)
                    && !values.ContainsKey(rule.Id)
                    && !ResultValues.IsConflict(values, rule.Id))
                .Select(rule => (candidate.SourcePath, rule, candidate.PinnedIdentity, candidate.LocalEvidence)))
            .ToArray();
        if (taijiRequests.Length > 0)
        {
            var taijiClient = CreateLocalOcrClient();
            TrackLocalOcrClient("太极九肖：圆盘区域复读", taijiClient);
            var progress = new Progress<LocalOcrProgress>(item =>
                statusLabel.Text = $"太极九肖：圆盘区域复读 {item.Completed}/{item.Total}");
            try
            {
                foreach (var item in await TaijiNineZodiacsRecovery.ReadCandidatesAsync(taijiClient,
                    taijiRequests, issue, recoveryInputFolder, cancellationToken, progress,
                    (rule, reason) => (discFailures ?? missingReasons)[rule.Id] = reason))
                {
                    AddExtractedEvidenceValues(item.Evidence, [item.Rule], issue, values, evidenceLedger);
                    if (values.ContainsKey(item.Rule.Id)) missingReasons.Remove(item.Rule.Id);
                }
            }
            catch (OcrException exception) when (!PaddleLocalOcrClient.IsCudaUnavailable(exception)
                && exception.Code != "OCR_IMAGE_CHANGED")
            {
                // Keep the original missing result and allow the normal cloud fallback to continue.
            }
        }
        var ownedRequests = candidates.SelectMany(candidate => rules
                .Where(rule => RuiErTeamRecovery.Supports(rule)
                    && candidate.Rules.Any(item => item.Id == rule.Id))
                .Select(rule => (candidate.SourcePath, rule))).Distinct().ToArray();
        if (ownedRequests.Length > 0)
        {
            var ownedClient = CreateLocalOcrClient();
            TrackLocalOcrClient("蕊儿团队：本人区域复核", ownedClient);
            var progress = new Progress<LocalOcrProgress>(item =>
                statusLabel.Text = $"蕊儿团队：本人区域复核 {item.Completed}/{item.Total}");
            try
            {
                foreach (var item in await RuiErTeamRecovery.ReadAsync(ownedClient, ownedRequests,
                    recoveryInputFolder, cancellationToken, progress))
                {
                    AddExtractedEvidenceValues(item.Evidence, [item.Rule], issue, values, evidenceLedger);
                    if (values.ContainsKey(item.Rule.Id)) missingReasons.Remove(item.Rule.Id);
                }
            }
            catch (OcrException exception) when (!PaddleLocalOcrClient.IsCudaUnavailable(exception))
            {
                // A failed image remains eligible for normal cloud fallback; device failures stay fatal.
            }
        }
        // The generic full-width issue strip cannot establish authorship on a collage.
        OcrRule[] recoverable = rules
            .Where(rule => !TaijiNineZodiacsRecovery.Supports(rule))
            .Where(rule => !RuiErTeamRecovery.Supports(rule))
            .Where(rule => !values.ContainsKey(rule.Id)
                && rule.Type == "生肖"
                && rule.AllowIssueLessSummary)
            .ToArray();
        OcrRule[] issueRowRules = rules
            .Where(rule => !TaijiNineZodiacsRecovery.Supports(rule))
            .Where(rule => !RuiErTeamRecovery.Supports(rule))
            .Where(rule => !values.ContainsKey(rule.Id)
                && rule.Type is "生肖" or "单生肖"
                && !string.IsNullOrWhiteSpace(rule.Folder)
                && !rule.AllowIssueLessSummary)
            .ToArray();
        OcrRule[] issueRowNumberRules = rules
            .Where(rule => !TaijiNineZodiacsRecovery.Supports(rule))
            .Where(rule => !values.ContainsKey(rule.Id)
                && rule.Type.StartsWith("号码", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(rule.Folder))
            .ToArray();
        OcrRule[] tailTableRules = rules.Where(rule => !TaijiNineZodiacsRecovery.Supports(rule))
            .Where(rule => !values.ContainsKey(rule.Id)
            && SummaryRowRecovery.SupportsHeikeTailRecovery(rule)).ToArray();
        // 右侧小块补读同时充当「按作者名横带」的回落：简单爱这类海报式卡面把作者名
        // 印在角落、与期号表格错位，横带算不出行距会直接跳过。它本来就在这个集合里，
        // 横带阶段没取到值时，下面的右侧批次会按目标期号那一行再裁一次。
        OcrRule[] rightBlockRules = rules
            .Where(rule => !TaijiNineZodiacsRecovery.Supports(rule))
            .Where(rule => !values.ContainsKey(rule.Id)
                && rule.Type == "生肖"
                && SummaryRowRecovery.SupportsRightBlockRecovery(rule))
            .ToArray();
        if (recoverable.Length == 0 && issueRowRules.Length == 0
            && issueRowNumberRules.Length == 0 && rightBlockRules.Length == 0 && tailTableRules.Length == 0)
            return;

        var client = CreateLocalOcrClient();
        TrackLocalOcrClient("复抓补读（medium，定位+裁剪重读）", client);
        double titleRatio = PaddleLocalOcrClient.TitleRatioFor(selectedImageDirectory);
        int? detectionMaxSide = PaddleLocalOcrClient.DetectionMaxSideFor(selectedImageDirectory);
        int recoverStageToken = BeginRecognitionStage("复抓补读：准备");
        statusLabel.Text = "复抓补读：正在准备待补行…";
        var requests = new List<SummaryRowRecoveryRequest>();
        AddRequests(recoverable, SummaryRowRecoveryKind.Summary);
        AddRequests(issueRowRules, SummaryRowRecoveryKind.IssueZodiac);
        AddRequests(issueRowNumberRules, SummaryRowRecoveryKind.IssueNumbers);
        AddRequests(tailTableRules, SummaryRowRecoveryKind.HeikeTail);
        await ApplyBatchAsync("横带");

        // 横带补读之后仍然没有值的规则，再按目标期号那一行裁一次右侧小块。
        // AddRequests 会跳过已取到值或已判冲突的规则，所以不会重复补读。
        requests.Clear();
        AddRequests(rightBlockRules, SummaryRowRecoveryKind.RightBlock);
        await ApplyBatchAsync("右侧");

        void AddRequests(IEnumerable<OcrRule> selected, SummaryRowRecoveryKind kind)
        {
            foreach (OcrRule rule in selected)
            {
                if (values.ContainsKey(rule.Id) || ResultValues.IsConflict(values, rule.Id))
                    continue;
                var matching = candidates.Where(
                    item => item.Rules.Any(candidateRule => candidateRule.Id == rule.Id));
                // Every eligible tail card contributes independently, so differing complete values remain conflicts.
                foreach (var candidate in kind == SummaryRowRecoveryKind.HeikeTail
                    ? matching.DistinctBy(item => item.SourcePath, StringComparer.OrdinalIgnoreCase) : matching.Take(1))
                    if (File.Exists(candidate.SourcePath) && AllowsSummaryRowRecoveryCandidate(candidate.SourcePath, rule, kind))
                        requests.Add(new SummaryRowRecoveryRequest(candidate.SourcePath, rule, kind,
                            kind == SummaryRowRecoveryKind.HeikeTail ? candidate.PinnedIdentity.SourceHash : null));
            }
        }

        async Task ApplyBatchAsync(string label)
        {
            if (requests.Count == 0)
                return;
            // 补读进度由本机 OCR 自己的回调驱动：定位与裁剪重读分开报，裁剪阶段不伪造协议项。
            var batchProgress = new Progress<LocalOcrProgress>(item =>
            {
                (string detail, bool countable) = ClassifyRecoveryProgress(item.Stage);
                (int workCompleted, int workTotal) = RecoveryStageWorkload(item, countable);
                SetStageStatus(recoverStageToken, $"复抓补读：{label}·{detail} {item.Completed}/{item.Total} · {ShortPath(item.Path)}");
                ReportRecognitionStage(
                    recoverStageToken,
                    $"复抓补读：{label}·{detail}",
                    item.Completed,
                    item.Total,
                    workCompleted,
                    workTotal);
            });
            var recovered = await SummaryRowRecovery.TryRecoverBatchAsync(
                client, requests, rules, issue, titleRatio, detectionMaxSide, cancellationToken, batchProgress);
            int applied = 0;
            foreach (var request in requests)
            {
                cancellationToken.ThrowIfCancellationRequested();
                applied++;
                SetStageStatus(recoverStageToken, $"复抓补读：{label}·结果应用 {applied}/{requests.Count} · {ShortPath(request.ImagePath)}");
                ReportRecognitionStage(
                    recoverStageToken, $"复抓补读：{label}·结果应用", applied, requests.Count, applied, requests.Count);
                if (!recovered.TryGetValue(request, out SummaryRowRecoveryResult? result))
                    continue;
                try
                {
                    ApplySummaryRowRecoveryResult(request, result, recoveryInputFolder, values, evidenceLedger);
                    if (request.Kind == SummaryRowRecoveryKind.HeikeTail && ResultValues.IsConflict(values, request.Rule.Id))
                        missingReasons[request.Rule.Id] = "同一期识别到不同的有效值";
                    else
                        missingReasons.Remove(request.Rule.Id);
                }
                catch (OcrException exception) when (!PaddleLocalOcrClient.IsCudaUnavailable(exception))
                {
                    // A source changed after the batch finished; keep that rule missing.
                }
            }
        }
    }

    internal static void ApplySummaryRowRecoveryResult(SummaryRowRecoveryRequest request, SummaryRowRecoveryResult result,
        string inputFolder, ResultValues values, ResultEvidenceLedger evidenceLedger)
    {
        var evidence = result.CreateEvidence(request, inputFolder);
        if (result.Reading.Status == RuleExtractionStatus.Conflict)
            evidenceLedger.ObserveConflict(values, request.Rule, evidence);
        else if (result.Value is { } value)
            evidenceLedger.Observe(values, request.Rule, value, evidence);
    }

    internal static int DiscardUnpersistedRecoveryValues(string inputFolder, ResultValues values,
        ResultEvidenceLedger ledger, IDictionary<string, string> missingReasons)
    {
        // SaveAsync moves trusted inputs out of this task directory. Aborted successes must remain retryable.
        var unsaved = ledger.Records.Values.Where(record => record.Status == "success"
            && string.Equals(Path.GetDirectoryName(record.InputPath), inputFolder, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var record in unsaved)
        {
            values.Remove(record.RuleId);
            ledger.Remove(record.RuleId);
            missingReasons[record.RuleId] = "补读证据尚未保存，请重新复抓";
        }
        return unsaved.Length;
    }

    // 缺项补读入口的身份过滤：号码/期行补读只接受与规则同资料夹的候选图，
    // 判定与候选识别阶段完全一致（RuleEngine.MatchesRuleFolder：目录段精确相等，允许下级目录）。
    internal static bool AllowsSummaryRowRecoveryCandidate(
        string sourcePath,
        OcrRule rule,
        SummaryRowRecoveryKind kind)
        => kind == SummaryRowRecoveryKind.HeikeTail
            ? SummaryRowRecovery.SupportsHeikeTailRecovery(rule) && RuleCatalog.PathBelongsToGroup(sourcePath, "黑色六合彩")
            : kind is not (SummaryRowRecoveryKind.IssueZodiac or SummaryRowRecoveryKind.IssueNumbers)
            || RuleEngine.MatchesRuleFolder(sourcePath, rule);

    internal static void AddExtractedEvidenceValues(
        OcrEvidence evidence,
        IEnumerable<OcrRule> rules,
        int issue,
        ResultValues values,
        ResultEvidenceLedger ledger,
        bool manualRetry = false)
    {
        foreach (OcrRule rule in rules)
        {
            if (!ShouldProcessCandidateRule(rule, values))
                continue;
            RuleExtractionResult result = RuleEngine.ExtractFinalResult(evidence, issue, rule);
            if (result.Status == RuleExtractionStatus.Conflict)
                ledger.ObserveConflict(values, rule, evidence);
            else if (result.Status == RuleExtractionStatus.Success)
            {
                if (manualRetry)
                    ledger.ObserveAfterManualRetry(values, rule, result.Value!, evidence, issue);
                else
                    ledger.Observe(values, rule, result.Value!, evidence);
            }
        }
    }

    internal static bool ShouldProcessCandidateRule(
        OcrRule rule,
        IReadOnlyDictionary<string, string> acceptedValues) =>
        rule.Id != MacauTitleIndex.SingleCardRule ||
        (!acceptedValues.ContainsKey(rule.Id) && !ResultValues.IsConflict(acceptedValues, rule.Id));

    // “宝典”固定海报的单缺格补读：候选图已有本机读数，再用同一候选的另一视图
    //（云兜底或另一模型）做邻位佐证。规则统一，任何流程只要两路证据齐全都走这里。
    // 返回仍未补回时的真实原因，供缺失原因记录使用。
    internal static IReadOnlyDictionary<string, string> TryFillSingleMissingNumberCells(
        IReadOnlyList<OcrRule> rules,
        int issue,
        ResultValues values,
        ResultEvidenceLedger ledger,
        OcrEvidence? localEvidence,
        params OcrEvidence?[] extraViews)
    {
        var notes = new Dictionary<string, string>(StringComparer.Ordinal);
        OcrEvidence[] views = new[] { localEvidence }
            .Concat(extraViews ?? [])
            .Where(view => view is not null)
            .Select(view => view!)
            .ToArray();
        if (views.Length < 2)
            return notes;
        foreach (OcrRule rule in rules)
        {
            if (values.ContainsKey(rule.Id))
                continue;
            if (RuleEngine.TryFillSingleMissingNumberCell(views, issue, rule, out string? reason) is { } filled)
                ledger.Observe(values, rule, filled.Value, filled.Evidence);
            else if (reason is not null)
                notes[rule.Id] = reason;
        }
        return notes;
    }

    private static void ApplyGapFillNotes(
        IReadOnlyDictionary<string, string> notes,
        IDictionary<string, string> missingReasons)
    {
        foreach ((string ruleId, string note) in notes)
        {
            if (!missingReasons.TryGetValue(ruleId, out string? existing))
                continue;
            missingReasons[ruleId] = existing.Contains("补读", StringComparison.Ordinal)
                ? existing
                : existing + "；补读未成立：" + note;
        }
    }

    internal static OcrEvidenceIdentity PinCreatedCandidateView(
        OcrEvidenceIdentity sourceAtStart,
        string inputPath)
    {
        // sourceAtStart must itself be a source==input snapshot taken before the
        // crop/compact rendering begins.
        if (!Path.GetFullPath(sourceAtStart.SourcePath).Equals(
                Path.GetFullPath(sourceAtStart.InputPath), StringComparison.OrdinalIgnoreCase)
            || !sourceAtStart.SourceHash.Equals(sourceAtStart.InputHash, StringComparison.OrdinalIgnoreCase))
            throw new OcrException("候选来源起始身份无效，请重新识别。", "OCR_IMAGE_CHANGED");

        sourceAtStart.EnsureCurrent();
        string input = Path.GetFullPath(inputPath);
        string source = Path.GetFullPath(sourceAtStart.SourcePath);
        string inputHash;
        try
        {
            inputHash = input.Equals(source, StringComparison.OrdinalIgnoreCase)
                ? sourceAtStart.SourceHash
                : LocalOcrIdentity.Image(input);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new OcrException("无法固定候选裁剪身份，请重新识别。", "OCR_IMAGE_CHANGED");
        }

        // Check the source again after hashing the crop. This proves that the
        // source stayed on the same version throughout crop creation/finalization.
        sourceAtStart.EnsureCurrent();
        return new OcrEvidenceIdentity(
            source,
            input,
            sourceAtStart.SourceHash,
            inputHash,
            "candidate");
    }

    internal static OcrEvidenceIdentity RequirePinnedCandidateIdentity(
        OcrEvidenceIdentity pinned,
        string sourcePath,
        string inputPath,
        string viewId)
    {
        string source = Path.GetFullPath(sourcePath);
        string input = Path.GetFullPath(inputPath);
        if (!source.Equals(Path.GetFullPath(pinned.SourcePath), StringComparison.OrdinalIgnoreCase))
            throw new OcrException("候选来源与创建时不一致，请重新识别。", "OCR_IMAGE_CHANGED");

        string inputHash;
        if (input.Equals(Path.GetFullPath(pinned.InputPath), StringComparison.OrdinalIgnoreCase))
            inputHash = pinned.InputHash;
        else if (input.Equals(Path.GetFullPath(pinned.SourcePath), StringComparison.OrdinalIgnoreCase))
            inputHash = pinned.SourceHash;
        else
            throw new OcrException("候选识别视图与创建时不一致，请重新识别。", "OCR_IMAGE_CHANGED");

        var identity = new OcrEvidenceIdentity(
            source,
            input,
            pinned.SourceHash,
            inputHash,
            string.IsNullOrWhiteSpace(viewId) ? pinned.ViewId : viewId);
        identity.EnsureCurrent();
        return identity;
    }

    internal static bool IsEvidenceCurrent(OcrEvidence evidence)
    {
        try
        {
            OcrEvidenceIdentity current = OcrEvidenceIdentity.Capture(
                evidence.SourcePath, evidence.InputPath, evidence.ViewId);
            return current.SourceHash.Equals(evidence.SourceHash, StringComparison.OrdinalIgnoreCase)
                && current.InputHash.Equals(evidence.InputHash, StringComparison.OrdinalIgnoreCase);
        }
        catch (OcrException)
        {
            return false;
        }
    }

    internal static string CloudEvidenceKey(OcrEvidenceIdentity identity) =>
        string.Join("|", identity.SourcePath, identity.SourceHash, identity.InputPath, identity.InputHash, identity.ViewId);

    private static string CloudEvidenceKey(OcrEvidence evidence) =>
        string.Join("|", evidence.SourcePath, evidence.SourceHash, evidence.InputPath, evidence.InputHash, evidence.ViewId);

    internal static bool CanReuseRetryCloudEvidence(
        IReadOnlyDictionary<string, string> values,
        IReadOnlyList<OcrRule> rules,
        OcrEvidence evidence,
        int issue)
    {
        if (rules.Any(rule => ResultValues.IsConflict(values, rule.Id)))
            return false;
        try
        {
            if (!File.Exists(evidence.SourcePath) ||
                !LocalOcrIdentity.Image(evidence.SourcePath).Equals(evidence.SourceHash, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
        return rules.Any(rule =>
            RuleEngine.ExtractFinalResult(evidence, issue, rule).Status == RuleExtractionStatus.Success);
    }

    internal static IReadOnlyList<OcrRule> ExpandDeclaredEvidenceRules(
        IReadOnlyList<OcrRule> selectedRules,
        IReadOnlyList<OcrRule> allRules,
        IReadOnlyList<string>? declaredRuleIds)
    {
        if (declaredRuleIds is not { Count: > 0 })
            return selectedRules;
        string[] ids = declaredRuleIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var byId = allRules.ToDictionary(rule => rule.Id, StringComparer.Ordinal);
        // A malformed declaration must never broaden evidence to an approximate
        // set. Fall back to the already-selected rules instead.
        if (ids.Length == 0 || ids.Any(id => !byId.ContainsKey(id)))
            return selectedRules;
        return ids.Select(id => byId[id]).ToArray();
    }

    private static OcrRule[] RetryEvidenceRules(RecognitionCandidate candidate, IReadOnlyList<OcrRule> allRules)
    {
        if (candidate.DeclaredRuleIds is { Count: > 0 })
            return ExpandDeclaredEvidenceRules(
                candidate.Rules, allRules, candidate.DeclaredRuleIds).ToArray();

        HashSet<string> selectedIds = candidate.Rules.Select(rule => rule.Id).ToHashSet(StringComparer.Ordinal);
        HashSet<string> folders = candidate.Rules
            .Select(rule => rule.Folder)
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return allRules.Where(rule => selectedIds.Contains(rule.Id)
            || !string.IsNullOrWhiteSpace(rule.Folder) && folders.Contains(rule.Folder!)).ToArray();
    }

    // 群结果 TXT 里已经有值的行：说明这些条目已有结论（多半是你手工改的），
    // 复抓跳过它们、统计也不再算缺失。读不到 TXT 时返回空表，行为回退到"按结构状态复抓"。
    private IReadOnlyDictionary<string, string> RefreshConcludedValueLines(string groupOutputPath)
    {
        lastConcludedValueRuleIds = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(groupOutputPath))
            return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            Dictionary<string, string> concluded = GroupResultFormatter.ReadConcludedValueLines(
                File.ReadAllLines(groupOutputPath, Encoding.UTF8), lastRules);
            lastConcludedValueRuleIds.UnionWith(concluded.Keys);
            return concluded;
        }
        catch (IOException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private bool CanRetryMissing()
    {
        if (selectedImageDirectory is null || Decimal.ToInt32(issueInput.Value) != lastIssue)
            return false;
        // 抓取设置里关掉的群、关掉的条目不算“还要复抓”，按钮直接置灰。
        string groupName = RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, selectedImageDirectory);
        IReadOnlyList<OcrRule> rules = EffectiveRules(groupName, selectedImageDirectory, lastRules);
        return rules.Any(rule =>
            !lastValues.ContainsKey(rule.Id) && !lastConcludedValueRuleIds.Contains(rule.Id));
    }

    private bool CanManualDistribute() =>
        selectedImageDirectory is not null
        && File.Exists(ResultFilePaths.ForGroup(AppContext.BaseDirectory, selectedImageDirectory, Decimal.ToInt32(issueInput.Value)));

    private void LoadExistingGroupResult()
    {
        if (isBusy) return;
        if (selectedImageDirectory is null)
        {
            ClearRetryState();
            resultsBox.Clear();
            return;
        }

        string path = ResultFilePaths.ForGroup(
            AppContext.BaseDirectory, selectedImageDirectory, Decimal.ToInt32(issueInput.Value));
        try
        {
            if (!File.Exists(path))
            {
                resultsBox.Clear();
                retryMissingButton.Enabled = CanRetryMissing();
                return;
            }

            string[] lines = File.ReadAllLines(path, Encoding.UTF8)
                .Select(GroupResultFormatter.RemoveLegacySourceSuffix).ToArray();
            resultsBox.Text = string.Join(Environment.NewLine, lines);
            RestoreRetryState(lines);
        }
        catch (Exception exception) when (exception is IOException or OcrException or JsonException)
        {
            ClearRetryState();
            resultsBox.Clear();
        }
    }

    private void RestoreRetryState(IReadOnlyList<string> lines)
    {
        string? restoreGroupName = selectedImageDirectory is null
            ? null
            : RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, selectedImageDirectory);
        // 恢复旧结果也按抓取设置和封存状态过滤：关掉的、被封存目录的条目当它不存在，不提示缺失。
        // 这条路径不能抛异常打断恢复，所以只用 EffectiveRules，不用 EnabledRulesOrThrow。
        IReadOnlyList<OcrRule> rules = EffectiveRules(restoreGroupName, selectedImageDirectory,
            RuleCatalog.Load(selectedRulePath
            ?? throw new OcrException("请先选择要读取的子文件夹。")));
        lastRules = rules;
        lastMissingReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        lastTextRecognizedRuleIds = new HashSet<string>(StringComparer.Ordinal);
        lastConcludedValueRuleIds = new HashSet<string>(StringComparer.Ordinal);
        lastCloudOcrResults = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        lastIssue = Decimal.ToInt32(issueInput.Value);

        RecognitionStateLoad restored = selectedImageDirectory is null
            ? new(new ResultValues(StringComparer.Ordinal), new ResultEvidenceLedger())
            : RecognitionStateStore.Load(
                AppContext.BaseDirectory, selectedImageDirectory, lastIssue, rules);
        lastValues = restored.Values;
        lastEvidenceLedger = restored.Evidence;
        lastTextRecognizedRuleIds.UnionWith(lastValues.Keys);

        foreach (string line in lines)
        {
            OcrRule? rule = rules
                .OrderByDescending(candidate => candidate.OutputLabel.Length)
                .FirstOrDefault(candidate =>
                    line.EndsWith(candidate.OutputLabel + "（已分流）", StringComparison.Ordinal) ||
                    line.EndsWith(candidate.OutputLabel, StringComparison.Ordinal));
            if (rule is null)
                continue;

            string distributedSuffix = rule.OutputLabel + "（已分流）";
            string suffix = line.EndsWith(distributedSuffix, StringComparison.Ordinal)
                ? distributedSuffix
                : rule.OutputLabel;
            string value = line[..^suffix.Length].Trim();
            if (value.StartsWith("缺失", StringComparison.Ordinal))
            {
                if (!lastValues.ContainsKey(rule.Id))
                    lastMissingReasons[rule.Id] = MissingReasonFrom(value);
                continue;
            }

            if (lastValues.ContainsKey(rule.Id))
                continue; // Structured state, not the TXT text, is the trusted source.
            // TXT 里这一行已经是值（多半是你手工改的）：算你已处理，复抓不再动它。
            lastConcludedValueRuleIds.Add(rule.Id);
            lastMissingReasons[rule.Id] = RuleEngine.IsFormattedOutputValueValid(rule, value)
                ? "保存TXT仅用于展示，未找到有效来源状态"
                : "保存结果未通过当前规则校验";
        }

        retryMissingButton.Enabled = CanRetryMissing();
    }

    // 「一张候选都没选到」时的真实原因：图就在这个资料的文件夹里，只是版式/身份没对上，
    // 不能报成「未找到对应图片」——那句话只留给资料夹里确实没有图的情况。
    internal static string NoCandidateReasonFor(OcrRule rule, IReadOnlyList<string> imagePaths)
    {
        if (imagePaths.Count == 0)
            return RuleEngine.DescribeMissing(foundImage: false, recognizedText: false);
        // 没有 folder 的条目按规则自己的关键词找资料夹（与候选识别共用同一套目录判定）。
        string expectedFolder = rule.Folder ?? rule.Keyword;
        if (!imagePaths.Any(path => RuleEngine.MatchesFolder(path, expectedFolder)))
            return RuleEngine.DescribeMissing(foundImage: false, recognizedText: false);
        return string.IsNullOrWhiteSpace(rule.Folder)
            ? "资料夹里有图片，但没有一张符合这条资料的版式（身份、期号或行归属对不上）"
            : $"「{rule.Folder}」文件夹里有图片，但没有一张符合这条资料的版式（身份、期号或行归属对不上）";
    }

    private static string MissingReasonFrom(string value)
    {
        const string prefix = "缺失（";
        if (value.StartsWith(prefix, StringComparison.Ordinal))
        {
            int end = value.IndexOf('）', prefix.Length);
            if (end > prefix.Length)
                return value[prefix.Length..end];
        }

        return RuleEngine.DescribeMissing(foundImage: false, recognizedText: false);
    }

    private void ClearRetryState()
    {
        lastRules = [];
        lastValues = new ResultValues(StringComparer.Ordinal);
        lastMissingReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        lastTextRecognizedRuleIds = new HashSet<string>(StringComparer.Ordinal);
        lastCloudOcrResults = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        lastEvidenceLedger = new ResultEvidenceLedger();
        lastIssue = 0;
        retryMissingButton.Enabled = false;
        manualDistributeButton.Enabled = CanManualDistribute();
    }

    private async Task<IReadOnlyList<VisualTemplateMatch>> MatchMacauTitlesAsync(
        IReadOnlyList<VisualTemplateDefinition> templates, MacauTitleIndex index,
        IReadOnlyList<VisualTemplateMatch> visual, int issue, CancellationToken token)
    {
        var requested = templates.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var reader = CreateLocalOcrClient();
        TrackLocalOcrClient("本地资料标题", reader);
        var unresolved = new List<string>();
        var progress = new Progress<LocalOcrProgress>(p =>
        {
            if (!IsCurrentRun(token)) return;
            SetProgress(p.Completed, p.Total);
            statusLabel.Text = $"核对资料标题 {p.Completed}/{p.Total} · {p.Stage}";
        });
        async Task Read(IReadOnlyList<string> paths, double ratio)
        {
            await reader.RecognizeBatchAsync(paths, progress, titleRatio: ratio,
                model: PaddleOcrModel.Medium, cancellationToken: token);
            foreach (var error in reader.LastImageErrors) RecordUnreadImage(error.Key, error.Value);
            await Task.Run(() =>
            {
                foreach (var evidence in reader.LastEvidence.Values)
                {
                    token.ThrowIfCancellationRequested();
                    TryRunForSingleImage(() =>
                    {
                        using var image = Image.FromFile(evidence.SourcePath);
                        if (!index.Read(evidence, image.Width, issue) && ratio < 1) unresolved.Add(evidence.SourcePath);
                    }, out _);
                }
            }, token);
        }
        await Read(imagePaths, .4);
        var matches = index.Combine(visual);
        if (unresolved.Count > 0 && templates.Any(t => !matches.Any(m => m.Template.Id == t.Id)))
        {
            await Read(unresolved, 1);
            matches = index.Combine(visual);
        }
        return matches.Where(m => requested.ContainsKey(m.Template.Id))
            .Select(m => m with { Template = requested[m.Template.Id] }).ToArray();
    }

    private async Task<CandidateSelection> SelectCandidatesAsync(
        IReadOnlyList<OcrRule> rules,
        int issue,
        bool allowTemplateSubset,
        IReadOnlySet<string> completeRuleIds,
        IReadOnlySet<string>? localLimitedRuleIds = null,
        IReadOnlyList<string>? localImagePathsOverride = null)
    {
        var templateCandidates = new List<RecognitionCandidate>();
        string? templateCropFolder = null;
        CancellationToken cancellationToken = ActiveToken;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool useMacauTitles = selectedImageDirectory is not null && RuleCatalog.IsGroupFolder(selectedImageDirectory, "新澳六合彩资料");
            if (selectedImageDirectory is not null && VisualTemplateMatcher.Supports(selectedImageDirectory))
            {
                string templatePath = VisualTemplateMatcher.ConfigPath(
                    AppContext.BaseDirectory, selectedImageDirectory);
                if (File.Exists(templatePath) || useMacauTitles)
                {
                    try
                    {
                        VisualTemplateSet catalog = VisualTemplateMatcher.Load(templatePath);
                        var ruleMap = rules.ToDictionary(rule => rule.Id, StringComparer.Ordinal);
                        string[] configuredIds = catalog.Templates.SelectMany(item => item.RuleIds).ToArray();
                        HashSet<string> configuredRuleIds = configuredIds.ToHashSet(StringComparer.Ordinal);
                        var identityMap = useMacauTitles && selectedRulePath is not null
                            ? RuleCatalog.Load(selectedRulePath).ToDictionary(rule => rule.Id, StringComparer.Ordinal) : ruleMap;
                        if (configuredIds.Distinct(StringComparer.Ordinal).Count() != configuredIds.Length ||
                            !(useMacauTitles ? configuredRuleIds.SetEquals(identityMap.Keys) : configuredRuleIds.SetEquals(completeRuleIds)))
                            throw new OcrException($"{catalog.Folder}标题模板与规则不一致。");

                        IReadOnlyList<VisualTemplateDefinition> templates = allowTemplateSubset || useMacauTitles
                            ? VisualTemplateMatcher.SelectForRules(
                                catalog.Templates,
                                ruleMap.Keys.ToHashSet(StringComparer.Ordinal))
                            : catalog.Templates;
                        if ((!allowTemplateSubset && !useMacauTitles && !configuredRuleIds.SetEquals(ruleMap.Keys)) ||
                            templates.Count == 0)
                            throw new OcrException($"{catalog.Folder}标题模板与规则不一致。");

                        IReadOnlyList<VisualTemplateDefinition> matchingTemplates =
                            useMacauTitles ? catalog.Templates : templates;
                        var watch = Stopwatch.StartNew();
                        var progress = new Progress<VisualTemplateProgress>(item =>
                        {
                            if (!IsCurrentRun(cancellationToken))
                                return;
                            SetProgress(item.Completed, item.Total);
                            int percent = item.Total == 0 ? 0 : item.Completed * 100 / item.Total;
                            statusLabel.Text = $"标题模板：{item.Completed}/{item.Total}（{percent}%） · 当前：{ShortPath(item.Path)} · 已用 {FormatDuration(watch.Elapsed)}";
                        });
                        IReadOnlyList<VisualTemplateMatch> matches = await Task.Run(() =>
                            VisualTemplateMatcher.Match(imagePaths, matchingTemplates, catalog.MaxDistance, progress, ocrDevice, cancellationToken,
                                    batchGpuRegions: useMacauTitles, useBackups: useMacauTitles)
                                .Where(match => match.Template.RuleIds.Any(ruleMap.ContainsKey))
                                .Select(match => match with
                                {
                                    Template = match.Template with
                                    {
                                        RuleIds = match.Template.RuleIds.Where(ruleMap.ContainsKey).ToArray()
                                    }
                                })
                                .ToArray(), cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        var requestedRuleIds = ruleMap.Keys.ToHashSet(StringComparer.Ordinal);
                        bool hasCompleteTemplateMatches = VisualTemplateMatcher.HasUsableMatches(matches, templates, requestedRuleIds);
                        if (useMacauTitles && !hasCompleteTemplateMatches)
                        {
                            matches = await MatchMacauTitlesAsync(templates, new MacauTitleIndex(catalog.Templates, identityMap),
                                matches, issue, cancellationToken);
                            hasCompleteTemplateMatches = VisualTemplateMatcher.HasUsableMatches(matches, templates, requestedRuleIds);
                        }
                        if (useMacauTitles && matches.Count == 0)
                            return new CandidateSelection([], null, MacauTitleIndex.SelectionName, MacauTitleIndex.MissingReason);

                        if (hasCompleteTemplateMatches || ((allowTemplateSubset || useMacauTitles) && matches.Count > 0))
                        {
                            templateCropFolder = Path.Combine(
                                Path.GetTempPath(), "OcrLineTool", "visual-templates-" + Guid.NewGuid().ToString("N"));
                            // 后台只收集单图失败原因，回到 UI 线程后再落状态，避免后台写控件。
                            var failedTemplateImages = new List<(string Path, string Error)>();
                            IReadOnlyList<VisualTemplateMatch> createdMatches = [];
                            await Task.Run(() =>
                            {
                                var created = new List<RecognitionCandidate>(matches.Count);
                                var usable = new List<VisualTemplateMatch>(matches.Count);
                                int index = 0;
                                foreach (VisualTemplateMatch match in matches)
                                {
                                    cancellationToken.ThrowIfCancellationRequested();
                                    // 单张图片自己的读取/身份失败只丢这一条模板候选：其余图片继续，
                                    // 取消、GPU、模型与协议错误仍向上抛出。
                                    string ocrPath = match.SourcePath;
                                    RecognitionCandidate? candidate = null;
                                    if (!TryRunForSingleImage(() =>
                                        {
                                            TemplateCandidateCheckpoint?.Invoke(match.SourcePath);
                                            OcrEvidenceIdentity sourceAtStart = OcrEvidenceIdentity.Capture(
                                                match.SourcePath, match.SourcePath, "candidate-source");
                                            string cropPath = Path.Combine(templateCropFolder, $"{index++:D2}.png");
                                            ocrPath = cropPath;
                                            try
                                            {
                                                VisualTemplateMatcher.CreateCrop(match, cropPath,
                                                    includeRemainingRows: match.Template.RuleIds.Any(id =>
                                                        ruleMap[id].StrictIssueBlock && !ruleMap[id].AllowNearbyValue),
                                                    scale: match.Template.RuleIds.Contains("翩翩公子尾") ? 2 : 1,
                                                    cancellationToken: cancellationToken);
                                            }
                                            catch (Exception exception) when (exception is ArgumentException or IOException or ExternalException)
                                            {
                                                ocrPath = match.SourcePath;
                                            }
                                            OcrEvidenceIdentity creationIdentity = PinCreatedCandidateView(
                                                sourceAtStart, ocrPath);
                                            string[] declaredRuleIds = catalog.Templates
                                                .Single(template => template.Id.Equals(match.Template.Id, StringComparison.Ordinal))
                                                .RuleIds;
                                            candidate = new RecognitionCandidate(
                                                match.SourcePath,
                                                ocrPath,
                                                match.Template.RuleIds.Select(id => ruleMap[id]).ToArray(),
                                                true,
                                                match.Distance < 0 ? "完整资料标题" : match.UsedBackup ? "备用标题模板" : "标题模板",
                                                match.Distance < 0 ? null : match.Distance,
                                                CreationIdentity: creationIdentity,
                                                DeclaredRuleIds: declaredRuleIds);
                                        }, out string? matchError))
                                    {
                                        RemoveFailedCandidateView(match.SourcePath, ocrPath);
                                        failedTemplateImages.Add((match.SourcePath, matchError!));
                                        continue;
                                    }
                                    usable.Add(match);
                                    created.Add(candidate!);
                                }
                                templateCandidates = created;
                                createdMatches = usable;
                            }, cancellationToken);
                            cancellationToken.ThrowIfCancellationRequested();

                            foreach ((string failedPath, string failure) in failedTemplateImages)
                                RecordUnreadImage(failedPath, failure);
                            // 覆盖情况必须按实际创建成功的候选重算，不能沿用丢弃坏图之前的判断。
                            hasCompleteTemplateMatches = VisualTemplateMatcher.HasUsableMatches(
                                createdMatches, templates, ruleMap.Keys.ToHashSet(StringComparer.Ordinal));
                            if (useMacauTitles)
                                return new CandidateSelection(templateCandidates, templateCropFolder,
                                    MacauTitleIndex.SelectionName, MacauTitleIndex.MissingReason);
                            if (hasCompleteTemplateMatches)
                                return new CandidateSelection(templateCandidates, templateCropFolder, "标题模板");

                            if (!allowTemplateSubset)
                            {
                                // 高级会员首轮：完整匹配门槛未达标时仍旧整体回退本地 OCR，
                                // 不能因为个别坏图改成部分回退。
                                statusLabel.Text =
                                    $"标题模板完整匹配不足（可用候选 {templateCandidates.Count}/{templates.Count}），正在回退本地 OCR……";
                                templateCandidates = [];
                            }
                            else
                            {
                                HashSet<string> matchedRuleIds = templateCandidates
                                    .SelectMany(candidate => candidate.Rules)
                                    .Select(rule => rule.Id)
                                    .ToHashSet(StringComparer.Ordinal);
                                rules = rules.Where(rule => !matchedRuleIds.Contains(rule.Id)).ToArray();
                                if (rules.Count == 0)
                                    return new CandidateSelection(templateCandidates, templateCropFolder, "标题模板");
                            }
                        }
                        else
                        {
                            statusLabel.Text = $"标题模板未命中可用图片（{matches.Count}/{templates.Count}），正在回退本地 OCR……";
                        }
                    }
                    catch (OcrException exception)
                    {
                        if (useMacauTitles || PaddleLocalOcrClient.IsCudaUnavailable(exception))
                            throw;
                        statusLabel.Text = $"标题模板不可用（{exception.Message}），正在回退本地 OCR……";
                    }
                }
            }

            var localWatch = Stopwatch.StartNew();
            var localProgress = new Progress<LocalOcrProgress>(item =>
            {
                if (!IsCurrentRun(cancellationToken))
                    return;
                if (string.IsNullOrEmpty(item.Path))
                {
                    SetIndeterminateProgress();
                    statusLabel.Text = $"{item.Stage} 已用 {FormatDuration(localWatch.Elapsed)}";
                    return;
                }

                SetProgress(item.Completed, item.Total);
                int percent = item.Total == 0 ? 0 : item.Completed * 100 / item.Total;
                TimeSpan remaining = item.Completed == 0
                    ? TimeSpan.Zero
                    : TimeSpan.FromSeconds(localWatch.Elapsed.TotalSeconds / item.Completed * (item.Total - item.Completed));
                statusLabel.Text = $"本地 OCR：{item.Completed}/{item.Total}（{percent}%） · 当前：{ShortPath(item.Path)} · 已用 {FormatDuration(localWatch.Elapsed)} · 预计剩余 {FormatDuration(remaining)}";
            });
            // 模板匹配仍用完整 imagePaths（避免模板漏图），只有本机候选识别
            // 在复抓按资料身份缩小范围时改用缩小后的列表。
            IReadOnlyList<string> localImagePaths = localImagePathsOverride ?? imagePaths;
            HashSet<string> limitedImagePaths = localLimitedRuleIds is null
                ? []
                : imagePaths.Take(60).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (localLimitedRuleIds is not null && rules.All(rule => localLimitedRuleIds.Contains(rule.Id)))
                localImagePaths = imagePaths.Take(60).ToArray();

            var localClient = CreateLocalOcrClient();
            TrackLocalOcrClient("候选筛选（small）", localClient);
            IReadOnlyDictionary<string, IReadOnlyList<string>> localResults =
                await localClient.RecognizeBatchAsync(
                    localImagePaths,
                    localProgress,
                    LocalRetryTitleRatio(localLimitedRuleIds),
                    PaddleLocalOcrClient.DetectionMaxSideFor(selectedImageDirectory!), cancellationToken: ActiveToken);
            foreach ((string failedPath, string error) in localClient.LastImageErrors)
                RecordUnreadImage(failedPath, error);
            localResults = CandidateTextMap(
                localResults, localClient.LastImageErrors, localClient.LastInvalidImagePaths);
            await Task.Yield();
            var localCandidates = new List<RecognitionCandidate>();
            IReadOnlyList<OcrRule> completeIdentityRules = selectedRulePath is null
                ? rules
                : EffectiveRules(
                    RuleCatalog.GroupNameForFolder(AppContext.BaseDirectory, selectedImageDirectory!),
                    selectedImageDirectory,
                    RuleCatalog.Load(selectedRulePath));
            bool isYanran = RuleCatalog.IsGroupFolder(selectedImageDirectory!, "嫣然心水");
            if (isYanran)
            {
                IReadOnlyList<LocalCandidatePlan> plans = LocalCandidatePlanner.Build(
                    imagePaths, localResults, rules, issue, completeIdentityRules);
                var reviewClient = CreateLocalOcrClient();
                TrackLocalOcrClient("选图复核（medium）", reviewClient);
                IReadOnlyList<LocalCandidatePlan> reviewedPlans = [];
                try
                {
                    reviewedPlans = await LocalCandidatePlanner.ReviewRowCandidatesAsync(
                        localImagePaths.Where(localResults.ContainsKey).ToArray(), plans, rules,
                        completeIdentityRules, issue, reviewClient, cancellationToken,
                        new PrefixedProgress(localProgress, "选图复核·"));
                }
                catch (OcrException exception) when (!PaddleLocalOcrClient.IsCudaUnavailable(exception))
                {
                    statusLabel.Text = "选图复核未完成：" + exception.Message;
                }
                foreach ((string failedPath, string error) in reviewClient.LastImageErrors)
                    RecordUnreadImage(failedPath, error);
                foreach (LocalCandidatePlan plan in plans.Concat(reviewedPlans))
                {
                    bool reviewed = reviewedPlans.Contains(plan);
                    // 单张图片自己的读取/身份失败只丢这一条候选：其余图片继续，
                    // 取消、GPU、模型与协议错误仍向上抛出。
                    string ocrPath = plan.Path;
                    OcrEvidenceIdentity? creationIdentity = null;
                    if (!TryRunForSingleImage(() =>
                        {
                            OcrEvidenceIdentity sourceAtStart = OcrEvidenceIdentity.Capture(
                                plan.Path, plan.Path, "candidate-source");
                            ocrPath = PrepareLocalCloudImage(
                                selectedImageDirectory!, plan.Path, plan.Rules, ref templateCropFolder);
                            creationIdentity = PinCreatedCandidateView(sourceAtStart, ocrPath);
                        }, out string? planError))
                    {
                        RemoveFailedCandidateView(plan.Path, ocrPath);
                        RecordUnreadImage(plan.Path, planError!);
                        continue;
                    }
                    localCandidates.Add(new RecognitionCandidate(
                        plan.Path,
                        ocrPath,
                        plan.Rules,
                        plan.IsPrimary,
                        (reviewed ? "中模型选图复核" : plan.IsPrimary ? "本地OCR首选" : "本地OCR备选") + (ocrPath == plan.Path ? "" : "（杰少密集表横向压缩整图）"),
                        null,
                        reviewed ? reviewClient.LastEvidence[plan.Path].Lines
                            : localResults.TryGetValue(plan.Path, out IReadOnlyList<string>? planLines) ? planLines : [],
                        BindPaddleEvidence(reviewed ? reviewClient : localClient, plan.Path, plan.Path,
                            reviewed ? "candidate-medium" : "candidate-small"),
                        creationIdentity));
                }
                return new CandidateSelection(templateCandidates.Concat(localCandidates).ToArray(), templateCropFolder, "本地OCR");
            }

            IReadOnlyDictionary<string, int> folderImageCounts = RuleEngine.CountImagesPerFolder(imagePaths);
            foreach (string path in localImagePaths)
            {
                if (!localResults.TryGetValue(path, out IReadOnlyList<string>? lines))
                    continue;
                IReadOnlyList<OcrRule> matched = RuleEngine.FindMatches(path, lines, rules, completeIdentityRules, folderImageCounts, issue);
                if (localLimitedRuleIds is not null && limitedImagePaths.Count > 0 &&
                    !limitedImagePaths.Contains(path))
                {
                    matched = matched
                        .Where(rule => !localLimitedRuleIds.Contains(rule.Id))
                        .ToArray();
                }
                if (matched.Count > 0)
                {
                    RecognitionCandidate? candidate = null;
                    if (TryRunForSingleImage(() => candidate = new RecognitionCandidate(
                            path, path, matched, true, "本地OCR", null, lines,
                            BindPaddleEvidence(localClient, path, path, "candidate-small")),
                        out string? candidateError))
                    {
                        localCandidates.Add(candidate!);
                    }
                    else
                    {
                        RecordUnreadImage(path, candidateError!);
                    }
                }
            }
            return new CandidateSelection(templateCandidates.Concat(localCandidates).ToArray(), templateCropFolder, "本地OCR");
        }
        catch
        {
            if (templateCropFolder is not null)
                try { Directory.Delete(templateCropFolder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    // 候选文字映射：每个单图错误都记录（缺失原因要用），但只有身份仍有效的普通
    // OCR 失败才保留空文字候选交给云兜底；已被删除/占用/无权/识别期间已变化的路径
    // 不得进入候选输入，否则后续身份读取会再次读盘失败并中断整轮。
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> CandidateTextMap(
        IReadOnlyDictionary<string, IReadOnlyList<string>> localResults,
        IReadOnlyDictionary<string, string> imageErrors,
        IReadOnlyCollection<string> invalidImagePaths)
    {
        var map = new Dictionary<string, IReadOnlyList<string>>(localResults, StringComparer.OrdinalIgnoreCase);
        HashSet<string> unusable = invalidImagePaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string unusablePath in unusable)
            map.Remove(unusablePath);
        foreach (string failedPath in imageErrors.Keys)
        {
            if (!unusable.Contains(failedPath))
                map[failedPath] = [];
        }
        return map;
    }

    // 测试专用检查点：模板候选创建前按源图路径触发，生产运行时为 null，不产生行为差异。
    // 用来确定性地复现「匹配完成之后、身份捕获之前」图片被删除/锁定/改变，以及取消/GPU 故障注入。
    internal static Action<string>? TemplateCandidateCheckpoint { get; set; }

    // 逐图保护：单张图片自身的读取/身份失败只丢这一张，其余异常（取消、GPU、
    // 模型、协议）继续上抛。
    internal static bool TryRunForSingleImage(Action action, out string? error)
    {
        try
        {
            action();
            error = null;
            return true;
        }
        catch (Exception exception) when (PaddleLocalOcrClient.IsSingleImageFailure(exception))
        {
            error = PaddleLocalOcrClient.MessageForSingleImageFailure(exception);
            return false;
        }
    }

    // 失败图自己创建的临时识别视图不留给后续候选使用。
    private static void RemoveFailedCandidateView(string sourcePath, string viewPath)
    {
        if (viewPath.Equals(sourcePath, StringComparison.OrdinalIgnoreCase))
            return;
        try { File.Delete(viewPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void RecordUnreadImage(string path, string error)
    {
        lastLocalImageReadErrors[path] = error;
        statusLabel.Text = $"本地 OCR 单图失败：{ShortPath(path)}；{error}";
    }

    internal static IReadOnlyList<OcrRule> RulesForAlreadyRequestedCloudFallback(
        IReadOnlyList<OcrRule> candidateRules,
        IReadOnlyDictionary<string, string> acceptedValues) =>
        candidateRules.Any(rule => !acceptedValues.ContainsKey(rule.Id))
            ? candidateRules
            : Array.Empty<OcrRule>();

    private async Task<IReadOnlyList<OcrEvidence>> PrepareStatisticsEvidenceBatchAsync(
        IReadOnlyList<OcrEvidence> evidence, IReadOnlyList<OcrRule> rules, int issue)
    {
        if (!evidence.Any(e => rules.Any(r => RuleEngine.NeedsStatisticsVerification(e, issue, r))))
            return evidence;
        var client = CreateLocalOcrClient();
        TrackLocalOcrClient("统计表独立核对（small）", client);
        statusLabel.Text = "正在独立核对统计表的生肖和次数……";
        return await StatisticsVerification.VerifyBatchAsync(evidence, rules, issue, client, ActiveToken);
    }

    private async Task<OcrEvidence> PrepareStatisticsEvidenceAsync(OcrEvidence evidence, IReadOnlyList<OcrRule> rules, int issue) =>
        (await PrepareStatisticsEvidenceBatchAsync([evidence], rules, issue))[0];

    private static OcrEvidence? BindPaddleEvidence(
        PaddleLocalOcrClient client,
        RecognitionCandidate candidate,
        string stage)
    {
        if (!client.LastEvidence.TryGetValue(candidate.OcrPath, out OcrEvidence? evidence))
            return null;
        OcrEvidenceIdentity identity = RequirePinnedCandidateIdentity(
            candidate.PinnedIdentity,
            candidate.SourcePath,
            candidate.OcrPath,
            stage + "/" + candidate.SelectionMode);
        return evidence.Bind(identity);
    }

    private static OcrEvidence? BindPaddleEvidence(
        PaddleLocalOcrClient client,
        string sourcePath,
        string inputPath,
        string stage)
    {
        if (!client.LastEvidence.TryGetValue(inputPath, out OcrEvidence? evidence))
            return null;
        OcrEvidenceIdentity identity = OcrEvidenceIdentity.Capture(sourcePath, inputPath, stage);
        return evidence.Bind(identity);
    }

    private static bool IsCompactJieshaoTable(string groupDirectory, IReadOnlyList<OcrRule> rules) =>
        RuleCatalog.IsGroupFolder(groupDirectory, "嫣然心水") &&
        rules.Any(rule => rule.Folder == "杰少" && (rule.Id, rule.Type) is
            ("杰少杀一肖", "生肖") or ("杰少杀一尾", "尾") or ("杰少禁一尾", "尾"));

    private static string RetryPrimaryImage(
        string groupDirectory,
        string sourcePath,
        string ocrPath,
        IReadOnlyList<OcrRule> rules) =>
        IsCompactJieshaoTable(groupDirectory, rules)
        || RuleCatalog.IsGroupFolder(groupDirectory, "新澳六合彩资料")
            && rules.Any(rule => rule.Id is "水哥肖" or "九宫格肖肖")
            ? ocrPath
            : sourcePath;

    private static bool CanReuseRetryCloudLines(
        string groupDirectory, IReadOnlyList<OcrRule> rules, IReadOnlyList<string> lines, int issue) =>
        lines.Any(line => !string.IsNullOrWhiteSpace(line)) &&
        rules.All(rule =>
            RuleEngine.ExtractFinalResult(lines, issue, rule).Status == RuleExtractionStatus.Success);

    private void LogMissingDetails(
        string operation,
        string groupName,
        int issue,
        IReadOnlyList<OcrRule> rules,
        IReadOnlyDictionary<string, string> values,
        IReadOnlyList<RecognitionCandidate> candidates,
        IReadOnlyDictionary<string, string>? missingReasons = null)
    {
        var logEntries = new List<(string Label, string? ImageName, string Reason)>();
        foreach (OcrRule rule in rules.Where(rule => !values.ContainsKey(rule.Id)))
        {
            RecognitionCandidate? candidate = candidates.FirstOrDefault(item =>
                item.Rules.Any(candidateRule => candidateRule.Id == rule.Id));
            IReadOnlyList<string> lines = candidate is null
                ? []
                : lastCloudOcrResults.TryGetValue(candidate.SourcePath, out IReadOnlyList<string>? cloudLines)
                    ? cloudLines
                    : candidate.LocalLines ?? [];
            string reason = missingReasons is not null && missingReasons.TryGetValue(rule.Id, out string? recorded)
                ? recorded
                : candidate is null
                    ? NoCandidateReasonFor(rule, imagePaths)
                    : RuleEngine.DescribeExtractionFailure(lines, issue, rule);
            string file = candidate is null ? "-" : Path.GetFileName(candidate.SourcePath);
            OperationLog.Append(
                AppContext.BaseDirectory,
                $"{operation}缺失：{rule.OutputLabel}；图片={file}；原因={reason}",
                groupName,
                issue);
            logEntries.Add((
                rule.OutputLabel,
                candidate is null || reason.Contains("未找到对应图片", StringComparison.Ordinal) ? null : file,
                reason));
        }
        // 当天失败日志：一个群一份，按期号分段；本次跑的那个群/期被刷新。
        FailureLog.WriteGroup(
            AppContext.BaseDirectory,
            CredentialSchedule.TodayInBeijing(),
            groupName,
            issue,
            DateTime.Now,
            logEntries);
    }

    private static string PrepareLocalCloudImage(
        string groupDirectory, string sourcePath, IReadOnlyList<OcrRule> rules, ref string? temporaryFolder)
    {
        if (!IsCompactJieshaoTable(groupDirectory, rules))
            return sourcePath;

        try
        {
            // Keep every row, but avoid the column layout seen in the saved cloud response.
            using var source = Image.FromFile(sourcePath);
            using var compact = new Bitmap(Math.Max(1, (int)(source.Width * 0.75)), source.Height);
            using (var graphics = Graphics.FromImage(compact))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(source, new Rectangle(0, 0, compact.Width, compact.Height));
            }
            temporaryFolder ??= Path.Combine(Path.GetTempPath(), "OcrLineTool", "jieshao-cloud-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporaryFolder);
            string destination = Path.Combine(temporaryFolder, Guid.NewGuid().ToString("N") + ".png");
            compact.Save(destination, System.Drawing.Imaging.ImageFormat.Png);
            return destination;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or ExternalException)
        {
            return sourcePath;
        }
    }

    private IReadOnlySet<string> LimitedLocalRetryRuleIds(IReadOnlyList<OcrRule> missingRules)
    {
        if (selectedImageDirectory is null ||
            !RuleCatalog.IsGroupFolder(selectedImageDirectory, "新澳六合彩资料"))
            return new HashSet<string>(StringComparer.Ordinal);

        return missingRules
            .Where(rule => rule.Id is "王者肖肖" or "九宫格肖肖")
            .Select(rule => rule.Id)
            .ToHashSet(StringComparer.Ordinal);
    }

    private double LocalRetryTitleRatio(IReadOnlySet<string>? localLimitedRuleIds)
    {
        if (localLimitedRuleIds is not null &&
            (localLimitedRuleIds.Contains("王者肖肖") || localLimitedRuleIds.Contains("九宫格肖肖")) &&
            selectedImageDirectory is not null &&
            RuleCatalog.IsGroupFolder(selectedImageDirectory, "新澳六合彩资料"))
            return 1.0;

        return PaddleLocalOcrClient.TitleRatioFor(selectedImageDirectory!, localLimitedRuleIds);
    }

    private sealed record RecognitionCandidate(
        string SourcePath,
        string OcrPath,
        IReadOnlyList<OcrRule> Rules,
        bool IsPrimary,
        string SelectionMode,
        int? TemplateDistance,
        IReadOnlyList<string>? LocalLines = null,
        OcrEvidence? LocalEvidence = null,
        OcrEvidenceIdentity? CreationIdentity = null,
        IReadOnlyList<string>? DeclaredRuleIds = null)
    {
        internal OcrEvidenceIdentity PinnedIdentity { get; } =
            CreationIdentity ?? OcrEvidenceIdentity.Capture(SourcePath, OcrPath, "candidate");
    }

    private sealed record CandidateSelection(
        IReadOnlyList<RecognitionCandidate> Candidates,
        string? TemporaryCropFolder,
        string DisplayName,
        // 模板挂起（未命中/部分命中）时给「没有任何候选」的规则准备的缺失原因，
        // 避免把「图在目录里但版式没对上」报成「未找到对应图片」。
        string? NoCandidateReason = null);

    private void SetBusy(bool busy)
    {
        isBusy = busy;
        if (busy)
        {
            // 先取消再释放：上一轮任务可能仍在飞（例如自动本地 OCR 的 fire-and-forget），
            // 直接 Dispose 会让它的 token 注册/等待抛 ObjectDisposedException。
            CancellationTokenSource? previous = activeCancellation;
            activeCancellation = new CancellationTokenSource();
            if (previous is not null)
            {
                // 取消回调自身抛异常时会包成 AggregateException；只吞这一种，其它照旧上抛。
                try { previous.Cancel(); }
                catch (ObjectDisposedException exception) { LogUnexpected(exception, "取消上一轮任务"); }
                catch (AggregateException exception)
                {
                    foreach (Exception inner in exception.Flatten().InnerExceptions)
                        LogUnexpected(inner, "取消上一轮任务");
                }
                previous.Dispose();
            }
        }
        folderList.Enabled = !busy;
        recognizeButton.Enabled = !busy && imagePaths.Length > 0 && selectedRulePath is not null && File.Exists(selectedRulePath);
        localPrimaryButton.Enabled = !busy && imagePaths.Length > 0 && selectedRulePath is not null && File.Exists(selectedRulePath);
        issueInput.Enabled = !busy;
        credentialSelector.Enabled = !busy;
        retryMissingButton.Enabled = !busy && CanRetryMissing();
        manualDistributeButton.Enabled = !busy && CanManualDistribute();
        batchDistributeButton.Enabled = !busy;
        clearResultsButton.Enabled = !busy;
        missingSummaryButton.Enabled = !busy;
        settingsButton.Enabled = !busy;
        UseWaitCursor = busy;
        if (!busy)
        {
            continueButton.Enabled = false;
            continueButton.Visible = false;
            cloudResume = null;
            activeCancellation?.Dispose();
            activeCancellation = null;
            if (closeWhenIdle && !IsDisposed && IsHandleCreated) BeginInvoke(new Action(Close));
        }
    }

    private void OpenSettings(object? sender, EventArgs e)
    {
        if (settingsDialogOpen || isBusy || automaticLocalOcrRunning)
            return;

        settingsDialogOpen = true;
        try
        {
            using var dialog = new SettingsForm(CurrentUiSettings(), AppContext.BaseDirectory);
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                UiSettings.Save(AppContext.BaseDirectory, dialog.Result);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                statusLabel.Text = "设置保存失败，未应用更改。";
                MessageBox.Show(this, exception.Message, "设置保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ApplyShowRecognizeButton(dialog.Result.ShowRecognizeButton);
            retryUsesLocalOcr = dialog.Result.RetryUsesLocalOcr;
            ocrDevice = dialog.Result.OcrDevice;
            useDualLocalOcr = dialog.Result.UseDualLocalOcr;
            string deviceName = $"{LocalDeviceName}（{(useDualLocalOcr ? "双路" : "单路")}）";
            string rootNote = ApplyImageRootDirectory(dialog.Result.EffectiveImageRootDirectory());
            statusLabel.Text = (showRecognizeButton
                ? $"已显示“开始识别”按钮；本地 OCR 使用{deviceName}，手动复抓使用{(retryUsesLocalOcr ? "本地 OCR" : "云 OCR")}。"
                : $"已隐藏“开始识别”按钮；本地 OCR 使用{deviceName}，手动复抓使用{(retryUsesLocalOcr ? "本地 OCR" : "云 OCR")}。") + rootNote;
        }
        finally
        {
            settingsDialogOpen = false;
            // “抓取设置”就在设置窗口里改的：关窗后立刻按新设置重画群列表和置灰。
            CurrentCaptureSettings();
            if (!IsDisposed && IsHandleCreated)
                RefreshFolderResultMarkers();
        }
    }

    /// <summary>
    /// 主界面当前生效的设置。必须带上正在使用的抓取路径，否则设置窗口会显示默认路径，
    /// 用户改别的选项再保存时会把自定义路径静默清回默认。
    /// </summary>
    internal UiSettings CurrentUiSettings() =>
        new(showRecognizeButton, retryUsesLocalOcr, ocrDevice, imageRootDirectory, useDualLocalOcr);

    /// <summary>
    /// 应用新的抓取路径：路径变化时立即刷新群列表并清空当前选择，返回可拼到状态栏的说明。
    /// 路径未变化时保持当前选择不动，返回空串。
    /// </summary>
    internal string ApplyImageRootDirectory(string resolvedRoot)
    {
        if (string.Equals(resolvedRoot, imageRootDirectory, StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        imageRootDirectory = resolvedRoot;
        selectedImageDirectory = null;
        selectedRulePath = null;
        imagePaths = [];
        folderNameLabel.Text = "尚未选择";
        resultsBox.Clear();
        ClearPreview();
        recognizeButton.Enabled = false;
        localPrimaryButton.Enabled = false;
        ClearRetryState();
        RefreshFolderList(null, EventArgs.Empty);
        SetProgress(0, 0);
        string availability = Directory.Exists(resolvedRoot)
            ? string.Empty
            : "（目录当前不可用，恢复后群列表会自动更新）";
        return $"抓取路径已切换为：{resolvedRoot}{availability}。";
    }

    internal void ApplyShowRecognizeButton(bool visible)
    {
        showRecognizeButton = visible;
        recognizeButton.Visible = visible;
        if (settingsContent is not null && settingsContent.RowStyles.Count > 11)
            settingsContent.RowStyles[11].Height = visible ? 48F : 0F;
    }


    private async Task WaitForCloudResumeAsync(int current, int total, string path)
    {
        cloudResume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        continueButton.Visible = true;
        continueButton.BringToFront();
        continueButton.Enabled = true;
        UseWaitCursor = false;
        statusLabel.Text = $"云 OCR 多次限流，已暂停在 {current}/{total}：{ShortPath(path)}。点击“继续云 OCR”从此处继续。";
        // 等待用户点“继续”的时间与识别速度无关：不计入均速，期间也不给倒计时。
        recognitionStage.BeginWait();
        UpdateRecognitionTiming();
        var wait = Stopwatch.StartNew();
        try
        {
            await cloudResume.Task.WaitAsync(ActiveToken);
        }
        finally
        {
            recognitionStage.AddExcludedWait(wait.Elapsed);
            recognitionStage.EndWait();
        }
    }

    private void ContinueCloudOcr(object? sender, EventArgs e)
    {
        if (cloudResume is null)
            return;
        continueButton.Enabled = false;
        continueButton.Visible = false;
        UseWaitCursor = true;
        statusLabel.Text = "正在从云 OCR 断点继续……";
        cloudResume.TrySetResult(true);
    }

    private void SetProgress(int completed, int total)
    {
        recognitionCompleted = completed;
        recognitionTotal = total;
        SetContinuousProgress(completed, total);
        UpdateRecognitionTiming();
    }

    private void SetContinuousProgress(int completed, int total)
    {
        progressBar.MarqueeAnimationSpeed = 0;
        progressBar.Style = ProgressBarStyle.Continuous;
        progressBar.Maximum = Math.Max(1, total);
        progressBar.Value = Math.Clamp(completed, 0, progressBar.Maximum);
    }

    private void SetMarqueeProgress()
    {
        progressBar.Style = ProgressBarStyle.Marquee;
        progressBar.MarqueeAnimationSpeed = 25;
    }

    private void SetIndeterminateProgress()
    {
        recognitionCompleted = 0;
        recognitionTotal = 0;
        SetMarqueeProgress();
        UpdateRecognitionTiming();
    }

    /// <summary>声明一个新的复抓阶段，返回用于丢弃过期回调的令牌。</summary>
    private int BeginRecognitionStage(string stage)
    {
        AccumulateStageElapsed();
        recognitionExcludedWait += recognitionStage.ExcludedWait;
        recognitionStageWatch.Restart();
        recognitionStageSecondsWatch.Restart();
        return recognitionStage.Begin(stage);
    }

    /// <summary>复抓阶段结束：让该阶段残留的回调失效，界面只保留总耗时。</summary>
    private void EndRecognitionStage()
    {
        AccumulateStageElapsed();
        recognitionExcludedWait += recognitionStage.ExcludedWait;
        recognitionStage.End();
        recognitionStageWatch.Reset();
        recognitionStageSecondsWatch.Reset();
    }

    /// <summary>把当前阶段已经过的时间累计进阶段耗时表（切换阶段、结束阶段时调用）。</summary>
    private void AccumulateStageElapsed()
    {
        if (!recognitionStageSecondsWatch.IsRunning || recognitionStage.StageName.Length == 0)
            return;
        recognitionStageSeconds[recognitionStage.StageName] =
            recognitionStageSeconds.GetValueOrDefault(recognitionStage.StageName)
            + recognitionStageSecondsWatch.Elapsed.TotalSeconds;
        recognitionStageSecondsWatch.Restart();
    }

    /// <summary>
    /// 阶段令牌仍有效时返回可写入状态栏的文本，过期回调返回 null（状态文字也必须走这道保护，
    /// 不能先在回调里改标签再去 <see cref="ReportRecognitionStage"/> 验令牌）。
    /// </summary>
    internal static string? StageStatusTextFor(RecognitionStageTracker tracker, int token, string text)
        => tracker.IsCurrent(token) ? text : null;

    /// <summary>阶段令牌仍有效时才更新状态文本。</summary>
    private void SetStageStatus(int token, string text)
    {
        if (StageStatusTextFor(recognitionStage, token, text) is { } current)
            statusLabel.Text = current;
    }

    /// <summary>
    /// 该回调是否仍属于当前这次识别任务：任务结束（activeCancellation 置空）或开始新任务后，
    /// 旧任务捕获的令牌不再等于当前令牌；已取消的任务也不再算当前。仅查 IsCancellationRequested
    /// 认不出正常完成的旧回调。先比 identity 再读取消状态，避免碰到已释放的令牌源。
    /// </summary>
    private bool IsCurrentRun(CancellationToken runToken) =>
        runToken.Equals(ActiveToken) && !runToken.IsCancellationRequested;

    /// <summary>
    /// 复抓本机 OCR 单批进度对应的状态文案与阶段报告：阶段名、批次基线、批次总量在每次调用前作为
    /// 不可变参数传入，不用可变局部量跨批复用（否则上一批延迟回调会披上下一批的标签、算错本批已处理数）。
    /// </summary>
    internal static (string Status, string Stage, int Completed, int Total, int StageCompleted, int StageTotal)
        RetryBatchStageReport(string phase, int baseCount, int batchTotal, LocalOcrProgress item, string? root = null)
    {
        int totalCompleted = Math.Clamp(baseCount + item.Completed, 0, Math.Max(0, batchTotal));
        if (item.Stage.Contains("加载", StringComparison.Ordinal))
            return ($"复抓本机 OCR：{phase}·正在加载模型", $"复抓本机 OCR：{phase}·加载模型", 0, 0, 0, 0);
        if (item.Stage.Contains("缓存", StringComparison.Ordinal))
            return (
                $"复抓本机 OCR：{phase}·检查缓存 {totalCompleted}/{batchTotal}",
                $"复抓本机 OCR：{phase}·缓存校验",
                totalCompleted,
                batchTotal,
                0,
                0);
        return (
            $"复抓本机 OCR：{phase}·识别 {totalCompleted}/{batchTotal} · "
                + ShortenPath(item.Path, root ?? UiSettings.DefaultImageRootDirectory),
            $"复抓本机 OCR：{phase}·识别",
            totalCompleted,
            batchTotal,
            item.BatchCompleted,
            item.BatchTotal);
    }

    /// <summary>诊断用的阶段耗时快照（含当前阶段未结算的部分），不改变运算中的计时。</summary>
    private Dictionary<string, double> StageSecondsSnapshot()
    {
        var snapshot = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach ((string stage, double seconds) in recognitionStageSeconds)
            snapshot[stage] = Math.Round(seconds, 3);
        if (recognitionStageSecondsWatch.IsRunning && recognitionStage.StageName.Length > 0)
            snapshot[recognitionStage.StageName] = Math.Round(
                snapshot.GetValueOrDefault(recognitionStage.StageName)
                + recognitionStageSecondsWatch.Elapsed.TotalSeconds,
                3);
        return snapshot;
    }

    /// <summary>
    /// 本地 OCR 统计的沿用结构：一个客户端在本次任务里的阶段标识与实际计数。
    /// <see cref="PlannedInferenceCount"/> 是计划交给 Python 的图片数，
    /// <see cref="InferenceCount"/> 是 worker 确认进入推理的图片数，两者不混用。
    /// </summary>
    internal readonly record struct LocalOcrStageStat(
        string Stage,
        int CacheHitCount,
        int PlannedInferenceCount,
        int InferenceCount,
        int PythonStartCount);

    /// <summary>
    /// 按阶段汇总本次任务的本地 OCR 客户端（同一实例只算一次，避免重复累计同一个客户端的自计数值）。
    /// </summary>
    internal static LocalOcrStageStat[] LocalOcrStageStatsFor(
        IEnumerable<(string Stage, PaddleLocalOcrClient Client)> clients) => clients
        .DistinctBy(entry => entry.Client)
        .Select(entry => new LocalOcrStageStat(
            entry.Stage,
            entry.Client.CacheHitCount,
            entry.Client.PlannedImageCount,
            entry.Client.InferenceCount,
            entry.Client.WorkerStartCount))
        .ToArray();

    private LocalOcrStageStat[] LocalOcrStageStats() => LocalOcrStageStatsFor(localOcrClients);

    private void TrackLocalOcrClient(string stage, PaddleLocalOcrClient client)
    {
        if (!localOcrClients.Any(entry => ReferenceEquals(entry.Client, client)))
            localOcrClients.Add((stage, client));
    }

    /// <summary>
    /// 本轮所有 Python worker 调用的阶段耗时（各阶段客户端按登记顺序合并），
    /// 用于在诊断里区分启动/导入、模型初始化、推理与读写结果的开销；全缓存命中时为空数组。
    /// </summary>
    private PaddleTiming[] WorkerTimingSnapshot() => localOcrClients
        .SelectMany(entry => entry.Client.WorkerTimings)
        .ToArray();

    /// <summary>
    /// 报告复抓阶段进度：整批进度驱动进度条（total 为 0 时显示跑马灯），阶段进度只用于估算本阶段剩余；
    /// 阶段内的限流/等待通过 <see cref="ExcludeStageWaitAsync"/> 累计扣除；过期令牌的报告直接丢弃。
    /// </summary>
    private void ReportRecognitionStage(
        int token,
        string stage,
        int completed,
        int total,
        int stageCompleted,
        int stageTotal)
    {
        // 先无副作用地验证令牌：过期报告不得结算旧阶段耗时、重启秒表或改写界面。
        if (!recognitionStage.IsCurrent(token))
            return;
        bool switched = !string.Equals(recognitionStage.StageName, stage, StringComparison.Ordinal);
        if (switched)
            AccumulateStageElapsed();
        if (!recognitionStage.Report(token, stage, completed, total, stageCompleted, stageTotal))
            return;
        if (switched)
        {
            recognitionStageWatch.Restart();
            recognitionStageSecondsWatch.Restart();
        }
        recognitionCompleted = recognitionStage.Completed;
        recognitionTotal = recognitionStage.Total;
        if (recognitionStage.Total > 0)
            SetContinuousProgress(recognitionStage.Completed, recognitionStage.Total);
        else
            SetMarqueeProgress();
        UpdateRecognitionTiming();
    }

    private void StartRecognitionTiming()
    {
        recognitionCompleted = 0;
        recognitionTotal = 0;
        recognitionStage.End();
        recognitionStageWatch.Reset();
        recognitionStageSeconds.Clear();
        recognitionStageSecondsWatch.Reset();
        recognitionExcludedWait = TimeSpan.Zero;
        localOcrClients.Clear();
        recognitionWatch.Restart();
        recognitionTimingLabel.Visible = true;
        recognitionTimer.Start();
        UpdateRecognitionTiming();
    }

    private void UpdateRecognitionTiming()
    {
        if (!recognitionWatch.IsRunning)
            return;
        string remaining = RemainingText();
        recognitionTimingLabel.Text = recognitionStage.StageName.Length == 0
            ? $"已用 {FormatDuration(recognitionWatch.Elapsed)} · 预计剩余 {remaining}"
            : $"已用 {FormatDuration(recognitionWatch.Elapsed)} · {recognitionStage.StageName} · 本阶段预计剩余 {remaining}";
    }

    // 剩余时间只按当前阶段估算；主流程没有声明阶段时沿用整轮进度，保持原有显示。
    private string RemainingText()
    {
        if (recognitionStage.IsWaiting)
            return "无法估算";
        if (recognitionStage.StageName.Length == 0)
            return recognitionCompleted > 0 && recognitionTotal > 0
                ? FormatDuration(TimeSpan.FromSeconds(Math.Max(0,
                    recognitionWatch.Elapsed.TotalSeconds - recognitionStage.ExcludedWait.TotalSeconds)
                    * Math.Max(0, recognitionTotal - recognitionCompleted) / recognitionCompleted))
                : "无法估算";
        return recognitionStage.EstimateRemaining(recognitionStageWatch.Elapsed) is { } estimate
            ? FormatDuration(estimate)
            : "无法估算";
    }

    private void StopRecognitionTiming()
    {
        recognitionTimer.Stop();
        recognitionWatch.Stop();
        recognitionTimingLabel.Text = $"总耗时 {FormatDuration(recognitionWatch.Elapsed)}";
        // 收尾的唯一出口：先让阶段令牌失效，否则残留回调还能写界面；再把跑马灯停回确定进度，
        // 否则 DarkProgressBar 的 marqueeTimer 会一直动到下次识别。进度值保持最后一次确定值，
        // 不伪造 100%（正常跑完本来就打满，取消/失败则冻结在最后一次确定值）。
        EndRecognitionStage();
        SetContinuousProgress(progressBar.Value, progressBar.Maximum);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalHours >= 1)
            return $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}";
        return $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}";
    }

    private static string DistributionErrorText(DistributionResult result) =>
        result.Errors.Count == 0
            ? string.Empty
            : $"，失败 {result.Errors.Count} 类（{result.Errors[0]}）";

    private static string NativeOcrMirrorText(DistributionResult result)
    {
        NativeOcrMirrorOutcome? mirror = result.NativeOcrMirror;
        if (mirror is null)
            return string.Empty;
        var parts = new List<string>();
        if (mirror.Written > 0)
            parts.Add($"写入 {mirror.Written}");
        if (mirror.SkippedExisting > 0)
            parts.Add($"已有数据跳过 {mirror.SkippedExisting}");
        if (mirror.SkippedMissingDirectory > 0)
            parts.Add($"无同名目录跳过 {mirror.SkippedMissingDirectory}");
        if (mirror.Failed > 0)
            parts.Add($"失败 {mirror.Failed}");
        return parts.Count == 0 ? string.Empty : $"，外部软件：{string.Join("，", parts)}";
    }

    // 相对当前抓取路径显示；路径不在抓取路径下（含自定义路径已切换）时退回文件名。
    private string ShortPath(string path) => ShortenPath(path, imageRootDirectory);

    private static string ShortenPath(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "-";

        string relative = Path.GetRelativePath(root, path);
        return relative.StartsWith("..", StringComparison.Ordinal) ? Path.GetFileName(path) : relative;
    }

    private async void SummarizeMissingAsync(object? sender, EventArgs e)
    {
        SetBusy(true);
        statusLabel.Text = "正在统计所有群的缺失及未分流数据……";
        try
        {
            await GenerateAndOpenMissingSummaryAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            statusLabel.Text = "统计失败，未更新汇总文件。";
            MessageBox.Show(this, exception.Message, "统计缺失失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception exception)
        {
            // async void 处理器里逃出去的异常会直接终止进程，而汇总读取规则/诊断 JSON
            // 时会抛 OcrException、JsonException 等非 IO 异常，所以这里必须兜住全部。
            statusLabel.Text = "统计失败，未更新汇总文件。";
            LogUnexpected(exception, "统计缺失");
            MessageBox.Show(this, "统计缺失时发生错误，请关闭软件后重试。",
                "统计缺失失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task GenerateAndOpenMissingSummaryAsync()
    {
        var result = await MissingResultSummary.WriteAsync(AppContext.BaseDirectory, imageRootDirectory);
        string summary = $"统计完成：缺失或未分流共 {result.Count} 条。汇总TXT：{result.Path}";
        statusLabel.Text = TryOpenTextFile(result.Path)
            ? summary + "（已打开）"
            : summary + "；" + statusLabel.Text;
    }

    private void OpenGroupResults()
    {
        if (selectedImageDirectory is null)
        {
            statusLabel.Text = "请先选择群组，再打开对应的群结果 TXT。";
            return;
        }
        string path = ResultFilePaths.ForGroup(AppContext.BaseDirectory, selectedImageDirectory,
            Decimal.ToInt32(issueInput.Value));
        if (TryOpenTextFile(path))
            statusLabel.Text = $"已打开群结果 TXT：{path}";
    }

    private bool TryOpenTextFile(string path)
    {
        if (!File.Exists(path))
        {
            statusLabel.Text = $"未找到对应的 TXT：{path}";
            return false;
        }
        try
        {
            openFile(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            statusLabel.Text = $"打开 TXT 失败：{path}。{exception.Message}";
            return false;
        }
    }

    private void ClearOutputFiles(object? sender, EventArgs e)
    {
        string temporary = ResultFilePaths.TemporaryFilesDirectory(AppContext.BaseDirectory);
        string important = ResultFilePaths.ImportantResultsDirectory(AppContext.BaseDirectory);
        DialogResult answer = MessageBox.Show(
            this,
            $"确定将以下目录及其子目录中的所有文件移入回收站吗？\n\n{temporary}\n{important}\n\n文件夹结构会保留。",
            "确认清除",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
            return;

        ClearFilesResult result = OutputFileCleaner.Clear([temporary, important]);
        statusLabel.Text = result.Deleted == 0 && result.Failed == 0
            ? "两个目录中没有需要清除的文件。"
            : result.Failed == 0
                ? $"已清 {result.Deleted} 个文件（进回收站，目录结构已保留）。"
                : $"已清 {result.Deleted} 个文件（进回收站），{result.Failed} 个文件清除失败。";
        RefreshResultsAfterClear();
        manualDistributeButton.Enabled = CanManualDistribute();
    }

    // 清除后让界面与磁盘一致：群结果 TXT 已不在时不再显示旧识别结果，
    // 并同步清空复抓状态；TXT 仍在（清除失败）时按磁盘内容重新加载。
    internal void RefreshResultsAfterClear()
    {
        if (selectedImageDirectory is not null
            && File.Exists(ResultFilePaths.ForGroup(
                AppContext.BaseDirectory, selectedImageDirectory, Decimal.ToInt32(issueInput.Value))))
        {
            LoadExistingGroupResult();
            return;
        }
        ClearRetryState();
        resultsBox.Clear();
    }

    private void ShowPreview(string path)
    {
        try
        {
            using Image source = Image.FromFile(path);
            var copy = new Bitmap(source.Width, source.Height);
            copy.SetResolution(source.HorizontalResolution, source.VerticalResolution);
            using (Graphics graphics = Graphics.FromImage(copy))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.DrawImageUnscaled(source, 0, 0);
            }
            Image? previous = preview.Image;
            preview.Image = copy;
            previous?.Dispose();
        }
        catch
        {
            ClearPreview();
        }
    }

    /// <summary>预览图归预览框所有：换图或清空都要释放上一张，避免留下孤儿位图。</summary>
    private void ClearPreview()
    {
        Image? previous = preview.Image;
        preview.Image = null;
        previous?.Dispose();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (isBusy && keyData == Keys.Escape)
        {
            activeCancellation?.Cancel();
            statusLabel.Text = "正在取消本次任务……";
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (isBusy)
        {
            e.Cancel = true;
            closeWhenIdle = true;
            activeCancellation?.Cancel();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            activeCancellation?.Cancel();
            activeCancellation?.Dispose();
            activeCancellation = null;
            dateTimer.Dispose();
            folderRefreshTimer.Dispose();
            captureNotificationListener?.Dispose();
            captureNotificationListener = null;
            recognitionTimer.Dispose();
            preview.Image?.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class SingleLineEllipsisLabel : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        OnPaintBackground(e);
        Rectangle bounds = new(
            Padding.Left,
            Padding.Top,
            Math.Max(0, ClientSize.Width - Padding.Horizontal),
            Math.Max(0, ClientSize.Height - Padding.Vertical));
        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            bounds,
            Enabled ? ForeColor : SystemColors.GrayText,
            TextFormatFlags.Left |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPrefix);
    }
}

internal static class RoundedGeometry
{
    internal static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int diameter = Math.Min(Math.Min(radius * 2, bounds.Width), bounds.Height);
        if (diameter <= 1)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var arc = new Rectangle(bounds.X, bounds.Y, diameter, diameter);
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Min(Math.Min(radius * 2F, bounds.Width), bounds.Height);
        if (diameter <= 1F)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var arc = new RectangleF(bounds.X, bounds.Y, diameter, diameter);
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class DarkButton : Button
{
    private bool hovered;
    private bool pressed;

    public DarkButton()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint,
            true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateRegion();
    }

    private void UpdateRegion()
    {
        if (Width <= 0 || Height <= 0)
            return;

        using GraphicsPath path = RoundedGeometry.RoundedRectangle(ClientRectangle, MainForm.CardRadius);
        Region? previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hovered = false;
        pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        pressed = mevent.Button == MouseButtons.Left;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        Color background = pressed && Enabled
            ? FlatAppearance.MouseDownBackColor
            : hovered && Enabled
                ? FlatAppearance.MouseOverBackColor
                : BackColor;
        pevent.Graphics.Clear(background);
        if (Width <= 1 || Height <= 1)
            return;

        pevent.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using GraphicsPath path = RoundedGeometry.RoundedRectangle(
            new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F), MainForm.CardRadius);
        var gradientBounds = new Rectangle(0, 0, Width, Height);

        if (Enabled)
        {
            // Raised cap: lighter at the top, darker at the bottom, with a matching
            // gradient edge. The pressed state inverts the shading so it reads as
            // pushed in.
            using var fillBrush = new LinearGradientBrush(
                gradientBounds,
                Shade(background, pressed ? -0.14F : 0.10F),
                Shade(background, pressed ? 0.06F : -0.14F),
                LinearGradientMode.Vertical);
            pevent.Graphics.FillPath(fillBrush, path);

            if (FlatAppearance.BorderSize > 0)
            {
                using var edgeBrush = new LinearGradientBrush(
                    gradientBounds,
                    Shade(FlatAppearance.BorderColor, pressed ? -0.20F : 0.30F),
                    Shade(FlatAppearance.BorderColor, pressed ? 0.25F : -0.30F),
                    LinearGradientMode.Vertical);
                using var borderPen = new Pen(edgeBrush, FlatAppearance.BorderSize);
                pevent.Graphics.DrawPath(borderPen, path);
            }
        }
        else
        {
            using var fillBrush = new SolidBrush(background);
            pevent.Graphics.FillPath(fillBrush, path);
            if (FlatAppearance.BorderSize > 0)
            {
                using var borderPen = new Pen(FlatAppearance.BorderColor, FlatAppearance.BorderSize);
                pevent.Graphics.DrawPath(borderPen, path);
            }
        }

        Rectangle textBounds = ClientRectangle;
        if (pressed && Enabled)
            textBounds.Offset(0, 1);
        TextRenderer.DrawText(
            pevent.Graphics,
            Text,
            Font,
            textBounds,
            ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(pevent.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4), ForeColor, background);
    }

    private static Color Shade(Color color, float factor)
    {
        if (factor >= 0F)
            return Color.FromArgb(
                color.A,
                Math.Clamp(color.R + (int)((255 - color.R) * factor), 0, 255),
                Math.Clamp(color.G + (int)((255 - color.G) * factor), 0, 255),
                Math.Clamp(color.B + (int)((255 - color.B) * factor), 0, 255));
        return Color.FromArgb(
            color.A,
            Math.Clamp((int)(color.R * (1F + factor)), 0, 255),
            Math.Clamp((int)(color.G * (1F + factor)), 0, 255),
            Math.Clamp((int)(color.B * (1F + factor)), 0, 255));
    }
}

internal sealed class DarkComboBox : ComboBox
{
    private const int PaintMessage = 0x000F;
    private const int PrintMessage = 0x0317;
    private const int PrintClientMessage = 0x0318;
    private static readonly Color Surface = MainForm.InputBackground;
    private static readonly Color Border = MainForm.BorderColor;
    private static readonly Color Arrow = MainForm.SecondaryText;

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (DropDownStyle == ComboBoxStyle.Simple || Width <= 2 || Height <= 2)
            return;

        if (message.Msg == PaintMessage)
        {
            using Graphics graphics = CreateGraphics();
            DrawChrome(graphics);
            return;
        }

        if ((message.Msg == PrintMessage || message.Msg == PrintClientMessage) && message.WParam != IntPtr.Zero)
        {
            using Graphics graphics = Graphics.FromHdc(message.WParam);
            DrawChrome(graphics);
        }
    }

    private void DrawChrome(Graphics graphics)
    {
        int arrowWidth = Math.Min(28, Math.Max(20, Height));
        var arrowArea = new Rectangle(Width - arrowWidth, 1, arrowWidth - 1, Height - 2);
        using var surfaceBrush = new SolidBrush(Surface);
        using var borderPen = new Pen(Border);
        using var arrowPen = new Pen(Enabled ? Arrow : Color.FromArgb(120, 122, 110), 1.5F);
        graphics.FillRectangle(surfaceBrush, arrowArea);
        graphics.DrawLine(borderPen, arrowArea.Left + 0.5F, arrowArea.Top, arrowArea.Left + 0.5F, arrowArea.Bottom);
        graphics.DrawRectangle(borderPen, 0.5F, 0.5F, Width - 1F, Height - 1F);

        int centerX = arrowArea.Left + arrowArea.Width / 2;
        int centerY = arrowArea.Top + arrowArea.Height / 2;
        graphics.DrawLines(arrowPen,
        new Point[]
        {
            new Point(centerX - 4, centerY - 2),
            new Point(centerX, centerY + 2),
            new Point(centerX + 4, centerY - 2)
        });
    }
}

internal sealed class DarkNumericUpDown : NumericUpDown
{
    private const int EmSetMargins = 0x00D3;
    private const int EcLeftMargin = 0x0001;
    private const int EcRightMargin = 0x0002;
    private const int TextInset = 12;
    private static readonly Color Surface = MainForm.InputBackground;
    private static readonly Color Border = MainForm.BorderColor;
    private static readonly Color Arrow = MainForm.SecondaryText;
    private readonly Control? buttons;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    public DarkNumericUpDown()
    {
        buttons = Controls.Count > 0 ? Controls[0] : null;
        if (buttons is null)
            return;

        buttons.BackColor = Surface;
        buttons.ForeColor = Arrow;
        buttons.Paint += DrawButtons;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        foreach (Control child in Controls)
        {
            if (child is not TextBox)
                continue;

            // Match the text inset of the sibling fields so all three line up.
            _ = SendMessage(
                child.Handle,
                EmSetMargins,
                (IntPtr)(EcLeftMargin | EcRightMargin),
                (IntPtr)((TextInset << 16) | TextInset));
            break;
        }
        CenterText();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        CenterText();
    }

    // The digits sit on the control's baseline otherwise, which reads as
    // top-aligned inside the tall input.
    private void CenterText()
    {
        foreach (Control child in Controls)
        {
            if (child is TextBox textBox)
                textBox.Top = Math.Max(0, (ClientSize.Height - textBox.Height) / 2);
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        buttons?.Invalidate();
        base.OnEnabledChanged(e);
    }

    private void DrawButtons(object? sender, PaintEventArgs e)
    {
        if (sender is not Control control || control.Width <= 1 || control.Height <= 1)
            return;

        e.Graphics.Clear(Surface);
        int middle = control.Height / 2;
        using var borderPen = new Pen(Border);
        using var arrowPen = new Pen(Enabled ? Arrow : Color.FromArgb(120, 122, 110), 1.4F);
        e.Graphics.DrawLine(borderPen, 0.5F, 0F, 0.5F, control.Height);
        e.Graphics.DrawLine(borderPen, 0.5F, middle + 0.5F, control.Width, middle + 0.5F);

        int centerX = control.Width / 2;
        int upperCenter = Math.Max(3, middle / 2);
        int lowerCenter = middle + Math.Max(3, (control.Height - middle) / 2);
        e.Graphics.DrawLines(arrowPen,
        new Point[]
        {
            new Point(centerX - 3, upperCenter + 1),
            new Point(centerX, upperCenter - 2),
            new Point(centerX + 3, upperCenter + 1)
        });
        e.Graphics.DrawLines(arrowPen,
        new Point[]
        {
            new Point(centerX - 3, lowerCenter - 1),
            new Point(centerX, lowerCenter + 2),
            new Point(centerX + 3, lowerCenter - 1)
        });
    }
}

internal sealed class DarkProgressBar : Control
{
    private readonly System.Windows.Forms.Timer marqueeTimer = new();
    private int minimum;
    private int maximum = 100;
    private int currentValue;
    private int marqueeAnimationSpeed;
    private int marqueeOffset;
    private ProgressBarStyle progressStyle = ProgressBarStyle.Continuous;

    public DarkProgressBar()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint,
            true);
        BackColor = MainForm.InputBackground;
        ForeColor = MainForm.AccentAmber;
        marqueeTimer.Tick += (_, _) =>
        {
            marqueeOffset = Width <= 0 ? 0 : (marqueeOffset + 10) % Math.Max(1, Width + Math.Max(28, Width / 4));
            Invalidate();
        };
    }

    public int Minimum
    {
        get => minimum;
        set
        {
            minimum = value;
            if (maximum < minimum)
                maximum = minimum;
            Value = currentValue;
        }
    }

    public int Maximum
    {
        get => maximum;
        set
        {
            maximum = Math.Max(minimum, value);
            Value = currentValue;
        }
    }

    public int Value
    {
        get => currentValue;
        set
        {
            currentValue = Math.Clamp(value, minimum, maximum);
            Invalidate();
        }
    }

    public ProgressBarStyle Style
    {
        get => progressStyle;
        set
        {
            progressStyle = value;
            UpdateMarqueeTimer();
            Invalidate();
        }
    }

    public int MarqueeAnimationSpeed
    {
        get => marqueeAnimationSpeed;
        set
        {
            marqueeAnimationSpeed = Math.Max(0, value);
            UpdateMarqueeTimer();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateMarqueeTimer();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (ClientSize.Width <= 1 || ClientSize.Height <= 1)
            return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        RectangleF track = new(0.5F, 1.5F, Width - 2F, Math.Max(1F, Height - 3F));
        using GraphicsPath trackPath = RoundedGeometry.RoundedRectangle(track, Math.Min(7F, track.Height / 2F));
        using var trackBrush = new SolidBrush(BackColor);
        using var borderPen = new Pen(MainForm.BorderColor);
        e.Graphics.FillPath(trackBrush, trackPath);
        e.Graphics.DrawPath(borderPen, trackPath);

        RectangleF fill = progressStyle == ProgressBarStyle.Marquee
            ? MarqueeRectangle(track)
            : ValueRectangle(track);
        if (fill.Width <= 0)
            return;

        GraphicsState state = e.Graphics.Save();
        e.Graphics.SetClip(trackPath);
        using var fillBrush = new SolidBrush(ForeColor);
        e.Graphics.FillRectangle(fillBrush, fill);
        e.Graphics.Restore(state);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            marqueeTimer.Dispose();
        base.Dispose(disposing);
    }

    private RectangleF ValueRectangle(RectangleF track)
    {
        int range = maximum - minimum;
        double ratio = range <= 0 ? 0 : (double)(currentValue - minimum) / range;
        return new RectangleF(track.X, track.Y, (float)Math.Round(track.Width * ratio), track.Height);
    }

    private RectangleF MarqueeRectangle(RectangleF track)
    {
        float blockWidth = Math.Max(28F, track.Width / 4F);
        float x = track.X + marqueeOffset - blockWidth;
        return RectangleF.Intersect(track, new RectangleF(x, track.Y, blockWidth, track.Height));
    }

    private void UpdateMarqueeTimer()
    {
        bool shouldRun = Visible && progressStyle == ProgressBarStyle.Marquee && marqueeAnimationSpeed > 0;
        if (!shouldRun)
        {
            marqueeTimer.Stop();
            return;
        }

        marqueeTimer.Interval = Math.Clamp(marqueeAnimationSpeed, 15, 1000);
        marqueeTimer.Start();
    }
}

internal sealed class DarkRoundedPanel : Panel
{
    private int cornerRadius = 12;
    private Color borderColor = MainForm.BorderColor;
    private bool borderVisible = true;

    public DarkRoundedPanel()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint,
            true);
    }

    public int CornerRadius
    {
        get => cornerRadius;
        set
        {
            cornerRadius = Math.Max(0, value);
            UpdateRegion();
            Invalidate();
        }
    }

    public Color BorderColor
    {
        get => borderColor;
        set
        {
            borderColor = value;
            Invalidate();
        }
    }

    public bool BorderVisible
    {
        get => borderVisible;
        set
        {
            borderVisible = value;
            Invalidate();
        }
    }

    protected override void OnResize(EventArgs eventArgs)
    {
        base.OnResize(eventArgs);
        UpdateRegion();
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        base.OnPaint(eventArgs);
        if (!borderVisible || Width <= 1 || Height <= 1)
            return;

        // Half-pixel inset keeps the 1px stroke on a single pixel row instead of
        // smearing it across two rows through antialiasing.
        eventArgs.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using GraphicsPath path = RoundedGeometry.RoundedRectangle(
            new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F), cornerRadius);
        using var pen = new Pen(borderColor);
        eventArgs.Graphics.DrawPath(pen, path);
    }

    private void UpdateRegion()
    {
        if (Width <= 0 || Height <= 0)
            return;

        using GraphicsPath path = RoundedGeometry.RoundedRectangle(ClientRectangle, cornerRadius);
        Region? previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }
}
