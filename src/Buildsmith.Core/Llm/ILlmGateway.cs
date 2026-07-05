namespace Buildsmith.Core.Llm;

/// <summary>One chat message in the OpenAI-compatible wire format.</summary>
public sealed record LlmMessage(string Role, string Content);

/// <summary>A completion request. <paramref name="Model"/> is chosen by capability-tier routing.</summary>
public sealed record LlmRequest(
    string Model,
    IReadOnlyList<LlmMessage> Messages,
    double Temperature = 0.2,
    int? MaxTokens = null);

/// <summary>Token accounting for one call. Provider-returned cost is the source of truth when present.</summary>
public sealed record LlmUsage(int InputTokens, int OutputTokens, int CachedTokens, decimal CostUsd);

/// <summary>A completion response plus its stop reason and usage.</summary>
public sealed record LlmResponse(string Content, string StopReason, LlmUsage Usage);

/// <summary>
/// Seam to the LLM gateway — the LiteLLM-Rust proxy (platform Zone 3). .NET talks OpenAI-compatible
/// HTTP to it; the gateway owns dynamic routing, token tracking, resiliency, and guardrails. The
/// specific gateway binary is a config swap, never a code change (spec §4.4).
/// </summary>
public interface ILlmGateway
{
    /// <summary>Runs one chat completion through the gateway.</summary>
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);
}
