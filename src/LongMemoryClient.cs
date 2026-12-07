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

    public async Task<IngestResult> IngestAsync(MemoryEvent item, CancellationToken cancellationToken)
    {
        var result = await SendAsync<IngestResult>("v1/ingest", item, cancellationToken);
        ValidateNode(result.Node, requireClaims: true);
        if (result.Node.World is null || string.IsNullOrEmpty(result.Node.World.WorldId) ||
            result.Diff?.CreatedNodeIds is null || result.Diff.CreatedEdgeIds is null ||
            result.Edges is null || result.Edges.Any(edge => edge is null || string.IsNullOrEmpty(edge.Type)))
            throw new InvalidDataException("LongMemory ingest returned incomplete data.");
        return result;
    }

    public async Task<RecallResult> RecallAsync(RecallQuery query, CancellationToken cancellationToken)
    {
        var result = await SendAsync<RecallResult>("v1/recall", query, cancellationToken);
        if (string.Equals(query.Mode, "historical", StringComparison.OrdinalIgnoreCase))
        {
            if (result.Timeline?.WorldTruthAtTime is null)
                throw new InvalidDataException("LongMemory historical recall returned no timeline.");
            foreach (var node in result.Timeline.WorldTruthAtTime)
                ValidateNode(node);
        }
        else
        {
            if (result.Items is null || result.Context?.Items is null)
                throw new InvalidDataException("LongMemory recall returned incomplete results.");
            foreach (var item in result.Items)
                ValidateNode(item?.Node);
            foreach (var node in result.Context.Items)
                ValidateNode(node, requireContent: true);
        }
        return result;
    }

    public async Task<MemoryNode> ExplainAsync(string id, CancellationToken cancellationToken)
    {
        var node = (await SendAsync<Explanation>("v1/explain/" + Uri.EscapeDataString(id), null, cancellationToken)).Node;
        ValidateNode(node, requireState: true);
        return node;
    }

    private static void ValidateNode(MemoryNode? node, bool requireContent = false,
        bool requireClaims = false, bool requireState = false)
    {
        if (node is null || string.IsNullOrEmpty(node.Id) ||
            (requireContent && node.Content?.Raw is null) ||
            (requireClaims && (node.Content?.Claims is null ||
                node.Content.Claims.Any(claim => claim is null || claim.Topic is null))) ||
            (requireState && string.IsNullOrEmpty(node.State?.Status)))
            throw new InvalidDataException("LongMemory returned an incomplete memory node.");
    }

    private async Task<T> SendAsync<T>(string path, object? payload, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = payload is null
            ? await http.GetAsync(path, cancellationToken)
            : await http.PostAsJsonAsync(path, payload, Json, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw await CreateHttpErrorAsync($"LongMemory {path}", response, cancellationToken);

        var envelope = await response.Content.ReadFromJsonAsync<Envelope<T>>(Json, cancellationToken);
        return envelope is { Data: not null }
            ? envelope.Data
            : throw new InvalidDataException($"LongMemory {path} returned no data.");
    }

    internal static async Task<HttpRequestException> CreateHttpErrorAsync(string operation,
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string body = (await response.Content.ReadAsStringAsync(cancellationToken)).Trim();
        if (body.Length > 256)
            body = body[..256] + "...";
        string message = string.IsNullOrEmpty(body)
            ? $"{operation} returned HTTP {(int)response.StatusCode}."
            : $"{operation} returned HTTP {(int)response.StatusCode}: {body}";
        return new HttpRequestException(message, null, response.StatusCode);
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
