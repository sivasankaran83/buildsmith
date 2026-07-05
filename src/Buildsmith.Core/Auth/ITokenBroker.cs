namespace Buildsmith.Core.Auth;

/// <summary>
/// The OAuth2 flow used to reach an egress target, selected on whose authority the call must carry
/// (spec §4.11): M2M / managed identity for system-scoped actions, on-behalf-of for user-scoped.
/// </summary>
public enum EgressFlow { ManagedIdentity, ClientCredentials, OnBehalfOf }

/// <summary>A request for a token to reach one target with a given flow (and user token for OBO).</summary>
public sealed record TokenRequest(string Target, EgressFlow Flow, string? UserToken = null);

/// <summary>An acquired access token and its expiry.</summary>
public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

/// <summary>
/// Egress token acquisition (spec §4.11) — not request authentication. Selects per target between
/// M2M/managed-identity and OBO; each agent/zone gets a distinct, narrowly scoped identity — never
/// one shared super-client.
/// </summary>
public interface ITokenBroker
{
    Task<AccessToken> AcquireAsync(TokenRequest request, CancellationToken cancellationToken = default);
}
