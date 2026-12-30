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
- One simple web page.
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
- SQL Server integration tests for concurrent booking behavior: many users contending for the same court/time yields exactly one success; concurrent bookings by one user for different slots yields exactly two successes; and the same time on different courts allows both bookings. Use separate database connections, real migrations, and a throwaway database. Run locally and in CI with a SQL Server service container. Tests must fail, not skip, when SQL Server is unavailable. Never put real-system passwords in the repository.

## Later (not in version 1)

- MCP tools, club rules Q&A and agent-to-agent front desk
- Multi-court and group bookings, court preference, one-month horizon
- Public holiday pricing and manual holidays
- Checkout holds, test payments and account credit
- Waitlist and notifications
- Admin screens and audit history
- Phone sign-in with one-time codes, and password reset