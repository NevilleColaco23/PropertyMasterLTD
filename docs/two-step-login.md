# Two-step login

A user can protect their login with a second step: after the password, the API asks for a 6-digit code from an
authenticator app (TOTP). It is optional, and each user switches it on for themselves on the Profile page.

## Set up the secret (once)

The authenticator keys are encrypted with `TwoFactor:EncryptionKey`: 32 random bytes in base64. Make one in PowerShell:

```powershell
$b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
```

**Every API that uses the same database needs the same value**, so set it in both places:

- Locally, in `WebApi/`: `dotnet user-secrets set "TwoFactor:EncryptionKey" "<value>"`
- In Azure: the Terraform variable `two_factor_encryption_key` (in `terraform.tfvars`, or as
  `TF_VAR_two_factor_encryption_key`), which becomes the app setting `TwoFactor__EncryptionKey`. A setting added only in the
  Azure portal could be removed by the next `terraform apply`.

Keep a copy in a password manager, and never in the repository. If the value is lost or changed:

- The API still starts, and logs a warning. Nobody can switch two-step login on.
- Users who have it on can't use the codes of their app, but their recovery codes still work. The code step is never skipped.
- The first setup stores a check value in `TwoFactorKeyCheck`, so an API with another value notices it.

To start again with a new value, switch two-step login off for every user who has it on and delete the document in
`TwoFactorKeyCheck`. Then set the new value everywhere and restart the API.

## Logging in

1. `POST /api/v1/account/login` with the right password answers `{ "twoFactorRequired": true, "ticket": "..." }`: no access token and
   no refresh cookie.
2. `POST /api/v1/account/login/two-factor` with `{ "ticket", "code" }` signs in. The code is one of the app, or a recovery code.

The ticket lasts 5 minutes, belongs to one user and their security stamp, and works for one login. The second step checks
again that the account is not locked, deactivated or not activated.

`POST /account/oauth2/access_token` (at the root, not under `/api/v1`; used by Swagger) takes the code as the extra form field `code`. Without it the answer is
401 with `two_factor_required`. Swagger's own login box has no field for it.

Google sign-in and the demo guest don't use it. API tokens and sessions that are already open keep working.

## Rules

- A code is accepted from one time step (30 seconds) before or after the current one, and only once.
- Each try is counted before the code is checked, in the same count as wrong passwords. Five failures lock the account
  for 15 minutes. Only a finished login clears the count.
- The endpoints share the login rate limit per IP address.
- A password change or reset does not switch it off.

## Settings of the user

Under `/api/v1/account/two-factor`, for the signed-in user:

| Request | Needs | What it does |
| --- | --- | --- |
| `GET` | | On or off, whether it is available, and the number of recovery codes left |
| `POST setup` | password | Gives a new key, once. The browser draws the QR code itself |
| `POST enable` | first code | Switches it on and gives 10 recovery codes, once |
| `POST recovery-codes` | password, code | Gives new recovery codes. The old ones stop working |
| `POST disable` | password, code | Switches it off |

## When someone loses their phone

1. They log in with a recovery code.
2. Without one, a system admin switches it off in User Account Master (`DELETE UserAccounts/{id}/two-factor`). This ends the
   user's sessions, keeps their API tokens and is written to the activity log.
3. If no system admin can log in, use `scripts/mongo/queries/Turn-Off-Two-Step-Login.js`.

Have at least two system admins, so that one can help the other.

## Storage

The collection `TwoFactorLogins` has one document per user, with the encrypted key, the salted hashes of the recovery codes
and the last accepted time step. It is separate from `Users` on purpose: some code saves whole user documents, which would
remove fields it doesn't know and so switch two-step login off. Keys and codes are never logged.

An API version from before this feature does not know about two-step login and lets a user in with only the password. Don't
run one against the same database, and keep that in mind before a rollback.
