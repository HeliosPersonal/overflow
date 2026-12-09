# Overflow

A private, ChatGPT-like LLM chat (Ollama-backed) plus Planning Poker, built as .NET microservices with a Next.js frontend. It is intentionally over-engineered to exercise microservices, event-driven messaging, Kubernetes, CI/CD, secrets management, and observability.

## Architecture

```
Browser → Cloudflare → NGINX Ingress (K3s)
  /                     → webapp (Next.js 16)
  /api/chats            → chat-svc           (PostgreSQL, Redis, Ollama, SSE)
  /api/profiles         → profile-svc        (PostgreSQL)
  /api/stats            → stats-svc          (Marten on PostgreSQL)
  /api/estimation       → estimation-svc     (PostgreSQL, Redis, WebSocket)
  /api/notifications    → notification-svc   (RabbitMQ, Mailgun)
```

- Services exchange domain events over RabbitMQ via Wolverine.
- Keycloak issues and validates JWTs for auth.
- Local development runs the same services under .NET Aspire.

## Tech Stack

| Layer | Technology |
|---|---|
| Frontend | Next.js 16 (App Router), React 19, TypeScript, Tailwind CSS 4, HeroUI, NextAuth v5 |
| Backend | .NET 11, ASP.NET Core, EF Core, Wolverine, Marten, CommandFlow (CQRS) |
| Data | PostgreSQL (one database per service), Redis, Ollama |
| Messaging | RabbitMQ (Wolverine) |
| Auth | Keycloak (Google sign-in via identity brokering) |
| Secrets | Infisical |
| Infrastructure | K3s, Kustomize, Terraform, GitHub Actions, Cloudflare |
| Observability | OpenTelemetry → Grafana Alloy → Grafana Cloud |
| Local dev | .NET Aspire |

## Quick Start

Prerequisites: .NET 11 SDK, Node.js 22+, Docker Desktop.

```bash
# Backend: all services plus Postgres, RabbitMQ, Redis, Ollama, Keycloak, YARP gateway
cd Overflow.AppHost && dotnet run

# Frontend (separate terminal)
cd webapp && npm install && npm run dev
```

| | URL |
|---|---|
| App | http://localhost:3000 |
| Aspire dashboard | http://localhost:18888 |
| Gateway (YARP) | http://localhost:8001 |
| Keycloak admin | http://localhost:6001/admin |

`webapp/.env.development` is committed and works without changes. See [docs/QUICKSTART.md](docs/QUICKSTART.md) for details and Kubernetes deployment.

## Services

| Service | Description | Docs |
|---|---|---|
| [ChatService](Overflow.ChatService/) | Topics, messages, SSE streaming, model registry (Ollama) | [README](Overflow.ChatService/README.md) |
| [ProfileService](Overflow.ProfileService/) | User profiles | [README](Overflow.ProfileService/README.md) |
| [StatsService](Overflow.StatsService/) | Chat usage statistics (Marten projections) | [README](Overflow.StatsService/README.md) |
| [EstimationService](Overflow.EstimationService/) | Planning Poker rooms over WebSocket | [README](Overflow.EstimationService/README.md) |
| NotificationService | Email notifications (Mailgun) via RabbitMQ | — |

Shared libraries: [Overflow.Common](Overflow.Common/README.md) (secrets, auth, Wolverine/RabbitMQ, migrations), [Overflow.Contracts](Overflow.Contracts/README.md) (message records), [Overflow.ServiceDefaults](Overflow.ServiceDefaults/README.md) (OpenTelemetry, health, discovery), [Overflow.AppHost](Overflow.AppHost/README.md) (Aspire, local only).

## Event Flow

```
chat-svc          → ChatTopicCreated / ChatTopicDeleted / ChatMessageCompleted / ChatMessageRated
profile-svc       → UserDeleted

stats-svc         ← ChatTopicCreated / ChatTopicDeleted / ChatMessageCompleted / ChatMessageRated, UserDeleted
chat-svc          ← ChatMessageCompleted (auto-title), UserDeleted
profile-svc       ← UserDeleted
notification-svc  ← SendNotification
```

## Environments

| | Local | Staging | Production |
|---|---|---|---|
| URL | http://localhost:3000 | https://staging.devoverflow.org | https://devoverflow.org |
| Branch | — | `development` | `main` |
| Kubernetes namespace | (Aspire) | `apps-staging` | `apps-production` |
| Infisical environment | — | `staging` | `production` |

## Git Branching

`feature/*` → squash-merge into `development` (staging) → squash-merge into `main` (production).

After every production release, back-sync `main` into `development` with a merge commit (open a PR `main` → `development` and choose "Create a merge commit", or `git checkout development && git pull origin main && git push origin development`). Squash merges create new SHAs on `main`; without the back-sync, the next release PR would show already-released commits.

## Documentation

| Document | Contents |
|---|---|
| [QUICKSTART](docs/QUICKSTART.md) | Local development and Kubernetes deployment steps |
| [INFRASTRUCTURE](docs/INFRASTRUCTURE.md) | Components, CI/CD pipeline, Kubernetes and Terraform layout, runbooks |
| [NETWORK_ARCHITECTURE](docs/NETWORK_ARCHITECTURE.md) | Traffic path, ingress routing, service-to-service and database connections |
| [KEYCLOAK_SETUP](docs/KEYCLOAK_SETUP.md) | Realms, clients, token settings, admin role, local auth |
| [GOOGLE_AUTH_SETUP](docs/GOOGLE_AUTH_SETUP.md) | Google sign-in through Keycloak |
| [INFISICAL_SETUP](docs/INFISICAL_SETUP.md) | Secret inventory and how secrets reach each component |
| [PASSWORD_RESET_AND_EMAILS](docs/PASSWORD_RESET_AND_EMAILS.md) | Password reset flow and the notification service |
| [k8s/README.md](k8s/README.md) | Kustomize base and overlays |
| [terraform/README.md](terraform/README.md) | Project-specific Terraform |
