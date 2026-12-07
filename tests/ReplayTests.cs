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
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        })) { BaseAddress = new Uri("http://memory/") };
        var item = new MemoryEvent("e1", "default", "test", "test", 0, 0, new("e1"));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            new LongMemoryClient(http).IngestAsync(item, CancellationToken.None));
        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.Equal(1, attempts);
    }


    private sealed class CallbackHandler(Func<HttpRequestMessage, CancellationToken,
        Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => handle(request, cancellationToken);
    }
}
