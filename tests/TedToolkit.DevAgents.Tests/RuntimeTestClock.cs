namespace TedToolkit.DevAgents.Tests;

internal sealed class RuntimeTestClock(DateTimeOffset initial) : TimeProvider
{
    private DateTimeOffset _utc = initial;

    public override DateTimeOffset GetUtcNow()
    {
        return _utc;
    }

    public void Advance(in TimeSpan duration)
    {
        _utc += duration;
    }
}