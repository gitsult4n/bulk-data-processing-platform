#!/usr/bin/env bash
# Evidence helpers. Requires curl + jq. Source it:  source scripts/demo.sh
# API defaults to the http launch profile port.
API="${API:-http://localhost:5276}"

register() { curl -s -o /dev/null -w "%{http_code}\n" -X POST "$API/api/auth/register" -H 'Content-Type: application/json' -d "{\"username\":\"$1\",\"password\":\"$2\"}"; }
login()    { curl -s -X POST "$API/api/auth/login" -H 'Content-Type: application/json' -d "{\"username\":\"$1\",\"password\":\"$2\"}" | jq -r .token; }
upload()   { curl -s -X POST "$API/api/jobs" -H "Authorization: Bearer $1" -F "file=@$2" | jq -r .id; }
start()    { curl -s -o /dev/null -w "%{http_code}\n" -X POST "$API/api/jobs/$2/start"  -H "Authorization: Bearer $1"; }
cancel()   { curl -s -o /dev/null -w "%{http_code}\n" -X POST "$API/api/jobs/$2/cancel" -H "Authorization: Bearer $1"; }
retry()    { curl -s -o /dev/null -w "%{http_code}\n" -X POST "$API/api/jobs/$2/retry"  -H "Authorization: Bearer $1"; }
status()   { curl -s "$API/api/jobs/$2" -H "Authorization: Bearer $1"; }
errors()   { curl -s "$API/api/jobs/$2/errors" -H "Authorization: Bearer $1"; }
jobs()     { curl -s "$API/api/jobs" -H "Authorization: Bearer $1" | jq .; }
audit()    { curl -s "$API/api/audit?jobId=$2" -H "Authorization: Bearer $1" | jq .; }
watch()    {
  while :; do
    s=$(status "$1" "$2")
    echo "$s" | jq -c '{status,attempt,processedRows,totalRows,successCount,failureCount,percent,rowsPerSecond,etaSeconds}'
    [[ $(echo "$s" | jq -r .status) =~ ^(Completed|Failed|Cancelled)$ ]] && break
    sleep 2
  done
}

cat <<'USAGE'
Loaded. Example flow:
  register user1 Pass123! ; register user2 Pass123!
  T1=$(login user1 Pass123!) ; T2=$(login user2 Pass123!) ; A=$(login admin Admin123!)
  python3 scripts/gen_customers.py 1000000 2 > /tmp/customers.csv
  J=$(upload $T1 /tmp/customers.csv) ; start $T1 $J ; time watch $T1 $J        # LOAD
  start $T1 $J                                                                  # DUP START -> 409
  errors $T1 $J | head                                                          # CORRECTNESS
  status $T2 $J ; errors $T2 $J                                                 # ISOLATION -> 404
  cancel $T1 $J ; retry $A $J ; audit $A $J                                     # CANCEL / RETRY / AUDIT
  RESILIENCE: start, wait ~10s, kill the app (Ctrl+C), start it again, watch -> attempt 2, resumes from checkpoint
USAGE
