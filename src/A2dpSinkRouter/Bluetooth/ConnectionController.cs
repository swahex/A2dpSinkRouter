using System.Diagnostics;
using System.Runtime.InteropServices;

namespace A2dpSinkRouter.Bluetooth;

internal interface IPlaybackSession : IDisposable
{
    event Action? StateChanged;
    string State { get; }
    // Lifecycle checks must preserve native errors; UI reads may use a safe fallback.
    string ReadState() => State;
    Task OpenAsync(CancellationToken cancellation);
}

// One owned phone connection. Retired sessions cannot change the new state.
internal sealed class ConnectionController : IAsyncDisposable
{
    public const int DefaultMaxAttempts = 4;
    private static readonly TimeSpan[] DefaultRetryCooldowns =
    [
        TimeSpan.FromMilliseconds(1500),
        TimeSpan.FromMilliseconds(2200),
        TimeSpan.FromMilliseconds(3000)
    ];

    private sealed class Entry(string id, IPlaybackSession session)
    {
        public string Id { get; } = id;
        public IPlaybackSession Session { get; } = session;
        public Action? Handler;
        public bool Connecting = true;
    }

    private readonly Func<string, IPlaybackSession> _create;
    private readonly int _maxAttempts;
    private readonly TimeSpan _releaseCooldown;
    private readonly TimeSpan[] _retryCooldowns;
    private readonly SemaphoreSlim _operations = new(1, 1);
    private readonly object _stateLock = new();
    private Entry? _current;
    private string? _connectingId;
    private int _connectingAttempt;
    private long? _releasedAt;
    private bool _disposed;

    public ConnectionController(Func<string, IPlaybackSession> create, int maxAttempts = DefaultMaxAttempts,
        TimeSpan? releaseCooldown = null, TimeSpan[]? retryCooldowns = null)
    {
        _create = create;
        _maxAttempts = Math.Max(1, maxAttempts);
        _releaseCooldown = releaseCooldown ?? TimeSpan.FromMilliseconds(1500);
        _retryCooldowns = retryCooldowns is { Length: > 0 } ? retryCooldowns : DefaultRetryCooldowns;
    }

    public int MaxAttempts => _maxAttempts;
    public event Action<string, string>? StateChanged;
    public event Action<string, int, int>? AttemptChanged;
    public event Action<string>? Diagnostic;

    private string FormatConnectingState(int attempt) => attempt <= 1
        ? "正在连接…"
        : $"正在连接（第 {attempt}/{_maxAttempts} 次）…";

    private TimeSpan GetCooldown(int attempt)
    {
        if (attempt == 0) return _releaseCooldown;
        int index = Math.Min(attempt - 1, _retryCooldowns.Length - 1);
        return _retryCooldowns[index];
    }

    public string State(string id)
    {
        lock (_stateLock)
        {
            if (_connectingId == id) return FormatConnectingState(_connectingAttempt);
            return _current is { } entry && entry.Id == id
                ? entry.Connecting ? FormatConnectingState(_connectingAttempt) : entry.Session.State
                : "未连接";
        }
    }

    public async Task ConnectAsync(string id, CancellationToken cancellation)
    {
        await _operations.WaitAsync(cancellation);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellation.ThrowIfCancellationRequested();
            CloseCurrent();
            lock (_stateLock) { _connectingId = id; _connectingAttempt = 1; }
            try
            {
                StateChanged?.Invoke(id, FormatConnectingState(1));
                for (int attempt = 0; ; attempt++)
                {
                    int displayAttempt = attempt + 1;
                    lock (_stateLock) _connectingAttempt = displayAttempt;
                    if (attempt > 0) StateChanged?.Invoke(id, FormatConnectingState(displayAttempt));
                    AttemptChanged?.Invoke(id, displayAttempt, _maxAttempts);

                    // Dispose releases our reference, not a Bluetooth transport completion
                    // barrier. Allow the old sink to settle before enabling another one.
                    if (_releasedAt is long released)
                    {
                        var remaining = GetCooldown(attempt) - Stopwatch.GetElapsedTime(released);
                        if (remaining > TimeSpan.Zero) await Task.Delay(remaining, cancellation);
                    }
                    cancellation.ThrowIfCancellationRequested();
                    try
                    {
                        var entry = new Entry(id, _create(id));
                        entry.Handler = () =>
                        {
                            lock (_stateLock)
                                if (ReferenceEquals(_current, entry) && !entry.Connecting)
                                    StateChanged?.Invoke(id, entry.Session.State);
                        };
                        lock (_stateLock) _current = entry;
                        entry.Session.StateChanged += entry.Handler;
                        await entry.Session.OpenAsync(cancellation);
                        // Open completion and the native State update can arrive separately.
                        long openedAt = Stopwatch.GetTimestamp();
                        while (entry.Session.ReadState() != "已连接")
                        {
                            cancellation.ThrowIfCancellationRequested();
                            if (Stopwatch.GetElapsedTime(openedAt) >= TimeSpan.FromSeconds(1))
                                throw new ClosedDuringOpenException();
                            await Task.Delay(100, cancellation);
                        }
                        cancellation.ThrowIfCancellationRequested();
                        lock (_stateLock)
                        {
                            // Recheck after entering the publication lock, and publish
                            // that snapshot rather than taking another fallible UI read.
                            string state = entry.Session.ReadState();
                            if (state != "已连接") throw new ClosedDuringOpenException();
                            entry.Connecting = false;
                            _connectingId = null;
                            _connectingAttempt = 0;
                            StateChanged?.Invoke(id, state);
                        }
                        break;
                    }
                    catch (ClosedDuringOpenException) when (displayAttempt < _maxAttempts && !cancellation.IsCancellationRequested)
                    {
                        Diagnostic?.Invoke($"蓝牙重试 {displayAttempt}/{_maxAttempts - 1}：蓝牙连接在打开完成前已关闭，准备重新尝试。");
                        CloseCurrent(notify: false);
                    }
                    catch (PlaybackOpenException ex) when (ex.CanRetry && displayAttempt < _maxAttempts && !cancellation.IsCancellationRequested)
                    {
                        Diagnostic?.Invoke($"蓝牙重试 {displayAttempt}/{_maxAttempts - 1}：{ex.Message}");
                        // The old transport can still be shutting down after a phone
                        // Bluetooth toggle, timeout, or cancelled Open. Recreate after cooldown.
                        CloseCurrent(notify: false);
                    }
                    catch (COMException ex) when (PlaybackOpenException.IsTransientHResult(ex.HResult) &&
                        displayAttempt < _maxAttempts && !cancellation.IsCancellationRequested)
                    {
                        Diagnostic?.Invoke($"蓝牙重试 {displayAttempt}/{_maxAttempts - 1}：0x{ex.HResult:X8} {ex.Message}");
                        CloseCurrent(notify: false);
                        _releasedAt ??= Stopwatch.GetTimestamp();
                    }
                }
            }
            catch { CloseCurrent(notify: false); throw; }
            finally
            {
                bool failed;
                lock (_stateLock) { _connectingId = null; _connectingAttempt = 0; failed = _current is null; }
                if (failed) StateChanged?.Invoke(id, "未连接");
            }
        }
        finally { _operations.Release(); }
    }

    public async Task DisconnectAsync(string id)
    {
        await _operations.WaitAsync();
        try { if (_current?.Id == id) CloseCurrent(); }
        finally { _operations.Release(); }
    }

    private sealed class ClosedDuringOpenException() : IOException("蓝牙连接在打开完成前已关闭，请重新连接。");

    private void CloseCurrent(bool notify = true)
    {
        Entry? entry;
        lock (_stateLock) { entry = _current; _current = null; }
        if (entry is null) return;
        try
        {
            try { entry.Session.StateChanged -= entry.Handler; }
            finally { entry.Session.Dispose(); }
        }
        finally
        {
            _releasedAt = Stopwatch.GetTimestamp();
            if (notify) StateChanged?.Invoke(entry.Id, "未连接");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _operations.WaitAsync();
        try { _disposed = true; CloseCurrent(); }
        finally { _operations.Release(); }
    }
}
