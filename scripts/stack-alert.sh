#!/bin/sh
# Alert check (spec: logging, criterion 1). Run it after `docker compose stop db`, in a throwaway curl
# container on the Compose network, like stack-smoke.sh; afterwards: docker compose start db
set -eu

API=${API:-http://api:8080}
MAIL=${MAIL:-http://mail:8025}
EMAIL="alert-$(date +%s)@example.com"

echo "register with the database down: expect a generic 500"
status=$(curl -sS -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' \
  -d "{\"email\":\"$EMAIL\",\"password\":\"correct horse battery\"}" "$API/auth/register")
[ "$status" = 500 ] || { echo "got $status"; exit 1; }

echo "wait for WebAPI's alert in Mailpit"
for _ in $(seq 30); do
  id=$(curl -fsS "$MAIL/api/v1/search?query=to:alerts@health-agent.local%20subject:WebAPI" |
    sed -n 's/.*"ID":"\([^"]*\)".*/\1/p' | head -n 1)
  if [ -n "$id" ]; then
    # The address was in the failed request; an alert must never carry it.
    if curl -fsS "$MAIL/api/v1/message/$id" | grep -q "$EMAIL"; then echo "the alert leaks the address"; exit 1; fi
    echo "stack alert check passed"
    exit 0
  fi
  sleep 1
done
echo "no alert from WebAPI"
exit 1
