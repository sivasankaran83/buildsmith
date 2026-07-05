namespace Buildsmith.Core.Memory;

/// <summary>
/// Identity of a learned decision: archetype id + version + a digest of the salient inputs. For
/// code archetypes the signature includes the subject content hash, so a codebase change
/// invalidates the entry (docs §6.2).
/// </summary>
public sealed record DecisionKey(string ArchetypeId, string Version, string ContextSignature);

/// <summary>A cache hit: the recorded (serialized) decision and its similarity to the query intent.</summary>
public sealed record DecisionHit(string SerializedDecision, double Similarity);

/// <summary>Trust signals attached when promoting a decision — only trustworthy decisions are learned.</summary>
public sealed record DecisionProvenance(bool Converged, bool Verified, bool HumanApproved, string? Source);

/// <summary>
/// The learned decision cache (docs §6.2): a second, semantic tier of memoization that lets a
/// previously learned decision for a matching intent be reused without an LLM call. Its <em>use</em>
/// is always recorded inside a step, so replay reproduces exactly what happened. Only decisions that
/// converged, verified, and were not human-rejected are promoted; human overrides are learned with
/// elevated trust so they are not re-asked.
/// </summary>
public interface IDecisionCache
{
    /// <summary>Finds the nearest still-valid decision for a key (exact key, else vector near-match). Null on miss.</summary>
    Task<DecisionHit?> LookupAsync(DecisionKey key, float[]? intentEmbedding, CancellationToken cancellationToken = default);

    /// <summary>Records a trustworthy decision for future reuse.</summary>
    Task PromoteAsync(
        DecisionKey key,
        float[]? intentEmbedding,
        string serializedDecision,
        DecisionProvenance provenance,
        CancellationToken cancellationToken = default);
}
