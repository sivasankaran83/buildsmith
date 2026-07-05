using Buildsmith.Core.Archetypes;

namespace Buildsmith.Factory.Contracts;

/// <summary>
/// Output of the <b>Plan</b> phase — a DAG of tasks over the <see cref="Spec"/>. Each node names the
/// archetype that will build it and its capability tier (which drives cost-aware model routing);
/// edges are <see cref="TaskNode.DependsOn"/> links, from which levels and barriers fall out.
/// </summary>
public sealed record TaskGraph(
    string SpecRef,
    IReadOnlyList<TaskNode> Nodes)
{
    /// <summary>Schema version — bump on any breaking change to this contract.</summary>
    public const string SchemaVersion = "0.1.0";
}

/// <summary>One unit of work in the plan, bound to the archetype that realizes it.</summary>
public sealed record TaskNode(
    string Id,
    string Description,
    string ArchetypeId,
    CapabilityTier CapabilityRequired,
    IReadOnlyList<string> DependsOn,
    IReadOnlyList<string> AcceptanceCriteria);
