# Kubernetes Manifests

## Overview
This directory contains Kubernetes manifests for deploying the Overflow application using Kustomize.

## Structure

```
k8s/
├── base/                      # Base manifests for all services
│   ├── chat-svc/              # Chat service (topics, messages, SSE streaming, Ollama)
│   ├── estimation-svc/        # Planning Poker estimation rooms
│   ├── infisical/             # Infisical secret credentials
│   ├── notification-svc/      # Notification dispatch service
│   ├── overflow-webapp/       # Next.js web application
│   ├── profile-svc/           # User profile service
│   └── stats-svc/             # Chat usage statistics
├── overlays/                  # Environment-specific configurations
│   ├── staging/               # Staging environment (apps-staging namespace)
│   └── production/            # Production environment (apps-production namespace)
└── scripts/                   # Utility scripts
    ├── cleanup-k8s-resources.sh  # Automated cleanup of old resources
    ├── reset-staging.sh          # Full staging data reset (drops all DBs)
    └── reset-production.sh       # Full production data reset (drops all DBs)
```

## Deployment

### Prerequisites
- Kubernetes cluster with kubectl configured
- Kustomize (included in kubectl 1.14+)
- Infisical credentials configured in GitHub Secrets

### Manual Deployment

#### Staging Environment
```bash
# Deploy to apps-staging namespace
kubectl apply -k k8s/overlays/staging

# Watch rollout status
kubectl rollout status deployment -n apps-staging

# Check pods
kubectl get pods -n apps-staging
```

#### Production Environment
```bash
# Deploy to apps-production namespace
kubectl apply -k k8s/overlays/production

# Watch rollout status
kubectl rollout status deployment -n apps-production

# Check pods
kubectl get pods -n apps-production
```

### CI/CD Deployment
Deployments are automated via GitHub Actions:
- **Staging:** Triggered on push to `development` branch
- **Production:** Triggered on push to `main` branch
- **Manual:** Use workflow_dispatch to deploy any branch to any environment

## Secrets Management

### Infisical Integration
All application secrets (database passwords, API keys, RabbitMQ credentials, etc.) are managed centrally in Infisical.

**How it works:**
1. CI/CD injects Infisical credentials into `k8s/base/infisical/secret.yaml`
2. All services mount this secret as environment variables
3. Services use Infisical SDK to load all other secrets at startup
4. No hardcoded secrets in manifests or code

**Required GitHub Secrets:**
- `INFISICAL_PROJECT_ID`
- `INFISICAL_CLIENT_ID`
- `INFISICAL_CLIENT_SECRET`

**Services using Infisical:**
- ✅ chat-svc
- ✅ estimation-svc
- ✅ notification-svc
- ✅ profile-svc
- ✅ stats-svc
- ✅ overflow-webapp

## Service Architecture

### Backend Services (.NET)
All backend services are built with .NET and follow the same pattern:
- **Port:** 8080
- **Health checks:** `/ready` and `/alive` endpoints
- **Secrets:** Loaded from Infisical at startup
- **Replicas:** Base manifests default to 2; overlays set to 1 per service (staging and production)

### Web Application (Next.js)
- **Port:** 3000
- **Type:** Server-side rendered React application
- **Secrets:** Build-time from Infisical, runtime from environment

## Resource Cleanup

The `cleanup-k8s-resources.sh` script automatically removes old Kubernetes resources:
- **ReplicaSets:** With 0 desired replicas (not backing any live pod)
- **Pods:** Failed or Evicted pods
- **Jobs:** Completed Jobs older than 1 hour

The namespaces are shared with other applications, so only objects labelled `app=<Overflow service>` are selected. Add a new service to `OVERFLOW_APPS` in the script; `./k8s/scripts/cleanup-k8s-resources.test.sh` fails until you do, and needs no cluster.

**When it runs:**
- After every deployment in CI/CD
- Can be run manually: `./k8s/scripts/cleanup-k8s-resources.sh apps-staging`

**Dry-run mode:**
```bash
./k8s/scripts/cleanup-k8s-resources.sh apps-staging --dry-run
```

## Staging Reset

The `reset-staging.sh` script wipes all staging data for a clean slate:

- Scales down all deployments in `apps-staging` to 0
- Drops and recreates all 4 PostgreSQL databases: `staging_profiles`, `staging_stats`, `staging_chats`, `staging_estimations`
- Purges all queues and exchanges in RabbitMQ vhost `overflow-staging` (auto-recreated by Wolverine on startup)
- Scales all deployments back up to 1

**Usage:**
```bash
export PGPASSWORD=<postgres-password>
export RABBITMQ_USER=<rabbitmq-user>
export RABBITMQ_PASSWORD=<rabbitmq-password>
./k8s/scripts/reset-staging.sh

# Preview without making changes
./k8s/scripts/reset-staging.sh --dry-run
```

> ⚠️ **Destructive** — all staging data will be permanently deleted. Never run against production.

## Production Reset

The `reset-production.sh` script wipes all production data for a clean slate:

- Scales down all deployments in `apps-production` to 0
- Drops and recreates all 4 PostgreSQL databases: `production_profiles`, `production_stats`, `production_chats`, `production_estimations`
- Purges all queues and exchanges in RabbitMQ vhost `overflow-production` (auto-recreated by Wolverine on startup)
- Scales all deployments back up to 1
- Pulls the Ollama model (`qwen3.5:4b`) that ChatService needs for answers

**Usage:**
```bash
export PGPASSWORD=<postgres-password>
export RABBITMQ_USER=<rabbitmq-user>
export RABBITMQ_PASSWORD=<rabbitmq-password>
./k8s/scripts/reset-production.sh

# Preview without making changes
./k8s/scripts/reset-production.sh --dry-run
```

> ⚠️ **IRREVERSIBLE** — destroys ALL production data. Use with extreme caution.

## Common Operations

### View Logs
```bash
# All pods in namespace
kubectl logs -n apps-staging -l app=chat-svc --tail=100

# Follow logs
kubectl logs -n apps-staging -l app=chat-svc -f

# Multiple pods
kubectl logs -n apps-staging -l app=profile-svc --all-containers=true --prefix=true
```

### Scale Deployments
```bash
# Scale up
kubectl scale deployment chat-svc -n apps-staging --replicas=3

# Scale down
kubectl scale deployment chat-svc -n apps-staging --replicas=1
```

### Removing a service

`kubectl apply -k` does not prune. When a service is removed from `base/` and the overlays, delete its live objects by hand:

```bash
kubectl delete deployment,service,ingress <service-name> -n apps-staging
```

Also remove the service's RabbitMQ queues, databases, and secrets. The chat rework cutover runbook has the checklist: [docs/ops/chat-rework-cutover.md](../docs/ops/chat-rework-cutover.md).

### Restart Deployments
```bash
# Rolling restart
kubectl rollout restart deployment chat-svc -n apps-staging

# Restart all
kubectl rollout restart deployment -n apps-staging
```

### Check Resource Usage
```bash
# Pod resource usage
kubectl top pods -n apps-staging

# Node resource usage
kubectl top nodes
```

### Debug Failing Pods
```bash
# Get pod details
kubectl describe pod <pod-name> -n apps-staging

# Get events
kubectl get events -n apps-staging --sort-by='.lastTimestamp'

# Shell into pod
kubectl exec -it <pod-name> -n apps-staging -- /bin/bash
```

## Ingress Configuration

Ingresses are defined in overlays and route traffic:

### Staging
- **Domain:** `staging.devoverflow.org`
- **Services:** All backend services + webapp

### Production
- **Domain:** `devoverflow.org`
- **Services:** All backend services + webapp

## Health Checks

All services implement:
- **Liveness probe** (`/alive`): Ensures container is alive (restarts if fails)
- **Readiness probe** (`/ready`): Ensures service is ready for traffic
- **Startup probe** (`/ready`): Prevents premature liveness kills during boot

## Troubleshooting

### Pods not starting
```bash
# Check pod status
kubectl get pods -n apps-staging

# Check pod events
kubectl describe pod <pod-name> -n apps-staging

# Check logs
kubectl logs <pod-name> -n apps-staging
```

### Secrets not found
```bash
# Check if infisical-credentials secret exists
kubectl get secret infisical-credentials -n apps-staging

# View secret (base64 encoded)
kubectl get secret infisical-credentials -n apps-staging -o yaml
```

### Service not accessible
```bash
# Check service
kubectl get svc -n apps-staging

# Check endpoints
kubectl get endpoints -n apps-staging

# Test from within cluster
kubectl run curl-test --image=curlimages/curl --rm -i --restart=Never -n apps-staging -- \
  curl -v http://chat-svc:8080/health
```

### Too many old ReplicaSets
```bash
# Run cleanup manually
./k8s/scripts/cleanup-k8s-resources.sh apps-staging

# Or delete manually (only zero-replica replicasets)
kubectl delete replicaset -n apps-staging --field-selector=status.replicas=0
```

## Best Practices

1. **Always use Kustomize** - Don't apply base manifests directly
2. **Test in staging first** - Before deploying to production
3. **Use CI/CD** - Automated deployments ensure consistency
4. **Monitor logs** - Check logs after every deployment
5. **Clean up resources** - Run cleanup script regularly
6. **Version control** - All changes should go through Git
7. **Never commit secrets** - Use Infisical for secrets management

## SSL/TLS

**Cloudflare Full (Strict)** — HTTPS between Cloudflare and NGINX using a Cloudflare Origin Certificate.

- The `cloudflare-origin` TLS secret is created in `infra-production` by `infrastructure-helios`
- `overflow/terraform` copies it to `apps-staging` and `apps-production`
- All ingresses reference `secretName: cloudflare-origin`

## Links

- **Infisical Dashboard:** https://eu.infisical.com
- **Staging:** https://staging.devoverflow.org
- **Production:** https://devoverflow.org
- **Keycloak:** https://keycloak.devoverflow.org

---

## Additional Documentation

For comprehensive infrastructure documentation, see:
- **[Infrastructure Guide](../docs/INFRASTRUCTURE.md)** - Complete infrastructure overview, Terraform, monitoring, and runbooks

---

**Last Updated:** March 20, 2026

## Database roles

Each environment connects to the shared PostgreSQL as its own role, not as the `postgres` superuser.

| Role | Owns |
|---|---|
| `overflow_staging` | `staging_profiles`, `staging_stats`, `staging_chats`, `staging_estimations` |
| `overflow_production` | `production_profiles`, `production_stats`, `production_chats`, `production_estimations` |
| `overflow_models` (no login; both roles are members) | `shared_chat_models` |

`scripts/db-roles.sh` creates the roles and changes the owner of the databases and everything in them.
The connection strings live in Infisical (`/app/connections`); the script does not touch them.

The same roles, ownership and grants are described in [`terraform/database`](../terraform/database/README.md),
which creates them on a new cluster and is applied by hand. The script remains for handing over objects
that `postgres` already owns, and for rollback.

### Before the change that removes the ConfigMap connection strings is merged

1. Add `CONNECTION_STRINGS__MODELS_DB` to Infisical `/app/connections` in **both** `staging` and `production`:
   the same value as that environment's `__CHAT_DB`, with `Database=shared_chat_models`. It was the only
   connection string the services took from the ConfigMap, and a push to `development` applies Terraform to
   both namespaces. Without it chat-svc starts and reports healthy, but the model catalog fails.
2. Promote to `main` soon after. A push to `main` without the change writes the passwords back into both
   ConfigMaps. Afterwards check the key names in each namespace:
   `kubectl get configmap overflow-infra-config -n apps-production -o json | jq '.data | keys'`

### Switching an environment (staging first)

1. Generate a password (`openssl rand -hex 32`) and keep it in your password manager.
2. Run `k8s/scripts/db-roles.sh staging apply`, preferably when the environment is quiet. Services keep
   connecting as `postgres`, but each database is handed over in one transaction that briefly locks its
   tables. It waits at most 5 s for a lock; if it times out, run it again. A deadlock can instead abort a
   request that is in flight.
3. In Infisical, environment `staging`, path `/app/connections`, set `Username=overflow_staging` and the new
   password in `CONNECTION_STRINGS__PROFILE_DB`, `__STAT_DB`, `__CHAT_DB`, `__ESTIMATION_DB` and `__MODELS_DB`.
4. Restart: `kubectl rollout restart deployment/profile-svc deployment/stats-svc deployment/chat-svc deployment/estimation-svc -n apps-staging`
5. Run step 2 again. It hands over anything `postgres` created between steps 2 and 4.
6. Check the rollout, the `/health` endpoints and the logs for `permission denied`. In `pg_stat_activity`,
   `usename` for `datname LIKE 'staging_%'` should be `overflow_staging`.

For production, repeat with `production`.

### Rolling back

1. In Infisical, restore the previous versions of the five connection strings (secret version history)
   and restart the same deployments. This is enough: `postgres` can use the databases whoever owns them.
2. Only if the ownership itself must be undone: `k8s/scripts/db-roles.sh <env> rollback`. It leaves
   `shared_chat_models` and the roles in place, so the other environment is unaffected.

### Later

After a database reset, run `db-roles.sh <env> apply` **and then restart the four deployments** (step 4).
`reset-*.sh` recreates the databases as `postgres` and starts the services at once; their migrations fail,
only log it, and do not run again until a restart.

For a new database, add it to `DATABASES` in `db-roles.sh` and to `terraform/database`, then run `apply`.
`apply` sets the role password each time, so enter the same one unless you are rotating it.
