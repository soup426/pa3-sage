# Sage (PA3 Homelab) — Docker `run` Commands

This is the no-`docker compose` version. It runs:

- **Client**: Caddy serving the UI + proxying `/api/*` to the API container
- **API**: ASP.NET Core Web API
- **DB**: **host MySQL** (you said you already have it + tables)

Assumptions:

- Your domain: `sage.campbellthompson.com`
- Cloudflare Tunnel points to the **client** container (port **80** inside container, published as **3999** on host below)
- Ollama is on `http://10.0.0.161:11434`
- Notes mount on host: `/mnt/remotes/10.0.0.142_Documents/Documents/Notes`
- MySQL on host: `3306`, DB `pa3` already created, tables already created

---

## 0) One-time: ensure Ollama embedding model exists

On the Ollama machine (`10.0.0.161`):

```bash
ollama pull nomic-embed-text
```

---

## 1) One-time: create docker network

```bash
docker network create pa3 || true
```

---

## 2) Build the API image

Run this from the `PA3_homelab/` folder:

```bash
docker build -t pa3-api ./API
```
scp -r "/home/soup/Main/School/Spring 2026/MIS-321/Projects/PA3_homelab" root@10.0.0.160:"/mnt/user/appdata/sage"

---

## 3) Run the API container (connects to host MySQL)

Pick values:

- `YOUR_DB_USER`, `YOUR_DB_PASS`
- `PA3_API_KEY` (this is the password graders will type on the login page)

```bash
docker rm -f pa3-api 2>/dev/null || true

docker run -d --name pa3-api \
  --network pa3 \
  --add-host=host.docker.internal:host-gateway \
  -p 5032:5032 \
  -e ASPNETCORE_URLS="http://0.0.0.0:5032" \
  -e ASPNETCORE_ENVIRONMENT="Production" \
  -e ConnectionStrings__Default="Server=Helios;Port=3306;Database=pa3;User=root;Password=<YOUR_DB_PASSWORD>;SslMode=Preferred;" \
  -e Ollama__BaseUrl="http://10.0.0.161:11434" \
  -e Rag__ObsidianNotesPath="/notes" \
  -e Rag__AutoReindexEnabled="true" \
  -e Rag__AutoReindexHours="24" \
  -e Security__ApiKey="<YOUR_PA3_API_KEY>" \
  -v "/mnt/remotes/10.0.0.142_Documents/Documents/Notes":/notes:ro \
  pa3-api
```

Quick checks:

```bash
curl -s http://localhost:5032/api/health
curl -s http://localhost:5032/api/ollama/models
```

If `/api/ollama/models` fails, it’s either routing/network to `10.0.0.161` or the Ollama URL is wrong.

---

## 4) Run the client container (Caddy)

This serves the UI and proxies `/api/*` to `pa3-api:5032` per `deploy/Caddyfile`.

Run from the `PA3_homelab/` folder:

```bash
docker rm -f pa3-client 2>/dev/null || true

docker run -d --name pa3-client \
  --network pa3 \
  -p 3999:80 \
  -v "$PWD/Client":/usr/share/caddy:ro \
  -v "$PWD/deploy/Caddyfile":/etc/caddy/Caddyfile:ro \
  caddy:2
```

Local check:

```bash
curl -I http://localhost:3999/
curl -I http://localhost:3999/api/health
```

---

## 5) Cloudflare Tunnel

Point your Cloudflare Tunnel hostname:

- `sage.campbellthompson.com` → `http://<HOMELAB_HOST_IP>:3999`

Because the UI calls `/api/...` and Caddy proxies it, you don’t need a separate public API hostname.

---

## 6) One-time: index notes now

This clears + rebuilds the notes index.

```bash
curl -s -X POST "http://localhost:5032/api/rag/reindex-notes" \
  -H "X-PA3-API-Key: PA3_API_KEY"
```

Watch logs:

```bash
docker logs -f pa3-api
```

---

## 7) Useful commands

Restart containers:

```bash
docker restart pa3-api
docker restart pa3-client
```

Stop/remove:

```bash
docker rm -f pa3-client pa3-api
```

---

## Notes about host MySQL access (common gotcha)

If the API container can’t connect to MySQL:

- MySQL might be bound to `127.0.0.1` only (container can’t reach it).
- Your MySQL user might be restricted to `localhost` instead of allowing connections from docker bridge.

You want the MySQL user host to allow non-local connections (often `%`) and MySQL listening on an address reachable from docker.

