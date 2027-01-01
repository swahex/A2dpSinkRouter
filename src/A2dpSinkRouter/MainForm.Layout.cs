using A2dpSinkRouter.Audio;
using A2dpSinkRouter.Bluetooth;
using A2dpSinkRouter.Infrastructure;
using A2dpSinkRouter.UI;
using static A2dpSinkRouter.Infrastructure.UiText;

namespace A2dpSinkRouter;

internal sealed partial class MainForm
{
    private readonly MenuStrip _topBar = new() { Dock = DockStyle.Fill, AutoSize = false, BackColor = Theme.Surface, ForeColor = Theme.Muted,
        Font = new("Segoe UI", 9), Padding = new(16, 2, 16, 2), Margin = Padding.Empty, Renderer = new FlatMenuRenderer() };
    private readonly ToolStripMenuItem _languageMenu = new();
    private readonly ToolStripMenuItem _windowMenu = new();
    private readonly ToolStripMenuItem _preferencesMenu = new();
    private readonly ToolStripMenuItem _helpMenu = new();
    private readonly ToolStripMenuItem _appearanceMenu = new();
    private readonly ToolStripMenuItem _lightItem = new();
    private readonly ToolStripMenuItem _darkItem = new();
    private readonly ToolStripMenuItem _zhItem = new("简体中文");
    private readonly ToolStripMenuItem _enItem = new("English");
    private readonly ToolStripMenuItem _toTrayItem = new();
    private readonly ToolStripMenuItem _exitItem = new();
    private readonly ToolStripMenuItem _dataDirectoryItem = new();
    private readonly ToolStripMenuItem _checkUpdatesItem = new();
    private readonly ToolStripMenuItem _rateItem = new();
    private readonly ToolStripMenuItem _githubItem = new();
    private readonly ToolStripMenuItem _closeToTray = new() { CheckOnClick = true };
    private readonly ContextMenuStrip _trayMenu = new();
    private readonly ToolTip _tips = new() { AutoPopDelay = 12000, InitialDelay = 400 };
    private readonly Panel _header = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Margin = Padding.Empty };
    private readonly Panel _footer = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Margin = Padding.Empty };
    private readonly Panel _body = new BufferedPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly ScrollViewport _viewport = new() { Dock = DockStyle.Fill, BackColor = Theme.Background };
    private readonly Panel _logsPage = new() { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new(24, 16, 24, 16) };
    private readonly AppButton _routeTab = new();
    private readonly AppButton _logsTab = new();
    private readonly StatusBadge _badge = new();
    private readonly Label _title = new() { Text = "A2DP Sink Router", AutoSize = true };
    private readonly Label _subtitle = new() { AutoSize = true, ForeColor = Theme.Muted };
    private readonly Label _footerHint = new() { AutoSize = false, ForeColor = Theme.Muted };
    private readonly PictureBox _mark = new SharpPictureBox();
    private readonly List<SurfaceCard> _cards = [];
    private TableLayoutPanel _shell = null!;
    private bool _layoutReady, _layingOut, _applyingLanguage;
    private readonly System.Windows.Forms.Timer _layoutTimer = new() { Interval = 40 };
    private bool _layoutDirty, _resizingWindow;
    private bool? _twoColumns;
    private int _lastContentWidth = -1, _lastViewportHeight = -1;
    private int _layoutPasses;
    private bool _layingChrome;
    private int S(int value) => (int)Math.Round(value * DeviceDpi / 96f);

    private void BuildLayout()
    {
        _shell = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty, Padding = Padding.Empty };
        _shell.ColumnStyles.Add(new(SizeType.Percent, 100));
        _shell.RowStyles.Add(new(SizeType.Absolute, S(30)));
        _shell.RowStyles.Add(new(SizeType.Absolute, S(100)));
        _shell.RowStyles.Add(new(SizeType.Percent, 100));
        _shell.RowStyles.Add(new(SizeType.Absolute, S(64)));
        _shell.Controls.Add(_topBar, 0, 0); _shell.Controls.Add(_header, 0, 1); _shell.Controls.Add(_body, 0, 2); _shell.Controls.Add(_footer, 0, 3);
        Controls.Add(_shell);
        BuildTopBar();
        using (var stream = typeof(MainForm).Assembly.GetManifestResourceStream("App.Mark")!)
        using (var image = Image.FromStream(stream)) _mark.Image = new Bitmap(image);
        _title.Font = new("Segoe UI", 18, FontStyle.Bold);
        _subtitle.Font = new("Segoe UI", 9);
        Localize(_subtitle, "把手机音频，送到你选择的设备。", "Your phone audio. Your choice of output.");
        Localize(_routeTab, "音频路由", "Routing"); Localize(_logsTab, "诊断日志", "Activity log");
        _header.Controls.AddRange([_mark, _title, _subtitle, _routeTab, _logsTab]);
        _routeTab.Click += (_, _) => SetPage(false); _logsTab.Click += (_, _) => SetPage(true);
        _body.Controls.Add(_viewport); _body.Controls.Add(_logsPage);
        BuildCards(); BuildLogPage();
        foreach (var combo in new[] { _phones, _inputs, _outputs })
        {
            combo.SelectedIndexChanged += (_, _) => _tips.SetToolTip(combo, DisplayItem(combo.SelectedItem));
            combo.MouseEnter += (_, _) => _tips.SetToolTip(combo, DisplayItem(combo.SelectedItem));
        }
        ((AppButton)_action).Tone = ButtonTone.Primary;
        _action.AutoSize = false;
        _footerHint.Font = new("Segoe UI", 9);
        _footer.Controls.AddRange([_footerHint, _action]);
        _header.SizeChanged += (_, _) => LayoutChrome();
        _footer.SizeChanged += (_, _) => LayoutChrome();
        _header.Paint += (_, e) => { using var pen = new Pen(Theme.Border); e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1); };
        _footer.Paint += (_, e) => { using var pen = new Pen(Theme.Border); e.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0); };
        _viewport.SizeChanged += (_, _) => ScheduleCardLayout();
        _layoutTimer.Tick += (_, _) => { _layoutTimer.Stop(); if (_layoutDirty) LayoutCards(); };
        ResizeBegin += (_, _) => { _resizingWindow = true; _layoutTimer.Stop(); };
        ResizeEnd += (_, _) => { _resizingWindow = false; LayoutChrome(); LayoutCards(); };
        _layoutReady = true;
        SetPage(false); LayoutChrome();
    }

    private void BuildTopBar()
    {
        MenuText(_languageMenu, "语言", "Language");
        MenuText(_windowMenu, "窗口", "Window");
        MenuText(_preferencesMenu, "偏好", "Preferences");
        MenuText(_helpMenu, "帮助", "Help");
        MenuText(_appearanceMenu, "外观", "Appearance");
        MenuText(_lightItem, "亮色", "Light"); MenuText(_darkItem, "暗色", "Dark");
        MenuText(_toTrayItem, "收起到托盘", "Minimize to tray");
        MenuText(_exitItem, "退出程序", "Exit application");
        MenuText(_dataDirectoryItem, "打开数据目录", "Open data folder");
        MenuText(_closeToTray, "关闭窗口时收起到托盘", "Close window to the system tray");
        MenuText(_reconnect, "启动时连接上次的手机", "Connect last phone on launch");
        MenuText(_checkUpdatesOnStart, "启动时检查更新", "Check for updates on launch");
        MenuText(_checkUpdatesItem, "检查更新", "Check for updates");
        MenuText(_rateItem, "去商店评分", "Rate on Microsoft Store");
        MenuText(_githubItem, "GitHub 项目主页", "GitHub repository");
        _languageMenu.DropDownItems.AddRange([_zhItem, _enItem]);
        _windowMenu.DropDownItems.AddRange([_toTrayItem, new ToolStripSeparator(), _exitItem]);
        _appearanceMenu.DropDownItems.AddRange([_lightItem, _darkItem]);
        _preferencesMenu.DropDownItems.AddRange([_appearanceMenu, new ToolStripSeparator(), _closeToTray, _reconnect, _checkUpdatesOnStart, new ToolStripSeparator(), _dataDirectoryItem]);
        _helpMenu.DropDownItems.AddRange([_checkUpdatesItem, _rateItem, new ToolStripSeparator(), _githubItem]);
        _dataDirectoryItem.Click += (_, _) =>
        {
            if (_preview) return;
            Directory.CreateDirectory(Settings.DirectoryPath);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Settings.DirectoryPath) { UseShellExecute = true });
        };
        _checkUpdatesItem.Click += (_, _) => _ = CheckForUpdatesManualAsync();
        _rateItem.Click += (_, _) => _ = OpenRatingAsync();
        _githubItem.Click += (_, _) => { if (!_preview) AppFeedbackService.OpenUrl(AppFeedbackService.GitHubRepoUri); };
        _lightItem.Click += (_, _) => ChangeAppearance(false);
        _darkItem.Click += (_, _) => ChangeAppearance(true);
        _zhItem.Click += (_, _) => ChangeLanguage("zh-CN");
        _enItem.Click += (_, _) => ChangeLanguage("en-US");
        _toTrayItem.Click += (_, _) => HideToTray(); _exitItem.Click += (_, _) => RequestExit();
        _badge.Size = new(S(100), S(24));
        var host = new ToolStripControlHost(_badge) { Alignment = ToolStripItemAlignment.Right, AutoSize = false, Size = _badge.Size, Margin = Padding.Empty };
        _topBar.Items.AddRange([_languageMenu, _windowMenu, _preferencesMenu, _helpMenu, host]);
        MainMenuStrip = _topBar;
    }
    private static void MenuText(ToolStripItem item, string zh, string en) { item.Tag = new LocalizedText(zh, en); item.Text = T(zh, en); }
    private void ChangeLanguage(string language)
    {
        if (_applyingLanguage || UiText.Language == language) return;
        UiText.Language = language; _settings.Language = language;
        _waitingMessage = null;
        if (_routeStart.Requested is not null) SetWaitingMessage(GetRouteReadiness());
        ApplyLanguage(); SaveSelections();
    }

    private void BuildCards()
    {
        var phone = CreateCard("蓝牙音源", "Bluetooth source", "主按钮会自动连接；异常时可手动重连或断开。", "Main button connects automatically; reconnect or disconnect manually if needed.");
        AddField(phone, "手机", "Phone", _phones);
        Localize(_connect, "手动连接 / 重连", "Manual connect"); Localize(_disconnect, "断开", "Disconnect");
        Add(phone, MakeFlow(_connect, _disconnect));
        _connectionState.ForeColor = Theme.Muted; _connectionState.Margin = new(0, 4, 0, 0);
        Add(phone, _connectionState);
        var route = CreateCard("音频路径", "Audio path", "指定输入和输出，声音只走这条路径。", "Choose an input and output for this route.");
        AddField(route, "手机输入", "Phone input", _inputs);
        Localize(_allInputs, "显示其他输入设备", "Show other audio inputs"); Add(route, _allInputs);
        AddField(route, "播放到", "Play through", _outputs);
        var options = CreateCard("音量与延迟", "Volume & latency", null, null);
        var volumeRow = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, RowCount = 1, Height = 34, Margin = new(0, 0, 0, 4) };
        volumeRow.ColumnStyles.Add(new(SizeType.Percent, 100)); volumeRow.ColumnStyles.Add(new(SizeType.Absolute, 52));
        _volumeText.Dock = DockStyle.Fill; _volumeText.TextAlign = ContentAlignment.MiddleRight; _volumeText.Padding = Padding.Empty;
        volumeRow.Controls.Add(_volume, 0, 0); volumeRow.Controls.Add(_volumeText, 1, 0);
        Add(options, volumeRow); Localize(_mute, "静音此路由", "Mute this route"); Add(options, _mute);
        _buffer.BorderStyle = BorderStyle.FixedSingle; _buffer.Margin = new(0, 3, 8, 4);
        var bufferRow = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 3, RowCount = 1, Margin = new(0, 4, 0, 10) };
        bufferRow.ColumnStyles.Add(new(SizeType.AutoSize)); bufferRow.ColumnStyles.Add(new(SizeType.AutoSize)); bufferRow.ColumnStyles.Add(new(SizeType.Percent, 100));
        var bufferLabel = Caption("预缓冲", "Prebuffer"); var unit = MakeLabel("ms");
        foreach (Control control in new Control[] { bufferLabel, _buffer, unit })
        {
            control.Dock = DockStyle.None; control.Anchor = AnchorStyles.Left;
            control.Margin = new(0, 0, 8, 0);
        }
        bufferRow.Controls.Add(bufferLabel, 0, 0); bufferRow.Controls.Add(_buffer, 1, 0); bufferRow.Controls.Add(unit, 2, 0);
        Add(options, bufferRow);
        Localize(_exclusive, "使用独占输出", "Use exclusive output"); Add(options, _exclusive);
        var status = CreateCard("实时状态", "Live status", null, null);
        Add(status, Caption("输入电平", "Input level"));
        _meter.Margin = new(0, 2, 0, 4); Add(status, _meter);
        _stats.AutoSize = false; _stats.Dock = DockStyle.Top; _stats.Margin = new(0, 0, 0, 2);
        _stats.Font = new("Segoe UI", 9.5f); _stats.Padding = Padding.Empty; _stats.ForeColor = Theme.Ink;
        _stats.AutoEllipsis = true; _stats.Height = _stats.Font.Height + S(4);
        Add(status, _stats);
        _routeState.AutoSize = false; _routeState.Dock = DockStyle.Top; _routeState.Margin = new(0, 0, 0, 4);
        _routeState.Font = new("Segoe UI", 8.5f); _routeState.ForeColor = Theme.Muted; _routeState.Padding = Padding.Empty;
        _routeState.AutoEllipsis = true; _routeState.Height = _routeState.Font.Height * 3 + S(4);
        Add(status, _routeState);
        var details = MakeButton(T("查看诊断日志", "View activity log"), (_, _) => SetPage(true));
        Localize(details, "查看诊断日志", "View activity log"); ((AppButton)details).Tone = ButtonTone.Secondary;
        var detailsFlow = MakeFlow(details); detailsFlow.Margin = new(0, 2, 0, 0); Add(status, detailsFlow);
        _cards.AddRange([phone, route, options, status]);
        _viewport.Controls.AddRange(_cards.Cast<Control>().ToArray());
    }

    private void BuildLogPage()
    {
        var frame = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1, BackColor = Theme.Surface, Margin = Padding.Empty };
        frame.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) frame.RowStyles.Add(new(SizeType.AutoSize));
        frame.RowStyles.Add(new(SizeType.Percent, 100));
        var controls = MakeFlow(_refresh,
            MakeButton(T("蓝牙设置", "Bluetooth settings"), (_, _) => OpenBluetoothSettings()),
            MakeButton(T("清空显示", "Clear view"), (_, _) => _log.Clear()));
        ((Button)controls.Controls[1]).Tag = new LocalizedText("蓝牙设置", "Bluetooth settings");
        ((Button)controls.Controls[2]).Tag = new LocalizedText("清空显示", "Clear view");
        Localize(_refresh, "刷新设备", "Refresh devices");
        Localize(_logWrap, "自动换行", "Wrap lines"); Localize(_logFollow, "跟随最新日志", "Follow latest");
        _logWrap.Checked = _settings.LogWordWrap; _log.WordWrap = _logWrap.Checked;
        _logWrap.CheckedChanged += (_, _) => { _log.WordWrap = _logWrap.Checked; if (_logFollow.Checked) _log.ShowLatest(); SaveSelections(); };
        _logFollow.CheckedChanged += (_, _) => { if (_logFollow.Checked) _log.ShowLatest(); };
        _log.BrowseRequested += () => _logFollow.Checked = false;
        var viewOptions = MakeFlow(_logWrap, _logFollow);
        foreach (var check in new[] { _logWrap, _logFollow }) check.Margin = new(0, 9, 18, 0);
        _log.Font = new("Consolas", 9.5f); _log.BackColor = Theme.Surface; _log.ForeColor = Theme.Muted;
        _log.Margin = new(0, 12, 0, 0);
        frame.Controls.Add(Caption("运行记录与诊断信息", "Activity & diagnostic details"), 0, 0);
        frame.Controls.Add(controls, 0, 1); frame.Controls.Add(viewOptions, 0, 2);
        frame.Controls.Add(_log, 0, 3); _logsPage.Controls.Add(frame);
    }

    private void SetPage(bool logs)
    {
        _logsPage.Visible = logs; _viewport.Visible = !logs;
        _routeTab.Tone = logs ? ButtonTone.Quiet : ButtonTone.Primary;
        _logsTab.Tone = logs ? ButtonTone.Primary : ButtonTone.Quiet;
        if (!logs) LayoutCards();
        else if (_logFollow.Checked) _log.ShowLatest();
    }
    private void LayoutChrome()
    {
        if (!_layoutReady || _layingChrome) return;
        _layingChrome = true;
        try
        {
        int titleTop = S(12);
        _mark.SetBounds(S(24), titleTop, S(40), S(40));
        _title.Location = new(S(76), titleTop);
        // Use the font's actual preferred height, including CJK font fallback.
        int subtitleTop = titleTop + _title.PreferredSize.Height + S(4);
        _subtitle.Location = new(S(76), subtitleTop);
        int textBottom = subtitleTop + _subtitle.PreferredSize.Height;
        // Header and footer SizeChanged can fire at different stages of the same
        // table layout pass. Use their shared available width to avoid stale modes.
        int chromeWidth = _shell.ClientSize.Width;
        int navLeft = chromeWidth - S(24 + 224);
        bool inline = navLeft >= Math.Max(_title.Right, _subtitle.Right) + S(16);
        int navTop = inline ? S(24) : textBottom + S(8);
        if (!inline) navLeft = S(24);
        _routeTab.SetBounds(navLeft, navTop, S(102), S(32)); _routeTab.AutoSize = false;
        _logsTab.SetBounds(navLeft + S(110), navTop, S(114), S(32)); _logsTab.AutoSize = false;
        _shell.RowStyles[1].Height = Math.Max(textBottom, navTop + S(32)) + S(12);
        int fw = chromeWidth;
        bool narrowFooter = fw < S(640);
        _shell.RowStyles[3].Height = S(narrowFooter ? 100 : 64);
        int buttonTop = S(narrowFooter ? 48 : 12);
        int actionWidth = S(188);
        _action.SetBounds(fw - S(24) - actionWidth, buttonTop, actionWidth, S(40));
        _footerHint.SetBounds(S(24), S(narrowFooter ? 8 : 12), narrowFooter ? fw - S(48) : Math.Max(S(180), fw - actionWidth - S(64)), S(narrowFooter ? 34 : 40));
        }
        finally { _layingChrome = false; }
    }
    private void ScheduleCardLayout()
    {
        if (!_layoutReady || _layingOut || !_viewport.Visible) return;
        _layoutDirty = true;
        // Reflow once when the drag ends instead of re-measuring on every pixel.
        if (_resizingWindow) return;
        if (!_layoutTimer.Enabled) _layoutTimer.Start();
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!_layoutReady || _layingChrome) return;
        LayoutChrome();
        // Row styles changed from a child SizeChanged callback may have arrived
        // during a table pass. Apply the final chrome heights after form resizing.
        _shell.PerformLayout();
    }
    private void InvalidateCardMeasurements()
    {
        _lastContentWidth = -1; _lastViewportHeight = -1;
        foreach (var card in _cards) card.InvalidateMeasure();
    }
    private void LayoutCards(int pass = 0)
    {
        if (!_layoutReady || _layingOut || _cards.Count == 0) return;
        _layoutTimer.Stop(); _layoutDirty = false;
        int pad = S(24), verticalPad = S(12), gap = S(12);
        int scrollbar = SystemInformation.VerticalScrollBarWidth;
        // Reserve a stable scrollbar gutter. ClientSize itself shrinks when a vertical
        // scrollbar appears; recover that width so visibility cannot flip the layout.
        int fullWidth = _viewport.ClientSize.Width + (_viewport.VerticalScroll.Visible ? scrollbar : 0);
        int width = Math.Max(S(280), fullWidth - pad * 2 - scrollbar);
        int availableHeight = _viewport.ClientSize.Height;
        if (_lastContentWidth == width && _lastViewportHeight == availableHeight) return;
        _layingOut = true;
        _layoutPasses++;
        int oldY = -_viewport.AutoScrollPosition.Y;
        int anchor = _cards.FindIndex(c => c.Bottom > 0);
        int anchorTop = anchor < 0 ? 0 : _cards[anchor].Top;
        int targetY = oldY;
        _viewport.SuspendLayout();
        try
        {
            // Place in document coordinates, then restore the reader's position.
            // Keeping old negative child coordinates while changing the extent can
            // otherwise leave an empty tail or briefly create horizontal scrolling.
            _viewport.AutoScrollPosition = Point.Empty;
            bool columns = _twoColumns is null ? width >= S(850) : _twoColumns.Value ? width >= S(830) : width >= S(870);
            _twoColumns = columns;
            int cardWidth = columns ? (width - gap) / 2 : Math.Min(width, S(520));
            int[] heights = _cards.Select(c => c.MeasureHeight(cardWidth)).ToArray();
            void Place(int index, int x, int y)
            {
                _cards[index].SetBounds(x, y, cardWidth, heights[index]);
                _cards[index].DistributeExtraHeight();
            }
            int total;
            int topOffset;
            if (columns)
            {
                int firstRow = Math.Max(heights[0], heights[1]), secondRow = Math.Max(heights[2], heights[3]);
                int baseTotal = verticalPad * 2 + gap + firstRow + secondRow;
                // Grow cards only to a bounded amount; a much taller window then
                // centers the grid instead of pulling every card apart.
                int growth = Math.Min(Math.Max(0, availableHeight - baseTotal), S(160));
                int firstGrowth = growth / 2;
                firstRow += firstGrowth; secondRow += growth - firstGrowth;
                heights[0] = heights[1] = firstRow; heights[2] = heights[3] = secondRow;
                total = baseTotal + growth;
                topOffset = verticalPad + Math.Max(0, availableHeight - total) / 2;
                Place(0, pad, topOffset); Place(1, pad + cardWidth + gap, topOffset);
                Place(2, pad, topOffset + firstRow + gap); Place(3, pad + cardWidth + gap, topOffset + firstRow + gap);
            }
            else
            {
                int baseTotal = verticalPad * 2 + heights.Sum() + gap * (heights.Length - 1);
                int growth = Math.Min(Math.Max(0, availableHeight - baseTotal), S(40) * heights.Length);
                int each = growth / heights.Length, remainder = growth % heights.Length;
                for (int i = 0; i < heights.Length; i++) heights[i] += each + (i < remainder ? 1 : 0);
                total = baseTotal + growth;
                int y = verticalPad + Math.Max(0, availableHeight - total) / 2;
                int left = pad + (width - cardWidth) / 2;
                for (int i = 0; i < _cards.Count; i++) { Place(i, left, y); y += heights[i] + gap; }
                topOffset = verticalPad;
            }
            _viewport.AutoScrollMinSize = new(0, Math.Max(total, availableHeight));
            if (oldY > 0 && anchor >= 0) targetY = _cards[anchor].Top - anchorTop;
            _lastContentWidth = width;
            _lastViewportHeight = availableHeight;
        }
        finally
        {
            _viewport.ResumeLayout(true);
            _viewport.ScrollToY(targetY);
            _layingOut = false;
        }
        // Clearing horizontal scrolling changes the usable height. Recompute once
        // so the fill calculation uses the height the user actually sees.
        if (pass < 2 && _viewport.ClientSize.Height != availableHeight)
            LayoutCards(pass + 1);
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (!_layoutReady) return;
        _shell.RowStyles[0].Height = S(30); _shell.RowStyles[1].Height = S(100); _shell.RowStyles[3].Height = S(64);
        InvalidateCardMeasurements();
        LayoutChrome(); LayoutCards();
    }

    private static DeviceComboBox MakeCombo() => new DeviceComboBox { DisplayText = DisplayItem };
    private static string DisplayItem(object? item) => item is AudioEndpoint ep
        ? ep.Name + (ep.State == 2 ? T("  [已禁用]", "  [Disabled]") : ep.Flow == 1
            ? ep.IsActive ? T("  [就绪]", "  [Ready]") : T("  [等待音频]", "  [Waiting]") : "") : item?.ToString() ?? "";
    private static Button MakeButton(string text, EventHandler? click = null)
    {
        var button = new AppButton { Text = text };
        if (click is not null) button.Click += click;
        return button;
    }
    private static Label MakeLabel(string text) => new() { Text = text, AutoSize = true, UseMnemonic = false, Dock = DockStyle.Top, Padding = new(0, 1, 0, 1), Margin = new(0, 0, 0, 4) };
    private static Label Caption(string zh, string en)
    {
        var label = MakeLabel(T(zh, en)); label.ForeColor = Theme.Muted; label.Font = new("Segoe UI", 9);
        Localize(label, zh, en); return label;
    }
    private static void Localize(Control control, string zh, string en) { control.Tag = new LocalizedText(zh, en); control.Text = T(zh, en); }
    private static FlowLayoutPanel MakeFlow(params Control[] controls)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = true, Margin = new(0, 3, 0, 7) };
        flow.Controls.AddRange(controls); return flow;
    }
    private static SurfaceCard CreateCard(string zh, string en, string? descriptionZh, string? descriptionEn)
    {
        var card = new SurfaceCard();
        var title = MakeLabel(T(zh, en)); title.Font = new("Segoe UI", 12, FontStyle.Bold); Localize(title, zh, en);
        title.Margin = new(0, 0, 0, 6); Add(card, title);
        if (descriptionZh is not null) Add(card, Caption(descriptionZh, descriptionEn!));
        return card;
    }
    private static void Add(SurfaceCard card, Control control)
    {
        var content = card.Content; int row = content.RowCount++;
        content.RowStyles.Add(new(SizeType.AutoSize)); content.Controls.Add(control, 0, row);
        control.Anchor |= AnchorStyles.Left | AnchorStyles.Right;
        if (control is CheckBox) control.Margin = new(0, 4, 0, 7);
        card.TrackContent(control);
    }
    private static void AddField(SurfaceCard card, string zh, string en, Control control) { Add(card, Caption(zh, en)); Add(card, control); }

    private void ApplyLanguage()
    {
        _applyingLanguage = true;
        try
        {
            void Walk(Control parent)
            {
                foreach (Control control in parent.Controls)
                {
                    if (control.Tag is LocalizedText text) { control.Text = text.ToString(); control.AccessibleName = control.Text; }
                    Walk(control);
                }
            }
            Walk(this);
            void WalkMenu(ToolStripItemCollection items)
            {
                foreach (ToolStripItem item in items)
                {
                    if (item.Tag is LocalizedText text) item.Text = text.ToString();
                    if (item is ToolStripDropDownItem menu) WalkMenu(menu.DropDownItems);
                }
            }
            WalkMenu(_topBar.Items); WalkMenu(_trayMenu.Items);
            _zhItem.Checked = !English; _enItem.Checked = English;
            _tips.SetToolTip(_buffer, T("更小的预缓冲可减少等待，更大的预缓冲可容忍更多抖动。", "A smaller prebuffer reduces waiting; a larger one tolerates more jitter."));
            _tips.SetToolTip(_exclusive, T("独占期间，其他应用可能无法使用所选输出设备。", "Other applications may not be able to use this output while it is exclusive."));
            _toTrayItem.ToolTipText = T("音频继续运行，双击托盘图标可恢复窗口。", "Keep audio running. Double-click the tray icon to restore the window.");
            _closeToTray.ToolTipText = T("启用时，关闭窗口不影响音频。使用“退出”可结束程序。", "Closing the window keeps audio running. Use Exit to shut down the app.");
            _phones.AccessibleName = T("手机", "Phone"); _inputs.AccessibleName = T("手机输入", "Phone input");
            _outputs.AccessibleName = T("播放到", "Play through"); _volume.AccessibleName = T("路由音量", "Route volume");
            _buffer.AccessibleName = T("预缓冲毫秒数", "Prebuffer in milliseconds"); _meter.AccessibleName = T("输入电平", "Input level");
            _phones.Invalidate(); _inputs.Invalidate(); _outputs.Invalidate();
            InvalidateCardMeasurements();
            UpdateConnectionState(); UpdateStatus(); LayoutChrome(); LayoutCards();
        }
        finally { _applyingLanguage = false; }
    }
    private void AddMenu(string zh, string en, EventHandler click) => _trayMenu.Items.Add(new ToolStripMenuItem(T(zh, en), null, click) { Tag = new LocalizedText(zh, en) });
    private void HideToTray() { if (_preview) return; Hide(); ShowInTaskbar = false; }
    private void RequestExit() { _exitRequested = true; Close(); }

    private void PopulatePreview()
    {
        _binding = true;
        _phones.Items.Clear(); _inputs.Items.Clear(); _outputs.Items.Clear();
        var container = Guid.Empty;
        _phones.Items.Add(new BluetoothSource("preview-phone", T("示例手机", "Example Phone"), container)); _phones.SelectedIndex = 0;
        _endpoints = [new("preview-input", T("示例 A2DP 输入", "Example A2DP Input"), 1, 1, container), new("preview-output", T("示例输出设备", "Example Output"), 0, 1, null)];
        _inputs.Items.Add(_endpoints[0]); _inputs.SelectedIndex = 0;
        _outputs.Items.Add(_endpoints[1]); _outputs.SelectedIndex = 0;
        _binding = false;
        _connectionState.Text = T("已配对 · 示例手机", "Paired · Example Phone"); _connectionState.ForeColor = Theme.Muted;
        _badge.Text = T("就绪", "Ready"); _badge.Accent = Theme.Muted;
        _stats.Text = T("等待开始路由", "Ready to route");
        _routeState.Text = T("共享输出 · 独立音频路径\n界面预览不会连接、采集或播放音频。", "Shared output · Dedicated audio path\nThis preview does not connect, capture, or play audio.");
        _log.Text = T(
            "[19:42:08] 就绪。选择手机和输出设备后，点击下方主按钮即可自动连接并开始路由。\r\n" +
            "[19:42:11] 正在连接 示例手机…\r\n" +
            "[19:42:12] 蓝牙：已连接\r\n" +
            "[19:42:12] 设备已更新：1 个手机音源，1 个输入，2 个可用输出。\r\n" +
            "[19:42:13] 路由已启动：示例 A2DP 输入 → 示例输出设备\r\n" +
            "[19:42:13] 共享低周期 · 48000 Hz · 端点缓冲：输入 480 帧，输出 480 帧\r\n" +
            "[19:42:18] 音频已发送到目标输出；队列=24.8ms，欠载=0，暂停=0，漂移=+12.4ppm，丢帧=0",
            "[19:42:08] Ready. Choose your phone and output, then click the main button to connect and route.\r\n" +
            "[19:42:11] Connecting to Example Phone…\r\n" +
            "[19:42:12] Bluetooth: Connected\r\n" +
            "[19:42:12] Devices updated: 1 phone sources, 1 inputs, 2 available outputs.\r\n" +
            "[19:42:13] Route started: Example A2DP Input → Example Output\r\n" +
            "[19:42:13] Low-period shared · 48000 Hz · Device buffers: input 480 frames, output 480 frames\r\n" +
            "[19:42:18] Audio submitted to your output; queue=24.8ms, underruns=0, pauses=0, drift=+12.4ppm, dropped=0");
        _footerHint.Text = T("点击右侧按钮，自动连接手机并开始音频路由。", "Click the button to connect your phone and start routing.");
        _meter.Value = 0;
        _phones.Locked = _inputs.Locked = _outputs.Locked = false;
        UpdateButtons();
        LayoutCards();
    }

    internal void SetPreviewTitle(string title) => Text = title;

    internal void ApplyLivePreviewState()
    {
        if (!_preview) return;
        _connectionState.Text = T("已连接 · 示例手机", "Connected · Example Phone");
        _connectionState.ForeColor = Theme.Green;
        _badge.Text = T("正在路由", "Live");
        _badge.Accent = Theme.Green;
        _meter.Value = 620;
        _stats.Text = T("音频已发送到目标输出", "Audio submitted to your output");
        _routeState.Text = T(
            "共享低周期 · 48000 Hz · 预缓冲 25 ms\n端点缓冲：输入 480 帧，输出 480 帧",
            "Low-period shared · 48000 Hz · 25 ms prebuffer\nDevice buffers: input 480 frames, output 480 frames");
        _footerHint.Text = T("音频正在发送到所选设备。收起到托盘后仍会继续。", "Audio is going to your chosen device. It keeps playing in the tray.");
        _action.Text = T("停止路由", "Stop routing");
        ((AppButton)_action).Tone = ButtonTone.Secondary;
        _phones.Locked = _inputs.Locked = _outputs.Locked = true;
        _allInputs.Enabled = _buffer.Enabled = _exclusive.Enabled = false;
    }

    internal void RenderPreview(string path, bool logs, bool bottom, Size? canvasSize = null)
    {
        SetPage(logs); PerformLayout(); LayoutChrome(); LayoutCards();
        if (!logs && !bottom) _viewport.ScrollToY(0);
        if (bottom && !logs) _viewport.ScrollControlIntoView(_cards[^1]);
        Application.DoEvents();
        using var clientBitmap = new Bitmap(Math.Max(1, _shell.Width), Math.Max(1, _shell.Height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        _shell.DrawToBitmap(clientBitmap, new Rectangle(0, 0, clientBitmap.Width, clientBitmap.Height));
        using var windowBitmap = ComposeModernWindowFrame(clientBitmap);
        using var finalBitmap = canvasSize is Size target
            ? ComposeStudioCanvas(windowBitmap, target)
            : ComposeTightFramedShot(windowBitmap);
        finalBitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        if (_footer.Bottom > ClientSize.Height || _action.Right > _footer.Width) throw new InvalidOperationException("Footer controls are outside the window.");
        if (_footerHint.Bounds.IntersectsWith(_action.Bounds))
            throw new InvalidOperationException("Footer hint overlaps routing action button.");
        if (_helpMenu.Bounds.Right > _topBar.Items[^1].Bounds.Left)
            throw new InvalidOperationException("Top bar controls overlap.");
        if (_subtitle.Top < _title.Bottom || _subtitle.Bounds.IntersectsWith(_routeTab.Bounds) || _subtitle.Bounds.IntersectsWith(_logsTab.Bounds))
            throw new InvalidOperationException("Header text overlaps adjacent controls.");
        if (logs && _log.ClientSize.Height < 40) throw new InvalidOperationException("The log viewport is not accessible.");
        if (bottom && !logs && _cards[^1].Bottom > _viewport.ClientSize.Height + 2)
            throw new InvalidOperationException("The final card cannot be scrolled into view.");
        File.WriteAllText(path + ".layout.json", System.Text.Json.JsonSerializer.Serialize(new
        {
            Language = UiText.Language, Appearance = Theme.Dark ? "dark" : "light", Window = new { Width, Height },
            Output = new { finalBitmap.Width, finalBitmap.Height }, Dpi = DeviceDpi,
            FooterVisible = _footer.Bottom <= ClientSize.Height,
            VerticalScroll = _viewport.VerticalScroll.Visible,
            Columns = _cards[0].Top == _cards[1].Top ? 2 : 1,
            ActionText = _action.Text, TrayText = _toTrayItem.Text, ExitText = _exitItem.Text,
            Cards = _cards.Select(c => new { c.Left, c.Top, c.Width, c.Height })
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private Bitmap ComposeModernWindowFrame(Bitmap client)
    {
        int titleHeight = S(34);
        int radius = S(10);
        int width = client.Width + 2;
        int height = titleHeight + client.Height + 2;
        var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using var clipPath = CreateRoundedRect(new RectangleF(0.5f, 0.5f, width - 1f, height - 1f), radius);
        g.SetClip(clipPath);

        Color titleBg = Theme.Dark ? Color.FromArgb(25, 25, 25) : Color.White;
        Color titleInk = Theme.Dark ? Color.FromArgb(232, 232, 232) : Color.FromArgb(32, 32, 32);
        Color glyphInk = Theme.Dark ? Color.FromArgb(212, 212, 212) : Color.FromArgb(42, 42, 42);
        Color borderColor = Theme.Dark ? Color.FromArgb(72, 72, 72) : Color.FromArgb(204, 206, 210);

        using (var bgBrush = new SolidBrush(titleBg))
            g.FillRectangle(bgBrush, 0, 0, width, height);

        // Draw client area below modern flat title bar.
        g.DrawImageUnscaled(client, 1, titleHeight + 1);

        // App icon (16 px) + title text on left of title bar.
        int iconSize = S(16);
        int iconX = S(14);
        int iconY = 1 + (titleHeight - iconSize) / 2;
        if (_mark.Image is not null)
            g.DrawImage(_mark.Image, new Rectangle(iconX, iconY, iconSize, iconSize));

        using var titleFont = new Font("Segoe UI", 9f, FontStyle.Regular);
        var titleRect = new Rectangle(iconX + iconSize + S(10), 1, Math.Max(40, width - S(190)), titleHeight);
        TextRenderer.DrawText(g, Text, titleFont, titleRect, titleInk, titleBg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        // Modern Windows 11 crisp 1px vector caption glyphs (minimize, maximize, close).
        int btnW = S(46);
        int glyph = S(10);
        int cy = 1 + titleHeight / 2;
        using var glyphPen = new Pen(glyphInk, Math.Max(1f, DeviceDpi / 96f));
        int minCx = width - 1 - btnW * 3 + btnW / 2;
        int maxCx = width - 1 - btnW * 2 + btnW / 2;
        int closeCx = width - 1 - btnW + btnW / 2;

        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        g.DrawLine(glyphPen, minCx - glyph / 2, cy, minCx + glyph / 2, cy);
        g.DrawRectangle(glyphPen, maxCx - glyph / 2, cy - glyph / 2, glyph - 1, glyph - 1);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int half = glyph / 2;
        g.DrawLine(glyphPen, closeCx - half, cy - half, closeCx + half, cy + half);
        g.DrawLine(glyphPen, closeCx + half, cy - half, closeCx - half, cy + half);

        g.ResetClip();
        using var borderPen = new Pen(borderColor, 1f);
        g.DrawPath(borderPen, clipPath);
        return bitmap;
    }

    private Bitmap ComposeTightFramedShot(Bitmap window)
    {
        int padX = S(22), padTop = S(16), padBottom = S(30);
        int radius = S(10);
        var canvas = new Bitmap(window.Width + padX * 2, window.Height + padTop + padBottom, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(canvas);
        g.Clear(Color.Transparent);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        DrawSoftWindowShadow(g, new RectangleF(padX, padTop, window.Width, window.Height), radius, Theme.Dark ? 1.25f : 1.0f);
        g.DrawImageUnscaled(window, padX, padTop);
        return canvas;
    }

    private Bitmap ComposeStudioCanvas(Bitmap window, Size target)
    {
        var canvas = new Bitmap(target.Width, target.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(canvas);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

        // Opaque minimalist monochrome studio gradient matching the app's visual identity.
        Color topLeft = Theme.Dark ? Color.FromArgb(20, 21, 24) : Color.FromArgb(245, 246, 248);
        Color bottomRight = Theme.Dark ? Color.FromArgb(10, 11, 13) : Color.FromArgb(228, 231, 236);
        using (var bgBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
            new Rectangle(0, 0, target.Width, target.Height), topLeft, bottomRight, 135f))
        {
            g.FillRectangle(bgBrush, 0, 0, target.Width, target.Height);
        }

        // Subtle radial studio ambient glow centered behind the floating window.
        using (var glowPath = new System.Drawing.Drawing2D.GraphicsPath())
        {
            glowPath.AddEllipse(-target.Width * 0.1f, -target.Height * 0.1f, target.Width * 1.2f, target.Height * 1.2f);
            using var glow = new System.Drawing.Drawing2D.PathGradientBrush(glowPath)
            {
                CenterColor = Theme.Dark ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(120, 255, 255, 255),
                SurroundColors = [Color.Transparent]
            };
            g.FillEllipse(glow, -target.Width * 0.1f, -target.Height * 0.1f, target.Width * 1.2f, target.Height * 1.2f);
        }

        // Fit floating window cleanly with generous studio breathing room (top-weighted slightly per Store guidelines).
        float maxW = target.Width * 0.80f;
        float maxH = target.Height * 0.84f;
        float scale = Math.Min(maxW / window.Width, maxH / window.Height);
        scale = Math.Min(scale, 1.45f);
        int drawW = (int)Math.Round(window.Width * scale);
        int drawH = (int)Math.Round(window.Height * scale);
        int drawX = (target.Width - drawW) / 2;
        int drawY = (int)Math.Round((target.Height - drawH) * 0.48f);

        float scaledRadius = S(10) * scale;
        DrawSoftWindowShadow(g, new RectangleF(drawX, drawY, drawW, drawH), scaledRadius, Theme.Dark ? 1.5f : 1.0f);
        g.DrawImage(window, new Rectangle(drawX, drawY, drawW, drawH));

        // Flatten alpha channel to 255 everywhere so Store uploads are strictly opaque PNGs.
        var opaque = new Bitmap(target.Width, target.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var og = Graphics.FromImage(opaque)) og.DrawImageUnscaled(canvas, 0, 0);
        canvas.Dispose();
        return opaque;
    }

    private static void DrawSoftWindowShadow(Graphics g, RectangleF rect, float radius, float intensity)
    {
        for (int i = 18; i >= 1; i--)
        {
            float spread = i * 1.35f;
            float offsetY = i * 0.55f;
            int alpha = Math.Clamp((int)Math.Round((19 - i) * 0.95f * intensity), 1, 28);
            var shadowRect = new RectangleF(rect.X - spread * 0.7f, rect.Y + offsetY - spread * 0.35f,
                rect.Width + spread * 1.4f, rect.Height + spread * 1.25f);
            using var path = CreateRoundedRect(shadowRect, radius + spread * 0.5f);
            using var brush = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0));
            g.FillPath(brush, path);
        }
    }

    private static System.Drawing.Drawing2D.GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
    internal void CheckPreviewResize(string path)
    {
        Size original = Size;
        var samples = new List<object>();
        foreach (int width in new[] { 480, 540, 640, 720, 760, 900, 940, 980, 1120, 1400, 980, 940, 900, 640, 480, 1120 })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Size = new(width, 700); Application.DoEvents(); LayoutCards();
            watch.Stop();
            if (_twoColumns == true && (_cards[0].Bottom != _cards[1].Bottom || _cards[2].Top != _cards[3].Top || _cards[2].Bottom != _cards[3].Bottom))
                throw new InvalidOperationException("Card rows are not aligned.");
            if (_viewport.HorizontalScroll.Visible) throw new InvalidOperationException($"Unexpected horizontal scrolling at {width}: viewport {_viewport.ClientSize}, cards {string.Join(';', _cards.Select(c => c.Bounds))}.");
            if (_cards.Any(c => c.Content.Bottom > c.Height - c.Padding.Bottom)) throw new InvalidOperationException("Card content is clipped.");
            samples.Add(new { Width = width, Columns = _twoColumns == true ? 2 : 1, Milliseconds = watch.Elapsed.TotalMilliseconds });
        }
        int before = _cards.Sum(c => c.MeasureCount);
        for (int i = 0; i < 20; i++) { Height = 680 + i * 5; Application.DoEvents(); LayoutCards(); }
        int heightOnlyMeasurements = _cards.Sum(c => c.MeasureCount) - before;
        if (heightOnlyMeasurements != 0) throw new InvalidOperationException("Height-only resizing remeasured cards.");
        Size = new(1024, 1300); Application.DoEvents(); LayoutCards();
        int topGap = _cards.Min(c => c.Top), bottomGap = _viewport.ClientSize.Height - _cards.Max(c => c.Bottom);
        if (_viewport.VerticalScroll.Visible || Math.Abs(topGap - bottomGap) > S(24))
            throw new InvalidOperationException($"A tall window must center a bounded card grid instead of leaving a one-sided gap: viewport={_viewport.ClientSize}, gaps={topGap}/{bottomGap}, cards={string.Join(';', _cards.Select(c => c.Bounds))}.");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new { Samples = samples, HeightOnlyMeasurements = heightOnlyMeasurements, LayoutPasses = _layoutPasses }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Size = original; Application.DoEvents(); LayoutCards();
    }
    internal void LockSelectorsForPreview() => _phones.Locked = _inputs.Locked = _outputs.Locked = true;
    internal void SwitchPreviewLanguage(string language)
    {
        ChangeLanguage(language);
        PopulatePreview();
    }
    internal void DisposePreview()
    {
        _layoutTimer.Dispose(); _tray.Dispose(); _timer.Dispose(); _meterTimer.Dispose(); _tips.Dispose(); _router.Dispose(); _lifetime.Dispose(); _mark.Image?.Dispose();
        _allowClose = true; Close();
    }
}
