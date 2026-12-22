#!/bin/bash
# Dry-run test of cleanup-k8s-resources.sh against fixture data in a shared namespace.
# A fake kubectl serves the fixtures, so no cluster is contacted.
#
# Usage: ./cleanup-k8s-resources.test.sh

set -eo pipefail

SCRIPTS_DIR=$(cd "$(dirname "$0")" && pwd)
BASE_DIR="$SCRIPTS_DIR/../base"
TMP=$(mktemp -d)
trap 'rm -r "$TMP"' EXIT

cat > "$TMP/kubectl" <<'FAKE'
#!/usr/bin/env python3
import re, sys

# (name, app label, desired replicas)
REPLICASETS = [
    ("chat-svc-old1", "chat-svc", 0),
    ("estimation-svc-old1", "estimation-svc", 0),
    ("notification-svc-old1", "notification-svc", 0),
    ("overflow-webapp-old1", "overflow-webapp", 0),
    ("overflow-webapp-live1", "overflow-webapp", 3),
    ("profile-svc-old1", "profile-svc", 0),
    ("searxng-old1", "searxng", 0),
    ("stats-svc-old1", "stats-svc", 0),
    ("constant-learning-old1", "constant-learning", 0),
    ("constant-learning-old2", "constant-learning", 0),
    ("unlabelled-old1", None, 0),
]
# (name, app label, status)
PODS = [
    ("chat-svc-evicted", "chat-svc", "Evicted"),
    ("constant-learning-evicted", "constant-learning", "Evicted"),
]
# (name, app label)
JOBS = [("chat-svc-job", "chat-svc"), ("constant-learning-job", "constant-learning")]

args = sys.argv[1:]
if args[:1] != ["get"]:
    sys.exit("fake kubectl: only 'get' is allowed, got: " + " ".join(args))

apps = None
if "-l" in args:
    selector = args[args.index("-l") + 1]
    match = re.fullmatch(r"app in \(([^)]*)\)", selector)
    if not match:
        sys.exit("fake kubectl: unsupported selector: " + selector)
    apps = [a.strip() for a in match.group(1).split(",")]

def selected(rows):
    return [r for r in rows if apps is None or r[1] in apps]

kind = args[1]
if kind == "rs":
    for name, _, replicas in selected(REPLICASETS):
        print(f"{name} {replicas} {replicas} {replicas} 1d")
elif kind == "pods" and "--no-headers" in args:
    for name, _, status in selected(PODS):
        print(f"{name} 0/1 {status} 0 1d")
elif kind == "pods":
    print("overflow-webapp-live1", end="")
elif kind == "jobs":
    for name, _ in selected(JOBS):
        print(f"{name} 2020-01-01T00:00:00Z")
else:
    sys.exit("fake kubectl: unknown kind: " + kind)
FAKE

# `date -d` is GNU only; this keeps the Job section testable on macOS too.
cat > "$TMP/date" <<'FAKE'
#!/bin/bash
if [ "$1" = "-d" ]; then echo 1577836800; else exec /bin/date "$@"; fi
FAKE
chmod +x "$TMP/kubectl" "$TMP/date"

OUTPUT=$(PATH="$TMP:$PATH" bash "$SCRIPTS_DIR/cleanup-k8s-resources.sh" apps-production --dry-run)
echo "$OUTPUT"

SELECTED=$(echo "$OUTPUT" | awk '/would delete/ {print $4}' | sort)
EXPECTED=$(sort <<'LIST'
job/chat-svc-job
pod/chat-svc-evicted
replicaset/chat-svc-old1
replicaset/estimation-svc-old1
replicaset/notification-svc-old1
replicaset/overflow-webapp-old1
replicaset/profile-svc-old1
replicaset/searxng-old1
replicaset/stats-svc-old1
LIST
)

echo ""
if [ "$SELECTED" != "$EXPECTED" ]; then
    echo "FAIL: selected objects differ (< expected, > selected)"
    diff <(echo "$EXPECTED") <(echo "$SELECTED") || true
    exit 1
fi

# Every Overflow Deployment must be in the script's list, or its history is never cleaned.
DECLARED=$(sed -n 's/^OVERFLOW_APPS="\(.*\)"$/\1/p' "$SCRIPTS_DIR/cleanup-k8s-resources.sh" | tr ',' '\n' | sort)
DEPLOYED=$(for f in "$BASE_DIR"/*/deployment.yaml; do
    awk '/^  template:/ {t=1} t && $1 == "app:" {print $2; exit}' "$f"
done | sort)
if [ "$DECLARED" != "$DEPLOYED" ]; then
    echo "FAIL: OVERFLOW_APPS differs from k8s/base (< k8s/base, > script)"
    diff <(echo "$DEPLOYED") <(echo "$DECLARED") || true
    exit 1
fi

echo "PASS"
