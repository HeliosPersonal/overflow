# ====================================================================================
# PRODUCTION ENVIRONMENT RESET SCRIPT (PowerShell)
# ====================================================================================
# Drops and recreates all production databases so the
# environment starts completely fresh before a deploy.
#
# ⚠️  THIS DESTROYS ALL PRODUCTION DATA — chats, profiles,
#     estimation rooms, stats. This is IRREVERSIBLE.
#
# What it does:
#   1. Scales down all deployments in apps-production to 0 (prevents writes during reset)
#   2. Drops & recreates 4 PostgreSQL databases (via a temporary pod):
#        production_profiles, production_stats, production_chats,
#        production_estimations
#   3. Deletes all queues and exchanges in RabbitMQ vhost: overflow-production
#        (Wolverine auto-recreates them on next startup)
#   4. Scales deployments back up to 1
#   5. Pulls the Ollama model (qwen3.5:4b)
#
# Prerequisites:
#   - kubectl configured and pointing at the correct cluster
#   - postgres.infra-production.svc.cluster.local reachable from the cluster
#   - rabbitmq.infra-production.svc.cluster.local:15672 (management API) reachable
#   - PGPASSWORD, RABBITMQ_USER, RABBITMQ_PASSWORD available
#
# Usage:
#   $env:PGPASSWORD="<pw>"; $env:RABBITMQ_USER="<user>"; $env:RABBITMQ_PASSWORD="<pw>"; .\reset-production.ps1
#   .\reset-production.ps1 -DryRun
# ====================================================================================

param(
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"

$NAMESPACE            = "apps-production"
$PG_HOST              = "postgres.infra-production.svc.cluster.local"
$PG_PORT              = "5432"
$PG_USER              = "postgres"
$RABBITMQ_HOST        = "rabbitmq.infra-production.svc.cluster.local"
$RABBITMQ_MGMT_PORT   = "15672"
$RABBITMQ_VHOST       = "overflow-production"

$PG_DATABASES = @(
    "production_profiles"
    "production_stats"
    "production_chats"
    "production_estimations"
)

$DEPLOYMENTS = @(
    "profile-svc"
    "stats-svc"
    "chat-svc"
    "estimation-svc"
    "overflow-webapp"
    "notification-svc"
)

if ($DryRun) {
    Write-Host "🔍 DRY RUN — nothing will be changed"
}

function Run-Command {
    param([string[]]$Cmd)
    if ($DryRun) {
        Write-Host "  [dry-run] $($Cmd -join ' ')"
    } else {
        & $Cmd[0] $Cmd[1..$Cmd.Length]
        if ($LASTEXITCODE -ne 0) { throw "Command failed: $($Cmd -join ' ')" }
    }
}

function Require-Env {
    param([string]$VarName)
    if (-not (Get-Item "env:$VarName" -ErrorAction SilentlyContinue)) {
        Write-Host "❌ Required environment variable `$$VarName is not set."
        Write-Host "   Set it before running this script:"
        Write-Host "   `$env:$VarName = '<value>'"
        exit 1
    }
}

# ============================================================================
# Preflight checks
# ============================================================================
Write-Host ""
Write-Host "🔎 Preflight checks..."

$nsCheck = kubectl get namespace $NAMESPACE 2>&1
if ($LASTEXITCODE -ne 0) {
    Write-Host "❌ Namespace '$NAMESPACE' not found. Is kubectl configured correctly?"
    exit 1
}

Require-Env "PGPASSWORD"
Require-Env "RABBITMQ_USER"
Require-Env "RABBITMQ_PASSWORD"

Write-Host "  ✅ Namespace $NAMESPACE exists"
Write-Host "  ✅ PGPASSWORD is set"
Write-Host "  ✅ RABBITMQ_USER is set"
Write-Host "  ✅ RABBITMQ_PASSWORD is set"

# ============================================================================
# Safety confirmation (production is serious business)
# ============================================================================
if (-not $DryRun) {
    Write-Host ""
    Write-Host "╔══════════════════════════════════════════════════════════════╗"
    Write-Host "║  ⚠️   WARNING: PRODUCTION ENVIRONMENT RESET                 ║"
    Write-Host "║                                                            ║"
    Write-Host "║  This will PERMANENTLY DESTROY all production data:        ║"
    Write-Host "║    • All chats and messages                                ║"
    Write-Host "║    • All user profiles                                     ║"
    Write-Host "║    • All stats and projections                             ║"
    Write-Host "║    • All estimation rooms and history                      ║"
    Write-Host "║                                                            ║"
    Write-Host "║  Databases: $($PG_DATABASES -join ' ')"
    Write-Host "║                                                            ║"
    Write-Host "║  THIS CANNOT BE UNDONE.                                    ║"
    Write-Host "╚══════════════════════════════════════════════════════════════╝"
    Write-Host ""
    $confirm = Read-Host "  Type 'RESET PRODUCTION' to confirm"
    if ($confirm -ne "RESET PRODUCTION") {
        Write-Host "  ❌ Aborted — confirmation text did not match."
        exit 1
    }
    Write-Host ""
    $confirm2 = Read-Host "  Are you absolutely sure? (yes/no)"
    if ($confirm2 -ne "yes") {
        Write-Host "  ❌ Aborted."
        exit 1
    }
}

# ============================================================================
# 1. Scale down all deployments
# ============================================================================
Write-Host ""
Write-Host "⏬ Scaling down deployments in $NAMESPACE..."

foreach ($DEPLOY in $DEPLOYMENTS) {
    $check = kubectl get deployment $DEPLOY -n $NAMESPACE 2>&1
    if ($LASTEXITCODE -eq 0) {
        Run-Command @("kubectl", "scale", "deployment", $DEPLOY, "-n", $NAMESPACE, "--replicas=0")
        Write-Host "  ✅ scaled down $DEPLOY"
    } else {
        Write-Host "  ⚠️  deployment $DEPLOY not found — skipping"
    }
}

if (-not $DryRun) {
    Write-Host ""
    Write-Host "⏳ Waiting for all pods to terminate..."
    kubectl wait --for=delete pod --all -n $NAMESPACE --timeout=120s 2>&1 | Out-Null
}

# ============================================================================
# 2. Drop & recreate PostgreSQL databases
# ============================================================================
Write-Host ""
Write-Host "🗄️  Resetting PostgreSQL databases..."

if ($DryRun) {
    Write-Host "  [dry-run] would run psql against ${PG_HOST}:${PG_PORT} as $PG_USER"
    foreach ($DB in $PG_DATABASES) {
        Write-Host "  [dry-run] DROP DATABASE IF EXISTS `"$DB`"; CREATE DATABASE `"$DB`";"
    }
} else {
    $POD_NAME = "production-reset-pg-$PID"
    Write-Host "  ▶ Launching temporary pod $POD_NAME..."

    kubectl run $POD_NAME `
        --namespace=infra-production `
        --image=postgres:16-alpine `
        --restart=Never `
        --env="PGPASSWORD=$env:PGPASSWORD" `
        --command -- sleep 300 2>&1 | Out-Null

    kubectl wait --for=condition=Ready "pod/$POD_NAME" `
        --namespace=infra-production --timeout=60s

    Write-Host "  ▶ Running DROP/CREATE for: $($PG_DATABASES -join ' ')"
    foreach ($DB in $PG_DATABASES) {
        kubectl exec $POD_NAME --namespace=infra-production -- `
            psql -h $PG_HOST -p $PG_PORT -U $PG_USER -d postgres `
            -c "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$DB' AND pid <> pg_backend_pid();"
        kubectl exec $POD_NAME --namespace=infra-production -- `
            psql -h $PG_HOST -p $PG_PORT -U $PG_USER -d postgres `
            -c "DROP DATABASE IF EXISTS `"$DB`";"
        kubectl exec $POD_NAME --namespace=infra-production -- `
            psql -h $PG_HOST -p $PG_PORT -U $PG_USER -d postgres `
            -c "CREATE DATABASE `"$DB`";"
    }

    Write-Host "  ▶ Cleaning up temporary pod..."
    kubectl delete pod $POD_NAME --namespace=infra-production --ignore-not-found 2>&1 | Out-Null

    foreach ($DB in $PG_DATABASES) {
        Write-Host "  ✅ reset $DB"
    }
}

# ============================================================================
# 3. Purge RabbitMQ queues and exchanges
# ============================================================================
Write-Host ""
Write-Host "🐇 Purging RabbitMQ vhost '$RABBITMQ_VHOST'..."

$RABBITMQ_MGMT_URL = "http://${RABBITMQ_HOST}:${RABBITMQ_MGMT_PORT}"

if ($DryRun) {
    Write-Host "  [dry-run] DELETE all queues in vhost $RABBITMQ_VHOST via $RABBITMQ_MGMT_URL"
    Write-Host "  [dry-run] DELETE all non-default exchanges in vhost $RABBITMQ_VHOST"
    Write-Host "  [dry-run] (queues/exchanges will be auto-recreated by Wolverine on next startup)"
} else {
    $POD_NAME = "production-reset-rmq-$PID"
    Write-Host "  ▶ Launching temporary pod $POD_NAME..."

    kubectl run $POD_NAME `
        --namespace=infra-production `
        --image=python:3.12-alpine `
        --restart=Never `
        --command -- sleep 300 2>&1 | Out-Null

    kubectl wait --for=condition=Ready "pod/$POD_NAME" `
        --namespace=infra-production --timeout=60s

    $PYTHON_SCRIPT = @"
import urllib.request, urllib.parse, json, base64, sys

url      = '$RABBITMQ_MGMT_URL'
user     = '$($env:RABBITMQ_USER)'
password = '$($env:RABBITMQ_PASSWORD)'
vhost    = '$RABBITMQ_VHOST'
vhost_enc = urllib.parse.quote(vhost, safe='')

creds   = base64.b64encode(f'{user}:{password}'.encode()).decode()
headers = {'Authorization': f'Basic {creds}', 'Content-Type': 'application/json'}

def api(method, path):
    req = urllib.request.Request(f'{url}{path}', headers=headers, method=method)
    try:
        urllib.request.urlopen(req)
        return True
    except urllib.error.HTTPError as e:
        if e.code == 404:
            return False
        print(f'  HTTP {e.code} on {method} {path}', file=sys.stderr)
        return False

def api_get(path):
    req = urllib.request.Request(f'{url}{path}', headers=headers)
    return json.loads(urllib.request.urlopen(req).read())

# Delete all queues in vhost
queues = api_get(f'/api/queues/{vhost_enc}')
if not queues:
    print('  No queues found')
for q in queues:
    name = q['name']
    enc  = urllib.parse.quote(name, safe='')
    if api('DELETE', f'/api/queues/{vhost_enc}/{enc}'):
        print(f'  Deleted queue: {name}')

# Delete all non-built-in exchanges in vhost
exchanges = api_get(f'/api/exchanges/{vhost_enc}')
for ex in exchanges:
    name = ex['name']
    if not name or name.startswith('amq.'):  # skip default and built-in exchanges
        continue
    enc = urllib.parse.quote(name, safe='')
    if api('DELETE', f'/api/exchanges/{vhost_enc}/{enc}'):
        print(f'  Deleted exchange: {name}')

print('Done')
"@

    Write-Host "  ▶ Deleting queues and exchanges in '$RABBITMQ_VHOST'..."
    kubectl exec $POD_NAME --namespace=infra-production -- python3 -c $PYTHON_SCRIPT

    Write-Host "  ▶ Cleaning up temporary pod..."
    kubectl delete pod $POD_NAME --namespace=infra-production --ignore-not-found 2>&1 | Out-Null

    Write-Host "  ✅ RabbitMQ vhost '$RABBITMQ_VHOST' purged"
    Write-Host "  ℹ️  Queues and exchanges will be auto-recreated by Wolverine on next startup"
}

# ============================================================================
# 4. Scale deployments back up
# ============================================================================
Write-Host ""
Write-Host "⬆️  Scaling deployments back up..."

foreach ($DEPLOY in $DEPLOYMENTS) {
    $check = kubectl get deployment $DEPLOY -n $NAMESPACE 2>&1
    if ($LASTEXITCODE -eq 0) {
        Run-Command @("kubectl", "scale", "deployment", $DEPLOY, "-n", $NAMESPACE, "--replicas=1")
        Write-Host "  ✅ scaled up $DEPLOY"
    } else {
        Write-Host "  ⚠️  deployment $DEPLOY not found — skipping"
    }
}

# ============================================================================
# 5. Pull Ollama model
# ============================================================================
$OLLAMA_MODEL = "qwen3.5:4b"
Write-Host ""
Write-Host "🤖 Pulling Ollama model '$OLLAMA_MODEL'..."

if ($DryRun) {
    Write-Host "  [dry-run] would wait for ollama pod in infra-production and run: ollama pull $OLLAMA_MODEL"
} else {
    kubectl get deployment ollama -n "infra-production" *>$null
    if ($LASTEXITCODE -eq 0) {
        Write-Host "  ▶ Waiting for ollama deployment to be ready..."
        kubectl rollout status deployment/ollama -n "infra-production" --timeout=180s

        $OLLAMA_POD = kubectl get pod -n "infra-production" -l app=ollama -o jsonpath='{.items[0].metadata.name}' 2>$null
        if ($OLLAMA_POD) {
            Write-Host "  ▶ Pulling $OLLAMA_MODEL in pod $OLLAMA_POD (this may take a few minutes)..."
            kubectl exec $OLLAMA_POD -n "infra-production" -- ollama pull $OLLAMA_MODEL
            Write-Host "  ✅ Model $OLLAMA_MODEL pulled successfully"
        } else {
            Write-Host "  ⚠️  Could not find ollama pod — model must be pulled manually"
        }
    } else {
        Write-Host "  ⚠️  ollama deployment not found in infra-production — skipping model pull"
    }
}

# ============================================================================
# Done
# ============================================================================
Write-Host ""
Write-Host "=================================="
Write-Host "✨ Production reset complete!"
Write-Host ""
Write-Host "   Namespace : $NAMESPACE"
Write-Host "   Postgres  : $($PG_DATABASES -join ' ')"
Write-Host "   RabbitMQ  : vhost '$RABBITMQ_VHOST' (queues + exchanges purged)"
Write-Host "   Ollama    : $OLLAMA_MODEL (infra-production)"
Write-Host ""
Write-Host "   Services are starting up. Monitor with:"
Write-Host "   kubectl rollout status deployment -n $NAMESPACE"
Write-Host "=================================="
if ($DryRun) {
    Write-Host "   (dry-run — nothing was changed)"
}

