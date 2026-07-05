namespace Buildsmith.Core.Memory;

/// <summary>Scope of durable agent memory: episodic (this run) vs semantic (cross-run, per subject).</summary>
public enum MemoryScope { Run, Subject }

/// <summary>A learned pattern an agent carries between attempts / across runs.</summary>
public sealed record MemoryItem(
    string ArchetypeId,
    MemoryScope Scope,
    string Content,
    IReadOnlyDictionary<string, string>? Tags = null);

/// <summary>
/// Cross-run agent memory (docs §6.3): CodeFabric's <c>JobMemory</c> generalized. Retrieved and
/// injected as grounding — RAG over the agent's own history — and written on <see cref="RememberAsync"/>
/// when a loop discovers a durable pattern or a run seals. Lives here, not in the ephemeral loop
/// grain, so loop invocations stay stateless and horizontally scalable.
/// </summary>
public interface IAgentMemory
{
    Task<IReadOnlyList<MemoryItem>> RecallAsync(
        string archetypeId,
        MemoryScope scope,
        string query,
        int k = 8,
        CancellationToken cancellationToken = default);

    Task RememberAsync(MemoryItem memory, CancellationToken cancellationToken = default);
}
