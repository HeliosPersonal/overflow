# Overflow.IntegrationTests: inter-service messaging

Docker-gated (Testcontainers RabbitMQ + Postgres; skipped, and reported as skipped, without Docker or with
`SKIP_DOCKER_TESTS=1`). One shared `MessagingFixture` starts the containers and four real Wolverine hosts that
mirror the Wolverine/DI section of each service's `Program.cs` (same `UseWolverineWithRabbitMqAsync`, same handler
assembly, same `ApplicationName`, therefore the same `{FullTypeName}.{ApplicationName}` queues; real Postgres/Marten
for handler effects). Only the outside world is faked: the LLM, Mailgun and the Keycloak admin HTTP API.
Keep the fixture in sync with the services' `Program.cs`.

## Event matrix (contracts in `Overflow.Contracts`)

| Contract | Published by (real path) | Handled by | Queue(s) |
|---|---|---|---|
| `ChatTopicCreated` | ChatService `CreateTopicHandler` via `WolverineTransactionalPublisher` (outbox) | StatsService `ChatEventsHandler` | `Overflow.Contracts.ChatTopicCreated.Overflow.StatsService` |
| `ChatTopicDeleted` | ChatService `DeleteTopicHandler` (outbox) | StatsService `ChatEventsHandler` | `...ChatTopicDeleted.Overflow.StatsService` |
| `ChatMessageCompleted` | ChatService `GenerationRunner` (outbox) | ChatService `TopicTitleHandler`, StatsService `ChatEventsHandler` | `...ChatMessageCompleted.Overflow.ChatService`, `...Overflow.StatsService` |
| `ChatMessageRated` | ChatService `RateMessageHandler` (outbox) | StatsService `ChatEventsHandler` | `...ChatMessageRated.Overflow.StatsService` |
| `UserDeleted` | ProfileService `AdminController` (`IMessageBus`) | ChatService, ProfileService, StatsService `UserDeletedHandler` | `...UserDeleted.Overflow.{Chat,Profile,Stats}Service` |
| `SendNotification` | NotificationService `PublishNotificationHandler` (`IMessageBus`, from `NotificationsController`) | NotificationService `SendNotificationHandler` | `...SendNotification.Overflow.NotificationService` |
| `AdminUserUpdated` | none | none | none (dead on purpose, allowlisted in the guard) |

`ChatMessageCompleted` and `UserDeleted` (and `SendNotification`) are published and handled by the same service, which
is the trap: Wolverine's conventional routing sends such a message only to its in-process queue unless
`DisableConventionalLocalRouting()` is set (see `Overflow.Common/CommonExtensions/WolverineExtensions.cs`).

## Tests

* `Events/`: one end-to-end test per (contract x consuming service): publish through the real publisher path, the
  message travels via Rabbit, the real handler runs and its real effect is asserted (topic retitled, stats projections,
  stream archived, topics/messages deleted, profile + Keycloak delete, email sent).
* `Guards/MessagingRoutingGuardTests`: for every contract and every service host the message routes to Rabbit and never
  to a local queue; every handling service owns its Rabbit queue; the publisher/handler matrix above is enforced by
  reflection/IL scan; contracts with no handler or no publisher fail unless allowlisted; Rabbit queues exist only for
  contract types.

Adding a contract or handler: update the matrix in the guard test, this table, and add an `Events/` test.
