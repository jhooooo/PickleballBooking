# Pickleball Booking

A Version 1 booking website for one Singapore venue. Players can view court availability and prices, register or sign in, book courts for up to three hours, view their bookings, and cancel eligible bookings.

## How I built this

I started with the concept, writing and refining the requirements before building the app. I directed a coding agent through implementation and tested the app in a loop against those requirements. When testing uncovered bugs, I turned them into lessons in [.github/copilot-instructions.md](./.github/copilot-instructions.md) and regression tests where practical—for example, tests verify half-open availability-search hours and that registration shows password-rule errors without revealing duplicate-account status.

## Version 1 rules

- Three courts, open daily from 07:00 to 23:00 Singapore time. Slots start on the hour; the last slot is 22:00–23:00.
- A booking covers one or more courts for one or more back-to-back hours, with the same hours on each court. By default the limits are two courts and three hours (see [Booking limits](#booking-limits)). Courts and hours are chosen when booking; to change them, cancel the booking and book again.
- Booking dates are limited to today through 14 days ahead. A slot that has started cannot be booked.
- Each player may have at most two upcoming bookings.
- Prices are per court per hour: SGD 50 normally and SGD 60 from Friday 16:00 onward and all day Saturday and Sunday.
- Cancellation is allowed up to and including 25 hours before the first hour starts and releases the whole booking.
- Players can see and manage only their own bookings. The database prevents overlapping active bookings for a court.
- Players pay at the venue; online payments are not part of Version 1.

## Booking limits

| Setting | Default | Allowed |
|---|---|---|
| `BookingRules:MaxCourts` (courts per booking) | 2 | 1–3 |
| `BookingRules:MaxHours` (back-to-back hours per booking) | 3 | 1–16 |

The defaults are in `PickleballBooking.Web/appsettings.json`. To change them in production without redeploying, open the web app in Azure Portal, go to **Settings > Environment variables**, add `BookingRules__MaxCourts` or `BookingRules__MaxHours` (two underscores), and select **Apply**. Azure restarts the app; players with the page already open need to refresh it. A value outside the allowed range stops the app from starting, so check the site after changing it. Existing bookings are not changed when a limit is lowered.

## Technology

- .NET 10, ASP.NET Core and Identity
- React and TypeScript with Vite
- SQL Server and Entity Framework Core
- xUnit
- GitHub Actions CI on pushes and pull requests

## Secret hygiene

- Keep credentials out of tracked files, pull requests, issues and logs. Use .NET user-secrets for local development and the existing GitHub Actions secrets or Azure App Service settings where needed. Use only disposable credentials for test databases.
- The `.gitignore` excludes common local environment files and private certificate formats. Ignore rules do not protect files that are already tracked and do not cover every secret; check changes before committing.
- For this public repository, enable GitHub's free [secret scanning](https://docs.github.com/en/code-security/how-tos/secure-your-secrets/detect-secret-leaks/enable-secret-scanning) and [push protection](https://docs.github.com/en/code-security/how-tos/secure-your-secrets/prevent-future-leaks/enable-push-protection). In **Settings > Security and quality > Advanced Security**, enable both, then privately review alerts under **Security and quality**. Push protection covers supported patterns, not every possible credential.
- If an alert might be real, revoke or rotate the credential with its provider promptly and replace it in the appropriate secret store. Check its use and impact without copying its value into an issue, pull request or log. A token-shaped value in a sanitizer test has not been verified; inspect it privately and rotate it if real.
- Removing a value from a new commit does not remove it from published history. Do not rewrite history without explicit approval; rotation is still required if a real credential was exposed.

## Code scanning

The CodeQL workflow scans C# and JavaScript/TypeScript on pull requests, pushes to `main`, and Mondays at 02:25 UTC. Review results in the pull request checks and under **Security and quality > Code scanning**. If CodeQL default setup is already enabled, switch it to advanced setup before using this workflow. GitHub may delay scheduled runs and disables them in public repositories after 60 days without repository activity; re-enable the workflow in Actions if needed.

CodeQL and standard GitHub-hosted runners are free for public repositories. Actions cache and artifact storage have separate quotas; private repositories, larger runners or increased cache limits may incur charges.

## Prerequisites

- .NET 10 SDK
- SQL Server accessible from the application
- `dotnet-ef` 10.0.1 CLI tool to apply EF Core migrations
- Node.js, at the exact version in `PickleballBooking.Web/ClientApp/.nvmrc` (needed to build the React front end)

Install the EF CLI tool if it is not already available:

```powershell
dotnet tool install --global dotnet-ef --version 10.0.1
```

## Configure the database

Set the `ConnectionStrings:Booking` connection string using .NET user-secrets so credentials do not go into source control. From the repository root, for a local SQL Server using Windows authentication:

```powershell
dotnet user-secrets set "ConnectionStrings:Booking" "Server=localhost;Database=PickleballBooking;Trusted_Connection=True;TrustServerCertificate=True;" --project .\PickleballBooking.Web
```

Apply the database migrations:

```powershell
dotnet ef database update --project .\PickleballBooking.Web --startup-project .\PickleballBooking.Web
```

The ownership migration requires every existing booking to have a valid owner. If migrating a database that already contains bookings, assign owners before applying that migration; it intentionally fails rather than leave bookings without an owner.

The multi-court migration groups existing active bookings for the same user and start time under the lowest existing booking ID. It stops if more than two such court reservations exist. Cancelled booking history is preserved.

SQL Server transient failures are retried up to 10 times with delays capped at 30 seconds, including during MCP OAuth client provisioning. This retry window accommodates a database taking about a minute to resume; startup still fails in production if it remains unavailable or its required migration is missing.

Without a configured connection string, the website can start, but account and live availability features are unavailable.

## Natural-language availability search

The optional search box interprets natural-language date and time requests with Microsoft Agent Framework and Gemini. It only interprets the request; the existing availability service validates the date and returns free slots. Morning, afternoon, evening, and night searches use the ranges documented in [requirements.md](./requirements.md); an exact time selects one hour, while a date without a time shows all free slots for that day. Search displays the interpreted range and does not create a booking. A player must still choose a slot and confirm the booking.

Set a Gemini API key locally with user-secrets; do not put it in source control or GitHub Actions:

```powershell
dotnet user-secrets set "Gemini:ApiKey" "<your-Gemini-API-key>" --project .\PickleballBooking.Web
```

For a deployed app, configure `Gemini__ApiKey` as a secret environment variable; local user-secrets do not configure the deployed app.

The default model is `gemini-3.1-flash-lite`. To choose another Gemini model:

```powershell
dotnet user-secrets set "Gemini:Model" "<model-name>" --project .\PickleballBooking.Web
```

AI availability searches are limited to 10 requests per minute. By default the limit is shared across all visitors; set `AiSearch:SharedAcrossVisitors` to `false` to apply it per visitor IP address instead. Further requests receive HTTP 429 with a friendly message to wait a minute or use the date search.

Without a Gemini key, regular date-based availability remains available and natural-language search is disabled.

## Azure deployment

The Azure workflow runs only after the `CI` workflow succeeds for a push to `main`, and it deploys the exact commit CI tested. There is no manual trigger; to redeploy, re-run the `CI` run for that commit.

The build job publishes a `migration-script` artifact before the deploy job waits for approval in the GitHub `production` environment. In **Actions**, open the corresponding **Build and deploy PickleballBooking to Azure** run and download `migration-script` from its artifacts. Review `migrate.sql`, take a database backup and verify it is restorable before approving the pending deployment. Approval releases the deploy job: it downloads the same run's artifacts, wakes the database, applies the reviewed script, then deploys the published app. Reject the deployment if the script or backup is not ready.

The `production` environment must have its required reviewer protection configured and applicable to this repository; naming the environment alone does not require approval. Verify its deployment branch policy and that the reviewer can approve the run. Environment protection availability and free-tier limits depend on repository visibility and GitHub plan.

## JSON endpoints

The React front end uses these endpoints, which call the existing services: `GET /api/session` (sign-in state and anti-forgery token), `GET /api/availability?date=`, `POST /api/availability/search`, `GET /api/bookings`, `POST /api/bookings` and `POST /api/bookings/{id}/cancel`. Every POST must send the token from `/api/session` in the `X-CSRF-TOKEN` header. Unauthenticated calls get 401 JSON instead of a redirect, the AI search keeps its 429 limit with a JSON message, and unhandled errors return a JSON 500.

Booking requests accept either the existing `courtNumber` or a `courtNumbers` array of distinct courts, plus an optional `durationHours` (default one), both within the [booking limits](#booking-limits). Booking responses include `courtNumbers`, `durationHours`, the total `priceSgd`, and the first court as `courtNumber` for existing clients. Cancelling by the booking ID cancels the entire group.

## MCP tools and OAuth

When `ConnectionStrings:Booking` is configured, the app exposes two stateless Streamable HTTP MCP endpoints:

- `/mcp` is anonymous and exposes only `get_free_slots`. Pass a date in `yyyy-MM-dd` format to receive the same free-slot information as `GET /api/availability`; the result never identifies who booked a slot.
- `/mcp/account` exposes only `get_my_bookings` and requires a bearer token. Website cookies do not authorize it. VS Code uses OAuth authorization code with PKCE and a pre-registered public client; the authorization server is backed by existing ASP.NET Core Identity accounts. The tool takes no user selector and returns only the token owner's bookings.

The API scope is `bookings.read`. `offline_access` only enables a refresh token; refresh tokens expire 30 days from initial sign-in even when rotated. The consent screen explains the duration and users can revoke VS Code access from **Connected apps** in their account. `/mcp/account` is limited to 60 requests per minute per user. `/mcp` is limited to 60 requests per minute across all callers. Protected-resource metadata is served at `/.well-known/oauth-protected-resource/mcp/account`.

In Development, the issuer and resource URLs default to `https://localhost:7083/` and `https://localhost:7083/mcp/account`; set `McpOAuth:Issuer` and `McpOAuth:Resource` if your local HTTPS URL differs. Production must configure canonical public HTTPS URLs, without trailing path variations:

```text
McpOAuth__Issuer=https://<your-app-host>/
McpOAuth__Resource=https://<your-app-host>/mcp/account
```

For local OAuth testing, start the `https` launch profile so that the issuer matches the app at `https://localhost:7083/`:

```powershell
dotnet run --project .\PickleballBooking.Web --launch-profile https
```

### Production certificates

Production startup settings from `Program.cs`:

| Setting | Required when | Format / startup effect |
|---|---|---|
| `ConnectionStrings:Booking` | Booking, MCP and OAuth features are needed | SQL Server connection string, for example `Server=<host>,1433;Database=PickleballBooking;User Id=<user>;Password=<password>;Encrypt=True;TrustServerCertificate=False`. If blank, the database-backed booking and MCP services are not registered. |
| `McpOAuth:Issuer` | `ConnectionStrings:Booking` is configured in Production | Absolute canonical HTTPS URL ending in `/`, for example `https://<host>/`. Missing or non-HTTPS values stop startup. |
| `McpOAuth:Resource` | `ConnectionStrings:Booking` is configured in Production | Absolute canonical HTTPS URL ending exactly in `/mcp/account`, for example `https://<host>/mcp/account`. Missing or non-HTTPS values stop startup. |
| `McpOAuth:SigningCertificateThumbprints` | `ConnectionStrings:Booking` is configured in Production | Unique uppercase 40-character hex thumbprints, comma- or semicolon-separated. Missing or malformed values stop startup. |
| `McpOAuth:EncryptionCertificateThumbprints` | `ConnectionStrings:Booking` is configured in Production | Unique uppercase 40-character hex thumbprints, comma- or semicolon-separated. Must be separate from signing thumbprints. |
| `McpOAuth:Certificates:<THUMBPRINT>` | Each configured signing or encryption thumbprint | Base64-encoded passwordless PFX for that exact uppercase thumbprint. Missing, invalid Base64 or invalid PFX/private-key data stops startup. |
| `BookingRules:MaxCourts` | Any environment | Integer from 1 through 3; defaults to 2. Invalid values stop startup. |
| `BookingRules:MaxHours` | Any environment | Integer from 1 through 16; defaults to 3. Invalid values stop startup. |
| `AiSearch:SharedAcrossVisitors` | Any environment | Boolean, defaults to `true`; controls whether availability-search rate limiting is shared. |
| `Gemini:ApiKey` | Optional natural-language availability search | Secret API key. Missing it only disables natural-language search; it does not stop startup. |
| `Gemini:Model` | Optional natural-language availability search | Model name. Defaults to `gemini-3.1-flash-lite`. |

The hosted MCP OAuth client seeder also requires the booking database to be reachable and the `AddMcpOAuth` migration to be applied in Production. Database access and migration failures stop startup when the booking connection is configured.

Create two separate RSA certificates, one for signing and one for encryption. A certificate must be valid for the deployment period and include its private key. The app loads passwordless PFX values directly from configuration and works on App Service F1 or higher, including Linux and Windows, without `WEBSITE_LOAD_CERTIFICATES` or `/var/ssl/private` mounting.

From a PowerShell session, run:

```powershell
.\scripts\Create-McpOAuthCertificates.ps1 `
  -Issuer "https://<your-app-host>/" `
  -Resource "https://<your-app-host>/mcp/account"
```

The script creates separate RSA certificates and sets `McpOAuth__*` environment variables for the current process session only. It keeps PFX bytes and private keys in memory and does not write them to the repository or to disk. Copy the Base64 PFX values from the environment variables into App Service application settings. These settings can be changed for rotation without uploading certificates or using `WEBSITE_LOAD_CERTIFICATES`.

Do not put PFX Base64 values, passwords or private keys in source code, `appsettings*.json`, GitHub workflows or commits.

Every production MCP OAuth setting:

| Setting | Format |
|---|---|
| `McpOAuth:Issuer` | Absolute canonical HTTPS URL ending in `/`, for example `https://<host>/` |
| `McpOAuth:Resource` | Absolute canonical HTTPS URL ending in `/mcp/account`, for example `https://<host>/mcp/account` |
| `McpOAuth:SigningCertificateThumbprints` | One or more unique uppercase 40-character SHA-1 thumbprints, comma- or semicolon-separated |
| `McpOAuth:EncryptionCertificateThumbprints` | One or more unique uppercase 40-character SHA-1 thumbprints, comma- or semicolon-separated; must not overlap signing thumbprints |
| `McpOAuth:Certificates:<THUMBPRINT>` | A Base64-encoded passwordless PFX containing the matching RSA private key; use an uppercase thumbprint in the key name |

Environment-variable equivalents use double underscores, for example `McpOAuth__Certificates__ABCDEF...`.

For rotation, deploy with both old and new Base64 PFX values and thumbprints in the corresponding settings, retaining the same separate signing/encryption roles. OpenIddict publishes and accepts the overlapping certificates so existing tokens remain verifiable. After the longest outstanding token lifetime has elapsed and the deployment is confirmed, remove the old thumbprints and PFX values. Keep certificates and their backups in a controlled location outside the repository.

In Azure App Service, enable **HTTPS Only**. In Production the app forces `Request.Scheme` to HTTPS before authentication and does not trust forwarded headers. This relies on the App Service ingress enforcing external HTTPS; traffic that bypasses that boundary is outside this deployment design.

### Production database migration

The deployment workflow generates an idempotent script for all migrations and applies it in the approved deploy job before deploying application code, as described in [Azure deployment](#azure-deployment). Never apply migrations automatically on app startup. Review the script and verify a restorable backup before approval. For additive schema changes, rollback application code by redeploying the previous version and leave the new tables in place. Restore the database only if verified data/schema corruption requires it; account for and preserve writes made after the backup point.

When the multi-court migration is pending, review its SQL in the generated artifact and verify the backup before approval. Stop booking writes before applying it and keep them stopped until the new application is deployed: older application versions do not understand grouped bookings. The migration retains the lowest ID for existing active same-time reservations. Do not roll back to the older app or drop the grouping column without a reviewed reconciliation plan; older code would treat grouped courts as separate bookings and could cancel only one court. The migration's down operation refuses to drop the column while grouped rows exist.

## Run the local bug-fix agent

The local agent takes a text file with a title and body, reads `requirements.md` and `.github/copilot-instructions.md`, and uses only the repository file tools. It has no shell, git, or network tools. Writes remain limited by the existing file-tool protections. Inside `PickleballBooking.Web/ClientApp` it may write only `src/**` files ending in `.ts`, `.tsx`, `.css` or `.js`; `eslint.config.js`, `package.json`, lock files and all other build config there are refused. `node_modules` cannot be listed, read, searched or written.

Save an issue text file outside the repository, for example as `$env:TEMP\pickleball-booking-issue.txt`:

```text
Title: Correct the reported booking issue

Body:
Describe the observed bug and the expected behavior.
```

Set `GEMINI_API_KEY` in your local environment without adding it to source control, then run from the repository root:

```powershell
dotnet run --project .\tools\BugFixAgent -- "$env:TEMP\pickleball-booking-issue.txt"
```

The default model is `gemini-3.1-flash-lite`; set `GEMINI_MODEL` to override it. Each run stops after 20 model requests or 15 minutes, whichever comes first. Gemini rate limits stop the run without retrying. Tool calls print only the tool name and path; the final output includes Cause, Fixed, Not fixed, and the changed-file list recorded by the file tools. Add `--summary-file <json-file>` after the issue file to also write the summary as JSON.

## Manual Copilot backup

When Gemini is unavailable, open this repository in VS Code, start a new Copilot chat, select **backup-bug-fixer** in the agent picker, and choose an available non-Gemini model. Describe the bug or paste the issue. The agent investigates and proposes a plan; approve it before it changes files. Review its changes and test results, then commit or push them yourself.

This is a manual alternative, not automatic failover for the GitHub workflow. Its limits in [`.github/agents/bug-fixer.agent.md`](.github/agents/bug-fixer.agent.md) are instructions to Copilot, not the enforced file-tool and patch-validator protections of the Gemini agent. Review tool actions and the diff.

## Bug-fix agent workflow

[`.github/workflows/bugfix-agent.yml`](.github/workflows/bugfix-agent.yml) runs when the repository owner adds the `agent-fix` label to an issue. Labels added by anyone else do nothing. It has three separate jobs:

1. **Fix** runs the agent on the `main` commit with the Gemini key and read-only access, then uploads a patch (`git add -A`, then `git diff --cached --binary`, so new files are included).
2. **Test** has no Gemini key and no write access. It checks the patch, applies it, then builds and runs all tests against SQL Server.
3. **Publish** always runs for the owner's label. It rechecks the patch (same hash as Fix; only `.cs`, `.cshtml`, `.css` and `.js` files in `PickleballBooking.Web` and `PickleballBooking.Tests`, except that inside `PickleballBooking.Web/ClientApp` only `src/**` files ending in `.ts`, `.tsx`, `.css` or `.js` are allowed and `node_modules` is never allowed; at most 8 files; no deletes or renames). If Fix and Test passed, it opens a pull request from `agent/issue-N`; it never merges or pushes to `main`. It always comments on the issue with the outcome. The pull request is titled and flagged when it changes existing tests.

A pull request opened with the default `GITHUB_TOKEN` does not start `build-and-test` by itself: GitHub creates the run but holds it until a person with write access selects **Approve workflows to run** in the pull request.

Settings to change by hand in GitHub:

- Add the Actions secret `GEMINI_API_KEY`.
- Add the Actions secret `BUGFIX_CI_SQL_PASSWORD`: a throwaway SQL Server `sa` password used only by this workflow's Test job. Do not reuse another password.
- Settings > Actions > General > Workflow permissions: allow GitHub Actions to create and approve pull requests.
- Create the issue label `agent-fix`.
- Protect `main`: require a pull request and the `build-and-test` check, and block direct and force pushes.

## Run locally

From the repository root:

```powershell
dotnet run --project .\PickleballBooking.Web --launch-profile http
```

Open [http://localhost:5125](http://localhost:5125).

To try the MCP endpoint in MCP Inspector, keep the app running and start the inspector in another terminal:

```powershell
npx @modelcontextprotocol/inspector
```

Choose **Streamable HTTP** and enter `http://localhost:5125/mcp`. Connect, select `get_free_slots`, and enter a date such as `2027-01-08`.

## React front end

The React and TypeScript app lives in `PickleballBooking.Web/ClientApp` (Vite). It is served by the same ASP.NET Core app through a Razor shell at `/` and `/Bookings/Mine` (also available at `/app`). Sign-in and register stay Razor. Booking and cancellation ask for confirmation in a site-styled dialog; cancellation is offered only when the service says it is allowed.

```powershell
cd .\PickleballBooking.Web\ClientApp
npm ci
npm run build     # writes the git-ignored bundle to PickleballBooking.Web\wwwroot\app
npm run lint; npm run typecheck; npm test
```

- Node is pinned in `ClientApp/.nvmrc`. CI, the bug-fix agent Test job, the Azure workflow and CodeQL all read that file (`node-version-file`), so there is one place to change it. All npm packages are pinned to exact versions.
- `npm run lint` fails on ESLint warnings as well as errors, locally and in CI.
- If the bundle has not been built, the shell shows a "has not been built" message instead of failing.
- For hot reload, run `npm run dev` and start the app in Development with `Vite__DevServerUrl=http://localhost:5173`.
- The workflows build the front end before the .NET build, because the static asset mapping reads `wwwroot` at build time. The Azure workflow also checks that `wwwroot/app/manifest.json` and the built script are in the publish output.

## Build and test

The solution enables the built-in .NET 10 default analyzers and treats compiler warnings as errors in every project. CI also treats MSBuild and restore warnings as errors. C# editor indentation and selected analyzer severities are set in `.editorconfig`; the file does not enforce formatting in CI.

From the repository root:

```powershell
dotnet build .\PickleballBooking.slnx --configuration Release
```

The SQL Server integration tests require `PICKLEBALLBOOKING_TEST_SQLSERVER` to point to a SQL Server `master` database. They create and drop only their uniquely named temporary database and apply the real migrations. For local SQL Server Express with Windows authentication:

```powershell
$env:PICKLEBALLBOOKING_TEST_SQLSERVER = 'Server=.\SQLEXPRESS;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False'
dotnet test .\PickleballBooking.slnx --configuration Release --no-build
```

CI supplies its own disposable SQL Server service container. Add a strong throwaway password as the repository Actions secret `PICKLEBALLBOOKING_CI_SQL_PASSWORD` under **Settings → Secrets and variables → Actions**. The workflow uses it only for that container; it is not the application's database credential. Tests fail if SQL Server is unavailable or the secret is missing. The SQL Server container has a health check, so a secret that SQL Server rejects (at least 8 characters with 3 of: upper case, lower case, digit, symbol) fails the job at startup with an unhealthy-container error. The same applies to `BUGFIX_CI_SQL_PASSWORD`.
