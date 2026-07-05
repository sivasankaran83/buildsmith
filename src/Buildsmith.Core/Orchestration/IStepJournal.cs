namespace Buildsmith.Core.Orchestration;

/// <summary>
/// The memoization seam: the durable record of every completed step result for one run.
/// <para>
/// The deterministic driver re-runs top-to-bottom on every reactivation, but each step whose
/// result is already recorded here is replayed instead of re-executed — so a crash re-bills
/// zero LLM tokens and repeats no side effect. Production implementations are backed by Orleans
/// grain persistence (→ PostgreSQL); <see cref="InMemoryStepJournal"/> is for tests and dev.
/// </para>
/// </summary>
public interface IStepJournal
{
    /// <summary>Returns the recorded (serialized) result for <paramref name="stepId"/>, if present.</summary>
    bool TryGet(string stepId, out string? serialized);

    /// <summary>Records the (serialized) result of a first-run step and checkpoints it durably.</summary>
    Task RecordAsync(string stepId, string serialized, CancellationToken cancellationToken = default);
}

/// <summary>
/// In-memory <see cref="IStepJournal"/> for tests and single-process dev. Never ship this to
/// production — it does not survive process restarts.
/// </summary>
public sealed class InMemoryStepJournal : IStepJournal
{
    private readonly Dictionary<string, string> _results = new(StringComparer.Ordinal);

    /// <summary>Number of recorded steps. Useful in tests to assert replay behaviour.</summary>
    public int Count => _results.Count;

    /// <inheritdoc />
    public bool TryGet(string stepId, out string? serialized) => _results.TryGetValue(stepId, out serialized);

    /// <inheritdoc />
    public Task RecordAsync(string stepId, string serialized, CancellationToken cancellationToken = default)
    {
        _results[stepId] = serialized;
        return Task.CompletedTask;
    }
}
