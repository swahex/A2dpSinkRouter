using System.Diagnostics;
using A2dpSinkRouter.Audio;
using A2dpSinkRouter.Bluetooth;
using A2dpSinkRouter.Infrastructure;
using A2dpSinkRouter.UI;
using static A2dpSinkRouter.Infrastructure.UiText;

namespace A2dpSinkRouter;

internal sealed partial class MainForm : Form
{
    private readonly BluetoothService _bluetooth = new();
    private readonly AudioRouter _router = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Settings _settings;
    private readonly DeviceComboBox _phones = MakeCombo();
    private readonly DeviceComboBox _inputs = MakeCombo();
    private readonly DeviceComboBox _outputs = MakeCombo();
    private readonly Button _connect = MakeButton("手动连接 / 重连");
    private readonly Button _disconnect = MakeButton("断开");
    private readonly Button _refresh = MakeButton("刷新设备");
    private readonly Button _action = MakeButton("连接并开始路由");
    private readonly CheckBox _allInputs = new ThemedCheckBox { Text = "显示其他输入设备" };
    private readonly ToolStripMenuItem _reconnect = new() { CheckOnClick = true };
    private readonly ToolStripMenuItem _checkUpdatesOnStart = new() { CheckOnClick = true };
    private readonly CheckBox _mute = new ThemedCheckBox { Text = "静音" };
    private readonly CheckBox _exclusive = new ThemedCheckBox { Text = "独占输出（运行时占用此设备）" };
    private readonly NumericUpDown _buffer = new() { Minimum = 5, Maximum = 100, Value = 25, Width = 75 };
    private readonly VolumeSlider _volume = new();
    private readonly Label _volumeText = new() { AutoSize = true, Text = "100%", Padding = new(0, 6, 12, 0) };
    private readonly Label _connectionState = MakeLabel("手机未连接");
    private readonly Label _routeState = MakeLabel("路由已停止");
    private readonly Label _stats = MakeLabel("等待开始路由");
    private readonly LevelMeter _meter = new();
    private readonly LogView _log = new();
    private readonly CheckBox _logWrap = new ThemedCheckBox();
    private readonly CheckBox _logFollow = new ThemedCheckBox { Checked = true };
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _meterTimer = new() { Interval = 16 };
    private long _lastMeterUpdate = Stopwatch.GetTimestamp();
    private float _displayPeak;
    private List<AudioEndpoint> _endpoints = [];
    private bool _binding, _busy, _closing, _allowClose;
    private string? _sourceId;
    private string? _lastRouteError;
    private Task _operation = Task.CompletedTask;
    private Task _updateCheck = Task.CompletedTask;
    private DateTime _lastTelemetry = DateTime.MinValue;
    private long _loggedUnderruns, _loggedPauses;
    // Current log plus one rotated file keeps the data folder under about 2 MB.
    private const long MaxLogBytes = 1_000_000;
    private readonly RouteStartGate _routeStart = new();
    private Task<List<AudioEndpoint>>? _endpointScan;
    private Task _endpointMonitor = Task.CompletedTask;
    private DateTime _nextEndpointCheck = DateTime.MinValue;
    private string? _endpointMonitorError;
    private string? _waitingMessage;
    private readonly bool _preview;
    private bool _exitRequested;
    private CancellationTokenSource? _connectCancellation;
    private int _connectAttempt, _connectMaxAttempts = ConnectionController.DefaultMaxAttempts;
    private bool _routeStreamedAudio, _reviewPromptShownThisSession, _checkingUpdates;
    private readonly Dictionary<string, string> _lastBluetoothStates = new();

    public MainForm(bool preview = false, string? previewLanguage = null)
    {
        _preview = preview;
        string? loadError = null;
        try { _settings = preview ? new Settings() : Settings.Load(); }
        catch (Exception ex) { _settings = new(); loadError = ex.Message; }
        if (!preview && _settings.FirstSeenUtc is null)
        {
            _settings.FirstSeenUtc = DateTime.UtcNow;
            try { _settings.Save(); } catch { }
        }
        UiText.Language = previewLanguage ?? _settings.Language;
        Theme.Dark = _settings.Appearance == "dark";
        Text = $"A2DP Sink Router {typeof(MainForm).Assembly.GetName().Version?.ToString(3)}";
        DoubleBuffered = true;
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Size = new(1024, 720); MinimumSize = new(480, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new("Segoe UI", 10);
        BackColor = Theme.Background; ForeColor = Theme.Ink;
        using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("App.Icon")!)
        using (var embeddedIcon = new Icon(iconStream)) Icon = (Icon)embeddedIcon.Clone();
        BuildLayout();
        _allInputs.Checked = _settings.ShowAllInputs;
        _reconnect.Checked = _settings.ReconnectOnStart;
        _checkUpdatesOnStart.Checked = _settings.CheckUpdatesOnStart;
        _buffer.Value = _settings.BufferMs;
        _volume.Value = _settings.Volume;
        _mute.Checked = _settings.Muted;
        _exclusive.Checked = _settings.ExclusiveOutput;
        _closeToTray.Checked = _settings.CloseToTray;
        UpdateVolume();
        AddMenu("打开控制面板", "Open control panel", (_, _) => ShowPanel());
        AddMenu("停止路由 / 取消等待", "Stop route / cancel waiting", (_, _) =>
        {
            if (_connectCancellation is not null) { _connectCancellation.Cancel(); return; }
            BeginOperation(() => StopRouteAsync(promptReview: true));
        });
        AddMenu("蓝牙设置", "Bluetooth settings", (_, _) => OpenBluetoothSettings());
        _trayMenu.Items.Add(new ToolStripSeparator());
        AddMenu("退出", "Exit", (_, _) => RequestExit());
        _tray = new NotifyIcon { Icon = Icon, Text = "A2DP Sink Router", ContextMenuStrip = _trayMenu, Visible = !preview };
        _tray.DoubleClick += (_, _) => ShowPanel();
        _connect.Click += (_, _) => BeginOperation(ConnectOnlyAsync);
        _disconnect.Click += (_, _) =>
        {
            if (_connectCancellation is not null) { _connectCancellation.Cancel(); return; }
            BeginOperation(async () =>
            {
                await StopRouteAsync();
                if (_phones.SelectedItem is BluetoothSource phone) await _bluetooth.DisconnectAsync(phone.Id);
                UpdateConnectionState();
            });
        };
        _refresh.Click += (_, _) => BeginOperation(RefreshDevicesAsync);
        _action.Click += (_, _) =>
        {
            if (_connectCancellation is not null) { _connectCancellation.Cancel(); return; }
            if (_router.Status.Running || _routeStart.Requested is not null)
                BeginOperation(() => StopRouteAsync(promptReview: true));
            else
                BeginOperation(ConnectAndStartRouteAsync);
        };
        _phones.SelectedIndexChanged += (_, _) => SourceChanged();
        _inputs.SelectedIndexChanged += (_, _) => { if (!_binding && !_closing) UpdateButtons(); };
        _allInputs.CheckedChanged += (_, _) => { if (!_binding) { BindInputs((_inputs.SelectedItem as AudioEndpoint)?.Id); UpdateButtons(); } };
        _volume.ValueChanged += (_, _) => UpdateVolume();
        _mute.CheckedChanged += (_, _) => UpdateVolume();
        _closeToTray.CheckedChanged += (_, _) => SaveSelections();
        _reconnect.CheckedChanged += (_, _) => SaveSelections();
        _checkUpdatesOnStart.CheckedChanged += (_, _) => SaveSelections();
        _bluetooth.StateChanged += (id, state) =>
        {
            if (_closing || !IsHandleCreated) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (_closing) return;
                    string current = _bluetooth.State(id);
                    if (!_lastBluetoothStates.TryGetValue(id, out var last) || last != current)
                    {
                        _lastBluetoothStates[id] = current;
                        Log(F("蓝牙：{0}", "Bluetooth: {0}", Connection(current)));
                    }
                    UpdateConnectionState();
                    UpdateButtons();
                    _nextEndpointCheck = DateTime.MinValue;
                });
            }
            catch (InvalidOperationException) { }
        };
        _bluetooth.AttemptChanged += (_, attempt, maxAttempts) =>
        {
            if (_closing || !IsHandleCreated) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (_closing) return;
                    _connectAttempt = attempt;
                    _connectMaxAttempts = maxAttempts;
                    UpdateConnectionState();
                    UpdateStatus();
                });
            }
            catch (InvalidOperationException) { }
        };
        _timer.Tick += (_, _) =>
        {
            UpdateStatus();
            if (!_busy && !_closing && !_resizingWindow && _endpointMonitor.IsCompleted && DateTime.UtcNow >= _nextEndpointCheck)
            {
                _nextEndpointCheck = DateTime.UtcNow.AddSeconds(1);
                _endpointMonitor = MonitorEndpointsAsync();
            }
        };
        _meterTimer.Tick += (_, _) =>
        {
            long now = Stopwatch.GetTimestamp();
            double elapsed = Stopwatch.GetElapsedTime(_lastMeterUpdate, now).TotalSeconds;
            _lastMeterUpdate = now;
            float peak = _router.ReadMeterPeak();
            // Immediate attack, time-based release, independent of UI timer jitter.
            _displayPeak = _router.Running ? Math.Max(peak, _displayPeak * (float)Math.Exp(-elapsed / 0.12)) : 0;
            _meter.Value = Math.Clamp((int)(_displayPeak * 1000), 0, 1000);
        };
        _bluetooth.Diagnostic += message =>
        {
            if (_closing || !IsHandleCreated) return;
            try { BeginInvoke(() => { if (!_closing) Log(Engine(message)); }); }
            catch (InvalidOperationException) { }
        };
        if (!preview) { _timer.Start(); _meterTimer.Start(); }
        Resize += (_, _) => { if (!preview && WindowState == FormWindowState.Minimized) HideToTray(); };
        FormClosing += OnClosing;
        Shown += (_, _) =>
        {
            if (preview) { PopulatePreview(); return; }
            var area = Screen.FromControl(this).WorkingArea;
            Size = new(Math.Min(Width, area.Width - 24), Math.Min(Height, area.Height - 24));
            BeginOperation(async () =>
            {
                await RefreshDevicesAsync();
                if (_reconnect.Checked && _phones.SelectedItem is BluetoothSource) await ConnectOnlyAsync();
            });
            _updateCheck = CheckForUpdatesOnStartupAsync();
        };
        ApplyLanguage();
        ApplyAppearance();
        Log(T("就绪。选择手机和输出设备后，点击下方主按钮即可自动连接并开始路由。", "Ready. Choose your phone and output, then click the main button to connect and route."));
        if (loadError is not null) Log(F("配置读取失败，已使用默认值：{0}", "Could not load settings; using defaults: {0}", loadError));
        UpdateButtons();
    }

    private void BeginOperation(Func<Task> action)
    {
        if (_busy || _closing) return;
        _operation = ExecuteAsync(action);
    }
    private async Task ExecuteAsync(Func<Task> action)
    {
        _busy = true; UpdateButtons();
        try { await action(); }
        catch (OperationCanceledException) { if (!_closing) Log(T("操作已取消或连接超时。", "The operation was cancelled or the connection timed out.")); }
        catch (Exception ex)
        {
            Log(ex is PlaybackOpenException
                ? F("操作失败：{0}", "Operation failed: {0}", Engine(ex.Message))
                : F("操作失败：{0} (0x{1:X8})", "Operation failed: {0} (0x{1:X8})", Engine(ex.Message), ex.HResult));
            if (!_closing) MessageBox.Show(this, Engine(ex.Message), T("操作失败", "Operation failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _busy = false; if (!_closing) { UpdateButtons(); UpdateStatus(); } }
    }

    private async Task RefreshDevicesAsync()
    {
        string? phoneId = (_phones.SelectedItem as BluetoothSource)?.Id ?? _settings.LastBluetoothId;
        string? inputId = (_inputs.SelectedItem as AudioEndpoint)?.Id ?? _settings.InputId;
        string? outputId = (_outputs.SelectedItem as AudioEndpoint)?.Id ?? _settings.OutputId;
        var endpointsTask = ScanEndpointsAsync();
        var phonesTask = _bluetooth.DiscoverAsync(_lifetime.Token);
        await Task.WhenAll(endpointsTask, phonesTask);
        if (_closing) return;
        _endpoints = endpointsTask.Result;
        _binding = true;
        try
        {
            _phones.Items.Clear(); _phones.Items.AddRange(phonesTask.Result.Cast<object>().ToArray());
            _phones.SelectedItem = _phones.Items.Cast<BluetoothSource>().FirstOrDefault(p => p.Id == phoneId);
            if (_phones.SelectedIndex < 0 && phoneId is null && _phones.Items.Count == 1) _phones.SelectedIndex = 0;
            _sourceId = (_phones.SelectedItem as BluetoothSource)?.Id;
            _outputs.Items.Clear(); _outputs.Items.AddRange(_endpoints.Where(e => e.Flow == 0 && e.IsActive).Cast<object>().ToArray());
            _outputs.SelectedItem = _outputs.Items.Cast<AudioEndpoint>().FirstOrDefault(e => e.Id == outputId);
        }
        finally { _binding = false; }
        if (_sourceId is not null && _settings.Routes.TryGetValue(_sourceId, out var saved))
        {
            inputId ??= saved.InputId;
            if (outputId is null) _outputs.SelectedItem = _outputs.Items.Cast<AudioEndpoint>().FirstOrDefault(e => e.Id == saved.OutputId);
        }
        BindInputs(inputId);
        UpdateConnectionState();
        Log(F("设备已更新：{0} 个手机音源，{1} 个输入，{2} 个可用输出。", "Devices updated: {0} phone sources, {1} inputs, {2} available outputs.", _phones.Items.Count, _inputs.Items.Count, _outputs.Items.Count));
    }

    private async Task<List<AudioEndpoint>> ScanEndpointsAsync()
    {
        // Coalesce overlapping manual refresh, monitoring, and start checks. Called
        // from the UI thread; only the read-only enumeration runs on a worker.
        var scan = _endpointScan ??= Task.Run(EndpointCatalog.Enumerate, _lifetime.Token);
        try { return await scan; }
        finally { if (ReferenceEquals(_endpointScan, scan)) _endpointScan = null; }
    }

    private void ApplyEndpointSnapshot(List<AudioEndpoint> endpoints)
    {
        if (_endpoints.SequenceEqual(endpoints)) return;
        string? inputId = _routeStart.Requested?.InputId ?? (_inputs.SelectedItem as AudioEndpoint)?.Id ?? SavedEndpointId(true);
        string? outputId = _routeStart.Requested?.OutputId ?? (_outputs.SelectedItem as AudioEndpoint)?.Id ?? SavedEndpointId(false);
        _endpoints = endpoints;
        _binding = true;
        try
        {
            _outputs.BeginUpdate(); _inputs.BeginUpdate();
            _outputs.Items.Clear();
            _outputs.Items.AddRange(endpoints.Where(e => e.Flow == 0 && e.IsActive).Cast<object>().ToArray());
            _outputs.SelectedItem = _outputs.Items.Cast<AudioEndpoint>().FirstOrDefault(e => e.Id == outputId);
            BindInputs(inputId);
        }
        finally { _outputs.EndUpdate(); _inputs.EndUpdate(); _binding = false; }
    }

    private string? SavedEndpointId(bool input)
    {
        if (_sourceId is not null)
            return _settings.Routes.TryGetValue(_sourceId, out var route) ? input ? route.InputId : route.OutputId : null;
        return input ? _settings.InputId : _settings.OutputId;
    }

    private async Task MonitorEndpointsAsync()
    {
        try
        {
            var endpoints = await ScanEndpointsAsync();
            if (_closing || _busy || _resizingWindow) return;
            ApplyEndpointSnapshot(endpoints);
            _endpointMonitorError = null;
            if (_routeStart.Requested is not null)
            {
                var readiness = GetRouteReadiness();
                SetWaitingMessage(readiness);
                if (readiness == RouteReadiness.Ready) BeginOperation(TryStartPendingRouteAsync);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_closing && _endpointMonitorError != ex.Message)
            {
                _endpointMonitorError = ex.Message;
                Log(F("设备更新失败，将自动重试：{0}", "Could not update devices; retrying automatically: {0}", Engine(ex.Message)));
            }
        }
    }

    private RouteReadiness GetRouteReadiness() => _routeStart.Evaluate(id => _endpoints.Any(e => e.Id == id && e.IsActive));
    private void SetWaitingMessage(RouteReadiness readiness)
    {
        var input = _endpoints.FirstOrDefault(e => e.Id == _routeStart.Requested?.InputId);
        string? message = readiness switch
        {
            RouteReadiness.WaitingForInput when input?.State == 2 => T("所选输入已禁用；启用后会自动开始。", "The input is disabled. Routing will start when it is enabled."),
            RouteReadiness.WaitingForInput when input is not null && !input.IsA2dp => T("等待输入设备就绪，就绪后会自动开始。", "Waiting for the input device. Routing will start when it is ready."),
            RouteReadiness.WaitingForInput => T("等待手机播放音频，输入就绪后会自动开始。", "Play audio on your phone. Routing will start when the input is ready."),
            RouteReadiness.WaitingForOutput => T("等待所选输出设备，就绪后会自动开始。", "Waiting for the selected output. Routing will start when it is ready."),
            RouteReadiness.Ready => T("输入和输出已就绪，正在启动…", "Devices ready. Starting the route…"),
            _ => null
        };
        if (message != _waitingMessage && message is not null) Log(message);
        _waitingMessage = message;
    }

    private void BindInputs(string? id)
    {
        _inputs.Items.Clear();
        var selectedPhone = _phones.SelectedItem as BluetoothSource;
        var inputs = _endpoints.Where(e => e.Flow == 1 && (e.IsA2dp || (_allInputs.Checked && e.IsActive))).ToArray();
        _inputs.Items.AddRange(inputs.Cast<object>().ToArray());
        _inputs.SelectedItem = inputs.FirstOrDefault(e => e.Id == id);
        if (_inputs.SelectedIndex < 0 && id is null && selectedPhone?.ContainerId is Guid container && container != Guid.Empty &&
            container != new Guid("00000000-0000-0000-ffff-ffffffffffff"))
        {
            var matches = inputs.Where(e => e.IsA2dp && e.ContainerId == container).ToArray();
            if (matches.Length == 1) _inputs.SelectedItem = matches[0];
        }
    }

    private void SourceChanged()
    {
        if (_binding || _closing) return;
        SaveSelections();
        _sourceId = (_phones.SelectedItem as BluetoothSource)?.Id;
        SavedRoute? route = null;
        if (_sourceId is not null) _settings.Routes.TryGetValue(_sourceId, out route);
        BindInputs(route?.InputId);
        _outputs.SelectedItem = _outputs.Items.Cast<AudioEndpoint>().FirstOrDefault(e => e.Id == route?.OutputId);
        UpdateConnectionState();
        UpdateButtons();
    }

    private bool ShouldAutoConnectBeforeRoute()
    {
        if (_phones.SelectedItem is not BluetoothSource phone) return false;
        if (_inputs.SelectedItem is AudioEndpoint input && !input.IsA2dp) return false;
        if (_preview) return true;
        return _bluetooth.State(phone.Id) != "已连接";
    }

    private async Task ConnectPhoneCoreAsync(BluetoothSource phone, CancellationToken cancellation)
    {
        Log(F("正在连接 {0}…", "Connecting to {0}…", phone.Name));
        _connectAttempt = 1;
        _connectMaxAttempts = ConnectionController.DefaultMaxAttempts;
        UpdateButtons();
        await _bluetooth.ConnectAsync(phone, cancellation);
        if (_closing) return;
        await RefreshDevicesAsync();
        _nextEndpointCheck = DateTime.MinValue;
    }

    private async Task ConnectOnlyAsync()
    {
        var phone = _phones.SelectedItem as BluetoothSource ?? throw new InvalidOperationException(T("请先选择已配对的手机。", "Select a paired phone first."));
        SaveSelections();
        await StopRouteAsync();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _connectCancellation = cancellation;
        UpdateButtons();
        try { await ConnectPhoneCoreAsync(phone, cancellation.Token); }
        finally { _connectCancellation = null; _connectAttempt = 0; if (!_closing) { UpdateButtons(); UpdateStatus(); } }
        if (_closing) return;
        Log(T("手机已连接。点击主按钮开始路由，再在手机播放音频即可。", "Phone connected. Click the main button to start routing, then play audio on your phone."));
    }

    private async Task ConnectAndStartRouteAsync()
    {
        if (_outputs.SelectedItem is not AudioEndpoint && SavedEndpointId(false) is null)
            throw new InvalidOperationException(T("请选择目标输出设备。", "Select an output device."));

        if (ShouldAutoConnectBeforeRoute())
        {
            var phone = _phones.SelectedItem as BluetoothSource
                ?? throw new InvalidOperationException(T("请先选择已配对的手机。", "Select a paired phone first."));
            SaveSelections();
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _connectCancellation = cancellation;
            UpdateButtons();
            try
            {
                await ConnectPhoneCoreAsync(phone, cancellation.Token);
                if (_closing) return;
                // Wait briefly for Windows to expose the phone's A2DP capture endpoint if not matched immediately.
                for (int i = 0; i < 5 && _inputs.SelectedItem is null && SavedEndpointId(true) is null && !_closing; i++)
                {
                    await Task.Delay(300, cancellation.Token);
                    ApplyEndpointSnapshot(await ScanEndpointsAsync());
                }
            }
            finally { _connectCancellation = null; _connectAttempt = 0; if (!_closing) { UpdateButtons(); UpdateStatus(); } }
            if (_closing) return;
            if (_inputs.SelectedItem is null && SavedEndpointId(true) is null)
            {
                string hint = T(
                    "手机已连接，但未能自动匹配 A2DP 输入。请在“音频路径”中手动选择输入设备，然后再次点击开始路由。",
                    "Phone connected, but no A2DP input matched automatically. Select the input in Audio path, then start routing again.");
                Log(hint);
                MessageBox.Show(this, hint, T("需要选择输入设备", "Input selection required"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }
        await StartRouteAsync();
    }

    private async Task StartRouteAsync()
    {
        string inputId = (_inputs.SelectedItem as AudioEndpoint)?.Id ?? SavedEndpointId(true)
            ?? throw new InvalidOperationException(T("请选择手机的 A2DP 输入设备。", "Select your phone's A2DP input."));
        string outputId = (_outputs.SelectedItem as AudioEndpoint)?.Id ?? SavedEndpointId(false)
            ?? throw new InvalidOperationException(T("请选择目标输出设备。", "Select an output device."));
        SaveSelections();
        _lastRouteError = null;
        // Register intent before refreshing. Do not reject a cached UNPLUGGED state:
        // Some A2DP inputs remain inactive until the remote source starts streaming.
        _routeStart.Request(new(inputId, outputId, (int)_buffer.Value, _exclusive.Checked));
        try
        {
            ApplyEndpointSnapshot(await ScanEndpointsAsync());
            if (_closing) return;
            await TryStartPendingRouteAsync();
        }
        catch { _routeStart.Cancel(); _waitingMessage = null; throw; }
        _nextEndpointCheck = DateTime.MinValue;
    }

    private async Task TryStartPendingRouteAsync()
    {
        var request = _routeStart.Requested;
        if (request is null || _closing) return;
        var readiness = GetRouteReadiness();
        SetWaitingMessage(readiness);
        if (readiness != RouteReadiness.Ready) return;
        try { await _router.StartAsync(request); }
        catch (Exception ex) when (ex is AudioEndpointNotReadyException || ex.HResult == unchecked((int)0x88890004) ||
                                  ex.HResult == unchecked((int)0x88890026) || ex.HResult == unchecked((int)0x80070490))
        {
            // The endpoint may disappear between enumeration and activation. Preserve
            // the explicit request, keep Stop available, and retry after the next scan.
            SetWaitingMessage(RouteReadiness.WaitingForInput);
            return;
        }
        catch { _routeStart.Cancel(); _waitingMessage = null; throw; }
        if (!_routeStart.Complete(request)) { await _router.StopAsync(); return; }
        _waitingMessage = null;
        _routeStreamedAudio = false;
        var input = _endpoints.First(e => e.Id == request.InputId);
        var output = _endpoints.First(e => e.Id == request.OutputId);
        Log(F("路由已启动：{0} → {1}", "Route started: {0} → {1}", input.Name, output.Name));
        Log(F("输入 ID：{0}；输出 ID：{1}；预缓冲 {2} ms；音量 {3}%；静音 {4}", "Input ID: {0}; output ID: {1}; prebuffer {2} ms; volume {3}%; muted {4}", input.Id, output.Id, _buffer.Value, _volume.Value, _mute.Checked));
        Log(Engine(_router.Status.Description.Replace('\n', ' ')));
        if (input.ListenEnabled == true)
        {
            string warning = T("所选输入已开启 Windows“侦听此设备”，可能出现双声或回声。可在声音控制面板 → 录制 → 该输入的属性 → 侦听中关闭；路由继续运行。",
                "Windows 'Listen to this device' is enabled for this input and may cause doubled audio or echo. Disable it in Sound control panel > Recording > input Properties > Listen. Routing continues.");
            Log(warning);
            _tray.ShowBalloonTip(8000, T("检测到系统侦听", "Windows monitoring detected"), warning, ToolTipIcon.Warning);
        }
        _lastTelemetry = DateTime.MinValue;
    }
    private async Task StopRouteAsync(bool promptReview = false)
    {
        bool wasWaiting = _routeStart.Requested is not null;
        _routeStart.Cancel(); _waitingMessage = null;
        if (wasWaiting) Log(T("等待已取消，不会自动开始路由。", "Waiting cancelled. The route will not start automatically."));
        bool wasRunning = _router.Status.Running;
        bool streamedAudio = _routeStreamedAudio;
        _routeStreamedAudio = false;
        if (wasRunning) Log(T("停止前统计：", "Final statistics: ") + DescribeTelemetry(_router.Status));
        await _router.StopAsync();
        if (wasRunning) Log(T("路由已停止，手机仍保持连接。", "Route stopped. Your phone remains connected."));
        if (promptReview && wasRunning && streamedAudio) TryShowReviewPrompt();
    }

    private void SaveSelections()
    {
        SavedRoute? previous = null;
        if (_sourceId is not null) _settings.Routes.TryGetValue(_sourceId, out previous);
        _settings.InputId = (_inputs.SelectedItem as AudioEndpoint)?.Id ?? (_sourceId is null ? _settings.InputId : previous?.InputId);
        _settings.OutputId = (_outputs.SelectedItem as AudioEndpoint)?.Id ?? (_sourceId is null ? _settings.OutputId : previous?.OutputId);
        if (_sourceId is not null) _settings.LastBluetoothId = _sourceId;
        _settings.BufferMs = (int)_buffer.Value; _settings.Volume = _volume.Value;
        _settings.Muted = _mute.Checked; _settings.ReconnectOnStart = _reconnect.Checked;
        _settings.CheckUpdatesOnStart = _checkUpdatesOnStart.Checked;
        _settings.ShowAllInputs = _allInputs.Checked;
        _settings.ExclusiveOutput = _exclusive.Checked;
        _settings.Language = UiText.Language; _settings.CloseToTray = _closeToTray.Checked;
        _settings.LogWordWrap = _logWrap.Checked;
        if (_sourceId is not null) _settings.Routes[_sourceId] = new() { InputId = _settings.InputId, OutputId = _settings.OutputId };
        if (_preview) return;
        try { _settings.Save(); } catch (Exception ex) { Log(T("设置保存失败：", "Could not save settings: ") + Engine(ex.Message)); }
    }
    private void UpdateVolume()
    {
        _router.Gain = _volume.Value / 100f; _router.Muted = _mute.Checked;
        _volumeText.Text = _volume.Value + "%";
    }
    private void UpdateConnectionState()
    {
        if (_preview)
        {
            _connectionState.Text = T("已配对 · 示例手机", "Paired · Example Phone");
            _connectionState.ForeColor = Theme.Muted;
            return;
        }
        string? state = _phones.SelectedItem is BluetoothSource p ? _bluetooth.State(p.Id) : null;
        _connectionState.Text = state is null ? T("尚未选择手机", "No phone selected") : Connection(state);
        _connectionState.ForeColor = state == "已连接" ? Theme.Green : Theme.Muted;
    }
    private void UpdateStatus()
    {
        var state = _router.Status;
        bool connecting = _connectCancellation is not null;
        SetStatusText(_routeState, connecting
            ? (_connectAttempt > 1
                ? F("正在尝试重新连接蓝牙（第 {0}/{1} 次）…", "Retrying Bluetooth connection ({0}/{1})…", _connectAttempt, _connectMaxAttempts)
                : T("正在连接手机蓝牙…", "Connecting to phone Bluetooth…"))
            : _routeStart.Requested is not null ? _waitingMessage ?? T("正在检查设备…", "Checking devices…") : Engine(state.Description));
        SetStatusText(_stats, connecting ? T("正在建立蓝牙连接", "Establishing Bluetooth link") : DescribeFlow(state));
        _badge.Text = connecting ? T("连接中", "Connecting") : _busy ? T("处理中", "Working") : _routeStart.Requested is not null ? T("等待音频", "Waiting")
            : state.Running ? T("正在路由", "Live") : state.Error is not null ? T("需处理", "Attention") : T("就绪", "Ready");
        _badge.Accent = state.Error is not null && _routeStart.Requested is null && !connecting ? Theme.Red : state.Running ? Theme.Green : _busy || _routeStart.Requested is not null || connecting ? Theme.Blue : Theme.Muted;
        _footerHint.Text = connecting
            ? (_connectAttempt > 1
                ? F("蓝牙连接遇到瞬态异常，正在自动重试（第 {0}/{1} 次）…", "Bluetooth connection hit a transient issue; retrying ({0}/{1})…", _connectAttempt, _connectMaxAttempts)
                : T("正在连接手机蓝牙，可随时取消。", "Connecting to your phone. You can cancel anytime."))
            : _routeStart.Requested is not null ? _waitingMessage
            : state.Running ? T("音频正在发送到所选设备。收起到托盘后仍会继续。", "Audio is going to your chosen device. It keeps playing in the tray.")
            : ShouldAutoConnectBeforeRoute()
                ? T("点击右侧按钮，自动连接手机并开始音频路由。", "Click the button to connect your phone and start routing.")
                : T("选择输入和输出，开始你的专属音频路径。", "Choose an input and output to start your audio route.");
        if (state.Running)
        {
            if (!_routeStreamedAudio && state.OutputSignalFrames > 0)
            {
                _routeStreamedAudio = true;
                if (!_preview) { _settings.SuccessfulRouteCount++; SaveSelections(); }
            }
            // Log underruns/pauses as they happen; otherwise 5 s while active and
            // 60 s while the phone is paused to keep the file small.
            bool reset = state.Underruns < _loggedUnderruns || state.IdleGaps < _loggedPauses;
            bool changed = state.Underruns != _loggedUnderruns || state.IdleGaps != _loggedPauses;
            double interval = state.InputIdle ? 60 : 5;
            if (reset || changed || (DateTime.UtcNow - _lastTelemetry).TotalSeconds >= interval)
            {
                _lastTelemetry = DateTime.UtcNow;
                _loggedUnderruns = state.Underruns; _loggedPauses = state.IdleGaps;
                if (!reset) { Log(DescribeTelemetry(state)); _router.ConsumePeakRenderFrames(); }
            }
        }
        else { _loggedUnderruns = state.Underruns; _loggedPauses = state.IdleGaps; }
        if (_routeStart.Requested is null && state.Error is not null && state.Error != _lastRouteError)
        {
            _lastRouteError = state.Error; Log(T("音频引擎：", "Audio engine: ") + Engine(state.Error));
        }
        UpdateButtons();
    }
    // The status card has fixed text heights, so status updates only repaint
    // labels instead of re-measuring and moving every card.
    private void SetStatusText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }
    private string DescribeFlow(RouteStatus state)
    {
        if (_routeStart.Requested is not null) return T("就绪后自动开始，可随时取消", "Starts when ready. You can cancel anytime.");
        if (!state.Running) return T("等待开始路由", "Ready to start routing");
        if (state.CapturePackets == 0) return T("等待手机音频", "Waiting for phone audio");
        if (state.InputIdle) return T("手机已暂停，等待音频", "Phone paused; waiting for audio");
        if (state.InputSignalFrames == 0) return T("已收到输入，当前为静音", "Input received; currently silent");
        if (_mute.Checked || _volume.Value == 0) return T("此路由已静音", "This route is muted");
        if (state.OutputSignalFrames > 0) return T("音频已发送到目标输出", "Audio submitted to your output");
        return state.Primed ? T("等待输出音频", "Waiting to submit audio") : T("正在预缓冲", "Prebuffering audio");
    }
    private string DescribeTelemetry(RouteStatus state) => DescribeFlow(state) + F(
        "；采集包={0}，采集帧={1}，输入有声帧={2}，源读取帧={3}，输出帧={4}，输出有声帧={5}，输入峰值={6:0.000000}，输出峰值={7:0.000000}，预缓冲就绪={8}，队列={9:0.0}ms，欠载={10}，暂停={11}，漂移={12:0.0}ppm，渲染帧={13}（峰值{14}），不连续={15}，丢帧={16}",
        "; packets={0}, captured={1}, input signal={2}, source reads={3}, rendered={4}, output signal={5}, input peak={6:0.000000}, output peak={7:0.000000}, primed={8}, queue={9:0.0}ms, underruns={10}, pauses={11}, drift={12:0.0}ppm, render frames={13} (peak {14}), gaps={15}, dropped={16}",
        state.CapturePackets, state.CapturedFrames, state.InputSignalFrames, state.SourceFramesRead, state.RenderedFrames, state.OutputSignalFrames,
        state.Peak, state.OutputPeak, state.Primed, state.QueueMs, state.Underruns, state.IdleGaps, state.DriftPpm, state.RenderFrames,
        state.PeakRenderFrames, state.Discontinuities, state.DroppedFrames);
    private void UpdateButtons()
    {
        bool running = _router.Status.Running;
        bool waiting = _routeStart.Requested is not null;
        bool connecting = _connectCancellation is not null;
        _connect.Enabled = _refresh.Enabled = !_busy && !running && !waiting;
        _disconnect.Enabled = !_closing && (!_busy || connecting);
        _disconnect.Text = connecting ? T("取消连接", "Cancel") : T("断开", "Disconnect");

        var actionButton = (AppButton)_action;
        if (connecting)
        {
            _action.Enabled = !_closing;
            _action.Text = _connectAttempt > 1
                ? F("取消连接 ({0}/{1})", "Cancel ({0}/{1})", _connectAttempt, _connectMaxAttempts)
                : T("取消连接", "Cancel connection");
            actionButton.Tone = ButtonTone.Secondary;
        }
        else if (waiting)
        {
            _action.Enabled = !_busy && !_closing;
            _action.Text = T("取消等待", "Cancel waiting");
            actionButton.Tone = ButtonTone.Secondary;
        }
        else if (running)
        {
            _action.Enabled = !_busy && !_closing;
            _action.Text = T("停止路由", "Stop routing");
            actionButton.Tone = ButtonTone.Secondary;
        }
        else
        {
            _action.Enabled = !_busy && !_closing;
            _action.Text = ShouldAutoConnectBeforeRoute()
                ? T("连接并开始路由", "Connect & route")
                : T("开始路由", "Start routing");
            actionButton.Tone = ButtonTone.Primary;
        }

        _action.AccessibleName = _action.Text;
        bool locked = _busy || running || waiting || connecting;
        _phones.Locked = _inputs.Locked = _outputs.Locked = locked;
        _allInputs.Enabled = _buffer.Enabled = !locked;
        _exclusive.Enabled = !locked;
        _toTrayItem.Enabled = !_closing; _exitItem.Enabled = !_closing;
        _checkUpdatesItem.Enabled = !_closing && !_checkingUpdates;
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        if (_preview || _closing || !AppFeedbackService.ShouldCheckUpdateAutomatically(_settings, DateTime.UtcNow)) return;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), _lifetime.Token);
            if (_closing) return;
            nint handle = IsHandleCreated ? Handle : 0;
            var result = await AppFeedbackService.CheckForUpdateAsync(handle, _lifetime.Token);
            if (_closing) return;
            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            SaveSelections();
            if (result.Status == UpdateCheckStatus.UpdateAvailable)
            {
                Log(result.IsStore
                    ? T("检查更新：Microsoft Store 有可用更新。", "Update check: an update is available on Microsoft Store.")
                    : F("检查更新：发现新版本 {0}（当前 {1}）。", "Update check: version {0} is available (current {1}).", result.LatestVersion, AppFeedbackService.DisplayVersion));
                if (AppFeedbackService.ShouldNotifyAutomaticUpdate(_settings, result) && Visible && WindowState != FormWindowState.Minimized)
                    ShowUpdateResultDialog(result, manual: false);
            }
            else if (result.Status == UpdateCheckStatus.Failed)
            {
                Log(F("自动检查更新跳过：{0}", "Automatic update check skipped: {0}", result.Error));
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task CheckForUpdatesManualAsync()
    {
        if (_preview || _closing || _checkingUpdates) return;
        _checkingUpdates = true;
        UpdateButtons();
        Log(T("正在检查更新…", "Checking for updates…"));
        try
        {
            var result = await AppFeedbackService.CheckForUpdateAsync(IsHandleCreated ? Handle : 0, _lifetime.Token);
            if (_closing) return;
            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            SaveSelections();
            if (result.Status == UpdateCheckStatus.UpdateAvailable)
                Log(result.IsStore
                    ? T("检查更新：Microsoft Store 有可用更新。", "Update check: an update is available on Microsoft Store.")
                    : F("检查更新：发现新版本 {0}（当前 {1}）。", "Update check: version {0} is available (current {1}).", result.LatestVersion, AppFeedbackService.DisplayVersion));
            else if (result.Status == UpdateCheckStatus.UpToDate)
                Log(F("检查更新：当前已是最新版本 ({0})。", "Update check: already up to date ({0}).", AppFeedbackService.DisplayVersion));
            else
                Log(F("检查更新失败：{0}", "Update check failed: {0}", result.Error));
            ShowUpdateResultDialog(result, manual: true);
        }
        catch (OperationCanceledException) { }
        finally
        {
            _checkingUpdates = false;
            if (!_closing) UpdateButtons();
        }
    }

    private void ShowUpdateResultDialog(UpdateCheckResult result, bool manual)
    {
        if (_closing) return;
        string title = T("更新检查", "Software update");
        if (result.Status == UpdateCheckStatus.UpdateAvailable)
        {
            string heading = result.IsStore
                ? T("Microsoft Store 有可用更新", "Update available on Microsoft Store")
                : F("发现新版本 {0}", "Version {0} is available", result.LatestVersion);
            string body = result.IsStore
                ? F("当前版本为 {0}。前往 Microsoft Store 即可获取最新更新。", "You are running {0}. Open Microsoft Store to install the latest update.", AppFeedbackService.DisplayVersion)
                : F("当前版本为 {0}，最新绿色版为 {1}。是否前往 GitHub 发布页查看并下载？", "You are running {0}; portable version {1} is now available. Open the GitHub release page?", AppFeedbackService.DisplayVersion, result.LatestVersion);
            var actions = new List<PromptAction>
            {
                new("open", result.IsStore ? T("前往商店更新", "Open Store") : T("前往下载", "Open release page"), ButtonTone.Primary, IsDefault: true),
                new("later", T("稍后", "Later"), ButtonTone.Secondary, IsCancel: true)
            };
            if (!result.IsStore && !string.IsNullOrWhiteSpace(result.LatestVersion))
                actions.Add(new("skip", T("忽略此版本", "Skip this version"), ButtonTone.Quiet));
            string? choice = PromptDialog.ShowPrompt(this, title, heading, body, actions.ToArray());
            if (choice == "open")
            {
                string primary = result.ActionUrl ?? (result.IsStore ? AppFeedbackService.StoreProductUri : AppFeedbackService.GitHubLatestWebUri);
                string fallback = result.IsStore ? AppFeedbackService.StoreWebUri : AppFeedbackService.GitHubLatestWebUri;
                AppFeedbackService.OpenUrlWithFallback(primary, fallback);
            }
            else if (choice == "skip" && !string.IsNullOrWhiteSpace(result.LatestVersion))
            {
                _settings.IgnoredUpdateVersion = result.LatestVersion;
                SaveSelections();
            }
            return;
        }
        if (!manual) return;
        if (result.Status == UpdateCheckStatus.UpToDate)
        {
            PromptDialog.ShowPrompt(this, title,
                T("当前已是最新版本", "You're up to date"),
                F("当前运行版本为 {0}，暂未发现更新。", "You are running version {0}, which is the latest available release.", AppFeedbackService.DisplayVersion),
                new PromptAction("ok", T("确定", "OK"), ButtonTone.Primary, IsDefault: true, IsCancel: true));
            return;
        }
        string failBody = result.IsStore
            ? T("暂时无法从 Microsoft Store 查询更新状态（测试包或离线环境也会出现此情况）。你仍可手动打开商店页面查看。",
                "Could not query Microsoft Store updates right now (this can also happen in local test builds or offline). You can still open the Store page manually.")
            : F("暂时无法连接到 GitHub 检查更新：{0}\n你仍可手动打开发布页查看。",
                "Could not reach GitHub to check for updates: {0}\nYou can still open the release page manually.", result.Error);
        string? failChoice = PromptDialog.ShowPrompt(this, title,
            T("无法完成更新检查", "Could not check for updates"),
            failBody,
            new PromptAction("open", result.IsStore ? T("打开商店页面", "Open Store page") : T("打开发布页", "Open release page"), ButtonTone.Primary, IsDefault: true),
            new PromptAction("close", T("关闭", "Close"), ButtonTone.Secondary, IsCancel: true));
        if (failChoice == "open")
        {
            AppFeedbackService.OpenUrlWithFallback(
                result.IsStore ? AppFeedbackService.StoreProductUri : AppFeedbackService.GitHubLatestWebUri,
                result.IsStore ? AppFeedbackService.StoreWebUri : AppFeedbackService.GitHubLatestWebUri);
        }
    }

    private void TryShowReviewPrompt()
    {
        if (_preview || _closing || _reviewPromptShownThisSession || !Visible || WindowState == FormWindowState.Minimized) return;
        if (!AppFeedbackService.ShouldPromptForReview(_settings, DateTime.UtcNow)) return;
        _reviewPromptShownThisSession = true;
        string? choice = PromptDialog.ShowPrompt(this,
            T("应用评价", "Rate A2DP Sink Router"),
            T("使用体验还满意吗？", "Enjoying A2DP Sink Router?"),
            T("如果这款工具帮你顺利把手机音频低延迟转发到了目标设备，欢迎去 Microsoft Store 留个评分支持一下。",
              "If this app helps route your phone audio smoothly, a quick rating on Microsoft Store really helps."),
            new PromptAction("rate", T("去商店评分", "Rate now"), ButtonTone.Primary, IsDefault: true),
            new PromptAction("later", T("稍后提醒", "Remind me later"), ButtonTone.Secondary, IsCancel: true),
            new PromptAction("never", T("不再提醒", "Don't ask again"), ButtonTone.Quiet));
        if (choice == "rate")
        {
            _settings.ReviewPromptState = "rated";
            SaveSelections();
            _ = OpenRatingAsync();
        }
        else if (choice == "later")
        {
            _settings.ReviewPromptSnoozeUntilUtc = DateTime.UtcNow.Add(AppFeedbackService.ReviewSnoozeDuration);
            SaveSelections();
        }
        else if (choice == "never")
        {
            _settings.ReviewPromptState = "dismissed";
            SaveSelections();
        }
    }

    private async Task OpenRatingAsync()
    {
        if (_preview || _closing) return;
        Log(T("正在打开 Microsoft Store 评分窗口…", "Opening Microsoft Store rating prompt…"));
        bool opened = await AppFeedbackService.RequestRateAndReviewAsync(IsHandleCreated ? Handle : 0);
        if (opened && _settings.ReviewPromptState == "pending")
        {
            _settings.ReviewPromptState = "rated";
            SaveSelections();
        }
    }
    private void Log(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        _log.AppendEntry(line, _logFollow.Checked);
        if (_preview) return;
        try
        {
            Directory.CreateDirectory(Settings.DirectoryPath);
            string path = Path.Combine(Settings.DirectoryPath, "router.log");
            if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes) File.Move(path, path + ".old", true);
            File.AppendAllText(path, line);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    private void ShowPanel() { ShowInTaskbar = true; Show(); WindowState = FormWindowState.Normal; Activate(); }
    private static void OpenBluetoothSettings() => Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });

    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_allowClose) return;
        if (!_exitRequested && !_closing && _closeToTray.Checked && e.CloseReason == CloseReason.UserClosing && !_preview)
        {
            e.Cancel = true; HideToTray(); return;
        }
        e.Cancel = true;
        if (_closing) return;
        _closing = true; Enabled = false; _timer.Stop(); _meterTimer.Stop(); _lifetime.Cancel();
        SaveSelections();
        try
        {
            foreach (var cleanup in new Func<Task>[] { () => _operation, () => _endpointMonitor, () => _updateCheck, () => StopRouteAsync(), () => _bluetooth.DisposeAsync().AsTask() })
                try { await cleanup(); }
                catch (Exception ex) { Log(T("退出清理：", "Shutdown cleanup: ") + Engine(ex.Message)); }
        }
        finally
        {
            _layoutTimer.Dispose(); _router.Dispose(); _tray.Dispose(); _timer.Dispose(); _meterTimer.Dispose(); _lifetime.Dispose(); _tips.Dispose(); _mark.Image?.Dispose();
            _allowClose = true; Close();
        }
    }
}
