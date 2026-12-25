# Email and account activation

How the API sends email, and how a new account is activated.

## Sending email

```
code that needs an email
   └─ IEmailQueueService.QueueEmailAsync(to, subject, html, type)
        └─ inserts an EmailOutboxMessage into the MongoDB "EmailOutbox" collection
           (id from the "EmailOutbox" counter in KeyCounter) and signals the processor
EmailOutboxProcessor (background service inside the API)
   └─ picks up queued messages, sends each through ResendHttpEmailSender
        └─ POST https://api.resend.com/emails
```

| Piece | File |
|---|---|
| Queue (writes the outbox row) | `classfiles/Infrastructure/Services/EmailQueueService.cs` |
| Wake-up signal | `classfiles/Infrastructure/Services/EmailOutboxSignal.cs` |
| Processor | `WebApi/Email/EmailOutboxProcessor.cs` |
| Sender | `WebApi/Email/ResendHttpEmailSender.cs` |
| Booking confirmation template | `WebApi/Email/BookingConfirmationEmail.cs` |
| "You already have an account" template | `classfiles/Infrastructure/Authentication/Core/Services/AccountExistsEmail.cs` |
| Activation template (sign-up and resend) | `classfiles/Infrastructure/Authentication/Core/Services/ActivationEmail.cs` |
| Retry decision | `WebApi/Email/OutboxRetryPolicy.cs` |
| Per-IP limit on sign-up / resend | `WebApi/API/AccountEmailRateLimit.cs` |

Processor behaviour:
- It runs when signalled, and every 30 seconds in case a signal was missed.
- A message is locked for 2 minutes while it is being sent, so two passes never send the same message.
- Sends are spaced 600 ms apart to stay under Resend's default rate limit (about 2 requests a second).
- Every request carries an `Idempotency-Key` (`emailoutbox-{id}-{createdAt ticks}`), the same on every attempt at a message. If an attempt reached Resend but its answer was lost (timeout, crash before the status was saved), Resend does not send the email a second time. Resend keeps keys for 24 hours.
- What happens after a failed send depends on the failure:
  - **Network error, timeout, 5xx, 408**: retried with exponential backoff (30 s, 60 s, 120 s, 240 s). After 5 attempts the message is marked `Failed`.
  - **429 (rate limited, including the daily quota)**: retried after Resend's `Retry-After` (default 60 s, at most 1 hour). The attempt is not counted, and the current batch stops.
  - **Other 4xx** (invalid address, unverified sender domain, bad API key, ...): marked `Failed` straight away, because retrying can't help. `LastError` holds Resend's answer.
- A message whose 5th (last) attempt never finished, because the API stopped mid-send, is marked `Failed` once its lock expires instead of staying `Processing` for ever.
- Without `Resend:ApiKey` it logs a warning and sends nothing; queued messages wait in the outbox.
- Without `Email:From`, or with it set to `onboarding@resend.dev`: in Development it logs a warning and sends from `onboarding@resend.dev` (Resend's test sender, which only delivers to the Resend account owner's own address). Anywhere else it logs an error and sends nothing until `Email:From` is set to an address on a domain verified in Resend; queued messages wait in the outbox. (Terraform's `email_from` default is the test sender, so set `email_from` in `terraform.tfvars`.)
- On its first pass it creates the `EmailOutbox` indexes: `{status, nextRunAtUtc}` (picking up due messages), `{to, type, createdAtUtc}` (the per-address limit) and a TTL index on `sentAtUtc` that deletes **sent** messages after 7 days, because their bodies hold activation links and guest details. `Failed` messages are kept for troubleshooting; delete them by hand once dealt with.
- User-entered text in the activation email (the username) is HTML-encoded.

Abuse limits (sign-up, resend and forgot password need no login):
- **Per IP**: `SignUp`, `ResendActivationEmail` and `ForgotPassword` share a limit of 10 requests an hour per client IP; past that they answer 429. On Azure App Service (Linux) the client IP is the last `X-Forwarded-For` entry, which Azure adds.
- **Per address**: at most 3 activation emails (sign-up included) go to one address per hour, counted from the `EmailOutbox` rows. Admins resending from User Accounts see the reason when this refuses.
- The anonymous `ResendActivationEmail` always answers with the same neutral message, whether or not the address has an account, is already confirmed or was limited, so it can't be used to find out who is registered. The real outcome is in the API log.
- `SignUp` with an address that already has an account answers exactly like a new sign-up (200, same fields; the property codes are looked up but nothing is added), so it can't be used to find out who is registered either. It also hashes the password, so the response time matches. Instead, the owner gets an email: a fresh activation link if the account was never activated (the resend path, with its limit), otherwise "You already have a Property Master account" (`AccountExistsEmail`, row type `account-exists`, at most 3 an hour per address). The API log has a "Sign-up with already-registered email" line.

There is no Service Bus or separate worker in the email path.

### Settings

| Setting | Purpose |
|---|---|
| `Resend:ApiKey` | Resend API key (secret: user secrets locally, app setting in Azure) |
| `Email:From` | Sender address, on a domain verified in Resend. Outside Development, missing or `onboarding@resend.dev` means nothing is sent |
| `FrontendSettings:BaseUrl` | Base of the activation link (the Angular app's URL) |

## Password reset

1. **Ask**: the login page's "Forgot password?" opens `/forgot-password`, which calls `POST /api/v1/account/ForgotPassword` with `{ "email": "..." }` (anonymous). The answer is always the same, so it can't be used to find out who is registered; the real outcome is in the API log. The address is looked up after the answer is sent (`WebApi/Email/PasswordResetRequests.cs`, in memory), so the response time doesn't tell either. `PasswordResetService` queues an email (`PasswordResetEmail`, row type `password-reset`, at most 3 an hour per address) with the link
   `{FrontendSettings:BaseUrl}/reset-password?userId={id}&token={token}`.
2. **Choose**: `/reset-password` (`ResetPasswordComponent`) calls `POST /api/v1/account/ResetPassword` with `{ "userId", "token", "newPassword" }` (anonymous, same per-IP limit as login). The page takes the link out of the address bar as soon as it has read it.

Rules:
- The token is Identity's own, from a separate provider that makes it live 1 hour (`PasswordResetTokens`). It works once: a reset changes the security stamp it is tied to.
- A reset also clears a lock after wrong passwords, ends the user's sessions (an access token already issued lasts at most 15 minutes more) and revokes their API tokens.
- The demo guest, deactivated logins and accounts that were never activated can't be reset, and a reset never activates a login. No email is sent for them.
- An account without a password can set its first one this way. A Google sign-in alone makes no account in `Users`, so it must have signed up with that address too.

Changing the password while signed in: **Profile > Change password** calls `POST /api/v1/account/ChangePassword` with `{ "currentPassword", "newPassword" }`. The current password is checked like a sign-in (a wrong one counts towards the lock-out, and the login's per-IP limit applies). Afterwards the user's sessions and API tokens end, as after a reset. Not for the demo guest or an external sign-in.

## Account activation

1. **Sign-up**: `POST /api/v1/account/SignUp` (anonymous). `UserService.SignUp` creates the user with ASP.NET Identity, makes a confirmation token with `UserManager.GenerateEmailConfirmationTokenAsync`, encodes it as URL-safe Base64 and queues an "Activate Your Account" email with the link
   `{FrontendSettings:BaseUrl}/activate?userId={id}&token={token}`.
2. **Activation page**: the Angular `activate` route (`ActivateAccountComponent`) reads `userId` and `token` from the link and calls `POST /api/v1/account/ConfirmEmail?userId=..&token=..`.
3. **Confirm**: `UserService.ConfirmEmail` decodes the token and calls `UserManager.ConfirmEmailAsync`. An already-confirmed account answers success ("already confirmed") when the link is valid. An unknown user and any link that doesn't work get the same message. The login's per-IP limit applies.
4. **Resend**: `POST /api/v1/account/ResendActivationEmail` with `{ "email": "..." }` (anonymous) issues a new token and queues a new email. Admins can also resend from User Accounts (`UserAccountsController.ResendActivation`).

Property codes at sign-up:
- A valid code adds the property to the new user's `PropertyAccessList` with `IsActive = false`. It gives no access until a system admin switches it on in User Account Master.
- At most 5 different codes per sign-up; more answers 400.

Rules:
- Login needs a confirmed email (`SignIn.RequireConfirmedEmail = true` in `classfiles/Infrastructure/Identity/Startup.cs`).
- The token is Identity's own token. Identity's default lifetime is 1 day, which matches "expires in 24 hours" in the email.
- The `EmailConfirmationToken*` fields on `Users` documents come from an older design and are not used.

## Troubleshooting

| Symptom | Check |
|---|---|
| No email arrives | `EmailOutbox` collection: the message's `Status`, `Attempts` and `LastError`. API log: "Resend:ApiKey is not configured" or "Email:From is missing or is Resend's test sender". |
| Message is `Failed` | `LastError` / the Resend response in the API log; the `Email:From` domain must be verified in Resend. A 4xx fails at once: fix the cause, then set `status` back to `1` (Queued), `attempts` to `0` and `nextRunAtUtc` to now to resend. |
| Resend says "No account found" / nothing arrives after "a new link is on its way" | Expected: the anonymous endpoint never says why. Check the API log for "Resend activation" lines (not found, already confirmed or refused by the per-address limit). |
| "I signed up but got a 'You already have an account' email" | Expected: the address already had an activated account. Sign in with it; no new account was made. |
| Login answers 429 | The per-IP limit on the sign-in endpoints (30 per 15 minutes, `LoginRateLimit` settings). `Retry-After` says when to try again. |
| Sign-up / resend answers 429 | The per-IP limit (10 an hour). It resets on its own. |
| Activation link points to the wrong site | `FrontendSettings:BaseUrl` |
| "Invalid or expired token" | The link is older than a day, or was cut when copied. Request a new link (resend). |
