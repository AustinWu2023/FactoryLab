#!/usr/bin/env bash
# Smoke test against a running FactoryLab stack (docker compose up).
# Verifies the real images end to end: API ready, Web up, Worker heartbeat, and a short
# simulation run that completes, publishes telemetry and reaches monitoring via MQTT.
#
# Usage: scripts/smoke-test.sh [API_URL] [WEB_URL]
# Needs: bash, curl, jq. Starts one 10-second run (demo seed devices) against the target stack.
set -euo pipefail

API_URL="${1:-${API_URL:-http://127.0.0.1:5080}}"
WEB_URL="${2:-${WEB_URL:-http://127.0.0.1:5081}}"
RUN_SECONDS="${SMOKE_RUN_SECONDS:-10}"

step() { printf '\n==> %s\n' "$*"; }
fail() { printf '\nSMOKE TEST FAILED: %s\n' "$*" >&2; exit 1; }

# wait_for <description> <timeout seconds> <command...>: retries the command every 2 s.
wait_for() {
  local what="$1" timeout="$2"; shift 2
  local deadline=$((SECONDS + timeout))
  until "$@"; do
    (( SECONDS < deadline )) || fail "timed out after ${timeout}s waiting for ${what}"
    sleep 2
  done
}

http_ok() { curl -fsS -o /dev/null -m 5 "$1"; }

step "API ready: ${API_URL}/health/ready"
wait_for "API readiness" 120 http_ok "${API_URL}/health/ready"

step "Web up: ${WEB_URL}"
wait_for "Web liveness" 60 http_ok "${WEB_URL}/health/live"
http_ok "${WEB_URL}/" || fail "Web root page did not return 2xx"

step "Worker heartbeat"
worker_alive() {
  curl -fsS -m 5 "${API_URL}/api/v1/simulation/workers" \
    | jq -e '[.[] | select((now - (.lastSeenAt | sub("\\.[0-9]+"; "") | sub("\\+00:00$"; "Z") | fromdateiso8601)) < 60)] | length > 0' >/dev/null
}
wait_for "a worker heartbeat" 90 worker_alive

step "Demo devices seeded"
device_count=$(curl -fsS -m 5 "${API_URL}/api/v1/devices?pageSize=200" | jq '[.items[] | select(.enabled)] | length')
(( device_count > 0 )) || fail "no enabled devices (is Database__SeedDemoData on?)"
echo "enabled devices: ${device_count}"

step "Start a ${RUN_SECONDS}s simulation run"
run_id=$(curl -fsS -m 10 -X POST "${API_URL}/api/v1/simulation-runs" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: smoke-$(date +%s)-$$" \
  -d "{\"durationSeconds\": ${RUN_SECONDS}, \"seed\": 1}" | jq -r '.runId')
[[ -n "$run_id" && "$run_id" != null ]] || fail "start run returned no runId"
echo "run: ${run_id}"

step "Wait for the run to finish"
run_json=""
run_finished() {
  run_json=$(curl -fsS -m 5 "${API_URL}/api/v1/simulation-runs/${run_id}")
  jq -e '.run.status | IN("Completed","Stopped","Failed","Interrupted")' <<<"$run_json" >/dev/null
}
wait_for "run ${run_id} to finish" $((RUN_SECONDS + 90)) run_finished
jq '.run | {status, deviceCount, counters, error}' <<<"$run_json"

status=$(jq -r '.run.status' <<<"$run_json")
[[ "$status" == Completed ]] || fail "run ended as ${status}: $(jq -r '.run.error // ""' <<<"$run_json")"
published=$(jq '.run.counters.published // 0' <<<"$run_json")
(( published > 0 )) || fail "run completed but published no telemetry"
failed=$(jq '.run.counters.failed // 0' <<<"$run_json")
(( failed == 0 )) || fail "run reported ${failed} failed publishes"

step "Telemetry reached monitoring over MQTT"
snapshots_present() {
  curl -fsS -m 5 "${API_URL}/api/v1/monitoring/devices?runId=${run_id//-/}" | jq -e 'length > 0' >/dev/null
}
wait_for "monitoring snapshots for run ${run_id}" 30 snapshots_present

printf '\nSMOKE TEST PASSED (run %s, %s messages published)\n' "$run_id" "$published"
