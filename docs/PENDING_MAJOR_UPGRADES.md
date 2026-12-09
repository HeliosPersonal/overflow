# Pending upgrades

Deliberately deferred items. The 2026-12 pass moved the backend to .NET 11 and took every
NuGet/npm package to its latest stable (incl. Wolverine 6, Marten 9, Aspire 17, Refit 18).
Re-check versions before starting any of these.

## webapp

| Package | Held at | Blocker |
|---|---|---|
| `@heroui/react` | 2.8.x | v3 is an API rewrite (49 files import HeroUI packages). |
| `eslint` | 9.x | `eslint-config-next` plugins declare peers up to ESLint 9. |
| `typescript` | 6.0.x | `eslint-config-next` requires `<6.1`. |
| `@dicebear/core`, `@dicebear/collection` | 9.4.x | Collection has no v11; peer is `core ^9`. |
| `next-auth` | beta | npm `latest` tag is still v4. |

Open: `npm audit` reports 2 high (zod < 4.6.6 nested in `@infisical/sdk` 5); the only
offered fix is an SDK downgrade. Revisit when the SDK bumps zod.

## infrastructure (terraform)

- Providers `hashicorp/kubernetes` 2.38 → 3.x and `hashicorp/helm` 2.17 → 3.x (majors; `set {}` blocks in `ollama.tf` change shape).
- Helm charts are pinned and match what runs in-cluster; bumping is a deliberate choice. Stateful ones (postgresql, redis, rabbitmq, keycloak) need a backup plan. The `ollama` chart values target the 1.54 schema.
- `terraform plan` has not been run against the Azure Blob backend; `terraform fmt ingress.tf` is outstanding.

## Ollama

- `ollama_memory_limit` is 40Gi on a 45.9 GiB node; with `qwen3.5:4b` 8–12Gi is enough.
- The PVC holds stale models (`gemma4:26b`, `qwen2.5:7b`, ~22 GB). After confirming the new model serves: `kubectl -n infra-production exec deploy/ollama -- ollama rm gemma4:26b qwen2.5:7b`.

## Unverified after the .NET 11 upgrade

Smoke-tested Stats, Profile, Estimation, Chat (health, migrations, Marten projections, Wolverine outbox startup, Redis backplane). Question/Vote services were removed in the chat rework. Not exercised: RabbitMQ event flow end-to-end, Notification, Keycloak auth, Docker image builds, the Aspire AppHost run.
