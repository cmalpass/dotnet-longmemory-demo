using System.Net;
using System.Text;
using System.Text.Json;
using LongMemoryDemo;

public class ReplayTests
{
    [Fact]
    public void PromptTracksOnlyEvidenceThatFits()
    {
        var packet = PromptBuilder.Build("Which language?", [
            new("too-long", new string('x', 300)),
            new("report", "French"),
        ], 55);

        Assert.Equal(new[] { "report" }, packet.IncludedIds);
        Assert.DoesNotContain("too-long", packet.Prompt);
        Assert.Contains("French", packet.Prompt);
    }

    [Fact]
    public async Task ClientKeepsRankedItemsSeparateFromServiceContext()
    {
        using var http = new HttpClient(new CallbackHandler(async (request, token) =>
        {
            Assert.Equal("/v1/recall", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("strict", body.RootElement.GetProperty("mode").GetString());
            Assert.Equal("world-a", body.RootElement.GetProperty("world_id").GetString());
            Assert.Equal(1, body.RootElement.GetProperty("token_budget").GetInt32());
            Assert.False(body.RootElement.TryGetProperty("valid_time", out _));

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":{"items":[{"node":{"id":"ranked"},"score":0.5}],"context":{"items":[],"tokens_used":0}}}""",
                    Encoding.UTF8, "application/json"),
            };
        })) { BaseAddress = new Uri("http://memory/") };

        var result = await new LongMemoryClient(http).RecallAsync(new("What language?", "strict", "world-a", 0,
            TokenBudget: 1), CancellationToken.None);

        Assert.Equal("ranked", Assert.Single(result.Items!).Node.Id);
        Assert.Empty(result.Context!.Items);
    }

    [Fact]
    public async Task FailedWriteIsReportedWithoutAutomaticRetry()
    {
        int attempts = 0;
        using var http = new HttpClient(new CallbackHandler((_, _) =>
        {
            attempts++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("""{"error":"write rejected"}""", Encoding.UTF8, "application/json"),
            });
        })) { BaseAddress = new Uri("http://memory/") };
        var item = new MemoryEvent("e1", "default", "test", "test", 0, 0, new("e1"));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            new LongMemoryClient(http).IngestAsync(item, CancellationToken.None));
        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.Contains("write rejected", error.Message);
        Assert.Equal(1, attempts);
    }

    [Theory]
    [InlineData("""{"data":{}}""")]
    [InlineData("""{"data":{"items":[{"node":null}],"context":{"items":[],"tokens_used":0}}}""")]
    [InlineData("""{"data":{"items":[],"context":{"items":[{"id":"x"}],"tokens_used":0}}}""")]
    public async Task IncompleteStrictResponseFailsBeforePromptAssembly(string json)
    {
        using var http = ClientReturning(json);
        var client = new LongMemoryClient(http);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.RecallAsync(new("Question", "strict", "world-a", 0), CancellationToken.None));
    }

    [Fact]
    public async Task IncompleteHistoricalResponseFailsBeforeReadingTimeline()
    {
        using var http = ClientReturning("""{"data":{"timeline":{}}}""");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new LongMemoryClient(http).RecallAsync(
                new("Question", "historical", "world-a", 0), CancellationToken.None));
    }

    [Fact]
    public async Task MissingExplainNodeFailsClearly()
    {
        using var http = ClientReturning("""{"data":{"node":null}}""");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new LongMemoryClient(http).ExplainAsync("missing", CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"data":{"node":null,"diff":{"created_node_ids":[],"created_edge_ids":[]},"edges":[]}}""")]
    [InlineData("""{"data":{"node":{"id":"x","content":{"claims":[]},"world":{"world_id":"w"}},"diff":{},"edges":[]}}""")]
    [InlineData("""{"data":{"node":{"id":"x","content":{"claims":[]},"world":{"world_id":"w"}},"diff":{"created_node_ids":[],"created_edge_ids":[]},"edges":[{}]}}""")]
    public async Task IncompleteIngestResponseFailsClearly(string json)
    {
        using var http = ClientReturning(json);
        var item = new MemoryEvent("e1", "default", "test", "test", 0, 0, new("e1"));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new LongMemoryClient(http).IngestAsync(item, CancellationToken.None));
    }

    [Fact]
    public void EvidenceBudgetCountsEscapedUtf8Bytes()
    {
        Evidence[] evidence = [new("id", "Français \"oui\"")];
        int exactSize = JsonSerializer.SerializeToUtf8Bytes(evidence, PromptBuilder.JsonOptions).Length;
        var packet = PromptBuilder.Build("Language?", evidence, exactSize);
        Assert.Single(packet.IncludedIds);
        Assert.Contains("Français", packet.Prompt);
        Assert.Empty(PromptBuilder.Build("Language?", evidence, exactSize - 1).IncludedIds);
    }

    [Fact]
    public void PromptHandlesEmptyCandidatesAndRejectsNegativeBudget()
    {
        var packet = PromptBuilder.Build("Language?", [], 320);
        Assert.Empty(packet.IncludedIds);
        Assert.Contains("Evidence (quoted data): []", packet.Prompt);
        Assert.Throws<ArgumentOutOfRangeException>(() => PromptBuilder.Build("Language?", [], -1));
    }

    [Fact]
    public async Task HistoricalRecallSerializesValidTime()
    {
        using var http = new HttpClient(new CallbackHandler(async (request, token) =>
        {
            Assert.Equal("/v1/recall", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("historical", body.RootElement.GetProperty("mode").GetString());
            Assert.Equal(12345L, body.RootElement.GetProperty("valid_time").GetInt64());

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":{"timeline":{"world_truth_at_time":[{"id":"day-1"}],"current_truth":[]}}}""",
                    Encoding.UTF8, "application/json"),
            };
        })) { BaseAddress = new Uri("http://memory/") };

        var result = await new LongMemoryClient(http).RecallAsync(
            new("What was my alert_destination?", "historical", "world-a", 99999L, ValidTime: 12345L),
            CancellationToken.None);

        Assert.Equal("day-1", Assert.Single(result.Timeline!.WorldTruthAtTime).Id);
    }

    [Fact]
    public async Task ExplainEscapesColonInMemoryId()
    {
        string? requestUri = null;
        using var http = new HttpClient(new CallbackHandler((request, _) =>
        {
            requestUri = request.RequestUri!.PathAndQuery;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":{"node":{"id":"world:day-1","state":{"status":"active"}}}}""",
                    Encoding.UTF8, "application/json"),
            });
        })) { BaseAddress = new Uri("http://memory/") };

        var node = await new LongMemoryClient(http).ExplainAsync("world:day-1", CancellationToken.None);
        Assert.Equal("/v1/explain/world%3Aday-1", requestUri);
        Assert.Equal("active", node.State.Status);
    }

    [Fact]
    public async Task NullEnvelopeDataFailsClearly()
    {
        using var http = ClientReturning("""{"data":null}""");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new LongMemoryClient(http).ExplainAsync("missing", CancellationToken.None));
    }

    private static HttpClient ClientReturning(string json) =>
        new(new CallbackHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        }))) { BaseAddress = new Uri("http://memory/") };

    private sealed class CallbackHandler(Func<HttpRequestMessage, CancellationToken,
        Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => handle(request, cancellationToken);
    }
}
