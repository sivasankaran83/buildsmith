namespace Buildsmith.Factory.Contracts;

/// <summary>
/// Output of the <b>Verify</b> phase — proof that the <see cref="ChangeSet"/> meets the
/// <see cref="Spec"/>. The last of the four contracts; its verdict and gaps feed the final
/// approval gate before merge.
/// </summary>
public sealed record Evidence(
    string ChangeSetRef,
    VerifyVerdict Verdict,
    IReadOnlyList<CheckResult> Checks,
    IReadOnlyList<Gap> Gaps,
    string Summary)
{
    /// <summary>Schema version — bump on any breaking change to this contract.</summary>
    public const string SchemaVersion = "0.1.0";
}

/// <summary>Result of one verification check (build, test, lint, criterion, security).</summary>
public sealed record CheckResult(string Name, CheckKind Kind, bool Passed, string? Detail);

/// <summary>An unmet acceptance criterion with a specific observation and severity.</summary>
public sealed record Gap(string Criterion, string Detail, GapSeverity Severity);

/// <summary>Overall verification verdict.</summary>
public enum VerifyVerdict { Passed, PassedWithGaps, Failed }

/// <summary>Kind of verification check.</summary>
public enum CheckKind { Build, Test, Lint, Criterion, Security }

/// <summary>Severity of a <see cref="Gap"/>.</summary>
public enum GapSeverity { Low, Medium, High }
