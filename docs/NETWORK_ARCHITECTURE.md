# Network Architecture

How traffic and connections flow between Cloudflare, the cluster, and shared infrastructure. Deployment and operations are in [INFRASTRUCTURE.md](./INFRASTRUCTURE.md).

## Traffic Path

```
Browser
  → Cloudflare edge      proxied DNS, WAF, DDoS, Universal SSL
  → home router          port 443 forwarded to helios
  → NGINX Ingress        TLS with the Cloudflare Origin Certificate; host and path routing
  → webapp or service    plain HTTP inside the cluster
```

Cloudflare runs in Full (Strict) mode, so the origin must present a valid certificate.

## Ingress Routing

Staging routes are on `staging.devoverflow.org`. Production uses the same paths on `devoverflow.org` and `www.devoverflow.org`.

| Path | Rewrite | Backend |
|---|---|---|
| `/api/questions/*` | `/questions/*` | question-svc:8080 |
| `/api/tags/*` | `/tags/*` | question-svc:8080 |
| `/api/search/*` | `/search/*` | search-svc:8080 |
| `/api/profiles/*` | `/profiles/*` | profile-svc:8080 |
| `/api/stats/*` | `/stats/*` | stats-svc:8080 |
| `/api/votes/*` | `/votes/*` | vote-svc:8080 |
| `/api/estimation/rooms/{id}/ws` | `/estimation/rooms/{id}/ws` | estimation-svc:8080 (WebSocket) |
| `/api/notifications/*` | `/notifications/*` | notification-svc:8080 |
| `/api/auth` | none | overflow-webapp:3000 |
| `/` | none | overflow-webapp:3000 |

Only the WebSocket path of estimation-svc is exposed. Other `/api/estimation/*` requests fall through to the webapp.

## Service Communication

**Webapp to backend (synchronous).** The Next.js server calls services by cluster DNS, for example `question-svc.apps-staging.svc.cluster.local:8080`, with `Authorization: Bearer <token>`. The webapp calls notification-svc with an `X-Api-Key` header for server-to-server sends.

**Service to service (asynchronous).** Services publish and consume domain events over RabbitMQ through Wolverine. Each environment has its own vhost. The event list is in the [README](../README.md#event-flow).

**Services to Keycloak.** Services validate JWTs against Keycloak's internal URL. Browsers use the public issuer at `https://keycloak.devoverflow.org`.

**Services to telemetry.** Services send OTLP to `grafana-alloy.monitoring.svc.cluster.local` (gRPC 4317, HTTP 4318). Alloy forwards to Grafana Cloud.

## Shared Dependencies

Both environments use the same shared instances in `infra-production`, isolated by database, vhost, realm, and collection prefix.

| Dependency | Address | Staging | Production |
|---|---|---|---|
| PostgreSQL | `postgres.infra-production.svc.cluster.local:5432` | `staging_questions`, `staging_profiles`, `staging_votes`, `staging_stats`, `staging_estimations` | `production_*` (same names) |
| RabbitMQ | `rabbitmq.infra-production.svc.cluster.local:5672` | vhost `overflow-staging` | vhost `overflow-production` |
| Typesense | `typesense.infra-production.svc.cluster.local:8108` | `staging_overflow_*` collections | `production_overflow_*` collections |
| Keycloak | `keycloak.infra-production.svc.cluster.local:8080` | realm `overflow-staging` | realm `overflow` |
| Ollama | `ollama.infra-production.svc.cluster.local:11434` | shared | shared |

## Injected Connection Settings

Terraform writes these into the `overflow-infra-config` ConfigMap in each app namespace. Infisical values override them when both define a key (see [INFISICAL_SETUP.md](./INFISICAL_SETUP.md#net-services--how-secrets-are-consumed)).

| Key | Purpose |
|---|---|
| `CONNECTION_STRINGS__QUESTION_DB`, `…PROFILE_DB`, `…VOTE_DB`, `…STAT_DB`, `…ESTIMATION_DB` | Per-service PostgreSQL databases |
| `CONNECTION_STRINGS__MESSAGING` | RabbitMQ with the environment vhost |
| `TYPESENSE_OPTIONS__CONNECTION_URL` | Typesense endpoint |
| `KEYCLOAK_OPTIONS__URL`, `KEYCLOAK_OPTIONS__REALM` | Keycloak endpoint and realm |
| `EnvironmentVariables__Values__OTEL_EXPORTER_OTLP_ENDPOINT` | Grafana Alloy HTTP endpoint |

Passwords are embedded in the connection strings. Do not copy live values into docs or tickets.

## DNS and TLS

- **DDNS:** three containers in `kube-system` update the `www`, `staging`, and `keycloak` records every 5 minutes. The root `devoverflow.org` record is static.
- **Origin certificate:** the certificate files live in `infrastructure-helios/terraform/certs/`. infrastructure-helios creates the `cloudflare-origin` secret in `infra-production`. Overflow's Terraform copies it to `apps-staging` and `apps-production`, and the ingresses reference it by `secretName`.
