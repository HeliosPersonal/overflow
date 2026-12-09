# Password Reset and Notifications

Overflow sends its own password-reset emails rather than using Keycloak's. Outbound email goes through **NotificationService**, which renders templates and sends via Mailgun.

Related: [Keycloak](./KEYCLOAK_SETUP.md) · [Infisical](./INFISICAL_SETUP.md)

## Password Reset Flow

```
"Forgot password?"  →  POST /api/auth/forgot-password            (webapp route)
                         ├─ look up user via Keycloak Admin API
                         ├─ create reset token (15 min, in-memory Map)
                         ├─ POST {API_URL}/notifications/send         (X-Api-Key)
                         └─ always return the same success message (no account enumeration)

NotificationService      ─ SendNotification published to RabbitMQ
                         ─ SendNotificationHandler renders PasswordReset, sends via Mailgun

Email link               →  /reset-password?token=...&email=...    (webapp page)
                         →  POST /api/auth/reset-password          (verifies and consumes token,
                                                                    sets password via Keycloak Admin API)
                         →  redirect to /login
```

The reset token store is in-memory (`webapp/src/lib/resetTokens.ts`). Tokens do not survive a webapp restart, and each replica has its own store. Keep this in mind before scaling the webapp.

Keycloak's reset flow is not used because its default email text is generic, its form is Keycloak-themed, and customizing it requires a custom Keycloak theme.

## NotificationService

`POST /notifications/send` is an `[Authorize]` endpoint. It accepts either:

- `X-Api-Key` with the shared internal key (`NOTIFICATION__INTERNAL_API_KEY`) for server-to-server calls, or
- a Keycloak JWT (`Authorization: Bearer`) for user-authenticated calls.

The controller publishes a `SendNotification` message. `SendNotificationHandler` renders the template and calls the channel.

```csharp
// Overflow.Contracts
public record SendNotification(
    NotificationChannel Channel,               // Email | Telegram
    string Recipient,
    NotificationTemplate Template,             // PasswordReset | Welcome | VerifyEmail
    Dictionary<string, string> Parameters);
```

Enum values are sent as strings (`"Email"`, `"PasswordReset"`).

| Template | Parameters | Used by |
|---|---|---|
| `PasswordReset` | `resetUrl`, `appName` | `forgot-password` route |
| `Welcome` | `displayName`, `appName`, `loginUrl` | No caller yet |
| `VerifyEmail` | `verifyUrl`, `appName` | `signup` and `upgrade` routes |

`Telegram` is in the channel enum, but only `MailgunEmailChannel` is implemented.

### Key Files

| Path | Purpose |
|---|---|
| `Overflow.NotificationService/Controllers/NotificationsController.cs` | `POST /notifications/send` |
| `Overflow.NotificationService/Auth/` | API-key and JWT authentication |
| `Overflow.NotificationService/Channels/` | `INotificationChannel`, `MailgunEmailChannel` |
| `Overflow.NotificationService/Templates/` | `TemplateRenderer`, `Html/*.html` (PasswordReset, VerifyEmail, Welcome), `Text/` |
| `Overflow.NotificationService/MessageHandlers/SendNotificationHandler.cs` | Renders and dispatches |
| `Overflow.NotificationService/Options/MailgunOptions.cs` | Mailgun settings |
| `Overflow.Contracts/SendNotification.cs`, `NotificationChannel.cs`, `NotificationTemplate.cs` | Message contract and enums |
| `webapp/src/app/api/auth/forgot-password/route.ts`, `…/reset-password/route.ts` | Webapp side |

### Adding a Channel

1. Add the value to `NotificationChannel` in `Overflow.Contracts`.
2. Implement `INotificationChannel` in `Channels/`. The recipient is channel-specific (for Telegram, a chat ID).
3. Register it in `Program.cs`.

Callers then send `"Channel": "<name>"`.

### Adding a Template

1. Add the value to `NotificationTemplate` in `Overflow.Contracts`.
2. Add `Templates/Html/<Name>.html` (with `{{placeholder}}` tokens) and `Templates/Text/<Name>.txt`.
3. Add a subject line in `TemplateRenderer`.

`{{year}}` is always available. Other placeholders come from `Parameters`.

## Mailgun Configuration

`MailgunEmailChannel` uses the Mailgun HTTP API over HTTPS (port 443), not SMTP. Keycloak's own emails use SMTP (see [KEYCLOAK_SETUP.md](./KEYCLOAK_SETUP.md#realm-settings)).

| Setting | Default (`appsettings.json`) | Notes |
|---|---|---|
| `Mailgun:Domain` | `devoverflow.org` | Same verified domain in all environments |
| `Mailgun:FromEmail` | `noreply@devoverflow.org` | |
| `Mailgun:FromName` | `Overflow` | Staging overrides to `Overflow Staging` |
| `Mailgun:Region` | `EU` | `US` selects the US endpoint |
| `Mailgun:ApiKey` | empty | Per environment (below) |

| Environment | API key source |
|---|---|
| Development | `dotnet user-secrets` / `appsettings.Development.json` |
| Staging | Infisical `MAILGUN__API_KEY` in `/app/services` |
| Production | Infisical `MAILGUN__API_KEY` in `/app/services` |

Infisical keys for this flow: `MAILGUN__API_KEY` (Mailgun dashboard → Sending → Domain settings → API keys) and `NOTIFICATION__INTERNAL_API_KEY` (generate with `openssl rand -hex 32`; the same value goes to the webapp). See [INFISICAL_SETUP.md](./INFISICAL_SETUP.md#appservices).
