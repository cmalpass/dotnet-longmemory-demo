# Initial replay evidence

Both runs used the .NET 10 Compose application, LongMemory npm 2.1.0 and synthetic fast embeddings with 256 dimensions. The containers ran on arm64 Docker Desktop. Exact base image indexes are in the Dockerfiles and the service package dependencies are locked in `memory/package-lock.json`. IDs in the output are stable fixture labels. Each independent run used fresh worlds. Strict ranking uses the synthetic embedding setup. Historical recall follows a separate path that filters candidates by subject relevance.

- [Scripted Compose run](compose.json) records service ranking, context packets, local prompt selection, state transitions, exact retry behavior, and the fixed responder. The companion verifier passed on this JSON.
- [Local Ollama run](ollama-qwen2.5-3b.json) records one run on Ollama 0.12.11 with `qwen2.5:3b` (model ID `357c53fb659c`). The container ran without GPU passthrough. Requests used temperature 0 and a 96-token generation cap. The same provider and question were used for each arm. Token counts come from Ollama and cover the answer call. This is an exploratory replay with synthetic data.

To reproduce, use the Compose commands in the README. The live test used a local Ollama container on the same Compose network and set `OLLAMA_URL` to its DNS name on port 11434. The same model can be served from the host as described in the README.
