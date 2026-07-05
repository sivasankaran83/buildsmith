using System.Text.Json;

namespace Buildsmith.Core.Orchestration;

/// <summary>
/// The memoization helper — the heart of the engine and the determinism boundary in code.
/// <para>
/// Wrap any non-deterministic or side-effecting unit (an LLM/loop call, agent dispatch, routing
/// decision, retrieval, tool execution) in <see cref="StepAsync{T}"/>. On first run it executes
/// the work exactly once and records the result. On replay (grain reactivation, crash recovery)
/// it returns the recorded result without re-executing — no duplicate side effect, no tokens
/// re-billed. Everything above this line is deterministic; everything inside <c>work</c> is not.
/// </para>
/// <para>Faithful to §8 of the Software Factory design spec (the <c>Step&lt;T&gt;</c> helper).</para>
/// </summary>
public sealed class StepRunner
{
    private static readonly JsonSerializerOptions DefaultSerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly IStepJournal _journal;
    private readonly JsonSerializerOptions _serializerOptions;

    /// <summary>Creates a runner over a step journal. Pass custom JSON options if your results need them.</summary>
    public StepRunner(IStepJournal journal, JsonSerializerOptions? serializerOptions = null)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _serializerOptions = serializerOptions ?? DefaultSerializerOptions;
    }

    /// <summary>
    /// Runs <paramref name="work"/> exactly once for a given <paramref name="stepId"/> and records its
    /// result; on any later call with the same id, replays the recorded result without re-executing.
    /// </summary>
    /// <param name="stepId">Stable, deterministic id for this step within the run (e.g. "decide:3").</param>
    /// <param name="work">The real, possibly non-deterministic / side-effecting work.</param>
    public async Task<T> StepAsync<T>(
        string stepId,
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepId);
        ArgumentNullException.ThrowIfNull(work);

        if (_journal.TryGet(stepId, out var recorded))
        {
            // REPLAY — the step already ran. Return its recorded result. No side effect, no LLM call, no tokens.
            return Deserialize<T>(recorded!);
        }

        // FIRST RUN — perform the real work exactly once, then checkpoint its result.
        var result = await work(cancellationToken).ConfigureAwait(false);
        await _journal.RecordAsync(stepId, Serialize(result), cancellationToken).ConfigureAwait(false);
        return result;
    }

    private string Serialize<T>(T value) => JsonSerializer.Serialize(value, _serializerOptions);

    private T Deserialize<T>(string serialized) =>
        JsonSerializer.Deserialize<T>(serialized, _serializerOptions)
        ?? throw new InvalidOperationException(
            $"Recorded step result deserialized to null for type {typeof(T).Name}.");
}
