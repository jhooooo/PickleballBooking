# Pickleball Court Booking: Version 1

## Purpose

Let players book a court at one Singapore venue with 3 courts. No online payment; players pay at the venue.

## Rules

- Users register and sign in with email and password.
- Courts are open every day, 07:00-23:00 Singapore time. Slots start on the hour and last one hour; the last starts at 22:00.
- One booking is one or more courts for one or more back-to-back hours, with the same hours on every court, under one booking ID. The limits are configurable (`BookingRules:MaxCourts`, default 2, up to 3; `BookingRules:MaxHours`, default 3, up to 16) and can be changed in production without redeploying. Courts and hours are chosen when booking and cannot be added afterwards; a user cannot make another booking that overlaps any of those hours. Lowering a limit does not change existing bookings.
- Users can see free slots, book, see their own bookings and cancel them.
- A slot that has already started cannot be booked.
- Users can book from today up to 14 days ahead.
- A user can have at most 2 upcoming bookings, each within the court and hour limits above.
- Price shown: SGD 60 from Friday 16:00 and all of Saturday and Sunday, otherwise SGD 50.
- Cancellation is allowed up to and including 25 hours before the first hour. Cancelling a booking releases all its courts and hours.
- The displayed price applies per court per hour, each hour at its own rate. If any selected court or hour is unavailable, book none and ask the user to select again.
- Two users can never hold a booking for the same court and time.
- When a player clicks a free slot that cannot be added to the current selection (too many courts, too many hours or a separate time), warn them of the limit and ask whether to continue. Continuing clears the selection and selects the clicked slot; otherwise the selection stays.
- Users cannot see or change other people's bookings.

## Acceptance criteria

1. When two users book the same court and slot at the same moment, exactly one succeeds.
2. The same time on a different court can be booked.
3. A past slot, a time outside opening hours or a date more than 14 days ahead is rejected.
4. A third upcoming booking is rejected.
5. Friday 15:00 shows SGD 50; Friday 16:00 and any Saturday slot show SGD 60.
6. Cancelling exactly 25 hours before the start works; any later is rejected.
7. Changing a booking ID in a request never exposes or changes another user's booking.
8. Times are correct even when the server is not set to Singapore time.

## Technology

- C#/.NET, SQL Server, ASP.NET Core Identity, EF Core, xUnit.
- One simple web page. The home and booking pages move to React with TypeScript (see Approved additions); Identity sign-in and register stay Razor.
- Ask before adding any other package, service or platform.

## Build order

Finish and test each feature before starting the next.

1. View free slots, with price
2. Register and sign in
3. Book a slot, and see my bookings
4. Cancel a booking

## Approved additions (outside Version 1)

- The approved Bug-Fix Agent addition is specified in [agent-requirements.md](./agent-requirements.md).
- Natural-language availability search: a player can type a request such as "tomorrow night" or "tomorrow 7pm". Microsoft Agent Framework with the Gemini API free tier interprets only the requested date and optional start/end hours; the existing availability service validates the date and finds matching free slots. Time periods are half-open ranges: morning 07:00-12:00, afternoon 12:00-18:00, evening 18:00-21:00, and night 19:00-23:00. An exact time selects only that one-hour slot; a date without a time shows all free slots that day. Display the interpreted date and range used. Limit AI searches to 10 per minute, shared across all visitors by default; the configuration setting `AiSearch:SharedAcrossVisitors=false` applies the limit per visitor IP instead. When the limit is exceeded, show the search page with a friendly message to wait a minute or use the date search, while keeping the HTTP 429 status. The AI does not book, and a booking requires a separate explicit user action. Keep the Gemini API key in user-secrets or an environment secret, never in the repository. Uses `Microsoft.Agents.AI` and Google's `Google.GenAI` `IChatClient` integration.
- React front end for the home and booking pages (approved scope change, built in small steps that each leave the site working): React and TypeScript built with Vite in `PickleballBooking.Web/ClientApp`, served by the same ASP.NET Core app through a Razor shell page that keeps the layout and sign-in state. Identity sign-in, register and sign-out stay Razor pages. The pages use JSON endpoints under `/api` that call the existing availability, booking and natural-language search services: `GET /api/session`, `GET /api/availability`, `POST /api/availability/search`, `GET /api/bookings`, `POST /api/bookings` and `POST /api/bookings/{id}/cancel`. The endpoints keep cookie authentication (401 or 403 JSON instead of a redirect), require the anti-forgery token header on every POST, never disclose who booked a slot, let users see and change only their own bookings, keep every booking rule above, and keep the HTTP 429 limit for AI search. Before a booking is made, a confirmation dialog in the site's style shows the court, date, time and total price (it replaces the native browser confirmation). New npm packages for this work are react, react-dom, typescript, vite, @vitejs/plugin-react, the React type packages, vitest, jsdom, the Testing Library packages and ESLint with its TypeScript and React plugins; the only NuGet package added is the test-only ``Microsoft.AspNetCore.Mvc.Testing`` in ``PickleballBooking.Tests`` for HTTP tests through the real pipeline. Unhandled errors on ``/api`` return a JSON 500 instead of the HTML error page. The bug-fix agent may edit only `ClientApp/src/**` of the client folder; `package.json`, lock files and build configuration stay blocked.
- SQL Server integration tests for concurrent booking behavior: many users contending for the same court/time yields exactly one success; concurrent bookings by one user for different slots yields exactly two successes; and the same time on different courts allows both bookings. Use separate database connections, real migrations, and a throwaway database. Run locally and in CI with a SQL Server service container. Tests must fail, not skip, when SQL Server is unavailable. Never put real-system passwords in the repository.
- MCP availability, step 1: when the Booking database connection string is configured, expose a stateless Streamable HTTP endpoint at `/mcp` using `ModelContextProtocol.AspNetCore`. It has no sign-in and exposes only the read-only `get_free_slots` tool, which accepts one `yyyy-MM-dd` date and reuses `AvailabilityService` to return the same information as `GET /api/availability` without revealing who booked a slot. Malformed and out-of-window dates return readable tool errors. Do not expose booking, cancellation or "my bookings" tools. The endpoint is limited to 60 requests per minute using one shared fixed partition for all callers; a busy caller can therefore consume the limit for everyone. Rate-limit and error responses on `/mcp` must not render HTML.
- MCP availability, step 2: add the read-only `get_my_bookings` tool at a separate stateless Streamable HTTP endpoint, `/mcp/account`. Keep `/mcp` anonymous with only `get_free_slots`. `/mcp/account` accepts bearer tokens only; a website cookie alone must not authorize it and must receive HTTP 401 with `WWW-Authenticate` pointing to the OAuth protected-resource metadata. Do not change website cookie sign-in.
- Host OAuth in this app with OpenIddict and the existing ASP.NET Core Identity users. Support only one pre-registered public VS Code client using authorization code with PKCE; do not use a client secret or dynamic client registration. Allow only these exact redirect URIs from the [current VS Code MCP documentation](https://code.visualstudio.com/api/extension-guides/ai/mcp): `http://127.0.0.1:33418/` and `https://vscode.dev/redirect`.
- `bookings.read` is the only API/resource scope. Support the standard `offline_access` scope only to enable refresh tokens; do not include it in protected-resource metadata or the `/mcp/account` `WWW-Authenticate` challenge. Include `bookings.read` and `offline_access` in authorization-server metadata. VS Code 1.142.0+ adds `offline_access` to the authorization request when the authorization-server metadata lists it in `scopes_supported` (confirmed in the [VS Code issue and cited implementation](https://github.com/microsoft/vscode/issues/342076)).
- Show an antiforgery-protected consent screen naming the registered VS Code client and `bookings.read`. State that VS Code can keep reading the user's bookings for up to 30 days, until revoked. Provide explicit Allow and Deny actions. Require antiforgery protection for the signed-in user's authorization-revoke control.
- Validate token signature, issuer, audience (the configured canonical HTTPS `/mcp/account` URL), `bookings.read` scope and expiry on every protected request. The tool takes no user ID or other user selector; derive the local Identity user ID only from the validated token and return only that user's bookings. `/mcp/account` must not accept the Identity cookie as authentication.
- Issue five-minute access tokens. Issue a refresh token only when `offline_access` was requested and granted. Refresh tokens expire 30 days after initial sign-in, even when rotated; rotation must not extend that absolute expiry. Store tokens for revocation. Provide revocation of a user's authorization and enable token-entry validation so revoked access tokens are rejected immediately.
- Protect the OAuth authorization and token endpoints: require an Identity-authenticated user at authorization, show consent before issuing tokens, allow only the registered client and authorization-code/PKCE flow, and reject other grants. Rate-limit these endpoints against abuse. Rate-limit `/mcp/account` to 60 requests per minute per authenticated local user ID.
- Use separate production signing and encryption certificates from Azure App Service certificate loading. For Linux App Service, set `WEBSITE_LOAD_CERTIFICATES` to the certificate thumbprints and load private certificates from `/var/ssl/private/<thumbprint>.p12`. The uploaded PFX files require passwords; the App Service-mounted `.p12` files are loaded by path without putting a password in app settings or code. Fail startup in Production if a configured certificate is absent or unusable. Use development certificates only outside Production. Support overlapping old/new certificates during rotation. Document certificate creation and upload steps; never commit certificates, private keys or passwords.
- Configure a canonical public HTTPS issuer and `/mcp/account` resource URL; do not derive either from request `Host` or forwarded headers. In Production only, set `Request.Scheme` to `https` before authentication and enable HTTPS Only in Azure App Service. Do not process or trust forwarded headers. This deliberately relies on App Service HTTPS Only and its ingress to enforce external HTTPS; if traffic bypasses that boundary, the app will still treat it as HTTPS.
- Apply production EF migrations as a reviewed idempotent SQL script in a separate controlled operation before deploying application code; never run migrations automatically at app startup. Back up the production database first and verify a restorable backup. For additive schema changes, rollback by redeploying the prior app and leave the new tables in place. Restore the database only for verified data/schema corruption, accounting for writes after the restore point.
- Add tests for missing and expired tokens, wrong issuer/audience/scope, cookie-only requests, user A being unable to see user B's bookings, anonymous `get_free_slots` remaining available at `/mcp`, refresh-token issuance only when `offline_access` is requested, and authorization-server/protected-resource metadata advertising the distinct scopes correctly.

## Later (not in version 1)

- Additional MCP tools beyond `get_free_slots` and `get_my_bookings`, club rules Q&A and agent-to-agent front desk
- Group bookings, court preference, one-month horizon
- Public holiday pricing and manual holidays
- Checkout holds, test payments and account credit
- Waitlist and notifications
- Admin screens and audit history
- Phone sign-in with one-time codes, and password reset