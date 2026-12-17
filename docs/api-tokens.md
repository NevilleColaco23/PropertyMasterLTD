# Read-only API tokens

Sign-in tokens last 15 minutes (`Jwt:AccessTokenMinutes`) and the browser refreshes them with a cookie. A tool that
cannot do that, such as an MCP server running on someone's desktop, needs something that lasts longer without being
a full sign-in. A **read-only API token** is that: a JWT that can only make `GET` requests, has its own expiry, is
listed in the API and can be revoked at any time.

## Endpoints

All under `api/v1/account/api-tokens`, and all need a normal sign-in (not an API token).

| Request | What it does |
| --- | --- |
| `POST` body `{ "name": "Claude Desktop", "expiresInDays": 30 }` | Creates a token for the signed-in user. `name` is required (up to 60 characters). `expiresInDays` is 1 to 90, default 30. The response has `accessToken`: **it is shown once, is not stored, and cannot be shown again.** The response is sent with `Cache-Control: no-store`. |
| `GET` | Lists the user's own tokens: id, name, created, expires, revoked, active. Never the token values. |
| `DELETE {id}` | Revokes one of the user's own tokens (`id` from the list). It stops working on its next request. `404` if there is no active token with that id. |

A user can have 10 active tokens at a time. The longest lifetime is `Jwt:ApiTokenMaxDays` (default 90, at most 365).

## What a token can do

- The token is a JWT signed with the same key, issuer and audience as a sign-in token, plus `token_use = api_read`
  and a `jti`. It has the same user identity, so it sees exactly what that user sees (the same property access).
- `ReadOnlyApiTokenMiddleware` runs right after authentication and answers **403** to any method other than `GET`,
  `HEAD` or `OPTIONS` made with an API token. It sits in front of every endpoint, including future ones.
- On every request the `OnTokenValidated` handler checks the token's `jti` against the `ApiTokens` collection: it
  must exist, belong to that user, not be revoked and not be expired. A valid signature alone is not enough, which is
  why revoking works immediately.
- Deactivating the user in User Account Master ends their API tokens too (the existing deactivation check runs for
  every token).
- Not allowed to manage tokens: an API token itself, the shared guest demo login and external (Google) sign-ins.

## Storage and audit

- `ApiTokens` collection: user id, name, `jti`, created, expires, revoked, creator IP. No token value, no hash.
  MongoDB removes a record once it has expired (TTL index on `expiresAt`).
- Creating and revoking a token is written to the activity log with the token's name or id, never the token.

## Limits to know about

- Changing a password does not revoke API tokens (it ends refresh-token sessions). Revoke tokens from the list, or
  deactivate the account.
- A `GET` endpoint that changes data would be reachable with an API token. None is known; keep reads read-only.
- The token is a bearer credential: anyone who has it can read what the user can read until it expires or is revoked.
  Use a low-privilege user for tools, and a short lifetime.

## Try it

```text
POST /api/v1/account/login                  -> accessToken (15 minutes)
POST /api/v1/account/api-tokens             Authorization: Bearer <accessToken>, body {"name":"demo"}
GET  /api/v1/property/accessible            Authorization: Bearer <api token>      -> 200
POST /api/v1/property                       Authorization: Bearer <api token>      -> 403 "This API token is read-only."
DELETE /api/v1/account/api-tokens/{id}      Authorization: Bearer <accessToken>    -> 204
GET  /api/v1/property/accessible            Authorization: Bearer <api token>      -> 401
```
