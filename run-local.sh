#!/bin/bash
# Run PA3 locally: API + frontend
# Usage: ./run-local.sh

set -e
cd "$(dirname "$0")"

API_PORT=5032
FRONTEND_PORT=3999

cleanup() {
  echo ""
  echo "Shutting down..."
  kill $API_PID $FRONTEND_PID 2>/dev/null || true
  exit 0
}
trap cleanup SIGINT SIGTERM

fuser -k $API_PORT/tcp 2>/dev/null || true
fuser -k $FRONTEND_PORT/tcp 2>/dev/null || true
sleep 1

echo "Starting API (port $API_PORT)..."
cd API
dotnet run --launch-profile http --urls "http://0.0.0.0:$API_PORT" &
API_PID=$!
cd ..

echo "Starting frontend (port $FRONTEND_PORT)..."
cd Client
npx -y serve . -l $FRONTEND_PORT &
FRONTEND_PID=$!
cd ..

sleep 3
echo ""
echo "=========================================="
echo "  PA3 running locally"
echo "  API:      http://localhost:$API_PORT (and LAN IP)"
echo "  Frontend: http://localhost:$FRONTEND_PORT"
echo "=========================================="
echo ""
echo "Press Ctrl+C to stop both"
wait

