# LLMExpert chat service

This is the answer-generation service behind [llmexpert.io](https://llmexpert.io). The
API service ([rag-widget](https://github.com/randallgann/rag-widget)) ingests YouTube
channels, videos and documents into Qdrant; this service takes a question, retrieves
the matching passages from that memory, and streams back an answer with timestamped
citations through Semantic Kernel.

It began as Microsoft's [Chat Copilot](https://github.com/microsoft/chat-copilot) sample
(MIT) and keeps that lineage in its history. Microsoft's original README is kept at
[docs/UPSTREAM_README.md](docs/UPSTREAM_README.md). The changes since the fork are the
LLMExpert parts: Qdrant collections keyed to the platform's users and contexts, per-user
model and provider selection, a Postgres-backed knowledge-base stats path, and the
platform's deployment shape.

I build and run it alone. It is published so the platform can be read, run and learned
from; see the walkthroughs in
[llmexpert-platform/docs/learn](https://github.com/randallgann/llmexpert-platform/tree/main/docs/learn).

## How it fits

- `webapi/` is the service that runs in production (net8.0, ASP.NET Core, Semantic Kernel).
  It is deployed on the platform's single k3s node as `chat-copilot-webapi`, behind the
  API gateway, and is only reached by the API service.
- `memorypipeline/` and `webapp/` are the upstream sample's worker and React app; the
  platform does not deploy them.
- Model keys are resolved per chat turn: the user's own key for the chosen provider if
  they saved one in the platform, otherwise the house key read from Google Secret
  Manager at startup (`webapi/Extensions/GoogleCloudSecretManagerExtensions.cs`), with
  an environment-variable fallback for local runs. OpenAI is the default provider;
  Anthropic, Google AI and xAI are available when a key exists.

## Running it locally

```bash
cd webapi
export OPENAI_API_KEY=...        # your own key; nothing here is checked in
dotnet run
```

The platform's one-command local stack (compose, emulators for the Google services) is
documented in the platform repo's learn/03 walkthrough; it builds this service from
source.

## Secrets

No key, token or credential is in this repository or its history. `webapi/appsettings.json`
holds empty `ApiKey` fields on purpose; production values live in Secret Manager and
are never committed. `scripts/.env` is Microsoft's upstream defaults file and holds no
secrets.

## License

MIT, from Microsoft's original work, with LLMExpert modifications. See [LICENSE](LICENSE).
