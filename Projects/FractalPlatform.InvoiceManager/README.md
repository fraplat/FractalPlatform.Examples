# Invoice Manager

Clients and invoices of a small business.

- **Dashboard**: totals and overdue invoices.
- **Clients**: search, client card with invoices.
- **Invoices**: filter by status, invoice with items, totals are calculated from items.

Status goes only forward: Draft, Sent, Paid (StateMachine dimension and `CanMoveStatus`). Only drafts can be edited.

| Role | Can do |
|------|--------|
| Manager | everything |
| Accountant | sees clients and invoices, marks sent invoices as paid |

Demo users are in `Database/Users`. Replace their passwords before a real deployment.

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"InvoiceManager"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["InvoiceManager"]`, add `"FractalPlatform.InvoiceManager.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
