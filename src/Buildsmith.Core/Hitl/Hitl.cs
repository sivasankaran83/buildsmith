namespace Buildsmith.Core.Hitl;

/// <summary>What kind of decision a human is being asked for.</summary>
public enum HitlIntent { FreeText, Approval, Choice }

/// <summary>
/// A request for a human decision, expressed as intent — not presentation. Each provider projects
/// it onto its native affordance (email reply, Adaptive Card, Block Kit, portal task).
/// </summary>
public sealed record HitlRequest(
    HitlIntent Intent,
    string Title,
    string Body,
    IReadOnlyList<string>? Choices = null);

/// <summary>A human's typed decision, recorded as the step result for resumption and audit.</summary>
public sealed record HitlResponse(
    string CorrelationToken,
    string Decision,
    string? Reason,
    string? ResponderId,
    DateTimeOffset RespondedAt);

/// <summary>
/// A transport-agnostic HITL channel (spec §4.7): send a request out, carrying the correlation
/// token natively. Gmail is the reference provider; Teams/Slack/webhook are additional providers.
/// </summary>
public interface IHitlProvider
{
    /// <summary>Stable channel name (e.g. "gmail", "teams", "webhook").</summary>
    string Channel { get; }

    /// <summary>Sends the request out with an unguessable correlation token the response will carry back.</summary>
    Task SendAsync(HitlRequest request, string correlationToken, CancellationToken cancellationToken = default);
}

/// <summary>
/// The shared resume path (spec §4.7): every provider funnels a parsed response here. Must be
/// idempotent — a duplicate delivery of an already-recorded token is a no-op (the memoization
/// helper gives this for free).
/// </summary>
public interface IHitlResponseSink
{
    /// <summary>Records a response against its token and reactivates the parked run.</summary>
    Task SubmitAsync(string correlationToken, HitlResponse response, CancellationToken cancellationToken = default);
}

/// <summary>Tracks which runs are parked so polling providers (Gmail) sleep when nothing waits.</summary>
public interface IPendingHitlRegistry
{
    Task MarkPendingAsync(string correlationToken, CancellationToken cancellationToken = default);
    Task ClearAsync(string correlationToken, CancellationToken cancellationToken = default);
    Task<bool> AnyPendingAsync(CancellationToken cancellationToken = default);
}
