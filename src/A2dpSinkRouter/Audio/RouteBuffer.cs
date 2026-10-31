namespace A2dpSinkRouter.Audio;

// Device-independent streaming policy, shared by the WASAPI worker and regression checks.
internal sealed class RouteBuffer
{
    private const double MaximumClockCorrection = 0.002;
    private readonly FrameQueue _queue;
    private readonly int _inputRate, _target;
    private readonly double _nominalStep;
    private double _smoothedError, _step;
    private bool _starvedThisBlock, _underrunPending, _primedOnce, _inputSilent;
    public bool Primed { get; private set; }
    public bool Idle { get; private set; }
    public long Discontinuities { get; private set; }
    public long Underruns { get; private set; }
    public long IdleGaps { get; private set; }
    public long SourceFramesRead { get; private set; }
    public long DroppedFrames => _queue.DroppedFrames;
    public double QueueMs => _queue.Count * 1000.0 / _inputRate;
    public double DriftPpm { get; private set; }

    public RouteBuffer(int inputRate, int outputRate, int bufferMs)
    {
        _inputRate = inputRate;
        _target = Math.Max(64, (int)Math.Ceiling(inputRate * bufferMs / 1000.0));
        _nominalStep = (double)inputRate / outputRate;
        _step = _nominalStep;
        _queue = new FrameQueue(Math.Max(inputRate / 4, _target * 2 + 64), inputRate, outputRate);
    }

    public void BeginPacket(bool discontinuity, bool hasFrames = true)
    {
        // New input ends any idle episode, including one that has not yet reached
        // the router's idle threshold. A zero-frame packet is not audio.
        if (hasFrames) Idle = false;
        if (!discontinuity) return;
        Discontinuities++;
        // This flag describes a gap BEFORE the current valid packet. Preserve both
        // queued audio and clock feedback: some drivers flag nearly every packet,
        // which would otherwise prevent the smoothed error from tracking drift.
        // Unprimed rendering and backlog trimming reset feedback below.
    }
    public void Push(float left, float right) => _queue.Push(left, right);

    // Some drivers keep the capture stream alive while the phone is paused and
    // deliver sporadic all-zero packets. Starving between them is inaudible, so it
    // must not be reported as a render underrun.
    // Confirming a pending starvation here (rather than on packet arrival) also
    // covers a short prompt sound: its tail drains the queue, then the driver's
    // silent keepalive ends the gap without any audible render failure.
    public void NoteInputLevel(bool silent)
    {
        _inputSilent = silent;
        if (!_underrunPending) return;
        _underrunPending = false;
        if (!silent) Underruns++;
    }

    // The capture stream stopped producing packets (the phone paused). Drop the
    // pre-pause lookahead and drift state so playback resumes from clean samples.
    // A starvation not followed by any packet was caused by this gap, not by a
    // render deadline, so it is reported as an idle pause instead of an underrun.
    public void EnterIdle()
    {
        if (Idle) return;
        Idle = true;
        if (_primedOnce) IdleGaps++;
        _underrunPending = false;
        _queue.Reset();
        Primed = false;
        _smoothedError = 0;
        _step = _nominalStep;
        DriftPpm = 0;
    }

    public void BeginRender(uint outputFrames)
    {
        int needed = (int)Math.Ceiling(outputFrames * _nominalStep * (1 + MaximumClockCorrection)) + _queue.LookaheadFrames + 1;
        int threshold = Math.Max(_target, needed);
        if (_queue.Count > Math.Max(threshold + _inputRate / 25, threshold * 2))
        {
            _queue.TrimTo(threshold); _smoothedError = 0;
        }
        if (!Primed && _queue.Count >= threshold) { Primed = true; _primedOnce = true; }
        _starvedThisBlock = false;
        _smoothedError += (_queue.Count - threshold - _smoothedError) * 0.005;
        double correction = Primed ? Math.Clamp(_smoothedError / (_inputRate * 5.0), -MaximumClockCorrection, MaximumClockCorrection) : 0;
        if (!Primed) _smoothedError = 0;
        DriftPpm = correction * 1_000_000;
        _step = _nominalStep * (1 + correction);
    }

    public bool TryRead(out float left, out float right)
    {
        left = right = 0;
        if (!Primed) return false;
        if (_queue.TryRead(_step, out left, out right)) { SourceFramesRead++; return true; }
        Primed = false;
        if (!_starvedThisBlock)
        {
            _starvedThisBlock = true;
            if (!_inputSilent) _underrunPending = true;
        }
        return false;
    }
}
