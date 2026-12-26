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
- One simple web page, plus Swagger.
- Ask before adding any other package, service or platform.

## Build order

Finish and test each feature before starting the next.

1. View free slots, with price
2. Register and sign in
3. Book a slot, and see my bookings
4. Cancel a booking

## Later (not in version 1)

- Booking by typing a request such as "tomorrow 7pm" (first AI feature)
- MCP tools, club rules Q&A and agent-to-agent front desk
- Multi-court and group bookings, court preference, one-month horizon
- Public holiday pricing and manual holidays
- Checkout holds, test payments and account credit
- Waitlist and notifications
- Admin screens and audit history
- Phone sign-in with one-time codes, and password reset