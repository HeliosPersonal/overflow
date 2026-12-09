# Infisical Secret Management

Infisical (https://eu.infisical.com) is the source of truth for runtime secrets. Project **Overflow**, environments `staging` and `production`.

Related: [Keycloak](./KEYCLOAK_SETUP.md) · [Google sign-in](./GOOGLE_AUTH_SETUP.md) · [Infrastructure](./INFRASTRUCTURE.md) · [Terraform](../terraform/README.md)

**Naming:** `SCREAMING_SNAKE_CASE`. A double underscore (`__`) is a section separator. `InfisicalSecretKeys.ToConfigurationKey` (in `Overflow.Common`) splits each `__`-separated segment on `_` and PascalCases the words, so `CONNECTION_STRINGS__CHAT_DB` becomes `ConnectionStrings:ChatDb` in .NET. Config keys are case-insensitive, so `GetConnectionString("chatDb")` resolves it.

## How Secrets Flow

**1. GitHub Actions (sync).** Infisical's GitHub integration copies 10 secrets from `/infisical` and `/infra` into GitHub Actions secrets. CI uses them for Azure auth, Terraform inputs, the Docker build args for the webapp, and injecting the bootstrap credentials into the cluster. See [GitHub Actions Integration](#github-actions-integration).

**2. .NET services (runtime).** Each pod has `INFISICAL_CLIENT_ID`, `INFISICAL_CLIENT_SECRET`, and `INFISICAL_PROJECT_ID` from the `infisical-credentials` Kubernetes secret. At startup, `AddEnvVariablesAndConfigureSecrets()` in `Overflow.Common` fetches the `/app/connections`, `/app/auth`, and `/app/services` paths for the current environment and adds them to `IConfiguration`. Infisical values override the ConfigMap values (`overflow-infra-config`) when both define a key. In `Development`, Infisical is skipped.

**3. Webapp (build and runtime).** `webapp/src/infisical.ts` fetches the same three `/app/*` paths at `next build` (so prerendering works) and again at pod startup. Secrets are merged into `process.env`. Non-secret config comes from `.env.staging` / `.env.production`, which are committed.

**Terraform** does not use the SDK. It reads `ARM_*` and the three passwords from GitHub Actions secrets and writes connection strings into the ConfigMap.

## Folder Layout

| Folder | Contents | Synced to GitHub Actions |
|---|---|---|
| `/infisical` | Infisical bootstrap credentials | Yes (all three) |
| `/infra` | Azure credentials, Postgres / RabbitMQ credentials, Cloudflare token, kubeconfig | Yes (`ARM_*`, `PG_PASSWORD`, `RABBIT_PASSWORD`) |
| `/app/connections` | Connection strings | No |
| `/app/auth` | Keycloak and NextAuth secrets | No |
| `/app/services` | Mailgun, notification key, OTLP headers, leftover AI user secrets | No |
| `/app/google` | Google OAuth reference copies (not read at runtime) | No |

| Infisical env | Namespace | `ASPNETCORE_ENVIRONMENT` | `APP_ENV` (webapp) |
|---|---|---|---|
| `staging` | `apps-staging` | `Staging` | `staging` |
| `production` | `apps-production` | `Production` | `production` |

## Complete Secret Inventory

### `/infisical`

| Key | Used by |
|---|---|
| `INFISICAL_CLIENT_ID`, `INFISICAL_CLIENT_SECRET`, `INFISICAL_PROJECT_ID` | CI → `infisical-credentials` K8s secret and webapp Docker build args |

Do not move or rename these. The folder already exists and is synced to GitHub.

### `/infra`

| Key | Used by |
|---|---|
| `ARM_CLIENT_ID`, `ARM_CLIENT_SECRET`, `ARM_TENANT_ID`, `ARM_SUBSCRIPTION_ID` | Terraform (Azure state backend) |
| `PG_PASSWORD` | Terraform → `TF_VAR_pg_password` |
| `RABBIT_PASSWORD` | Terraform → `TF_VAR_rabbit_password` |
| `CLOUDFLARE_API_TOKEN` | DDNS / infrastructure scripts (infrastructure-helios) |
| `KUBECONFIG` | Emergency access from external tooling |

### `/app/connections`

| Key | Consumer |
|---|---|
| `CONNECTION_STRINGS__MESSAGING` | All services (RabbitMQ) |
| `CONNECTION_STRINGS__PROFILE_DB` | profile-svc |
| `CONNECTION_STRINGS__STAT_DB` | stats-svc |
| `CONNECTION_STRINGS__ESTIMATION_DB` | estimation-svc |
| `CONNECTION_STRINGS__CHAT_DB` | chat-svc. Value: `<postgres host/credentials>;Database=staging_chats` in staging, `Database=production_chats` in production (same host and password pattern as `CONNECTION_STRINGS__PROFILE_DB`) |
| `CONNECTION_STRINGS__REDIS` | estimation-svc, chat-svc, and stats-svc (FusionCache L2 and backplane; staging and production read the `redis` connection string) |

These duplicate what Terraform writes to `overflow-infra-config`. They act as a fallback if the ConfigMap is stale.

### `/app/services`

| Key | Consumer |
|---|---|
| `MAILGUN__API_KEY` | notification-svc |
| `NOTIFICATION__INTERNAL_API_KEY` | notification-svc and webapp (`X-Api-Key` for server-to-server sends) |
| `AI_ANSWER_OPTIONS__AI_EMAIL`, `AI_ANSWER_OPTIONS__AI_PASSWORD` | none: the AI user's Keycloak login of the removed AI answer service; no running service reads these, an operator may delete them |
| `OTEL_EXPORTER_OTLP_HEADERS` | All .NET services |

### `/app/auth`

| Key | Consumer |
|---|---|
| `NEXTAUTH__KEYCLOAK_CLIENT_SECRET` (→ `NEXTAUTH_KEYCLOAK_CLIENT_SECRET`) | Webapp (NextAuth Keycloak provider) |
| `AUTH__SECRET` (→ `AUTH_SECRET`) | Webapp (session encryption) |

#### Keycloak Admin API

| Key | Consumer |
|---|---|
| `KEYCLOAK_OPTIONS__ADMIN_CLIENT_ID` (`overflow-admin`) | Webapp signup, guest, upgrade, and reset routes; AI Answer Service |
| `KEYCLOAK_OPTIONS__ADMIN_CLIENT_SECRET` | Same as above |
| `KEYCLOAK_OPTIONS__NEXT_JS_CLIENT_ID` (`overflow-web`) | AI Answer Service |
| `KEYCLOAK_OPTIONS__NEXT_JS_CLIENT_SECRET` | none: used by the removed AI answer service |

The `NEXT_JS_*` keys belonged to the removed AI answer service; no running service reads them.

### `/app/google` (reference only)

| Key | Notes |
|---|---|
| `GOOGLE__CLIENT_ID`, `GOOGLE__CLIENT_SECRET`, `GOOGLE__SERVICE_ACCOUNT_JSON` | Not read by any application. The active Google config is in Keycloak. See [GOOGLE_AUTH_SETUP.md](./GOOGLE_AUTH_SETUP.md). |

## GitHub Actions Integration

Infisical → Project → Integrations → GitHub syncs these 9 secrets:

- From `/infisical`: `INFISICAL_CLIENT_ID`, `INFISICAL_CLIENT_SECRET`, `INFISICAL_PROJECT_ID`
- From `/infra`: `ARM_CLIENT_ID`, `ARM_CLIENT_SECRET`, `ARM_TENANT_ID`, `ARM_SUBSCRIPTION_ID`, `PG_PASSWORD`, `RABBIT_PASSWORD`

Nothing else is stored in GitHub.

## .NET Services — How Secrets Are Consumed

- Infisical paths are listed in `AppSecretPaths` in `Overflow.Common/CommonExtensions/WebApplicationBuilderExtensions.cs`.
- Bind to config keys the usual way: `builder.Configuration["MyService:ApiKey"]` or an options class.

## Next.js Webapp — How Secrets Are Consumed

- Infisical paths are listed in `APP_SECRET_PATHS` in `webapp/src/infisical.ts`.
- Keys become env vars (`__` → `_`): `NEXTAUTH__KEYCLOAK_CLIENT_SECRET` → `process.env.NEXTAUTH_KEYCLOAK_CLIENT_SECRET`.

## Adding a New Secret

1. Add it in Infisical under the right folder for each environment (`staging`, `production`):
   - `/app/connections`, `/app/auth`, `/app/services` for runtime use
   - `/infra` only if CI or Terraform needs it. Then add it to the GitHub sync and reference it as `${{ secrets.NAME }}`.
2. For .NET, bind to the config key. No code change is needed for keys in the existing `/app/*` paths.
3. For the webapp, read `process.env.NAME`. No infra change is needed for existing paths.
4. For a **new** `/app/*` subfolder, add it to `AppSecretPaths` (.NET) and `APP_SECRET_PATHS` (webapp).

## Local Development

Infisical is not used when running locally (`ASPNETCORE_ENVIRONMENT=Development` / `APP_ENV=development`).

- **.NET services:** `appsettings.Development.json`, `dotnet user-secrets`, and environment variables from `Overflow.AppHost/AppHost.cs`.
- **Webapp:** `webapp/.env.development`. Keycloak setup is in [KEYCLOAK_SETUP.md → Local Development Setup](./KEYCLOAK_SETUP.md#local-development-setup).
