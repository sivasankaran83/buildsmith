namespace Buildsmith.Factory.Contracts;

/// <summary>
/// Output of the <b>Deep-dive</b> phase — a structured, typed understanding of the requirement.
/// The first of the four inter-phase contracts (Spec → TaskGraph → ChangeSet → Evidence), which
/// are the highest-leverage design artifact: the only thing each phase knows about the last.
/// </summary>
public sealed record Spec(
    string RequirementId,
    string Title,
    string Summary,
    IReadOnlyList<string> Goals,
    IReadOnlyList<string> NonGoals,
    IReadOnlyList<string> Constraints,
    IReadOnlyList<AcceptanceCriterion> AcceptanceCriteria,
    IReadOnlyList<string> AffectedAreas,
    IReadOnlyList<string> Assumptions,
    IReadOnlyList<OpenQuestion> OpenQuestions,
    IReadOnlyList<Risk> Risks)
{
    /// <summary>Schema version — bump on any breaking change to this contract.</summary>
    public const string SchemaVersion = "0.1.0";
}

/// <summary>A testable "done" condition derived from the requirement.</summary>
public sealed record AcceptanceCriterion(string Id, string Statement, bool Testable);

/// <summary>Something the deep-dive could not resolve — a candidate HITL gate for the Plan phase.</summary>
public sealed record OpenQuestion(string Id, string Question, bool BlocksProgress);

/// <summary>A risk surfaced during analysis, with an optional mitigation.</summary>
public sealed record Risk(string Description, RiskSeverity Severity, string? Mitigation);

/// <summary>Severity of a <see cref="Risk"/>.</summary>
public enum RiskSeverity { Low, Medium, High }
