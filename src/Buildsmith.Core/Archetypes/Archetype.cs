using System.Text.Json;
using Buildsmith.Core.Auth;
using Buildsmith.Core.Hitl;
using Buildsmith.Core.Memory;

namespace Buildsmith.Core.Archetypes;

/// <summary>
/// A versioned, declarative description of one kind of unit of work — the single artifact both
/// disciplines consult. The Harness reads the typed contract + <see cref="HarnessPolicy"/> and
/// <see cref="DecisionCachePolicy"/>; the Loop reads the <see cref="LoopSpec"/>. Data, not code:
/// stored in the registry, validated, versioned, retrieved by the router, referenced by name from
/// a system graph. (See docs/harness-loop-archetype.md §2.)
/// </summary>
public sealed record Archetype(
    string ArchetypeId,
    string Version,
    string Name,
    // Intent — the router matches on these.
    string Capability,
    IReadOnlyList<string> Tags,
    float[]? CapabilityEmbedding,
    // Typed contract — validated at both boundaries.
    JsonElement InputSchema,
    JsonElement OutputSchema,
    // Loop spec — Loop Engineering consults this.
    LoopSpec Loop,
    // Decision reuse — the harness may skip the loop on a learned hit (§6.2).
    DecisionCachePolicy Cache,
    // Harness policy — Harness Engineering consults this.
    HarnessPolicy Harness);

/// <summary>How the inner cognitive cycle is structured (docs §4.2).</summary>
public enum LoopShape { SingleShot, ToolCalling, PlanActVerify, DebateThenSynthesize, MapReduce }

/// <summary>Capability tier that drives cost-aware model routing at the LLM gateway.</summary>
public enum CapabilityTier { Low, Medium, High, Critical }

/// <summary>What the harness does when a loop cannot converge (docs §4.4; from CodeFabric's advisor).</summary>
public enum EscalationAction { RetryModified, Split, AcceptWithDebt, EscalateToHuman }

/// <summary>How finely the harness checkpoints a loop (docs §3.2, §6.3).</summary>
public enum DurabilityGrain { WholeLoopAsStep, PerToolStep }

/// <summary>Whether a loop's tools run in an isolated workspace before any write (docs §7).</summary>
public enum IsolationNeed { None, Worktree, Container }

/// <summary>What invalidates a learned decision in the cache (docs §6.2).</summary>
[Flags]
public enum CacheInvalidation { None = 0, Version = 1, ContextSignature = 2, Ttl = 4 }

/// <summary>The inner-loop specification (docs §2.1).</summary>
public sealed record LoopSpec(
    string Persona,
    LoopShape Shape,
    IReadOnlyList<string> Tools,
    CapabilityTier CapabilityTier,
    ConvergencePolicy Convergence,
    EscalationPolicy Escalation,
    IReadOnlyList<RetrievalNeed> Grounding,
    MemoryPolicy Memory);

/// <summary>When a loop is "done": iteration guard, testable criteria, optional verifier archetype.</summary>
public sealed record ConvergencePolicy(
    int MaxIterations,
    IReadOnlyList<string> AcceptanceCriteria,
    string? VerifierArchetypeId,
    double Temperature);

/// <summary>What to do when a loop cannot converge within <see cref="MaxAttempts"/>.</summary>
public sealed record EscalationPolicy(
    int MaxAttempts,
    EscalationAction OnNonConvergence,
    string? SplitInto = null);

/// <summary>Learn a decision against an intent and reuse it without the LLM (docs §6.2).</summary>
public sealed record DecisionCachePolicy(
    bool Cacheable,
    double ReuseThreshold,
    double WarmStartThreshold,
    CacheInvalidation InvalidateOn,
    bool PromoteOnlyIfVerified);

/// <summary>Durable agent memory the loop recalls / writes back (docs §6.3).</summary>
public sealed record MemoryPolicy(
    IReadOnlyList<MemoryScope> Recall,
    bool Remember,
    string? Retention);

/// <summary>A retrieval/grounding source injected into the loop's opening context (docs §6.1).</summary>
public sealed record RetrievalNeed(string Kind, string Query);

/// <summary>The harness-side policy for hosting a loop safely (docs §2.1).</summary>
public sealed record HarnessPolicy(
    DurabilityGrain Durability,
    IReadOnlyList<HitlGate> Gates,
    string SecurityZone,
    IReadOnlyList<EgressGrant> Egress,
    IsolationNeed Isolation,
    int MaxConcurrency,
    CostCeiling? Budget);

/// <summary>A point at which a human decision is required, plus provider and SLA.</summary>
public sealed record HitlGate(string Id, string When, HitlIntent Intent, string Provider, string Sla);

/// <summary>An enterprise egress target and the token flow used to reach it.</summary>
public sealed record EgressGrant(string Target, EgressFlow Flow);

/// <summary>An optional per-loop spend ceiling (checkpoint-enforced at the gateway).</summary>
public sealed record CostCeiling(decimal SoftUsd, decimal? HardUsd = null);
