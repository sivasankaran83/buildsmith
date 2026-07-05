namespace Buildsmith.Core.Archetypes;

/// <summary>
/// Authority for the archetype catalog (spec §4.3 registry grain): registration, validation, and
/// versioning. Write-light, so a singleton is fine — nothing reads through it on the hot path; the
/// router holds a cached snapshot and refreshes when <see cref="Version"/> moves.
/// </summary>
public interface IArchetypeRegistry
{
    /// <summary>Monotonic catalog version; the router polls this to know when to refresh its snapshot.</summary>
    long Version { get; }

    /// <summary>Resolves an archetype by id (and optional exact version); null if unknown.</summary>
    ValueTask<Archetype?> ResolveAsync(string archetypeId, string? version = null, CancellationToken cancellationToken = default);

    /// <summary>Registers or replaces an archetype, bumping <see cref="Version"/>.</summary>
    ValueTask RegisterAsync(Archetype archetype, CancellationToken cancellationToken = default);

    /// <summary>Returns the full catalog snapshot (the router caches this).</summary>
    ValueTask<IReadOnlyList<Archetype>> SnapshotAsync(CancellationToken cancellationToken = default);
}
