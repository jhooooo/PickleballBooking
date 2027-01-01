# Pickleball Booking

A Version 1 booking website for one Singapore venue. Players can view court availability and prices, register or sign in, book one-hour court slots, view their bookings, and cancel eligible bookings.

## How I built this

I started with the concept, writing and refining the requirements before building the app. I directed a coding agent through implementation and tested the app in a loop against those requirements. When testing uncovered bugs, I turned them into lessons in [.github/copilot-instructions.md](./.github/copilot-instructions.md) and regression tests where practical—for example, tests verify half-open availability-search hours and that registration shows password-rule errors without revealing duplicate-account status.

## Version 1 rules

- Three courts, open daily from 07:00 to 23:00 Singapore time. Slots start on the hour; the last slot is 22:00–23:00.
- Bookings are for one court and one hour.
- Booking dates are limited to today through 14 days ahead. A slot that has started cannot be booked.
- Each player may have at most two upcoming bookings.
- Prices are SGD 50 normally and SGD 60 from Friday 16:00 onward and all day Saturday and Sunday.
- Cancellation is allowed up to and including 25 hours before the slot starts.
- Players can see and manage only their own bookings. The database prevents overlapping active bookings for a court.
- Players pay at the venue; online payments are not part of Version 1.

## Technology

- .NET 10, ASP.NET Core and Identity
- React and TypeScript with Vite
- SQL Server and Entity Framework Core
- xUnit
- GitHub Actions CI on pushes and pull requests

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

## JSON endpoints

The React front end uses these endpoints, which call the existing services: `GET /api/session` (sign-in state and anti-forgery token), `GET /api/availability?date=`, `POST /api/availability/search`, `GET /api/bookings`, `POST /api/bookings` and `POST /api/bookings/{id}/cancel`. Every POST must send the token from `/api/session` in the `X-CSRF-TOKEN` header. Unauthenticated calls get 401 JSON instead of a redirect, the AI search keeps its 429 limit with a JSON message, and unhandled errors return a JSON 500.

## MCP availability

When `ConnectionStrings:Booking` is configured, the app exposes a stateless Streamable HTTP MCP endpoint at `/mcp` with one read-only tool: `get_free_slots`. Pass a date in `yyyy-MM-dd` format to receive the same free-slot information as `GET /api/availability`; the result never identifies who booked a slot. Invalid dates and dates outside today through 14 days ahead are returned as readable tool errors. No sign-in, booking, cancellation or "my bookings" MCP tools are available.

The endpoint allows 60 requests per minute across all callers, with one shared partition. A busy caller can consume the limit for everyone; per-caller limiting is planned with MCP sign-in. The 61st request receives a non-HTML 429 response.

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

The React and TypeScript app lives in `PickleballBooking.Web/ClientApp` (Vite). It is served by the same ASP.NET Core app through a Razor shell at `/` and `/Bookings/Mine` (also available at `/app`). Sign-in and register stay Razor. Booking and cancellation require browser confirmation; cancellation is offered only when the service says it is allowed.

```powershell
cd .\PickleballBooking.Web\ClientApp
npm ci
npm run build     # writes the git-ignored bundle to PickleballBooking.Web\wwwroot\app
npm run lint; npm run typecheck; npm test
```

- Node is pinned in `ClientApp/.nvmrc`. CI, the bug-fix agent Test job and the Azure workflow all read that file (`node-version-file`), so there is one place to change it. All npm packages are pinned to exact versions.
- If the bundle has not been built, the shell shows a "has not been built" message instead of failing.
- For hot reload, run `npm run dev` and start the app in Development with `Vite__DevServerUrl=http://localhost:5173`.
- The workflows build the front end before the .NET build, because the static asset mapping reads `wwwroot` at build time. The Azure workflow also checks that `wwwroot/app/manifest.json` and the built script are in the publish output.

## Build and test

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
