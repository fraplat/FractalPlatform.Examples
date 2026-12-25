# Booking

Online booking for a barbershop.

Public screens:
- **Home**: services, prices and barbers.
- **Booking wizard**: service and barber, day, time, contacts (Wizard dimension of `NewBooking`, one layout `Step` for all pages).
- **Confirmation**: payment of the deposit and the state of the booking.

Staff screens (`/Booking/?tag=Schedule`), standard forms:
- **Dashboard**: visits of today, of tomorrow and all visits. A barber sees own visits, the owner sees all of them.
- **Visit**: status and the mark of a paid deposit can be changed, for example when a client pays in cash.
- **Services**, **Barbers** with working hours: owner only. Hours are numbers: `9`, `17.5`.

Free time is working hours minus active bookings, the whole duration of the service has to fit in. A booking which is not paid keeps the time for 45 minutes.

Statuses: Pending to Paid or Cancelled, Paid to Completed, Cancelled or NoShow (formula `NextStatuses` of the Enum dimension).

# Payment and SMS

`Integrations.cs` calls Stripe Checkout and Twilio. Settings are in the `Config` collection:

| Setting | Meaning |
|---------|---------|
| IsTestMode | `true`: the deposit is confirmed by a button, SMS are not sent |
| SiteUrl | public address of the server without the application name, the client returns here after payment |
| Currency | currency of prices |
| PaymentApiKey | secret key of Stripe |
| SmsAccount, SmsApiKey, SmsFrom | account SID, auth token and sender number of Twilio |

Do not commit real keys. The deposit is not refunded automatically when a visit is cancelled.

The hourly job `CheckBookings` (Timer dimension on `Config`) sends reminders for tomorrow and releases bookings which were not paid.

A login of a barber is a document in `Users` with the role Barber and the same name as in `Barbers`. A new name of a barber is written to the login and to the visits.

Demo users are in `Database/Users`. Replace their passwords before a real deployment.

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"Booking"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["Booking"]`, add `"FractalPlatform.Booking.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
