// Runs inside the memory container. Every invocation uses the same synthetic event.
const [phase, world] = process.argv.slice(2);
const apiKey = process.env.LONGMEMORY_API_KEY || "local-synthetic-demo";
const id = world + ":event";
const event = {
    id,
    world,
    user_id: "default",
    text: "I prefer French as my report_language.",
    at: 1767225600000,
    valid_from: 1767225600000,
    source: { id, kind: "manual", reliability: 1 },
};

async function request(path, payload) {
    const response = await fetch("http://127.0.0.1:7331/" + path, {
        method: payload ? "POST" : "GET",
        headers: { "Content-Type": "application/json", "X-API-Key": apiKey },
        body: payload ? JSON.stringify(payload) : undefined,
        signal: AbortSignal.timeout(10000),
    });
    if (!response.ok) throw new Error(path + " returned " + response.status);
    return (await response.json()).data;
}

if (phase === "write") {
    const result = await request("v1/ingest", event);
    if (!result.diff.created_node_ids.includes(id)) throw new Error("Initial write was not recorded.");
} else if (phase === "read") {
    const result = await request("v1/explain/" + encodeURIComponent(id));
    if (result.node?.content?.raw !== event.text || result.node?.state?.status !== "active")
        throw new Error("Memory did not survive restart.");
    const retry = await request("v1/ingest", event);
    if (retry.diff.created_node_ids.length || retry.diff.created_edge_ids.length)
        throw new Error("Retry created new records.");
} else {
    throw new Error("Expected write or read phase.");
}
console.log(phase + " verified");
