# Overflow.AppHost

.NET Aspire orchestrator for local development — starts all backend services and dependencies with a single command.

---

## Overview

|             |                                                     |
|-------------|-----------------------------------------------------|
| **Type**    | .NET Aspire AppHost                                 |
| **Purpose** | Local development orchestration only (not deployed) |

---

## What It Starts

### Infrastructure (Docker containers)

| Resource   | Port         | Description                                  |
|------------|--------------|----------------------------------------------|
| PostgreSQL | 5432         | All service databases                        |
| RabbitMQ   | 5672 / 15672 | Message broker + management UI               |
| Redis      | auto         | Rate limits, generation locks, pub/sub       |
| Ollama     | 11434        | Local LLM runtime (pull the chat model once) |
| Keycloak   | 6001         | Identity provider |

### Services

| Service           | Port | Dependencies                   |
|-------------------|------|--------------------------------|
| ChatService (`chat-svc`)               | auto | PostgreSQL, RabbitMQ, Redis, Keycloak, Ollama |
| ProfileService (`profile-svc`)         | auto | PostgreSQL, RabbitMQ, Keycloak                |
| StatsService (`stat-svc`)              | auto | PostgreSQL, RabbitMQ, Redis, Keycloak         |
| EstimationService (`estimation-svc`)   | auto | PostgreSQL, Redis, Keycloak, ProfileService   |
| NotificationService (`notification-svc`) | auto | RabbitMQ, Keycloak                          |

### Gateway

YARP reverse proxy on port **8001** routes requests to services:

| Path                      | Service           |
|---------------------------|-------------------|
| `/chats/*`                | ChatService       |
| `/profiles/*`             | ProfileService    |
| `/stats/*`                | StatsService      |
| `/estimation/*`           | EstimationService |
| `/notifications/*`        | NotificationService |

---

## Usage

```bash
cd Overflow.AppHost
dotnet run
```

- **Aspire Dashboard:** http://localhost:18888 (logs, traces, health checks)
- **Gateway:** http://localhost:8001

Then start the webapp in a separate terminal:

```bash
cd webapp && npm install && npm run dev
```

- **App:** http://localhost:3000

---

## Keycloak Local Realm

Import `docs/keycloak/overflow-local-realm.json` manually (see docs/KEYCLOAK_SETUP.md) for pre-seeded test users:

| Email                         | Password                    | Role        |
|-------------------------------|-----------------------------|-------------|
| `admin@overflow.local`        | `admin`                     | `admin`     |
| `user@overflow.local`         | `user`                      | member      |
| `ai-assistant@overflow.local` | `AiAssistant@overflow2024!` | member (leftover seed user, unused) |

See [Keycloak Setup](../docs/KEYCLOAK_SETUP.md#local-development-setup) for details.

---

## Related Documentation

- [Quick Start](../docs/QUICKSTART.md) — Full local development walkthrough
- [Keycloak Setup](../docs/KEYCLOAK_SETUP.md) — Realm and client configuration
