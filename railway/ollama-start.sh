#!/bin/sh
set -eu

MODELS="${OLLAMA_PULL_MODELS:-${OLLAMA_MODEL:-gemma3:4b}}"
ollama serve &
SERVER_PID=$!
trap 'kill "$SERVER_PID" 2>/dev/null || true' INT TERM

until ollama list >/dev/null 2>&1; do
  sleep 2
done

OLD_IFS="$IFS"
IFS=', '
set -- $MODELS
IFS="$OLD_IFS"

for MODEL in "$@"; do
  [ -n "$MODEL" ] || continue
  if ! ollama show "$MODEL" >/dev/null 2>&1; then
    ollama pull "$MODEL"
  fi
done

wait "$SERVER_PID"
