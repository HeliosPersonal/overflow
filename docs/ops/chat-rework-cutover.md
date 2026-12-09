# Chat rework cutover runbook

Operator runbook for deploying the chat rework (Q&A replaced by a private LLM chat). This document is manual: nothing here is automated, and no step runs from CI. Staging goes first, then production.

Related: [Infisical setup](../INFISICAL_SETUP.md) · [Infrastructure](../INFRASTRUCTURE.md) · [k8s README](../../k8s/README.md) · [Phase 4 removal plan](../superpowers/plans/2026-12-09-phase-4-qa-removal.md)

Namespaces and hosts:

| Environment | Git branch | Namespace | RabbitMQ vhost | Public host | Databases |
|---|---|---|---|---|---|
| staging | `development` | `apps-staging` | `overflow-staging` | `staging.devoverflow.org` | `staging_profiles`, `staging_stats`, `staging_chats`, `staging_estimations` |
| production | `main` | `apps-production` | `overflow-production` | `devoverflow.org`, `www.devoverflow.org` | `production_profiles`, `production_stats`, `production_chats`, `production_estimations` |

Shared infrastructure (Postgres, RabbitMQ, Redis, Ollama) lives in the `infra-production` namespace and is shared by both environments.

---

## 1. Pre-merge checklist

Complete all of this before merging to `development` (staging) and again before merging `development` into `main` (production).

### 1a. Infisical secrets (staging and production environments)

In Infisical, project **Overflow**, folder `/app/connections`, for each environment:

- [ ] Add `CONNECTION_STRINGS__CHAT_DB`.
  - staging: the same Postgres host and password pattern as `CONNECTION_STRINGS__PROFILE_DB`, with `;Database=staging_chats`.
  - production: the same pattern with `;Database=production_chats`.
  - Do not paste the password into tickets or chat. Copy the pattern from the existing `CONNECTION_STRINGS__PROFILE_DB` value.
- [ ] Confirm `CONNECTION_STRINGS__REDIS` exists (read by chat-svc, stats-svc and estimation-svc).
- [ ] Confirm `CONNECTION_STRINGS__MESSAGING` exists (RabbitMQ, all services).

Terraform writes the same keys into the `overflow-infra-config` ConfigMap, and the Infisical values take precedence at startup. The Terraform step below creates the databases. It does not create Infisical entries, so the Infisical check is a manual step.

### 1b. Ollama model in the shared instance

Pull the model into the shared Ollama instance in `infra-production`. Find the pod first, then pull:

```bash
kubectl -n infra-production get pods | grep -i ollama
kubectl -n infra-production exec <ollama-pod> -- ollama pull qwen3.5:4b
kubectl -n infra-production exec <ollama-pod> -- ollama list
```

Check capacity before go-live:

```bash
# Parallel request limit and memory limits on the deployment
kubectl -n infra-production get deploy ollama -o jsonpath='{.spec.template.spec.containers[0].env}{"\n"}'
kubectl -n infra-production get deploy ollama -o jsonpath='{.spec.template.spec.containers[0].resources}{"\n"}'
```

- Confirm `OLLAMA_NUM_PARALLEL` is set to a value that fits the expected concurrent chat streams. Each stream holds a model slot for its full generation.
- Confirm the memory limit fits `qwen3.5:4b`. `docs/PENDING_MAJOR_UPGRADES.md` estimates 8–12 GiB is enough.
- Once the new model serves traffic, the stale models (`gemma4:26b`, `qwen2.5:7b`) can be removed with `ollama rm`. This is optional and separate from the cutover.

### 1c. Production database backup (before production only)

The `RemoveReputation` migration in ProfileService runs `DropColumn("Reputation", "UserProfiles")` at startup. Its `Down` method restores the column with default `0`, but **not the values**. A backup is the only way to recover reputation data.

```bash
# Find the shared Postgres pod
PG_POD=$(kubectl -n infra-production get pod -l app.kubernetes.io/name=postgresql -o jsonpath='{.items[0].metadata.name}')

# Custom-format dump of the production profile database
kubectl -n infra-production exec "$PG_POD" -- \
  env PGPASSWORD="$PG_PASSWORD" pg_dump -U postgres -Fc production_profiles > production_profiles-$(date +%F).dump

# Verify the dump is readable and contains the column
pg_restore --list production_profiles-$(date +%F).dump | grep -i "UserProfiles"
```

- `$PG_PASSWORD` is the `PG_PASSWORD` value from the `/infra` folder. Export it in your local shell only. Do not echo it.
- Store the dump outside the repository. Keep it until the cutover is stable (see section 5).
- If `pg_dump` cannot run from the `exec` environment, run it from a pod that has `postgresql-client`, using the same arguments.

---

## 2. Staging deployment (push `development`)

### 2a. What CI does, in order

1. `build-images`: builds and pushes the backend and webapp images to GHCR.
2. `terraform` (needs `build-images`): plan, then apply on pushes to `development` when the plan shows changes. The script `null_resource.create_postgres_databases` runs `CREATE DATABASE` for every entry in `pg_staging_dbs` and `pg_production_dbs`, including `staging_chats` and `production_chats`. It only creates databases. It never drops them. The ConfigMap is updated here.
3. `deploy-staging` (needs both): creates the `ghcr-pull-secret`, sets image tags, injects secrets, runs `kubectl apply -k k8s/overlays/staging`, waits for the rollouts of `profile-svc`, `stats-svc`, `chat-svc`, `estimation-svc`, `notification-svc` and `overflow-webapp`, then runs the cleanup script.

`kubectl apply -k` does not prune. See section 4 for removed services.

### 2b. Watch the rollout

After pushing `development`, watch the run in GitHub Actions. Then confirm in the cluster:

```bash
kubectl -n apps-staging rollout status deployment/chat-svc --timeout=10m
kubectl -n apps-staging rollout status deployment/profile-svc --timeout=10m
kubectl -n apps-staging rollout status deployment/overflow-webapp --timeout=10m
kubectl -n apps-staging get pods
```

Watch ProfileService for the migration:

```bash
kubectl -n apps-staging logs deploy/profile-svc --tail=200 | grep -i -E "migrat|RemoveReputation|error|exception"
```

Expected behavior: `RemoveReputation` runs once on the first pod to start. During the rolling update, old pods still select `Reputation`, so profile reads can return brief HTTP 500s until the rollout completes. Staging can tolerate this. Check ChatService for database migrations too:

```bash
kubectl -n apps-staging logs deploy/chat-svc --tail=200 | grep -i -E "migrat|error|exception"
```

### 2c. Verification checklist (staging)

Run these in a browser or with `curl` against `https://staging.devoverflow.org`.

- [ ] **Chat as a registered user:** sign in with a non-guest account, create a topic, send a message, and watch the reply stream in. Confirm the reply finishes and the message is saved after a page reload.
- [ ] **Stats endpoints:**
  ```bash
  curl -s -o /dev/null -w "%{http_code}\n" https://staging.devoverflow.org/api/stats/chat/public   # expect 200, no auth
  curl -s -o /dev/null -w "%{http_code}\n" https://staging.devoverflow.org/api/stats/me            # expect 401 without a token
  ```
  Also check `/api/stats/admin/*` as an admin user (expect 200) and as a normal user (expect 403).
- [ ] **Guest gating:** sign in as a guest (anonymous account). Creating a topic or sending a message must be refused with the "Full account required" message (the webapp maps 403 to the `guest` error kind). Upgrading the guest account must unlock chat.
- [ ] **Legacy redirect:**
  ```bash
  curl -s -o /dev/null -w "%{http_code} %{redirect_url}\n" https://staging.devoverflow.org/questions
  # expect: 301 https://staging.devoverflow.org/chat
  curl -s -o /dev/null -w "%{http_code} %{redirect_url}\n" https://staging.devoverflow.org/questions/123
  # expect: 301 .../chat
  ```
- [ ] **Profiles:** the profile page renders for a user, with no `Reputation` field.
- [ ] **Ingress annotations were applied:**
  ```bash
  kubectl -n apps-staging get ingress overflow-webapp-ingress -o jsonpath='{.metadata.annotations}{"\n"}'
  # expect proxy-buffering "off", proxy-read-timeout "330", proxy-send-timeout "330"
  kubectl -n apps-staging get deploy chat-svc -o jsonpath='{.spec.template.spec.terminationGracePeriodSeconds}{"\n"}'
  # expect 330
  ```
- [ ] **Stream survives a rollout:** start a long reply, then run `kubectl -n apps-staging rollout restart deployment/chat-svc`. The in-flight stream should finish (up to the 330 s grace period).

---

## 3. Staging cleanup (after the verification passes)

`kubectl apply -k` does not remove objects for services that were deleted from `k8s/base` and the overlays. Those objects keep running. Their Terraform configuration keys are already gone, so a restart can crash-loop. Remove them by hand.

Always list first and confirm the names:

```bash
kubectl -n apps-staging get deploy,svc,ingress
```

Delete the removed workloads. The names below are the ones removed from the manifests; confirm each one against the list above before running:

```bash
kubectl -n apps-staging delete deployment,service question-svc search-svc vote-svc data-seeder-svc --ignore-not-found
kubectl -n apps-staging delete ingress question-svc-ingress tags-ingress search-svc-ingress vote-svc-ingress --ignore-not-found
```

Then clean up the rest (each item below has its own gate):

- [ ] **RabbitMQ queues of removed services.** List the queues in the `overflow-staging` vhost first:
  ```bash
  RMQ_POD=$(kubectl -n infra-production get pod -l app.kubernetes.io/name=rabbitmq -o jsonpath='{.items[0].metadata.name}')
  kubectl -n infra-production exec "$RMQ_POD" -- rabbitmqctl list_queues -p overflow-staging name messages consumers
  ```
  Delete the queues that belong to removed services (`QuestionService`, `VoteService`, `SearchService`, `DataSeederService`). In particular, `Overflow.Contracts.UserDeleted.Overflow.QuestionService` and `Overflow.Contracts.UserDeleted.Overflow.VoteService` are still bound to the `UserDeleted` exchange and grow forever if left in place. Delete a queue only after confirming it has 0 consumers:
  ```bash
  kubectl -n infra-production exec "$RMQ_POD" -- rabbitmqctl delete_queue -p overflow-staging 'Overflow.Contracts.UserDeleted.Overflow.QuestionService'
  kubectl -n infra-production exec "$RMQ_POD" -- rabbitmqctl delete_queue -p overflow-staging 'Overflow.Contracts.UserDeleted.Overflow.VoteService'
  ```
- [ ] **Stale Marten rows in `staging_stats`.** The old Q&A event types and projections are inert but still stored. Back up the database first. Then inspect; do not run the SQL on a guess:
  ```sql
  SELECT DISTINCT type FROM mt_events;
  \dt mt_doc_*
  ```
  Only after confirming the real type and table names (the plan expects `question_created` and `user_reputation_changed`, and `mt_doc_tagdailyusage` / `mt_doc_userdailyreputation`):
  ```sql
  DELETE FROM mt_events WHERE type IN ('question_created','user_reputation_changed');
  DELETE FROM mt_streams s WHERE NOT EXISTS (SELECT 1 FROM mt_events e WHERE e.stream_id = s.id);
  DROP TABLE IF EXISTS mt_doc_tagdailyusage, mt_doc_userdailyreputation;
  ```
- [ ] **Typesense collections.** Delete `staging_questions` from the shared Typesense server. The server belongs to the `infrastructure-helios` repository, so keep it if other projects use it.
- [ ] **Old databases `staging_questions` and `staging_votes`.** Drop them only after a verified backup and a stable period (at least one week is a reasonable minimum). Keep the backup.
- [ ] **Obsolete secrets:**
  - GitHub Actions secret `TYPESENSE_API_KEY`.
  - Infisical `/app/connections`: `CONNECTION_STRINGS__QUESTION_DB`, `CONNECTION_STRINGS__VOTE_DB`, `TYPESENSE_*`.
  - Infisical `/app/services`: `AI_ANSWER_OPTIONS__AI_EMAIL`, `AI_ANSWER_OPTIONS__AI_PASSWORD`.
  - Infisical `/app/auth`: `KEYCLOAK_OPTIONS__NEXT_JS_CLIENT_ID`, `KEYCLOAK_OPTIONS__NEXT_JS_CLIENT_SECRET`.
  - Keep these until the rollback window closes. A rollback to the previous image set needs them.
- [ ] **`ai-assistant` Keycloak user.** It is a leftover seed account. Remove it through the admin panel, which publishes `UserDeleted`, so the ProfileService row and other data clean up as well. Do not delete it directly in Keycloak.

---

## 4. Production (merge `development` into `main`)

Repeat the checks from sections 1 and 2 for `apps-production` and `devoverflow.org`. Replace the namespace and hosts. The production cutover needs a maintenance window.

Recommended order:

1. Confirm the Infisical production entries (section 1a) and the Ollama model (section 1b).
2. Take the `production_profiles` backup (section 1c). Confirm it restores in the shell, not only that the file exists.
3. Choose a quiet window. The `RemoveReputation` migration drops a column, and profile reads can return 500s during the rolling update because old pods still select `Reputation`.
   - Option A: scale `profile-svc` down to one replica right after `kubectl apply -k` has started the rollout, so there is a single pod for the migration and fewer old pods serving reads. `kubectl apply -k` resets replicas to the overlay value, so the scale-down must come after the apply, never before it:
     ```bash
     kubectl -n apps-production scale deployment/profile-svc --replicas=1
     # after the migration has run and the rollout completes, restore the overlay value
     kubectl -n apps-production scale deployment/profile-svc --replicas=<overlay value>
     ```
   - Option B: accept brief profile 500s in a quiet window, and tell users in advance.
4. Merge `development` into `main`. CI runs the same order as staging: build, terraform, `kubectl apply -k k8s/overlays/production`.
5. Watch the rollouts and logs:
   ```bash
   kubectl -n apps-production rollout status deployment/profile-svc --timeout=10m
   kubectl -n apps-production rollout status deployment/chat-svc --timeout=10m
   kubectl -n apps-production logs deploy/profile-svc --tail=200 | grep -i -E "RemoveReputation|migrat|exception"
   ```
6. Run the staging verification checklist (section 2c) against `https://devoverflow.org`, with the same curl commands and the production hosts.
7. In the same maintenance window, do the web rollout (already part of step 4) and delete the old services (section 3 commands) in `apps-production`. Confirm names first with `kubectl -n apps-production get deploy,svc,ingress`.
8. Clean up production in the same way as staging (section 3): RabbitMQ queues in `overflow-production`, Marten rows in `production_stats`, `production_questions` in Typesense, `production_votes` and `production_questions` databases after backup, obsolete secrets, and the `ai-assistant` user.

### Rollback

- The `RemoveReputation` migration is the only destructive step. Its `Down` method restores the `Reputation` column as `integer NOT NULL DEFAULT 0`, but **the reputation values are not recoverable without the dump from section 1c**. A rollback to the previous image set also needs the old config (`CONNECTION_STRINGS__QUESTION_DB`, `CONNECTION_STRINGS__VOTE_DB`, Typesense keys) still present in Infisical and GitHub. Do not delete those until the release is stable.
- To restore reputation data, restore `production_profiles` from the dump into a scratch database first, then copy the `Reputation` values back into `UserProfiles` by `Id`. Do not restore over the live database.
- Roll the image back with `kubectl -n apps-production rollout undo deployment/<name>` for each deployment. This does not revert the database migration. A migration rollback is only a `Down` run with the matching image.

---

## 5. Known limitations

These are known and accepted for this release. Review them before the production window.

- **No SSE heartbeat.** The chat stream sends no keep-alive comments. A cold CPU Ollama can stay silent for up to 60 seconds before the first token (time to first token). The webapp ingress read timeout is 330 seconds, which covers this for the webapp route. If `API_URL` for the webapp goes through the public hostname, Cloudflare's roughly 100-second idle limit applies and can cut silent streams. Prefer the internal service or gateway address for `API_URL`.
- **Stats events are not de-duplicated.** StatsService does not de-duplicate events on RabbitMQ redelivery. A redelivered message can count twice.
- **Deleted user's late events can recreate stats documents.** An event that arrives after `UserDeleted` is processed can create a new stats document for the deleted user.
- **Guest gate relies on the email claim.** Guest accounts are identified by the `anon_*@anonymous.overflow.local` email. The ChatService `ChatPolicies` check uses `IsAnonymousGuest()`, which depends on that claim. A change to the Keycloak email format breaks the gate.
- **`kubectl apply -k` does not prune.** Every removed service needs a manual delete (section 3).
- **Shared Ollama is shared.** Chat generation and other consumers of the `infra-production` Ollama instance compete for the same slots and memory.

---

## Checklist summary

- [ ] Pre-merge: Infisical keys (1a), Ollama model and capacity (1b), production backup (1c)
- [ ] Staging: CI run, rollout, migration logs, verification (2b, 2c)
- [ ] Staging cleanup (3)
- [ ] Production: window chosen, backup verified, merge, rollout, verification, same-window deletes, cleanup (4)
- [ ] Known limitations reviewed (5)
