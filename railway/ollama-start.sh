#!/bin/sh
set -eu

MODEL="${OLLAMA_MODEL:-gemma3:4b}"
ollama serve &
SERVER_PID=$!
trap 'kill "$SERVER_PID" 2>/dev/null || true' INT TERM

until ollama list >/dev/null 2>&1; do
  sleep 2
done

if ! ollama show "$MODEL" >/dev/null 2>&1; then
  ollama pull "$MODEL"
fi

wait "$SERVER_PID"
