# Can a .NET agent change one preference without forgetting another?

A support assistant starts with email alerts and French reports. A user changes alerts to chat. This .NET 10 console replay asks what Cavira LongMemory kept, what it returned for a report-language question, and what went into the answer prompt. It also compares chronological and delayed delivery of three changes to one preference.

[Research and article discussion](https://github.com/cmalpass/chrismalpass.com/issues/86) · [Recorded runs](docs/evidence/README.md)

## Run with Docker Compose

From this repository’s root, run the following commands with Docker and Compose installed. Python 3 is only needed for the report assertions.

```bash
mkdir -p results
docker compose --progress quiet run --rm -T --build replay > results/replay.json
python3 tests/verify_replay.py results/replay.json
```

The images build the pinned LongMemory npm package and .NET application. Compose starts the API on its private network and waits for its health check. LongMemory writes an actual SQLite database and uses synthetic embeddings. The default answer is scripted and needs no model downloads or credentials. The bundled service key is for this isolated synthetic setup.

- In `Verbatim.Writes`, follow the active IDs after each write. In `Named.Writes`, see which correction produced a supersession edge.
- Compare `Reports.Ranked`, `Reports.ServicePacked`, and each variant’s `Request.IncludedIds`. The model input is visible in `Request.Prompt`. The application limits the serialized evidence block to 320 UTF-8 bytes, and the service applies its own budget before that.
- Compare `EarlierNamed` and `EarlierNatural` for wording sensitivity in date-scoped recall. Compare `TightRanked` and `TightPacked` to see what happens when the service budget is one token.
- Check `DeliveryOrder` for the same values and event timestamps replayed in three orders. The labels `day-1`, `day-2`, and `day-3` correspond to email, pager, and chat in those runs.

Run `docker compose down` to stop the service. Compose keeps the synthetic database in a project-scoped volume. Each replay creates fresh worlds in the database. Use `docker compose down --volumes` to remove this demo’s stored data when you no longer need it.

## Run with a local model

Start Ollama on an address reachable from the replay container and install a chat model, for example `ollama pull qwen2.5:3b`. Then run:

```bash
mkdir -p results
OLLAMA_MODEL=qwen2.5:3b docker compose --progress quiet run --rm -T --build replay > results/ollama.json
```

The default model URL inside Compose is `http://host.docker.internal:11434/`. Set `OLLAMA_URL` when using another endpoint. Leave the synthetic data and local-only service binding in place for the experiment. The live option changes answer generation and keeps the memory and embedding setup identical. Compare the no-evidence, recalled-evidence, and oracle-evidence inputs. A provider’s input and output counts are included when returned.

## Run directly with .NET

With the .NET 10 SDK and an existing local LongMemory service, set `LONGMEMORY_URL` and `LONGMEMORY_API_KEY` if needed. The defaults are `http://127.0.0.1:7331/` and the demo key used in Compose. Give the replay a test database and the same embedding settings as [compose.yaml](compose.yaml) to reproduce the example.

```bash
dotnet run --project src -- results/replay.json
dotnet test LongMemoryDemo.sln
```

The console writes JSON to stdout when it receives no path. The .NET tests check prompt packing, the HTTP client’s ranked/context response fields, and failure handling. The report verifier runs on the actual Compose result and checks the observed preference lifecycle, history, budgeting, retry, and ordering behavior.

The replay is single-user and sends only synthetic data. World selection scopes this fixture. Operational settings, authorization, and retention policy belong to the application.
