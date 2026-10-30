namespace A2dpSinkRouter.Audio;

// One audio producer, one UI consumer. Exchange retains short transients between paints.
internal sealed class PeakAccumulator
{
    private float _peak;
    public void Add(float peak)
    {
        float previous = Volatile.Read(ref _peak);
        while (peak > previous)
        {
            float observed = Interlocked.CompareExchange(ref _peak, peak, previous);
            if (observed == previous) return;
            previous = observed;
        }
    }
    public float ReadAndReset() => Interlocked.Exchange(ref _peak, 0);
}
