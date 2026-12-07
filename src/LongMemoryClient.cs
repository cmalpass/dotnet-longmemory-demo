using System.Net.Http.Json;
using System.Text.Json;

namespace LongMemoryDemo;

public sealed class LongMemoryClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,

    };

    public Task<IngestResult> IngestAsync(MemoryEvent item, CancellationToken cancellationToken) =>
        SendAsync<IngestResult>("v1/ingest", item, cancellationToken);

    public Task<RecallResult> RecallAsync(RecallQuery query, CancellationToken cancellationToken) =>
        SendAsync<RecallResult>("v1/recall", query, cancellationToken);

    public async Task<MemoryNode> ExplainAsync(string id, CancellationToken cancellationToken) =>
        (await SendAsync<Explanation>("v1/explain/" + Uri.EscapeDataString(id), null, cancellationToken)).Node;

    private async Task<T> SendAsync<T>(string path, object? payload, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = payload is null
            ? await http.GetAsync(path, cancellationToken)
            : await http.PostAsJsonAsync(path, payload, Json, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"LongMemory {path} returned HTTP {(int)response.StatusCode}.",
                null, response.StatusCode);

        var envelope = await response.Content.ReadFromJsonAsync<Envelope<T>>(Json, cancellationToken);
        return envelope is { Data: not null }
            ? envelope.Data
            : throw new InvalidDataException($"LongMemory {path} returned no data.");
    }

    private sealed record Envelope<T>(T Data);
    private sealed record Explanation(MemoryNode Node);
}

public sealed record Source(string Id, string Kind = "manual", double Reliability = 1);
public sealed record MemoryEvent(string Id, string UserId, string World, string Text,
    long At, long ValidFrom, Source Source);
public sealed record RecallQuery(string Text, string Mode, string WorldId, long Now,
    int K = 3, int TokenBudget = 128, long? ValidTime = null);
public sealed record IngestResult(MemoryNode Node, MemoryDiff Diff, Edge[] Edges);
public sealed record MemoryDiff(string[] CreatedNodeIds, string[] CreatedEdgeIds);
public sealed record Edge(string Type);
public sealed record MemoryNode(string Id, MemoryContent Content, MemoryState State, MemoryWorld World);
public sealed record MemoryContent(string Raw, Claim[] Claims);
public sealed record Claim(string Kind, string Topic);
public sealed record MemoryState(string Status);
public sealed record MemoryWorld(string WorldId);
public sealed record RecallResult(ScoredNode[]? Items, ContextPacket? Context, Timeline? Timeline);
public sealed record ScoredNode(MemoryNode Node, double Score);
public sealed record ContextPacket(MemoryNode[] Items, int TokensUsed);
public sealed record Timeline(MemoryNode[] WorldTruthAtTime, MemoryNode[] CurrentTruth);
