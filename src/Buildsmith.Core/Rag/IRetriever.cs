namespace Buildsmith.Core.Rag;

/// <summary>A grounding query. <paramref name="Scope"/> narrows to a subject/tenant when set.</summary>
public sealed record RetrievalQuery(string Text, int TopK = 8, string? Scope = null);

/// <summary>A retrieved chunk with its fused relevance score and optional metadata.</summary>
public sealed record RetrievedChunk(
    string Id,
    string Content,
    double Score,
    IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>
/// Hybrid retrieval (spec §4.5): pgvector dense + tsvector/BM25 lexical, merged with Reciprocal
/// Rank Fusion. The harness runs this as a memoized step and injects the result into the loop's
/// opening context (docs §6.1).
/// </summary>
public interface IRetriever
{
    Task<IReadOnlyList<RetrievedChunk>> RetrieveAsync(RetrievalQuery query, CancellationToken cancellationToken = default);
}

/// <summary>Swappable vector backend (pgvector by default; Qdrant/Weaviate later).</summary>
public interface IVectorStore
{
    Task UpsertAsync(
        string id,
        float[] embedding,
        string content,
        IReadOnlyDictionary<string, string>? metadata = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RetrievedChunk>> SearchAsync(
        float[] embedding,
        int topK,
        string? scope = null,
        CancellationToken cancellationToken = default);
}
