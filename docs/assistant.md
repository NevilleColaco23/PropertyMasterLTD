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
`AI:MaxOutputTokens` (default 1500, used as 256 to 4000) limits answer length. The provider is chosen in one place, `AssistantProviderFactory`.
Azure OpenAI's gpt-5 models reject `max_tokens` (HTTP 400, shown to the user as "not reachable"), so for AzureOpenAI the agent sends `max_completion_tokens` instead.
Those reasoning models also count their hidden reasoning against the limit: at 400 a booking-style question used all 400 on reasoning and returned an empty answer; 1500 worked, so 1500 is now the default everywhere (code, `appsettings.json`, Terraform).
The OpenAI connector's custom-endpoint constructor is flagged `SKEXP0010` (experimental) by Semantic Kernel although the package is stable; the warning is suppressed in that one file.

## Production (Azure App Service)
The Azure OpenAI resource `propmas-openai` (Sweden Central, `rg-propertymaster`) and its deployment `pm-assistant` (gpt-5-mini) were created by hand in the portal.
Terraform does **not** manage them (not imported, so an apply can never change or recreate them); it only passes their details to the API as App Settings (`terraform/main.tf`):

- `AI__Provider` = `AzureOpenAI`
- `AI__Endpoint` = `https://propmas-openai.openai.azure.com/` (variable `ai_endpoint`)
- `AI__DeploymentName` = `pm-assistant` (variable `ai_deployment_name`)
- `AI__MaxOutputTokens` = `1500` (variable `ai_max_output_tokens`)
- `AI__ApiKey` = the key (sensitive variable `ai_api_key`)

The settings are added only when `ai_api_key` is non-empty (without `AI__Provider` the API would fall back to Ollama on localhost).
Supply the key for one run, never in a file that is committed: `$env:TF_VAR_ai_api_key = "<key>"` (or a line in the gitignored `terraform.tfvars`).
Terraform state holds the key in plain text (`sensitive` only hides it in the plan output), and the state is local, so keep the backups outside the repo.
Rotate: regenerate the key in the portal, run `terraform apply` again with the new `TF_VAR_ai_api_key`; the API restarts once.
The assistant stays OFF in production until an admin turns it on in Admin Settings; the defaults are unchanged.
Check what is set: `az webapp config appsettings list -g rg-propertymaster -n <api app name> --query "[?starts_with(name,'AI__')].name"`.

## Tools (all through MediatR, as the signed-in user, inside their properties; the demo property for the demo guest)
`SearchProperties`, `CheckRoomAvailability` (new `GetRoomAvailabilityQuery`), `GetMyBookings`, `FindGuests`, `PrepareCreateBooking`,
`PrepareCancelBooking`, `ConfirmPendingAction`.
Changes are two steps: Prepare only stores a summary (`AssistantPendingActions`, 10 minutes, one per **conversation**). `ConfirmPendingAction` runs it only in a
LATER request that carries a plain "yes" or the Confirm button's `confirmActionId`; the model cannot confirm for the user. Access is checked again when it runs.

### Conversations (why the demo guest is safe to share)
The demo guest is ONE shared account, so a waiting action cannot be keyed by user id alone: one visitor's "yes" would confirm another's booking. Instead:
- The chat panel makes a random conversation id (`crypto.randomUUID()`) when it starts, keeps it in memory only (new on reload and on sign-out), and sends it as `conversationId` with every chat, and as `?conversationId=` on the Cancel call.
- The API requires it to be a GUID: a missing, malformed or all-zero one is **400** (`POST chat` counts no message; `DELETE pending/{id}` does nothing).
- Waiting actions are stored per `(userId, conversationId)`. A plain "yes", `confirmActionId` and `DELETE pending/{id}` only see actions of the SAME user AND conversation; anything else is "nothing waiting" (tool error / **404**). A new action replaces only that conversation's own.
- Action ids are random GUIDs (not guessable). The conversation id is not a secret or a login, it only keeps conversations apart; the user id still always comes from the token.
Creating a booking needs Guest Master access (to find or add the guest). New bookings are unconfirmed with payment pending.

## Not yet verified
Tool calling against a live model (Ollama / Gemini) has not been run: see the checklist in the pull request.

## Chat panel (Angular, `app/src/app/core/assistant/`)
`AssistantChatComponent` is mounted in the property landing shell. `AssistantService` (root) keeps the conversation in memory only: it survives page navigation, and is cleared on sign-out or reload.
- The button shows only while `GET Assistant/status` says `available`; status is re-checked on sign-in and after every message. A 403 hides it; a 429 keeps an open panel on screen to explain, with the input off.
- At most the last 12 messages are sent as history. Errors and "Cancelled." lines are never sent.
- A reply with `pendingActionId` is shown as a highlighted card. **Confirm** posts the chat with `confirmActionId`; **Cancel** calls `DELETE api/v1/Assistant/pending/{id}?conversationId=...` (own user and conversation only, costs no message) and shows "Cancelled."
- Replies are shown as plain text (paragraphs and simple lists, never HTML). Chat calls use the silent loader so the whole app does not freeze.
