# Pickleball Booking — Project Instructions

## Source of truth and scope

- Read `requirements.md` before changing behavior; it is the source of truth for Version 1.
- Implement the build-order features one at a time. Finish and test the current feature before starting the next.
- Do not implement items under “Later (not in version 1)” unless the user explicitly changes scope.
- Do not invent or silently change rules, prices, time boundaries, or security behavior. Ask when requirements are unclear or conflict.

## Approved stack

- Use C#/.NET, ASP.NET Core, SQL Server, ASP.NET Core Identity, EF Core, and xUnit as specified in `requirements.md`.
- Build the home and booking pages as one React and TypeScript (Vite) front end served by the same ASP.NET Core app; keep Identity sign-in and register as Razor pages. Expose only the JSON `/api` endpoints listed in `requirements.md`, the conditionally registered MCP endpoints, and the OAuth/discovery endpoints explicitly described there; do not add other API endpoints or API documentation unless requirements change.
- Ask before adding any other package, service, or platform. The npm packages listed in `requirements.md` for the React front end are approved.

## Version 1 booking rules

- Venue hours are 07:00–23:00 Singapore time daily; one-hour slots begin on the hour, with the last slot 22:00–23:00.
- There are three courts. A booking is courts for back-to-back hours (same hours on each court) under one booking ID, limited by `BookingRules:MaxCourts` (default 2) and `BookingRules:MaxHours` (default 3); users may hold at most two upcoming bookings.
- Prices are SGD 50 normally and SGD 60 from Friday 16:00 onward and all day Saturday/Sunday. Apply the rate for the slot's Singapore-local start time.
- Only today through 14 days ahead may be considered for booking; reject slots already started, outside operating hours, or beyond the horizon.
- Enforce no overlapping booking of the same court and time, including concurrent requests. Users may view/change only their own bookings; availability results must not disclose who booked a slot.
- Customers cancel up to and including 25 hours before the first hour. Cancellation releases every court and hour in the booking.
- Do not add payments or other “Later” features in Version 1; players pay at the venue.

## Quality

- Add/update xUnit tests for each feature's acceptance criteria, including time-zone and boundary cases.
- Follow existing repository conventions and use its established build/test commands. Do not claim validation that was not run.

## Learning loop

- When you make a mistake or the user corrects you, propose one short rule for the “Lessons” section and a test that would catch the mistake.
- Add lessons only after the user approves.

## Lessons

- Keep generated `bin` and `obj` output ignored and untracked; removing it from Git must not delete developers' local copies.
- In filtered availability searches, render only matching hours; do not label hours outside the search range as unavailable.
- Show password-policy errors on the registration page, but keep duplicate-account responses indistinguishable from success.