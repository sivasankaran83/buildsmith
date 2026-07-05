namespace Buildsmith.Core.Orchestration;

/// <summary>
/// The deterministic driver abstraction (spec §7 seam: <c>IWorkflow</c>). One entry point runs any
/// unit of work — an Agent Archetype (a single harnessed loop) or a System Archetype (a graph of
/// archetypes) — resolving it from the registry, validating typed contracts at the boundaries, and
/// memoizing every non-deterministic step via <see cref="StepRunner"/>.
/// <para>
/// The concrete implementation lives in the Orleans layer as the run/system orchestration grain;
/// this seam keeps the engine swappable (spec §11 keeps Durable Task and others as fallbacks).
/// </para>
/// </summary>
public interface IWorkflow
{
    /// <summary>Runs the archetype identified by <paramref name="archetypeId"/> over a typed input.</summary>
    Task<TOutput> RunArchetypeAsync<TInput, TOutput>(
        string archetypeId,
        TInput input,
        CancellationToken cancellationToken = default);
}
