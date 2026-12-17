# AI booking assistant (backend)

`POST api/v1/Assistant/chat` and `GET api/v1/Assistant/status` (JWT required). The Angular chat panel is a later step.

## Who can use it (off for everyone by default)
Decided in the API on every message by `AssistantAccessPolicy`, exposed as the Microsoft.FeatureManagement feature `Assistant`
(custom filter `AssistantAccess`, declared in `appsettings.json`).

- Admin Settings: **AI assistant** (master), **AI assistant for demo guest login**, **Demo guest messages per day** (default 5, ONE total for all visitors),
  **Messages per day for each user** (default 20).
- User Account Master, per user: enabled flag, optional last day of access, optional own daily limit (empty = the default above).
  Stored in the `AssistantAccess` collection (not on the Identity user, which would drop unknown fields).
- Counters live in MongoDB (`AssistantUsage`, one document per subject and UTC day, incremented atomically), so they survive restarts and
  are shared by every instance. The demo guest has one counter, `guest`.
- Responses: 403 off / not enabled / expired, 429 over today's limit, 503 provider busy or unreachable (not counted), all with a friendly `reply`.
  `status` returns `{ available, reason, remainingToday }`.

## Provider (config section `AI`)
| Provider | Connector | Needs |
|---|---|---|
| Ollama (default) | stable `Connectors.OpenAI`, endpoint `http://localhost:11434/v1` | a local model with tool calling: `ollama pull qwen2.5:7b` (alternative `llama3.1:8b`) |
| Gemini | stable `Connectors.OpenAI`, endpoint `https://generativelanguage.googleapis.com/v1beta/openai/` | `AI:ApiKey` (Google AI free tier), `AI:Model` (default `gemini-2.5-flash`) |
| AzureOpenAI | stable `Connectors.AzureOpenAI` | `AI:Endpoint`, `AI:DeploymentName`, `AI:ApiKey` |

The key is never in `appsettings.json`: locally `dotnet user-secrets set "AI:ApiKey" "<key>" --project WebApi`; in Azure the App Setting / Key Vault secret `AI__ApiKey`.
`AI:MaxOutputTokens` (default 400) limits answer length. The provider is chosen in one place, `AssistantProviderFactory`.
The OpenAI connector's custom-endpoint constructor is flagged `SKEXP0010` (experimental) by Semantic Kernel although the package is stable; the warning is suppressed in that one file.

## Tools (all through MediatR, as the signed-in user, inside their properties; the demo property for the demo guest)
`SearchProperties`, `CheckRoomAvailability` (new `GetRoomAvailabilityQuery`), `GetMyBookings`, `FindGuests`, `PrepareCreateBooking`,
`PrepareCancelBooking`, `ConfirmPendingAction`.
Changes are two steps: Prepare only stores a summary (`AssistantPendingActions`, 10 minutes, one per user). `ConfirmPendingAction` runs it only in a
LATER request that carries a plain "yes" or the Confirm button's `confirmActionId`; the model cannot confirm for the user. Access is checked again when it runs.
Creating a booking needs Guest Master access (to find or add the guest). New bookings are unconfirmed with payment pending.

## Not yet verified
Tool calling against a live model (Ollama / Gemini) has not been run: see the checklist in the pull request.
