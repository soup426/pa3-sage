#!/usr/bin/env bash
# PA3 chat smoke tests (local)
# Usage: ./scripts/test-chat.sh [BASE_URL]

set -u

BASE="${1:-http://localhost:5032}"
API_KEY="${PA3_API_KEY:-}"

pass() { echo "  OK:  $1"; }
fail() { echo "  FAIL:$1"; FAILED=1; }

FAILED=0

post() {
  local payload="$1"
  local hdrs=(-H "Content-Type: application/json")
  if [ -n "$API_KEY" ]; then hdrs+=(-H "X-PA3-API-Key: $API_KEY"); fi
  curl -s -S -X POST "$BASE/api/chat" "${hdrs[@]}" -d "$payload"
}

expect_json() {
  python3 -c 'import sys,json; json.load(sys.stdin); print("OK_JSON")' "$@"
}

echo "=== PA3 Chat Smoke Test ($BASE) ==="

echo ""
echo "[0] Health"
curl -s -S "$BASE/api/health" | python3 -c 'import sys,json; o=json.load(sys.stdin); assert o.get("ok") is True' >/dev/null
if [ $? -eq 0 ]; then pass "GET /api/health"; else fail "GET /api/health"; fi

echo ""
echo "[0b] Ollama connectivity (via API)"
M=$(curl -s -S "$BASE/api/ollama/models" ${API_KEY:+-H "X-PA3-API-Key: $API_KEY"} || true)
echo "$M" | python3 -c 'import sys,json; o=json.load(sys.stdin); assert isinstance(o.get("allModels"), list)' >/dev/null 2>&1
if [ $? -ne 0 ]; then
  echo "  SKIP: Ollama not reachable from this host/API (expected on homelab at 10.0.0.161)."
  echo ""
  if [ $FAILED -eq 0 ]; then
    echo "Core API health test passed. (Ollama tests skipped.)"
    exit 0
  else
    echo "Some core tests failed."
    exit 1
  fi
fi
pass "Ollama reachable"

MODEL=$(echo "$M" | python3 -c 'import sys,json; o=json.load(sys.stdin); cms=o.get("chatModels") or []; print(cms[0] if cms else "")')
if [ -z "$MODEL" ]; then
  echo "  SKIP: No chat models returned by /api/ollama/models."
  exit 0
fi
pass "Using model: $MODEL"

EMBED=$(echo "$M" | python3 -c 'import sys,json; o=json.load(sys.stdin); em=o.get("embeddingModels") or []; print(em[0] if em else "")')
if [ -z "$EMBED" ]; then
  echo "  NOTE: No embedding model detected. Notes/web RAG tests will be skipped."
fi

echo ""
echo "[1] Ollama: plain chat (no RAG)"
R=$(post "{\"message\":\"Say hello in 3 words.\",\"llmProvider\":\"ollama\",\"llmModel\":\"$MODEL\",\"useRag\":false,\"includeInternet\":false}")
echo "$R" | expect_json >/dev/null && pass "JSON response" || fail "JSON response"
echo "$R" | python3 -c 'import sys,json; o=json.load(sys.stdin); assert isinstance(o.get("message"),str) and o["message"].strip(); assert isinstance(o.get("citations"),list); assert o.get("providerUsed")=="ollama"; assert isinstance(o.get("latencyMs"),int)'
if [ $? -eq 0 ]; then pass "Non-empty message"; else fail "Non-empty message"; fi

echo ""
echo "[2] Ollama: notes RAG scoped to MIS 460"
if [ -z "$EMBED" ]; then
  echo "  SKIP: embeddings not configured on Ollama."
else
  R=$(post "{\"message\":\"Give me an overview of MIS 460 using my notes.\",\"llmProvider\":\"ollama\",\"llmModel\":\"$MODEL\",\"useRag\":true,\"includeInternet\":false}")
  echo "$R" | python3 -c 'import sys,json; o=json.load(sys.stdin); paths=[c.get("path","") for c in o.get("citations",[]) if c.get("sourceType")=="notes"]; assert paths; bad=[p for p in paths if "MIS 460" not in p]; assert not bad, bad[:5]'
  if [ $? -eq 0 ]; then pass "Notes citations are MIS 460-only"; else fail "Notes citations are MIS 460-only"; fi
fi

echo ""
echo "[2b] Ollama: notes RAG scoped to other courses"
courses=("MIS 321" "MIS 330" "MIS 464" "GBA 246" "CySA")
if [ -z "$EMBED" ]; then
  echo "  SKIP: embeddings not configured on Ollama."
else
  for C in "${courses[@]}"; do
    R=$(post "{\"message\":\"Give me an overview of $C using my notes.\",\"llmProvider\":\"ollama\",\"llmModel\":\"$MODEL\",\"useRag\":true,\"includeInternet\":false}")
    echo "$R" | python3 -c "import sys,json; o=json.load(sys.stdin); paths=[c.get('path','') for c in o.get('citations',[]) if c.get('sourceType')=='notes']; assert paths; bad=[p for p in paths if '$C' not in p]; assert not bad, bad[:5]" >/dev/null
    if [ $? -eq 0 ]; then pass \"Notes citations are ${C}-only\"; else fail \"Notes citations are ${C}-only\"; fi
  done
fi

echo ""
echo "[3] Ollama: internet RAG pinned kernel.org"
R=$(post "{\"message\":\"Include internet: Find the current stable and longterm Linux kernel versions.\",\"llmProvider\":\"ollama\",\"llmModel\":\"$MODEL\",\"useRag\":false,\"includeInternet\":true}")
echo "$R" | python3 -c 'import sys,json; o=json.load(sys.stdin); web=[x for x in o.get("citations",[]) if x.get("sourceType")=="web"]; k=[w for w in web if w.get("uri","")=="https://www.kernel.org/"]; assert k; sn=(k[0].get("snippet","") or "").lower(); assert "stable:" in sn and "longterm:" in sn'
if [ $? -eq 0 ]; then pass "Kernel.org citation + stable/longterm output"; else fail "Kernel.org citation + stable/longterm output"; fi

echo ""
echo "[4] Ollama: internet RAG general query returns web citations"
if [ -z "$EMBED" ]; then
  echo "  SKIP: embeddings not configured on Ollama."
else
  R=$(post "{\"message\":\"Include internet: What is RAG in LLMs? Give 1-2 sources.\",\"llmProvider\":\"ollama\",\"llmModel\":\"$MODEL\",\"useRag\":false,\"includeInternet\":true}")
  echo "$R" | python3 -c 'import sys,json; o=json.load(sys.stdin); web=[x for x in o.get("citations",[]) if x.get("sourceType")=="web" and x.get("uri")]; assert len(web)>0'
  if [ $? -eq 0 ]; then pass "Has web citations"; else fail "Has web citations"; fi
fi

echo ""
if [ $FAILED -eq 0 ]; then
  echo "All chat tests passed."
  exit 0
else
  echo "Some chat tests failed."
  exit 1
fi

