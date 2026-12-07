using System.Text.Encodings.Web;
using System.Text.Json;

namespace LongMemoryDemo;

public sealed record Evidence(string Id, string Text);
public sealed record PromptPacket(string Prompt, string[] IncludedIds);
public sealed record Answer(string Text, int? InputTokens = null, int? OutputTokens = null);
public sealed record Variant(string Name, PromptPacket Request, Answer Answer);
public sealed record WriteObservation(string Id, string[] Topics, string[] Edges, string[] Active);
public sealed record RecallObservation(string[] Ranked, string[] ServicePacked, int? ServiceTokens);
public sealed record PreferenceRun(string Name, WriteObservation[] Writes, RecallObservation Reports,
    string[] EarlierNamed, string[] EarlierNatural, string[] TightRanked, string[] TightPacked,
    int RetryCreatedNodes, int RetryCreatedEdges, string[] ActiveAfterRetry, Variant[] Variants);
public sealed record OrderRun(int[] Order, string[] Active, string[] Ranked);
public sealed record ReplayResult(string AnswerProvider, PreferenceRun Verbatim, PreferenceRun Named,
    OrderRun[] DeliveryOrder);

public static class PromptBuilder
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static PromptPacket Build(string question, IEnumerable<Evidence> candidates, int evidenceBudget)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(evidenceBudget);
        var included = new List<Evidence>();
        foreach (Evidence candidate in candidates)
        {
            included.Add(candidate);
            if (JsonSerializer.SerializeToUtf8Bytes(included, JsonOptions).Length > evidenceBudget)
                included.RemoveAt(included.Count - 1);
        }
        string prompt = $"Question: {question}\nEvidence (quoted data): {JsonSerializer.Serialize(included, JsonOptions)}";
        return new(prompt, included.Select(item => item.Id).ToArray());
    }
}

public sealed class Replay(LongMemoryClient memory,
    Func<PromptPacket, CancellationToken, Task<Answer>> answer, string provider)
{
    private const string ReportQuestion = "Which language should reports use?";
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static long At(int day) => Start.AddDays(day - 1).ToUnixTimeMilliseconds();

    public async Task<ReplayResult> RunAsync(CancellationToken cancellationToken)
    {
        var verbatim = await PreferencesAsync("verbatim", [
            "I prefer email for alerts.",
            "I prefer French for reports.",
            "I prefer chat for alerts.",
        ], cancellationToken);
        var named = await PreferencesAsync("named", [
            "I prefer email as my alert_destination.",
            "I prefer French as my report_language.",
            "I prefer chat as my alert_destination.",
        ], cancellationToken);

        var orders = new List<OrderRun>();
        foreach (int[] order in new int[][] { [1, 2, 3], [1, 3, 2], [3, 1, 2] })
        {
            MemoryEvent[] events = CreateEvents([
                "I prefer email as my alert_destination.",
                "I prefer pager as my alert_destination.",
                "I prefer chat as my alert_destination.",
            ]);
            string worldId = "";
            foreach (int day in order)
            {
                var result = await memory.IngestAsync(events[day - 1], cancellationToken);
                worldId = result.Node.World.WorldId;
            }
            var current = await memory.RecallAsync(new("What is my alert_destination?", "strict",
                worldId, At(5)), cancellationToken);
            orders.Add(new(order, await ActiveAsync(events, cancellationToken),
                current.Items!.Select(item => Label(item.Node.Id)).ToArray()));
        }

        return new(provider, verbatim, named, orders.ToArray());
    }

    private async Task<PreferenceRun> PreferencesAsync(string name, string[] texts,
        CancellationToken cancellationToken)
    {
        MemoryEvent[] events = CreateEvents(texts);
        var writes = new List<WriteObservation>();
        string worldId = "";
        for (int i = 0; i < events.Length; i++)
        {
            var result = await memory.IngestAsync(events[i], cancellationToken);
            // LongMemory maps the caller's world name to the canonical world_id used by /v1/recall.
            worldId = result.Node.World.WorldId;
            writes.Add(new(Label(events[i].Id), result.Node.Content.Claims.Select(claim => claim.Topic).ToArray(),
                result.Edges.Select(edge => edge.Type).ToArray(),
                await ActiveAsync(events.Take(i + 1), cancellationToken)));
        }

        var query = new RecallQuery(ReportQuestion, "strict", worldId, At(5));
        var reports = await memory.RecallAsync(query, cancellationToken);
        var tight = await memory.RecallAsync(query with { TokenBudget = 1 }, cancellationToken);
        var earlier = new RecallQuery("What was my alert_destination?", "historical", worldId, At(5),
            ValidTime: At(1));
        var historyNamed = await memory.RecallAsync(earlier, cancellationToken);
        var historyNatural = await memory.RecallAsync(earlier with { Text = "Where should alerts be sent?" },
            cancellationToken);

        // Retry an already-superseded event with the same ID to verify write idempotency.
        var retry = await memory.IngestAsync(events[0], cancellationToken);
        Evidence[] service = reports.Context!.Items.Select(node => new Evidence(Label(node.Id), node.Content.Raw))
            .ToArray();
        var variants = new List<Variant>();
        foreach (var (variant, candidates) in new (string, Evidence[])[]
        {
            ("baseline", []),
            ("recalled", service),
            ("oracle", [new("day-2", texts[1])]),
        })
        {
            var request = PromptBuilder.Build(ReportQuestion, candidates, evidenceBudget: 320);
            variants.Add(new(variant, request, await answer(request, cancellationToken)));
        }

        return new(name, writes.ToArray(),
            new(reports.Items!.Select(item => Label(item.Node.Id)).ToArray(),
                service.Select(item => item.Id).ToArray(), reports.Context.TokensUsed),
            historyNamed.Timeline!.WorldTruthAtTime.Select(node => Label(node.Id)).ToArray(),
            historyNatural.Timeline!.WorldTruthAtTime.Select(node => Label(node.Id)).ToArray(),
            tight.Items!.Select(item => Label(item.Node.Id)).ToArray(),
            tight.Context!.Items.Select(node => Label(node.Id)).ToArray(),
            retry.Diff.CreatedNodeIds.Length, retry.Diff.CreatedEdgeIds.Length,
            await ActiveAsync(events, cancellationToken), variants.ToArray());
    }

    private async Task<string[]> ActiveAsync(IEnumerable<MemoryEvent> events, CancellationToken cancellationToken)
    {
        var active = new List<string>();
        foreach (var item in events)
        {
            var node = await memory.ExplainAsync(item.Id, cancellationToken);
            if (node.State.Status == "active")
                active.Add(Label(node.Id));
        }

        return active.ToArray();
    }

    private static MemoryEvent[] CreateEvents(string[] texts)
    {
        string world = "replay-" + Guid.NewGuid().ToString("N");
        return texts.Select((text, index) =>
        {
            int day = index + 1;
            string id = $"{world}:day-{day}";
            return new MemoryEvent(id, "default", world, text, At(day), At(day), new Source(id));
        }).ToArray();
    }

    private static string Label(string id) => id[(id.LastIndexOf(':') + 1)..];
}
