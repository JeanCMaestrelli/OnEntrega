using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace OnEntrega.LoadTests;

// Observes the real EF commands. Never logs SQL parameter values or changes authorization.
internal sealed class DatabaseMetrics : DbCommandInterceptor
{
    private long commands, failures, gpsWrites, durationTicks;
    private readonly ConcurrentDictionary<string, long> errors = new();
    private void Done(DbCommand command, CommandExecutedEventData data)
    {
        Interlocked.Increment(ref commands);
        Interlocked.Add(ref durationTicks, data.Duration.Ticks);
        if (command.CommandText.StartsWith("UPDATE operational_shifts", StringComparison.Ordinal)
            && command.CommandText.Contains("location_captured_at", StringComparison.Ordinal)) Interlocked.Increment(ref gpsWrites);
    }
    public object Snapshot() => new { commands = Interlocked.Read(ref commands), failures = Interlocked.Read(ref failures),
        gpsWrites = Interlocked.Read(ref gpsWrites), commandMilliseconds = TimeSpan.FromTicks(Interlocked.Read(ref durationTicks)).TotalMilliseconds,
        errors = errors.ToDictionary() };
    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        DbDataReader result, CancellationToken cancellationToken = default) { Done(command, eventData); return ValueTask.FromResult(result); }
    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        int result, CancellationToken cancellationToken = default) { Done(command, eventData); return ValueTask.FromResult(result); }
    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
        object? result, CancellationToken cancellationToken = default) { Done(command, eventData); return ValueTask.FromResult(result); }
    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref failures);
        errors.AddOrUpdate(eventData.Exception is Npgsql.PostgresException pg ? pg.SqlState : eventData.Exception.GetType().Name, 1, (_, n) => n + 1);
        return Task.CompletedTask;
    }
}
