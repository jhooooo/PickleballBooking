# Pickleball Court Booking: Version 1

## Purpose

Let players book a court at one Singapore venue with 3 courts. No online payment; players pay at the venue.

## Rules

- Users register and sign in with email and password.
- Courts are open every day, 07:00-23:00 Singapore time. Slots start on the hour and last one hour; the last starts at 22:00.
- One booking is one court for one hour.
- Users can see free slots, book, see their own bookings and cancel them.
- A slot that has already started cannot be booked.
- Users can book from today up to 14 days ahead.
- A user can have at most 2 upcoming bookings.
- Price shown: SGD 60 from Friday 16:00 and all of Saturday and Sunday, otherwise SGD 50.
- Cancellation is allowed up to and including 25 hours before the start. A cancelled slot becomes free again.
- Two users can never hold a booking for the same court and time.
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
- React front end for the home and booking pages (approved scope change, built in small steps that each leave the site working): React and TypeScript built with Vite in `PickleballBooking.Web/ClientApp`, served by the same ASP.NET Core app through a Razor shell page that keeps the layout and sign-in state. Identity sign-in, register and sign-out stay Razor pages. The pages use JSON endpoints under `/api` that call the existing availability, booking and natural-language search services: `GET /api/session`, `GET /api/availability`, `POST /api/availability/search`, `GET /api/bookings`, `POST /api/bookings` and `POST /api/bookings/{id}/cancel`. The endpoints keep cookie authentication (401 or 403 JSON instead of a redirect), require the anti-forgery token header on every POST, never disclose who booked a slot, let users see and change only their own bookings, keep every booking rule above, and keep the HTTP 429 limit for AI search. The native browser confirmation with court, date and time stays before a booking is made. New npm packages for this work are react, react-dom, typescript, vite, @vitejs/plugin-react, the React type packages, vitest, jsdom, the Testing Library packages and ESLint with its TypeScript and React plugins; the only NuGet package added is the test-only ``Microsoft.AspNetCore.Mvc.Testing`` in ``PickleballBooking.Tests`` for HTTP tests through the real pipeline. Unhandled errors on ``/api`` return a JSON 500 instead of the HTML error page. The bug-fix agent may edit only `ClientApp/src/**` of the client folder; `package.json`, lock files and build configuration stay blocked.
- SQL Server integration tests for concurrent booking behavior: many users contending for the same court/time yields exactly one success; concurrent bookings by one user for different slots yields exactly two successes; and the same time on different courts allows both bookings. Use separate database connections, real migrations, and a throwaway database. Run locally and in CI with a SQL Server service container. Tests must fail, not skip, when SQL Server is unavailable. Never put real-system passwords in the repository.
- MCP availability, step 1: when the Booking database connection string is configured, expose a stateless Streamable HTTP endpoint at `/mcp` using `ModelContextProtocol.AspNetCore`. It has no sign-in and exposes only the read-only `get_free_slots` tool, which accepts one `yyyy-MM-dd` date and reuses `AvailabilityService` to return the same information as `GET /api/availability` without revealing who booked a slot. Malformed and out-of-window dates return readable tool errors. Do not expose booking, cancellation or "my bookings" tools. The endpoint is limited to 60 requests per minute using one shared fixed partition for all callers; a busy caller can therefore consume the limit for everyone. Per-caller limits will come with MCP sign-in. Rate-limit and error responses on `/mcp` must not render HTML.

## Later (not in version 1)

- Additional MCP tools, MCP sign-in and per-caller limits, club rules Q&A and agent-to-agent front desk
- Multi-court and group bookings, court preference, one-month horizon
- Public holiday pricing and manual holidays
- Checkout holds, test payments and account credit
- Waitlist and notifications
- Admin screens and audit history
- Phone sign-in with one-time codes, and password reset