using System.Text.Json;

namespace Buildsmith.Core.Routing;

/// <summary>The intent to route, plus cheap pre-filter tags and optional structured context.</summary>
public sealed record RouteRequest(string Intent, IReadOnlyList<string> Tags, JsonElement? Context = null);

/// <summary>Which routing tier produced a decision (cheap → expensive; spec §4.3).</summary>
public enum RouteTier { CacheHit, RuleMatch, Retrieval, LlmArbitration }

/// <summary>The chosen archetype for an intent, with confidence, tier, and rationale for the trace.</summary>
public sealed record RouteDecision(
    string ArchetypeId,
    string Version,
    double Confidence,
    RouteTier Tier,
    string? Rationale);

/// <summary>
/// Stateless-worker router (spec §4.3): rule/tag match → retrieval ranking → LLM arbitration only
/// when ambiguous. The driver calls this as a memoized step, so the router may be non-deterministic
/// yet replay-stable. Repeat intents can drop to a learned <c>CacheHit</c> (docs §6.2).
/// </summary>
public interface IArchetypeRouter
{
    /// <summary>Chooses the archetype best matching an intent.</summary>
    ValueTask<RouteDecision> RouteAsync(RouteRequest request, CancellationToken cancellationToken = default);
}
