# Quick Start

Related: [README](../README.md) · [Infrastructure](./INFRASTRUCTURE.md) · [Network](./NETWORK_ARCHITECTURE.md) · [Keycloak](./KEYCLOAK_SETUP.md) · [Infisical](./INFISICAL_SETUP.md)

## Local Development

Prerequisites: .NET 11 SDK, Node.js 22+, Docker Desktop.

```bash
# 1. Backend (Postgres, RabbitMQ, Redis, Typesense, Keycloak, all services, gateway on :8001)
cd Overflow.AppHost && dotnet run

# 2. Frontend
cd webapp && npm install && npm run dev
```

- App: http://localhost:3000
- Aspire dashboard: http://localhost:18888
- Keycloak admin: http://localhost:6001/admin

`webapp/.env.development` is committed and works as-is. Do not edit it for normal development.

To run the webapp against the **staging** Keycloak instead, see [KEYCLOAK_SETUP.md → Local Development Setup](./KEYCLOAK_SETUP.md#local-development-setup).

## Kubernetes Deployment

Shared infrastructure (Postgres, RabbitMQ, Typesense, Keycloak, Ollama, NGINX Ingress, Grafana Alloy, Cloudflare DDNS) lives in the separate `infrastructure-helios` repository. Deploy it first.

### 1. Shared infrastructure (infrastructure-helios)

```bash
cd infrastructure-helios/terraform
terraform init
terraform apply -var-file="terraform.tfvars" -var-file="terraform.secret.tfvars"
```

The Cloudflare Origin Certificate is stored as the `cloudflare-origin` TLS secret. Overflow's Terraform copies it into the app namespaces.

### 2. Project infrastructure (this repo)

Creates per-environment databases, RabbitMQ vhosts, and the `overflow-infra-config` ConfigMap:

```bash
cd terraform
terraform init
cp terraform.tfvars.example terraform.secret.tfvars
# Fill in pg_password, rabbit_password, typesense_api_key
terraform apply -var-file="terraform.secret.tfvars"
```

### 3. Secrets in Infisical

Add all secrets under the `staging` and `production` Infisical environments. Full list: [INFISICAL_SETUP.md → Complete Secret Inventory](./INFISICAL_SETUP.md#complete-secret-inventory).

The CI pipeline needs these GitHub Actions secrets, which Infisical syncs automatically from the `/infisical` and `/infra` folders:

- `INFISICAL_CLIENT_ID`, `INFISICAL_CLIENT_SECRET`, `INFISICAL_PROJECT_ID`
- `ARM_CLIENT_ID`, `ARM_CLIENT_SECRET`, `ARM_TENANT_ID`, `ARM_SUBSCRIPTION_ID`
- `PG_PASSWORD`, `RABBIT_PASSWORD`, `TYPESENSE_API_KEY`

### 4. Keycloak

Follow [KEYCLOAK_SETUP.md](./KEYCLOAK_SETUP.md) to create the `overflow` (production) and `overflow-staging` realms and their clients. For Google sign-in, also follow [GOOGLE_AUTH_SETUP.md](./GOOGLE_AUTH_SETUP.md).

### 5. Deploy

Push to a branch, or run the workflow manually (GitHub Actions → `workflow_dispatch`):

| Branch | Environment | Namespace |
|---|---|---|
| `development` | Staging | `apps-staging` |
| `main` | Production | `apps-production` |

The pipeline builds and pushes images to GHCR, runs Terraform for project infrastructure, then applies the Kustomize overlay with `kubectl apply -k`. See [INFRASTRUCTURE.md](./INFRASTRUCTURE.md#deployment-pipeline).

## Common Commands

```bash
# Local
cd Overflow.AppHost && dotnet run
cd webapp && npm run dev

# Kubernetes
kubectl get pods -n apps-staging
kubectl logs -n apps-staging -l app=question-svc -f
kubectl rollout restart deployment/question-svc -n apps-staging
kubectl port-forward svc/question-svc 8080:8080 -n apps-staging
```
