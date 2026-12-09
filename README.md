# Overflow

A Stack Overflow–style Q&A platform built as .NET microservices with a Next.js frontend. It is intentionally over-engineered to exercise microservices, event-driven messaging, Kubernetes, CI/CD, secrets management, and observability.

## Architecture

```
Browser → Cloudflare → NGINX Ingress (K3s)
  /                     → webapp (Next.js 16)
  /api/questions, /api/tags → question-svc   (PostgreSQL)
  /api/search           → search-svc         (Typesense)
  /api/profiles         → profile-svc        (PostgreSQL)
  /api/stats            → stats-svc          (Marten on PostgreSQL)
  /api/votes            → vote-svc           (PostgreSQL)
  /api/estimation       → estimation-svc     (PostgreSQL, Redis, WebSocket)
  /api/notifications    → notification-svc   (RabbitMQ, Mailgun)
```

- Services exchange domain events over RabbitMQ via Wolverine.
- Keycloak issues and validates JWTs for auth.
- `data-seeder-svc` consumes `QuestionCreated` and generates AI answers.
- Local development runs the same services under .NET Aspire.

## Tech Stack

| Layer | Technology |
|---|---|
| Frontend | Next.js 16 (App Router), React 19, TypeScript, Tailwind CSS 4, HeroUI, NextAuth v5 |
| Backend | .NET 11, ASP.NET Core, EF Core, Wolverine, Marten, CommandFlow (CQRS) |
| Data | PostgreSQL (one database per service), Redis, Typesense |
| Messaging | RabbitMQ (Wolverine) |
| Auth | Keycloak (Google sign-in via identity brokering) |
| Secrets | Infisical |
| Infrastructure | K3s, Kustomize, Terraform, GitHub Actions, Cloudflare |
| Observability | OpenTelemetry → Grafana Alloy → Grafana Cloud |
| Local dev | .NET Aspire |

## Quick Start

Prerequisites: .NET 11 SDK, Node.js 22+, Docker Desktop.

```bash
# Backend: all services plus Postgres, RabbitMQ, Redis, Typesense, Keycloak, YARP gateway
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
| [QuestionService](Overflow.QuestionService/) | Questions, answers, tags; publishes domain events via a durable outbox | [README](Overflow.QuestionService/README.md) |
| [SearchService](Overflow.SearchService/) | Full-text search via Typesense | [README](Overflow.SearchService/README.md) |
| [ProfileService](Overflow.ProfileService/) | User profiles and reputation | [README](Overflow.ProfileService/README.md) |
| [StatsService](Overflow.StatsService/) | Trending tags, top users (Marten projections) | [README](Overflow.StatsService/README.md) |
| [VoteService](Overflow.VoteService/) | Upvotes and downvotes | [README](Overflow.VoteService/README.md) |
| [EstimationService](Overflow.EstimationService/) | Planning Poker rooms over WebSocket | [README](Overflow.EstimationService/README.md) |
| NotificationService | Email notifications (Mailgun) via RabbitMQ | — |
| [DataSeederService](Overflow.DataSeederService/) | AI answer generation for new questions | [README](Overflow.DataSeederService/README.md) |

Shared libraries: [Overflow.Common](Overflow.Common/README.md) (secrets, auth, Wolverine/RabbitMQ, migrations), [Overflow.Contracts](Overflow.Contracts/README.md) (message records), [Overflow.ServiceDefaults](Overflow.ServiceDefaults/README.md) (OpenTelemetry, health, discovery), [Overflow.AppHost](Overflow.AppHost/README.md) (Aspire, local only).

## Event Flow

```
question-svc      → QuestionCreated / Updated / Deleted, AnswerCountUpdated, AnswerAccepted, UserReputationChanged
vote-svc          → VoteCasted, UserReputationChanged

search-svc        ← QuestionCreated / Updated / Deleted, AnswerCountUpdated, AnswerAccepted
stats-svc         ← QuestionCreated, UserReputationChanged, UserDeleted
profile-svc       ← UserReputationChanged, UserDeleted
question-svc      ← VoteCasted, UserDeleted
vote-svc          ← UserDeleted
data-seeder-svc   ← QuestionCreated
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
