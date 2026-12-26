Pickleball Booking Project Guidelines
Requirements and scope
Read requirements.md before changing any behavior. It is the source of truth.
Build version 1 only. Do not build anything on the "Later" list unless asked.
Do not invent or change business rules, prices or opening hours. Ask when something is unclear or conflicting.
Technology
Use C#/.NET, SQL Server, ASP.NET Core Identity, EF Core and xUnit.
Ask before adding any other language, package, service or platform.
Never commit passwords, keys or connection strings.
Rules that must never break
Two users can never book the same court and time. Enforce this in the database (for example, a unique index on court and slot start for active bookings), not only with an availability check.
Use Singapore time for slots, pricing and cancellation, whatever the server's time zone.
Users can only see and change their own bookings. Check ownership on the server.
How we work
Build one feature at a time, in the build order in requirements.md.
Show a short plan and wait for approval before writing code.
Add or update tests with every change. Cover double booking and time boundaries.
Run the build and tests, and report the real results. Never claim a check that was not run.
Never delete, skip or weaken a test to make it pass.
Explain anything new in simple terms when asked.
Learning loop
When you make a mistake or the user corrects you, propose one short rule for the "Lessons" section and a test that would catch the mistake.
Add them only after the user approves.
Lessons

(None yet.)