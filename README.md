# MIS-321 PA3

Full-stack PA3: **vanilla JS + Bootstrap** frontend, **ASP.NET Core Web API (.NET 9)** backend, **MySQL**, plus **LLM + RAG + function calling**.

## Project structure

```
PA3/
├── API/                 # ASP.NET Core Web API
├── Client/              # Frontend SPA (static)
├── Database/            # schema.sql
├── Documents/           # (optional) writeups
└── run-local.sh         # run API + frontend
```

## Prereqs

- .NET SDK 9
- Node (only used to run a static file server for the frontend)
- Ollama running locally (`http://localhost:11434`)
- MySQL running (you already have a `mysql` docker container on port 3306)

## Configuration

Backend config lives in `API/appsettings.json`.

Important values:
- **MySQL**: `ConnectionStrings:Default`
- **Ollama**: `Ollama:BaseUrl`, `Ollama:Model`, `Ollama:EmbeddingModel`
- **RAG Notes path**: `Rag:ObsidianNotesPath` (defaults to `/home/soup/Documents/Notes`)
- **Anthropic** (optional / Claude): set `Anthropic:ApiKey` (or env var `ANTHROPIC__APIKEY`)
  - **Model**: `Anthropic:Model` (or env var `ANTHROPIC__MODEL`). If you get a 404 "model not found", change this.

### Initialize DB schema

This repo includes `Database/schema.sql`.

If your MySQL is the `mysql` container (root password `Password`), run:

```bash
docker exec -i mysql mysql -uroot -pPassword < Database/schema.sql
```

## Run locally

```bash
export ANTHROPIC__APIKEY="sk-ant-..."           # only needed for Claude
export ANTHROPIC__MODEL="claude-3-5-sonnet-20241022"  # optional override
./run-local.sh
```

- Frontend: `http://localhost:3999`
- API: `http://localhost:5032`

## Quick API test

```bash
curl -s http://localhost:5032/api/health
curl -s -X POST http://localhost:5032/api/chat \
  -H "Content-Type: application/json" \
  -d '{"message":"What is RAG in LLMs?","llmProvider":"ollama","useRag":true,"includeInternet":false}'
```

## Homelab hosting (Cloudflare Tunnel)

This repo includes a homelab-ready compose file in `docker-compose.yml`.

- **Local models (Ollama)**: expected at `http://10.0.0.161:11434` (set in compose + `API/appsettings.json` in this homelab copy).\n+- **API auth**: when hosted, set an API key and enter it in the UI.\n+\n+### Start services\n+\n+Create a `.env` next to `docker-compose.yml`:\n+\n+```bash\n+MYSQL_ROOT_PASSWORD=change_me\n+MYSQL_PASSWORD=change_me\n+OBSIDIAN_NOTES_PATH=/path/to/your/notes\n+PA3_API_KEY=change_me\n+\n+# Optional\n+ANTHROPIC__APIKEY=\n+ANTHROPIC__MODEL=\n+SEARXNG_BASE_URL=http://10.0.0.x:8080\n+```\n+\n+Then:\n+\n+```bash\n+docker compose up -d --build\n+```\n+\n+- Client: `http://<host>:3999`\n+- API: `http://<host>:5032/api/health`\n+\n+### Cloudflare Tunnel\n+\n+Recommended routing:\n+- `https://pa3.yourdomain/` → client (3999)\n+- `https://pa3.yourdomain/api/*` → api (5032)\n+\n+Protect the hostname with **Cloudflare Access**, and keep the API key enabled (`PA3_API_KEY`).\n*** End Patch"} } }Oops tool JSON wrong. Need apply patch freeform not JSON. Let's redo.

