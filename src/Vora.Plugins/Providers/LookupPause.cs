namespace Vora.Plugins.Providers;

internal sealed class LookupPause
{
    private readonly object _gate = new();
    private DateTime? _until;

    public DateTime? Until
    {
        get
        {
            lock (_gate) return _until;
        }
    }

    public bool IsPaused => Until is { } until && DateTime.UtcNow < until;

    public bool PauseUntil(DateTime until)
    {
        lock (_gate)
        {
            var wasPaused = _until is { } current && DateTime.UtcNow < current;
            if (!wasPaused || until > _until) _until = until;
            return !wasPaused;
        }
    }

    public void Resume()
    {
        lock (_gate) _until = null;
    }

    public static DateTime NextUtcMidnight() => DateTime.UtcNow.Date.AddDays(1);
}
