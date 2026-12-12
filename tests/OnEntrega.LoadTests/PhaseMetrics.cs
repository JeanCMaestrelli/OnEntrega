using System.Collections.Concurrent;

namespace OnEntrega.LoadTests;

internal sealed class PhaseMetrics(string name)
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<double>> durations = new();
    private readonly ConcurrentDictionary<string, long> counters = new();
    private readonly ConcurrentQueue<string> errors = new();
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
    public void Count(string key, long n = 1) => counters.AddOrUpdate(key, n, (_, current) => current + n);
    public void Time(string key, double milliseconds) => durations.GetOrAdd(key, _ => new()).Enqueue(milliseconds);
    public void Error(string key, Exception error)
    {
        Count(key);
        if (errors.Count < 30) errors.Enqueue(key + ": " + error.GetType().Name + ": " + error.Message.Split('\n')[0]);
    }
    public object Finish(int companies, int seconds, bool fallback) => new { name, companies, drivers = companies * 3,
        startedAt = StartedAt, endedAt = DateTimeOffset.UtcNow, offeredGpsPerSecond = companies * 3.0 / (fallback ? 10 : 2),
        scheduledDurationSeconds = seconds, counters = counters.ToDictionary(),
        timings = durations.ToDictionary(k => k.Key, k => Summary(k.Value.ToArray())), errors = errors.ToArray() };
    private static object Summary(double[] values)
    {
        Array.Sort(values);
        double P(double p) => values.Length == 0 ? 0 : values[(int)Math.Ceiling((values.Length - 1) * p)];
        return new { count = values.Length, meanMs = values.Length == 0 ? 0 : values.Average(), p50Ms = P(.5), p95Ms = P(.95), p99Ms = P(.99), maxMs = P(1) };
    }
}
