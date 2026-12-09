# Infrastructure

Related: [QUICKSTART](./QUICKSTART.md) · [Network](./NETWORK_ARCHITECTURE.md) · [Keycloak](./KEYCLOAK_SETUP.md) · [Infisical](./INFISICAL_SETUP.md) · [Google auth](./GOOGLE_AUTH_SETUP.md) · [Kubernetes](../k8s/README.md) · [Terraform](../terraform/README.md) · [infrastructure-helios](https://github.com/heliospersonal/infrastructure-helios) (shared infrastructure repo)

## Overview

- **Cluster:** single-node K3s on a home server ("helios"), Flannel CNI, local-path storage.
- **Edge:** Cloudflare (proxy, WAF, DDoS protection, DDNS) → home router (443) → NGINX Ingress.
- **Environments:** staging (`apps-staging`, branch `development`) and production (`apps-production`, branch `main`).
- **Shared infrastructure** (`infra-production`, managed by infrastructure-helios): PostgreSQL, RabbitMQ, Typesense, Keycloak, Ollama, and Grafana Alloy in `monitoring`.

| Namespace | Contents |
|---|---|
| `apps-staging` | Staging workloads |
| `apps-production` | Production workloads |
| `infra-production` | PostgreSQL (5432), RabbitMQ (5672 / management 15672), Typesense (8108), Keycloak (8080), Ollama (11434) |
| `ingress` | NGINX Ingress Controller |
| `monitoring` | Grafana Alloy, node-exporter, kube-state-metrics |

## Workloads

Each service is a `ClusterIP` service on port 8080. The webapp serves on 3000. Replica counts come from the overlays:

| Workload | Staging | Production |
|---|---|---|
| question-svc | 1 | 2 |
| search-svc | 1 | 2 |
| profile-svc | 1 | 2 |
| stats-svc | 1 | 1 |
| vote-svc | 1 | 1 |
| estimation-svc | 1 | 2 |
| notification-svc | 1 | 1 |
| data-seeder-svc | 1 | 1 |
| overflow-webapp | 1 | 3 |

Both overlays deploy the same set of services. See [NETWORK_ARCHITECTURE.md](./NETWORK_ARCHITECTURE.md) for routing and connections.

## Deployment Pipeline

`.github/workflows/ci-cd.yml`:

1. **build-and-test**: restore, build, `dotnet test Overflow.slnx`. Note: the solution currently contains no test projects.
2. **build-images**: builds each backend service and the webapp in parallel, pushes to GHCR. Tags are commit SHAs.
3. **terraform**: self-hosted runner. Runs plan and apply for `terraform/` (skipped when no Terraform files changed, except on manual dispatch).
4. **deploy-staging** / **deploy-production**: self-hosted runner. Creates the GHCR pull secret, injects Infisical bootstrap credentials, runs `kubectl kustomize` (preview) and `kubectl apply -k`, waits for rollout, then runs the cleanup script.
5. **Smoke tests** run in the production job only.

GitHub Actions only holds the Infisical bootstrap credentials, Azure credentials, and the three Terraform inputs (see [INFISICAL_SETUP.md](./INFISICAL_SETUP.md#github-actions-integration)).

## Kubernetes Layout

```
k8s/
├── base/                 per-service deployment + service; infisical (credentials secret); overflow-webapp
├── overlays/
│   ├── staging/          kustomization.yaml (namespace, images, replicas, app-config) + ingress.yaml
│   └── production/       same structure
└── scripts/              cleanup-k8s-resources.sh, reset-{staging,production}.{sh,ps1}
```

- Overlays set `app-config` (`aspnetcore-environment`: `Staging` / `Production`) and replace image placeholders with commit SHAs.
- `overflow-infra-config` is created by this repo's Terraform, not by Kustomize.
- `infisical-credentials` holds the three Infisical bootstrap values.

`cleanup-k8s-resources.sh <namespace>` removes ReplicaSets with zero replicas, Failed/Evicted pods, and Jobs completed more than an hour ago. It never touches Secrets, ConfigMaps, Services, or active ReplicaSets.

Full manifest reference: [k8s/README.md](../k8s/README.md).

## Terraform

Split between two repositories:

- **infrastructure-helios** (separate repo): PostgreSQL, RabbitMQ, Keycloak, Typesense, Ollama, NGINX Ingress, Grafana Alloy, DDNS, and the `cloudflare-origin` certificate secret. Its outputs are read via `terraform_remote_state`.
- **this repo** (`terraform/`): per-environment databases, RabbitMQ vhosts (`overflow-staging`, `overflow-production`), copies of `cloudflare-origin` into the app namespaces, and the `overflow-infra-config` ConfigMaps.

| File | Purpose |
|---|---|
| `provider.tf` | Azure Blob state backend (`rg-helios-tfstate` / `stheliosinfrastate`, key `overflow.tfstate`), kubernetes and null providers |
| `data.tf` | Remote state from infrastructure-helios and locals (hosts, DB names, vhosts) |
| `variables.tf` | `kubeconfig_path`, `pg_password`, `rabbit_password`, `typesense_api_key` |
| `main.tf` | DB creation (`null_resource`), secret copies, ConfigMaps |
| `outputs.tf` | Per-environment config outputs |

## Secrets

Secrets live in Infisical and are loaded at pod startup by the Infisical SDK. Infrastructure connection strings are also injected from the `overflow-infra-config` ConfigMap, and Infisical values take precedence when both define a key. Full details: [INFISICAL_SETUP.md](./INFISICAL_SETUP.md).

## Observability

Services export OpenTelemetry traces, metrics, and logs over OTLP to Grafana Alloy (gRPC 4317, HTTP 4318). Alloy forwards them to Grafana Cloud (Prometheus for metrics, Loki for logs, Tempo for traces). Node-exporter and kube-state-metrics are scraped by Alloy.

Explore data in Grafana Cloud under Explore → Prometheus / Loki / Tempo.

## TLS and DNS

- Cloudflare SSL mode is **Full (Strict)**: browser to Cloudflare uses Universal SSL; Cloudflare to NGINX uses the Cloudflare Origin Certificate (`cloudflare-origin` secret).
- DDNS containers in `kube-system` update the `www`, `staging`, and `keycloak` A records every 5 minutes. The root domain uses a static A record.
- The origin certificate lives in `infrastructure-helios/terraform/certs/`. Overflow's Terraform copies it to `apps-staging` and `apps-production`.

## Troubleshooting

**Pod not starting**
```bash
kubectl get pods -n apps-staging
kubectl describe pod <pod> -n apps-staging
kubectl logs <pod> -n apps-staging
```

**Service unreachable**
```bash
kubectl get svc,endpoints -n apps-staging
kubectl run curl-test --image=curlimages/curl --rm -i --restart=Never -n apps-staging -- curl -v http://question-svc:8080/health
```

**Cloudflare 526 (origin certificate invalid)**
- `cloudflare-origin` missing in the app namespace: run `terraform apply` in `terraform/`.
- Certificate expired: regenerate it in the Cloudflare dashboard (SSL/TLS → Origin Server), then update `infrastructure-helios/terraform/certs/`.

**Database connection issues**
```bash
kubectl port-forward svc/postgres 5432:5432 -n infra-production
```

**Secrets not loading**
```bash
kubectl get secret infisical-credentials -n apps-staging
kubectl logs -n apps-staging -l app=question-svc | grep -i infisical
```

## Runbooks

**Hotfix to staging:** push to `development`; CI deploys. Then `kubectl get pods -n apps-staging`.

**Emergency manual deploy:**
```bash
cd k8s/overlays/staging    # edit image tag in kustomization.yaml first
kubectl apply -k .
kubectl rollout status deployment/<service> -n apps-staging
```

**Scale:** temporary with `kubectl scale deployment <service> -n apps-staging --replicas=3`; permanent by editing `replicas:` in the overlay's `kustomization.yaml`.

**Rollback:**
```bash
kubectl rollout history deployment/question-svc -n apps-staging
kubectl rollout undo deployment/question-svc -n apps-staging --to-revision=2
```

**Restart everything:** `kubectl rollout restart deployment -n apps-staging`

**Database backup** (per-environment databases `<env>_questions`, `_profiles`, `_votes`, `_stats`, `_estimations`):
```bash
kubectl port-forward svc/postgres 5432:5432 -n infra-production &
for db in questions profiles votes stats estimations; do
  pg_dump -h localhost -U postgres -d staging_$db > backup_staging_$db.sql
done
```

**Logs:** `kubectl logs -n apps-staging -l app=question-svc -f`, or `--all-containers=true --prefix=true` for every pod in the namespace.

## Reference

| | URL |
|---|---|
| Staging | https://staging.devoverflow.org |
| Production | https://devoverflow.org |
| Keycloak admin | https://keycloak.devoverflow.org/admin |
| Infisical | https://eu.infisical.com |
| GitHub Actions | https://github.com/heliospersonal/overflow/actions |
