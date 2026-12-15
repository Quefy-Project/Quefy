#!/usr/bin/env bash
# REST smoke test for a running API (default http://localhost:5080). Needs bash, curl and python.
B=${QUEFY_API:-http://localhost:5080}/api/v1
j() { python -c "import sys,json; d=json.load(sys.stdin); print(eval(sys.argv[1]))" "$1"; }
req() { # method url token body [extra header]
  curl -s -o ${TMPDIR:-/tmp}/quefy_body -w "%{http_code}" -X "$1" "$2" -H "Content-Type: application/json" ${3:+-H "Authorization: Bearer $3"} ${5:+-H "$5"} ${4:+-d "$4"}; }
show() { echo "[$1] $(head -c ${2:-300} ${TMPDIR:-/tmp}/quefy_body)"; echo; }

echo "--- health: $(curl -s -o /dev/null -w '%{http_code}' ${QUEFY_API:-http://localhost:5080}/health/ready)"
s=$(req POST $B/auth/device "" '{"displayName":"Dmytro","locale":"uk-UA"}'); A=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['accessToken']"); echo "host device: $s"
s=$(req POST $B/auth/device "" '{"displayName":"Anna","avatarColor":"#FF2D55"}'); G=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['accessToken']"); echo "guest device: $s"
s=$(req POST $B/rooms "$A" '{"name":"Friday Night","vibePreset":"party"}'); show $s 400; RID=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['id']"); CODE=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['code']")
s=$(req GET $B/rooms/by-code/$CODE "$G"); show $s 250
s=$(req POST $B/rooms/by-code/$CODE/join "$G"); show $s
s=$(req GET "$B/catalog/search?q=daft%20punk&limit=3" "$G"); show $s 200; T1=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['items'][0]['ref']"); T2=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['items'][1]['ref']"); T3=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['items'][2]['ref']")
echo "refs: $T1 $T2 $T3"
s=$(req POST $B/rooms/$RID/queue "$G" "{\"trackRef\":\"$T1\"}" "Idempotency-Key: k1"); echo "add #1: $s"; ITEM=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['id']")
s=$(req POST $B/rooms/$RID/queue "$G" "{\"trackRef\":\"$T1\"}" "Idempotency-Key: k1"); echo "replay same key: $s id_same=$([ "$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['id']")" = "$ITEM" ] && echo yes || echo no)"
s=$(req POST $B/rooms/$RID/queue "$G" "{\"trackRef\":\"$T2\"}" "Idempotency-Key: k1"); show $s 200
s=$(req POST $B/rooms/$RID/queue "$G" "{\"trackRef\":\"$T1\"}"); show $s 250
s=$(req POST $B/rooms/$RID/queue "$G" "{\"trackRef\":\"$T2\"}"); echo "add #2: $s"
s=$(req POST $B/rooms/$RID/queue "$G" "{\"trackRef\":\"$T3\"}"); show $s 250
s=$(req PUT $B/rooms/$RID/queue/$ITEM/vote "$A" '{"value":1}'); echo "host upvote: $s up=$(cat ${TMPDIR:-/tmp}/quefy_body | j "d['upvotes']")"
s=$(req PUT $B/rooms/$RID/queue/$ITEM/vote "$G" '{"value":1}'); show $s 200
s=$(req POST $B/rooms/$RID/queue "$A" "{\"trackRef\":\"$T3\"}"); echo "host add: $s"
s=$(req GET $B/rooms/$RID/queue "$G"); echo "queue: $s"; cat ${TMPDIR:-/tmp}/quefy_body | python -c "
import sys,json; d=json.load(sys.stdin)
for i in d['items']: print('  #',i['position'],i['track']['artist'],'-',i['track']['title'],'| by',i['addedBy']['displayName'],'| score',i['score'],'|',[(f['kind'],f['value']) for f in i['factors']],'| vibe',i['vibe'])"
echo "--- errors"
s=$(req GET $B/rooms/00000000-0000-0000-0000-000000000001 "$G"); show $s 200
s=$(req POST $B/rooms "$G" '{"name":""}'); show $s 260
s=$(req PATCH $B/rooms/$RID "$G" '{"name":"Hacked","expectedRevision":0}'); show $s 200
s=$(req PATCH $B/rooms/$RID "$A" '{"name":"Friday Night!","expectedRevision":7}'); show $s 260
s=$(req POST $B/rooms/$RID/playback/skip-vote "$G"); show $s 200
s=$(req GET $B/me "" ); show $s 200
s=$(req GET $B/rooms/$RID "$G"); echo "snapshot: $s keys=$(cat ${TMPDIR:-/tmp}/quefy_body | j "list(d.keys())") members=$(cat ${TMPDIR:-/tmp}/quefy_body | j "[m['displayName'] for m in d['members']['members']]")"
echo "--- openapi paths: $(curl -s ${QUEFY_API:-http://localhost:5080}/openapi/v1.json | j "len(d['paths'])") ; docs: $(curl -s -o /dev/null -w '%{http_code}' ${QUEFY_API:-http://localhost:5080}/docs)"
echo "--- metrics sample:"; curl -s ${QUEFY_API:-http://localhost:5080}/metrics | grep -E "^quefy_" | head -12
