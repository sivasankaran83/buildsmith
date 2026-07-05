namespace Buildsmith.Factory.Contracts;

/// <summary>
/// Output of the <b>Build</b> phase — the proposed changes as a shadow diff. The working tree is
/// untouched until an approved diff (shadow-clone discipline), which is the natural HITL gate
/// ("here's the diff, approve to merge"). Carries any accepted debt for the approval gate.
/// </summary>
public sealed record ChangeSet(
    string TaskGraphRef,
    string ShadowRef,
    IReadOnlyList<FileChange> Changes,
    IReadOnlyList<DebtItem> Debt,
    string Summary)
{
    /// <summary>Schema version — bump on any breaking change to this contract.</summary>
    public const string SchemaVersion = "0.1.0";
}

/// <summary>A single file change staged in the shadow workspace.</summary>
public sealed record FileChange(
    string Path,
    FileChangeKind Kind,
    string? UnifiedDiff,
    string? NewContent,
    string? OldPath);

/// <summary>A knowingly-accepted, documented gap (CodeFabric's <c>accept_with_debt</c>).</summary>
public sealed record DebtItem(string Type, DebtSeverity Severity, string Justification);

/// <summary>Kind of change to a file.</summary>
public enum FileChangeKind { Add, Modify, Delete, Rename }

/// <summary>Severity of a <see cref="DebtItem"/>.</summary>
public enum DebtSeverity { Low, Medium, High }
