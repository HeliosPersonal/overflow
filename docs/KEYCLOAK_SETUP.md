# Keycloak Setup

Related: [Infrastructure](./INFRASTRUCTURE.md) · [Infisical](./INFISICAL_SETUP.md) · [Google sign-in](./GOOGLE_AUTH_SETUP.md) · [Password reset and emails](./PASSWORD_RESET_AND_EMAILS.md) · [Quick start](./QUICKSTART.md) · [Terraform](../terraform/README.md)

## Overview

Overflow uses one shared Keycloak deployed by infrastructure-helios in `infra-production`, public at `https://keycloak.devoverflow.org`. Each environment has its own realm:

| Realm | Used by |
|---|---|
| `overflow` | Production (`devoverflow.org`, `apps-production`) |
| `overflow-staging` | Staging (`staging.devoverflow.org`, `apps-staging`) and `overflow-web-local` for local development |

Locally, Aspire runs its own Keycloak on `http://localhost:6001` (see [Local Development Setup](#local-development-setup)).

## Clients

| Realm | Client ID | Type | Used by | Secret |
|---|---|---|---|---|
| `overflow` | `overflow-web` | Confidential | Production webapp | Infisical `production` |
| `overflow` | `overflow-admin` | Confidential, service account | Admin API (user management) | Infisical `production` |
| `overflow` | `overflow-postman` | Public | Postman | none |
| `overflow` | `overflow` | Public (audience) | `aud` claim target | none |
| `overflow-staging` | `overflow-web` | Confidential | Staging webapp | Infisical `staging` |
| `overflow-staging` | `overflow-web-local` | Confidential | Webapp on `localhost:3000` against staging | local `.env` only |
| `overflow-staging` | `overflow-admin` | Confidential, service account | Admin API + AI Answer Service | Infisical `staging` |
| `overflow-staging` | `overflow-postman` | Public | Postman | none |
| `overflow-staging` | `overflow-staging` | Public (audience) | `aud` claim target | none |

Realm JSON files are in [`keycloak/`](./keycloak/). They contain the client definitions, mappers, token settings, SMTP settings, and the `admin` role.

### Client Settings

- **`overflow-web`** (both realms): client authentication ON, standard flow ON, direct access grants ON, service accounts OFF. Used by two NextAuth providers: the Credentials provider (direct access grant) and the Keycloak provider (authorization code). Redirect URIs are `https://devoverflow.org/*` and `https://www.devoverflow.org/*` in `overflow`, and `https://staging.devoverflow.org/*` in `overflow-staging`.
- **`overflow-web-local`** (staging realm only): same as `overflow-web`, with redirect URIs `http://localhost:3000/*` and `http://localhost:4000/*`.
- **`overflow-postman`**: public client, standard flow and direct access grants ON, redirect `https://oauth.pstmn.io/v1/callback`.
- **Audience clients** (`overflow`, `overflow-staging`): no flows enabled. Each `overflow-web` client has an `oidc-audience-mapper` that adds its realm's audience client to the `aud` claim. .NET services check `aud` against `KeycloakOptions.Audience`.
- **`overflow-admin`**: client authentication ON, service accounts ON, standard and direct grants OFF. Service account roles `realm-management` → `manage-users` and `view-users` are included in the realm JSON. It is used for:
  - Webapp `/api/auth/*` routes: signup, guest account creation, account upgrade, and password reset. Signup obtains its admin token via `client_credentials`.
  - AI Answer Service: creates the AI user and obtains tokens for it.

### Scopes and Claims

The webapp requests `openid profile email offline_access`. Tokens must contain:

| Claim | Source |
|---|---|
| `sub`, `email`, `name`, `given_name`, `family_name`, `preferred_username` | Built-in and profile/email mappers |
| `aud` | Audience mapper on `overflow-web` |
| `realm_access.roles` | Realm roles (used for the `admin` check) |

All mappers are included in the realm JSON files.

## Realm Settings

**Token settings** (set in both realm JSON files):

| Setting | Value |
|---|---|
| Access token lifespan | 300 s (refreshed proactively by `auth.ts`) |
| SSO session idle / max | 1800 s / 36000 s |
| Offline session idle | 30 days (`offline_access` requested by `auth.ts`) |
| Revoke refresh token | OFF |

> **Do not enable "Revoke Refresh Token".** The webapp runs multiple replicas. If two pods refresh the same token, the second one gets `invalid_grant`. The webapp then clears the session and redirects to `/login?error=SESSION_EXPIRED`.

**Email:** both realms use Mailgun SMTP (`smtp.eu.mailgun.org`, port 587, STARTTLS, auth ON) for Keycloak's own emails (for example, email verification). Sender addresses are `noreply@staging.devoverflow.org` (staging) and `noreply@devoverflow.org` (production).

Keycloak does **not** send password-reset emails. The webapp has its own flow; see [PASSWORD_RESET_AND_EMAILS.md](./PASSWORD_RESET_AND_EMAILS.md).

`registrationEmailAsUsername` is ON in both realms, so the email address is the username. This makes account linking with Google work.

## Realm Import

Import the JSON with the Admin UI: sign in at `https://keycloak.devoverflow.org/admin` → realm selector → **Create realm** → **Browse…** → select the file → **Create**.

Alternatively, copy the file into the Keycloak pod and run `/opt/keycloak/bin/kc.sh import --file <path>`.

After importing a realm:

1. **Generate the client secrets.** The import creates confidential clients without secrets. For each of `overflow-web`, `overflow-admin` (and `overflow-web-local` in staging), open **Clients → … → Credentials → Regenerate** and copy the value.
2. **Store them in Infisical** (see [INFISICAL_SETUP.md](./INFISICAL_SETUP.md#keycloak-admin-api)). For `overflow-web-local`, use the value in your local env file.
3. **Set the SMTP password** under **Realm settings → Email**. The JSON masks it as `**********`. Click **Test connection** to verify.
4. **Check the admin service account** under **Clients → overflow-admin → Service account roles**. It should include `manage-users` and `view-users`.

## Google Identity Provider

The realm JSON files already include a Google IdP (alias `google`) and the custom first-broker-login flow (`first broker login - google`, Review Profile disabled). The Google client ID and secret are set in Keycloak's Admin Console, not in the JSON. See [GOOGLE_AUTH_SETUP.md](./GOOGLE_AUTH_SETUP.md).

The webapp starts Google sign-in with `signIn('keycloak', { callbackUrl }, { kc_idp_hint: 'google' })`.

## Admin Role

The `admin` **realm** role (not a client role) controls admin-only features:

- **Frontend:** `auth.ts` reads `realm_access.roles` and exposes it as `session.user.roles`. The `/admin/*` pages redirect users without `admin` to `/chat`.
- **Backend:** `[Authorize(Roles = "admin")]` on ProfileService's `AdminController` and on StatsService's `/stats/admin/*` endpoints. Calls without the role return `403`.

**Grant:** Admin UI → **Users** → user → **Role mapping** → **Assign role** → filter by realm roles → `admin`.

**Revoke:** same screen → **Unassign**.

Roles are embedded in the access token at login. The user must sign out and back in, or wait for the token to expire (5 minutes).

**Verify** (after the user logs in again):

```bash
TOKEN=$(curl -s -X POST https://keycloak.devoverflow.org/realms/overflow-staging/protocol/openid-connect/token \
  -d grant_type=password -d client_id=overflow-postman \
  -d "username=user@example.com" -d "password=<password>" \
  -d "scope=openid profile email offline_access" | jq -r '.access_token')
echo "$TOKEN" | cut -d. -f2 | base64 -d 2>/dev/null | jq '.realm_access.roles'
```

## Local Development Setup

### Option A: full local stack (Aspire)

```bash
cd Overflow.AppHost && dotnet run     # Keycloak on http://localhost:6001
cd webapp && npm run dev
```

Aspire starts Keycloak with a data volume but **does not import a realm**. On first run, import [`keycloak/overflow-local-realm.json`](./keycloak/overflow-local-realm.json) through the Admin UI at `http://localhost:6001/admin` (create realm from file). The file defines realm `overflow`, audience `overflow`, SSL disabled, and the local `overflow-web` and `overflow-admin` secrets.

The file also seeds test users: `admin@overflow.local` (has `admin` role), `user@overflow.local`, and `ai-assistant@overflow.local`. Credentials are in the file. `ai-assistant@overflow.local` is a leftover seed account: no running service uses it since the AI answer service was removed.

`webapp/.env.development` is already set up for this stack.

To reset the local realm, stop Aspire, remove the `keycloak-data` Docker volume, restart, and import the file again.

### Option B: local webapp against staging Keycloak

Point the webapp at the staging realm by setting these in `webapp/.env.development` (do not commit the secret):

- `AUTH_KEYCLOAK_ID=overflow-web-local`
- `AUTH_KEYCLOAK_ISSUER` and `AUTH_KEYCLOAK_ISSUER_INTERNAL` = `https://keycloak.devoverflow.org/realms/overflow-staging`
- `NEXTAUTH_KEYCLOAK_CLIENT_SECRET` = the `overflow-web-local` secret from the staging realm
- `KEYCLOAK_OPTIONS_ADMIN_CLIENT_ID` / `KEYCLOAK_OPTIONS_ADMIN_CLIENT_SECRET` = the `overflow-admin` values from the staging realm

Then `cd webapp && npm run dev`.

## Postman

Collections are in [`postman/`](./postman/): `overflow-api.postman_collection.json` plus environment files for local, staging, and production. The environments use the `overflow-postman` public client with the password grant, so no secret is needed.

## Troubleshooting

**401 from a backend API:** decode the token and check that `iss` matches a configured issuer and that `aud` contains the realm's audience client. A missing `aud` means the audience mapper is missing from `overflow-web`.

**`unauthorized_client` on sign-in:** enable **Direct access grants** on `overflow-web`.

**NextAuth error on the login page:** check that `NEXTAUTH__KEYCLOAK_CLIENT_SECRET` exists in Infisical `/app/auth`. Webapp logs are tagged `[Auth]`.

**Refresh token expired:** the user must sign in again. Check that `offline_access` is requested and the offline session idle timeout is at least 30 days.

**Admin pages redirect or the API returns 403:** confirm the `admin` realm role exists and is assigned, that the user signed out and back in, and that the token contains `admin` under `realm_access.roles`. A client role does not work.
