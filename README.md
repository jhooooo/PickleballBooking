# Pickleball Booking

A Version 1 booking website for one Singapore venue. Players can view court availability and prices, register or sign in, book one-hour court slots, view their bookings, and cancel eligible bookings.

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

- .NET 10, ASP.NET Core MVC and Identity
- SQL Server and Entity Framework Core
- xUnit
- GitHub Actions CI on pushes and pull requests

## Prerequisites

- .NET 10 SDK
- SQL Server accessible from the application
- `dotnet-ef` 10.0.1 CLI tool to apply EF Core migrations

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

## Run locally

From the repository root:

```powershell
dotnet run --project .\PickleballBooking.Web --launch-profile http
```

Open [http://localhost:5125](http://localhost:5125).

## Build and test

From the repository root:

```powershell
dotnet build .\PickleballBooking.slnx --configuration Release
dotnet test .\PickleballBooking.slnx --configuration Release --no-build
```
