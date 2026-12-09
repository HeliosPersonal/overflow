# StatsService

Chat usage statistics, built from event-sourced inline projections (Marten).

---

## Overview

|               |                                                      |
|---------------|------------------------------------------------------|
| **Type**      | .NET 11 ASP.NET Core (Minimal API)                   |
| **Database**  | PostgreSQL via Marten (document store + event store) |
| **Messaging** | Wolverine — subscribes to events via RabbitMQ        |
| **Auth**      | Keycloak JWT. `/stats/chat/public` anonymous (cached 5 min), `/stats/me` any signed-in user, `/stats/admin/*` role `admin` |
| **Port**      | 8080                                                 |

---

## Endpoints

Defined in `Controllers/ChatStatsController.cs` (route prefix `/stats`).

| Method | Route | Auth |
|---|---|---|
| `GET` | `/stats/chat/public?days=7` | anonymous, FusionCache 5 min |
| `GET` | `/stats/me?days=365` | signed-in (own data only) |
| `GET` | `/stats/admin/overview?days=30` | role `admin` |
| `GET` | `/stats/admin/models?days=30` | role `admin` |

---

## Events Consumed

| Event | Handler | Action |
|---|---|---|
| `ChatTopicCreated`, `ChatTopicDeleted`, `ChatMessageCompleted`, `ChatMessageRated` | `ChatEventsHandler` | Appended to the stream keyed by user id; `ChatStatsProjection` (inline) updates the aggregates |
| `UserDeleted` | `UserDeletedHandler` | Deletes the user's `UserDailyChatStats` and `DailyActiveUser` documents and archives the stream |

---

## Chat statistics

`ChatStatsProjection` (inline) maintains `UserDailyChatStats`, `ModelDailyStats` (latency/TTFT histograms, ratings with −previous/+current), `DailyActiveUser`, `GlobalDailyStats`. Mutation logic is pure (`ChatStatsApplier`); percentiles are estimated from fixed histogram buckets (`LatencyHistogram`).

Intake is serialised by `StatsWriteGate` (Postgres advisory lock) so concurrent handlers never lose updates. On `UserDeleted`, the user's `UserDailyChatStats` + `DailyActiveUser` documents are deleted and the stream archived; model/global aggregates are kept.

---

## Project Structure

```
Overflow.StatsService/
├── Program.cs                        # Endpoints, DI, Marten + Wolverine setup
├── Controllers/
│   └── ChatStatsController.cs        # /stats/chat/public, /stats/me, /stats/admin/*
├── Features/Chat/                    # ChatStatsApplier (pure), ChatStatsAggregator, LatencyHistogram, queries, DTOs
├── Projections/
│   └── ChatStatsProjection.cs        # Inline projection
├── Models/                           # UserDailyChatStats, ModelDailyStats, DailyActiveUser, GlobalDailyStats
├── Infrastructure/
│   └── StatsWriteGate.cs             # Postgres advisory lock for intake
├── MessageHandlers/                  # ChatEventsHandler, UserDeletedHandler
├── Extensions/                       # Marten and PostgreSQL setup
├── appsettings.json
├── appsettings.Staging.json
├── appsettings.Production.json
└── Dockerfile
```

---

## Configuration

| Key                           | Source                | Description                           |
|-------------------------------|-----------------------|---------------------------------------|
| `ConnectionStrings:statDb`    | ConfigMap / Infisical | PostgreSQL connection string (Marten) |
| `ConnectionStrings:messaging` | ConfigMap / Infisical | RabbitMQ AMQP URL                     |

---

## Related Documentation

- [Infrastructure](../docs/INFRASTRUCTURE.md) — Platform architecture
- [Infisical Setup](../docs/INFISICAL_SETUP.md) — Secrets management
