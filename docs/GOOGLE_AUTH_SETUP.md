# Google Sign-In Setup

Google sign-in goes through Keycloak identity brokering. The webapp calls `signIn('keycloak', { kc_idp_hint: 'google' })`, Keycloak redirects to Google, and on return Keycloak issues its own JWT. Backend services need no changes.

Related: [Keycloak](./KEYCLOAK_SETUP.md) · [Infisical](./INFISICAL_SETUP.md) · [Infrastructure](./INFRASTRUCTURE.md) · [Quick start](./QUICKSTART.md)

## Flow

```
"Continue with Google"
  → Keycloak (kc_idp_hint=google, login screen skipped)
  → Google consent
  → https://keycloak.devoverflow.org/realms/{realm}/broker/google/endpoint
  → Keycloak first-broker-login flow (creates or links the user)
  → webapp callback with standard Keycloak JWT
```

## 1. Google Cloud Console

1. Create or select a project (for example `overflow-auth`).
2. **APIs & Services → OAuth consent screen**: External, app name `Overflow`, domain `devoverflow.org`, scopes `email`, `profile`, `openid`. Then **Publish App**. Testing mode limits sign-in to 100 allowlisted users.
3. **APIs & Services → Credentials → Create credentials → OAuth client ID**, type **Web application**. Add these authorized redirect URIs:

   | URI | Use |
   |---|---|
   | `https://keycloak.devoverflow.org/realms/overflow/broker/google/endpoint` | Production |
   | `https://keycloak.devoverflow.org/realms/overflow-staging/broker/google/endpoint` | Staging |
   | `http://localhost:6001/realms/overflow/broker/google/endpoint` | Local (Aspire) |

4. Copy the client ID and secret. You need them for Keycloak and Infisical.

The redirect URI must match exactly, with no trailing slash.

## 2. Keycloak Identity Provider

Repeat for each realm (`overflow`, `overflow-staging`, and the local `overflow` realm if you use Aspire). In **Identity providers → Add provider → Google**:

| Setting | Value |
|---|---|
| Alias | `google` (case-sensitive, the webapp depends on it) |
| Enabled, Trust email | ON |
| First login flow | `first broker login - google` |
| Default scopes | `openid email profile` |
| Client ID / secret | From Google Cloud Console |
| Sync mode | `import` |
| Store tokens | OFF |

After saving, confirm the redirect URI shown by Keycloak matches the table above.

Both staging and production realm JSON files already contain this IdP and flow. The local realm does not, so add it by hand.

## 3. First Login Flow

The realm JSON files include `first broker login - google`, a copy of the default flow with **Review Profile disabled**. Google always returns a verified email and name, so the Keycloak review screen is unnecessary. `UserProfileCreationMiddleware` in ProfileService handles missing names with a fallback chain.

To build it manually (**Authentication → Flows**), keep only these steps in order:

| Step | Requirement |
|---|---|
| Review Profile (`idp-review-profile`) | DISABLED |
| Create User If Unique (`idp-create-user-if-unique`) | ALTERNATIVE |
| Automatically Set Existing User (`idp-auto-link`) | ALTERNATIVE |

With `trustEmail` on and `idp-auto-link` configured, a Google sign-in whose email matches an existing password account links to that account automatically. Google only issues verified emails, so this is safe.

## 4. Claims

Google's claims map to user attributes through the default IdP mappers: `email` → `email`, `given_name` → `firstName`, `family_name` → `lastName`. Keycloak's JWT then carries `sub`, `email`, `name`, `given_name`, `family_name`, and `preferred_username`. For Google users, `preferred_username` is the email.

## 5. Infisical (reference only)

Store the Google client ID and secret in Infisical for backup. Neither is read at runtime; Keycloak holds the live config.

| Key | Folder | Environments |
|---|---|---|
| `GOOGLE__CLIENT_ID` | `/app/google` | staging, production |
| `GOOGLE__CLIENT_SECRET` | `/app/google` | staging, production |

## Local Development

- **Aspire:** add the Google IdP and `first broker login - google` flow to the local `overflow` realm at `http://localhost:6001/admin`, following steps 2 and 3. The local redirect URI is already in the Google console from step 1.
- **Local webapp against staging:** no extra setup if the staging realm already has the IdP.

## Verification

1. Open the webapp login page, click **Continue with Google**, and check that you reach Google's consent screen and return signed in.
2. In Keycloak (**Users**), confirm the user has the Google email and name and an `google` identity provider link.
3. Check the JWT claims: `iss` is `https://keycloak.devoverflow.org/realms/{realm}`, `aud` contains the realm's audience client, and `email`, `given_name`, `family_name` are present. Decode the access token at jwt.io or with `base64 -d`. Google-only users have no password, so do not use the password grant to test them.
4. Check that the profile exists: open `/api/profiles/me` in browser DevTools (Network tab) while signed in.

## Troubleshooting

- **Button goes to the Keycloak login page:** the `kc_idp_hint=google` parameter is missing, or the IdP alias is not exactly `google`.
- **Google shows "Invalid redirect_uri":** the redirect URI in Google Cloud Console does not exactly match Keycloak's broker endpoint.
- **"Account already exists" on first Google login:** check that `idp-auto-link` is ALTERNATIVE and `trustEmail` is ON.
- **Google shows an "unverified app" warning:** publish the consent screen (step 1). Production may also need Google verification.
- **User exists in Keycloak but no profile:** `UserProfileCreationMiddleware` creates the profile on the first authenticated API call. Check `kubectl logs -n apps-staging -l app=profile-svc | grep -i profile`.
