# Can a .NET agent change one preference without forgetting another?

A support assistant starts with email alerts and French reports. A user changes alerts to chat. This .NET 10 console replay asks what Cavira LongMemory kept, what it returned for a report-language question, and what went into the answer prompt. It also compares chronological and delayed delivery of three changes to one preference.

[Article draft and research](https://github.com/cmalpass/chrismalpass.com/issues/86) · [Recorded runs](docs/evidence/README.md)

## What the replay observes

| Checkpoint | `Verbatim` statements | `Named` statements | What causes it |
| --- | --- | --- | --- |
| Write topics & supersession | All 3 collapse to `preference:user:general`; day 3 supersedes day 2 (`French`) | Separate `alert_destination` and `report_language` topics; day 3 supersedes only day 1 | Deterministic claim extraction |
| Report question recall (`strict`) | Only `day-3` (`chat`); answer is `I don't know.` | `day-3` and `day-2` fit in `ServicePacked`; answer is `French.` | Topic lifecycle + `synthetic` ranking (`day-3` before `day-2`) |
| 1-token budget (`TightPacked`) | `TightRanked` keeps `day-3`; `TightPacked` is empty | `TightRanked` keeps `day-3`, `day-2`; `TightPacked` is empty | Service context budget |
| Historical day-1 query | `EarlierNamed` empty; `EarlierNatural` finds `day-1` | `EarlierNamed` finds `day-1`; `EarlierNatural` empty | Subject relevance filtering and query wording |
| Exact retry (`events[0]`) | `0` new nodes/edges | `0` new nodes/edges | Service write idempotency |
| Delayed delivery (`1,3,2` / `3,1,2`) | — | Older events remain active and rank ahead of `day-3` | Observed lifecycle and ranking for these arrival orders |

## Repository layout

- [src/LongMemoryClient.cs](src/LongMemoryClient.cs): Typed HTTP client for `/v1/ingest`, `/v1/recall`, and `/v1/explain/{id}` with response-shape validation.
- [src/Replay.cs](src/Replay.cs): Replay fixture (`Verbatim`, `Named`, `DeliveryOrder`) and `PromptBuilder` (320-byte UTF-8 evidence cap).
- [src/Program.cs](src/Program.cs): Console entry point with scripted responder or optional Ollama `/api/chat` provider.
- [tests/ReplayTests.cs](tests/ReplayTests.cs): Unit tests for prompt packing, byte-budget boundary, response validation, and error handling.
- [tests/verify_replay.py](tests/verify_replay.py) & [tests/verify_restart.sh](tests/verify_restart.sh): Report checkpoint verifier and container-recreation persistence probe.

## Run with Docker Compose

From this repository’s root, run the following commands in bash/zsh with Docker and Compose installed (on PowerShell, use `mkdir results` instead of `mkdir -p results`). Python 3 is only needed for the report assertions.

```bash
mkdir -p results
docker compose --progress quiet run --rm -T --build replay > results/replay.json
python3 tests/verify_replay.py results/replay.json
```

The images build the pinned LongMemory npm package and .NET application. Compose starts the API on its private network and waits for its health check. LongMemory writes an actual SQLite database and uses synthetic embeddings. The default answer is scripted and needs no model downloads or credentials. The bundled service key is for this isolated synthetic setup.

- **Engine behavior and retrieval:** Claim-topic extraction, supersession edges, `TokenBudget = 1` packing (`TightRanked` vs. `TightPacked`), exact-retry idempotency (`RetryCreatedNodes`, `RetryCreatedEdges`, `ActiveAfterRetry`), and delivery-order state transitions reflect this version’s behavior for these fixtures. Strict recall ranks candidates with synthetic embeddings in this setup. Historical recall follows a separate path and filters candidates by subject relevance before building the timeline.
- In `Verbatim.Writes`, follow the active IDs after each write. In `Named.Writes`, see which correction produced a supersession edge.
- Compare `Reports.Ranked`, `Reports.ServicePacked`, and each variant’s `Request.IncludedIds`. The model input is visible in `Request.Prompt`. The application limits the serialized evidence block to 320 UTF-8 bytes after the service applies its own budget; both items in the `Named` fixture fit within 320 bytes, while [tests/ReplayTests.cs](tests/ReplayTests.cs) tests local truncation when candidates exceed the cap.
- Compare `EarlierNamed` and `EarlierNatural` for wording sensitivity in date-scoped recall. Compare `TightRanked` and `TightPacked` to see what happens when the service budget is one token.
- Check `DeliveryOrder` for the same values and event timestamps replayed in three orders. The labels `day-1`, `day-2`, and `day-3` correspond to email, pager, and chat in those runs.

Run `docker compose down` to stop the service. Compose keeps the synthetic database in a project-scoped volume. Each replay creates fresh worlds in the database. Use `docker compose down --volumes` to remove this demo’s stored data when you no longer need it.

## Run with a local model

Start Ollama on an address reachable from the replay container and install a chat model, for example `ollama pull qwen2.5:3b`. Then run (on PowerShell, set `$env:OLLAMA_MODEL = "qwen2.5:3b"` before `docker compose ...`):

```bash
mkdir -p results
OLLAMA_MODEL=qwen2.5:3b docker compose --progress quiet run --rm -T --build replay > results/ollama.json
python3 tests/verify_replay.py results/ollama.json
```

The default model URL inside Compose is `http://host.docker.internal:11434/`. Set `OLLAMA_URL` when using another endpoint. Leave the synthetic data and local-only service binding in place for the experiment. The live option changes answer generation and keeps the memory and embedding setup identical. `tests/verify_replay.py` also verifies all structural memory checkpoints and non-empty token usage on `results/ollama.json`. Compare the no-evidence, recalled-evidence, and oracle-evidence inputs. A provider’s input and output counts are included when returned.

## Run directly with .NET

With the .NET 10 SDK and an existing local LongMemory service, set `LONGMEMORY_URL` and `LONGMEMORY_API_KEY` if needed. The defaults are `http://127.0.0.1:7331/` and the demo key used in Compose. ([compose.yaml](compose.yaml) keeps `memory` on its private Compose network without publishing a host port by default.) Give the replay a test database and the same embedding settings as [compose.yaml](compose.yaml) to reproduce the example.

```bash
dotnet run --project src -- results/replay.json
dotnet test LongMemoryDemo.sln
```

The console writes JSON to stdout when it receives no path. The .NET tests check prompt packing, the HTTP client’s ranked/context response fields, and failure handling. The report verifier runs on the actual Compose result and checks the observed preference lifecycle, history, budgeting, retry, and ordering behavior. To verify that a saved memory survives container recreation on the Compose volume and an exact retry does not create new records, run `sh tests/verify_restart.sh`. It creates and removes its own Compose project, volume, and local image.

The replay is single-user and sends only synthetic data. World selection scopes this fixture. Operational settings, authorization, and retention policy belong to the application.
