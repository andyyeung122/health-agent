#!/bin/sh
# Stack smoke test (spec: identity, "Changes to delivery"). Runs inside a throwaway curl container
# on the Compose network, so it reaches services the host can't (api, mail):
#   docker run --rm --network health-agent_default -v "$PWD/scripts:/scripts:ro" curlimages/curl:8.17.0 sh /scripts/stack-smoke.sh
# Fictional address on a reserved domain; Mailpit catches it, so nothing is really sent.
set -eu

API=${API:-http://api:8080}
MAIL=${MAIL:-http://mail:8025}
EMAIL="smoke-$(date +%s)@example.com"
CREDENTIALS="{\"email\":\"$EMAIL\",\"password\":\"correct horse battery\"}"

# Our own JSON is flat and simple, so sed is enough (no jq in this image).
field() { sed -n "s/.*\"$1\":\"\\([^\"]*\\)\".*/\\1/p"; }

echo "register"
curl -fsS -o /dev/null -H 'Content-Type: application/json' -d "$CREDENTIALS" "$API/auth/register"

echo "token: expect mfa_required"
challenge=$(curl -fsS -H 'Content-Type: application/json' -d "$CREDENTIALS" "$API/auth/token")
echo "$challenge" | grep -q '"status":"mfa_required"'
challenge_id=$(echo "$challenge" | field challengeId)

echo "read the code from Mailpit"
code=""
for _ in 1 2 3 4 5 6 7 8 9 10; do
  id=$(curl -fsS "$MAIL/api/v1/search?query=to:$EMAIL%20subject:code" | field ID | head -n 1)
  if [ -n "$id" ]; then
    code=$(curl -fsS "$MAIL/api/v1/message/$id" | field Text | sed 's/\\r\\n/\n/g; s/\\n/\n/g' | grep -E '^ +[A-Z0-9]{8} *$' | tr -d ' ')
    break
  fi
  sleep 1
done
[ -n "$code" ] || { echo "no sign-in code email for $EMAIL"; exit 1; }

echo "verify"
token=$(curl -fsS -H 'Content-Type: application/json' \
  -d "{\"challengeId\":\"$challenge_id\",\"code\":\"$code\",\"trustDevice\":false}" "$API/auth/mfa/verify" | field accessToken)

echo "bills with the token: a new user has none"
[ "$(curl -fsS -H "Authorization: Bearer $token" "$API/bills")" = "[]" ]

echo "welcome email listed"
curl -fsS "$MAIL/api/v1/search?query=to:$EMAIL%20subject:Welcome" | grep -q '"Subject":"Welcome to Health Agent"'

echo "stack smoke test passed"
