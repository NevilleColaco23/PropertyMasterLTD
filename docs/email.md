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

Processor behaviour:
- It runs when signalled, and every 30 seconds in case a signal was missed.
- A message is locked for 2 minutes while it is being sent, so two passes never send the same message.
- A failed send is retried with exponential backoff (30 s, 60 s, 120 s, ...). After 5 attempts the message is marked `Failed`.
- Without `Resend:ApiKey` it logs a warning and sends nothing; queued messages wait in the outbox.

There is no Service Bus or separate worker in the email path.

### Settings

| Setting | Purpose |
|---|---|
| `Resend:ApiKey` | Resend API key (secret: user secrets locally, app setting in Azure) |
| `Email:From` | Sender address |
| `FrontendSettings:BaseUrl` | Base of the activation link (the Angular app's URL) |

## Account activation

1. **Sign-up**: `POST /api/v1/account/SignUp` (anonymous). `UserService.SignUp` creates the user with ASP.NET Identity, makes a confirmation token with `UserManager.GenerateEmailConfirmationTokenAsync`, encodes it as URL-safe Base64 and queues an "Activate Your Account" email with the link
   `{FrontendSettings:BaseUrl}/activate?userId={id}&token={token}`.
2. **Activation page**: the Angular `activate` route (`ActivateAccountComponent`) reads `userId` and `token` from the link and calls `POST /api/v1/account/ConfirmEmail?userId=..&token=..`.
3. **Confirm**: `UserService.ConfirmEmail` decodes the token and calls `UserManager.ConfirmEmailAsync`. An already-confirmed account answers success ("already confirmed").
4. **Resend**: `POST /api/v1/account/ResendActivationEmail` with `{ "email": "..." }` (anonymous) issues a new token and queues a new email. Admins can also resend from User Accounts (`UserAccountsController.ResendActivation`).

Rules:
- Login needs a confirmed email (`SignIn.RequireConfirmedEmail = true` in `classfiles/Infrastructure/Identity/Startup.cs`).
- The token is Identity's own token. Identity's default lifetime is 1 day, which matches "expires in 24 hours" in the email.
- The `EmailConfirmationToken*` fields on `Users` documents come from an older design and are not used.

## Troubleshooting

| Symptom | Check |
|---|---|
| No email arrives | `EmailOutbox` collection: the message's `Status`, `Attempts` and `LastError`. API log: "Resend:ApiKey is not configured". |
| Message is `Failed` | The Resend response in the API log; the `Email:From` domain must be verified in Resend. |
| Activation link points to the wrong site | `FrontendSettings:BaseUrl` |
| "Invalid or expired token" | The link is older than a day, or was cut when copied. Request a new link (resend). |
