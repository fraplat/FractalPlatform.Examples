# Invoice Manager

Clients and invoices of a small company. All screens are standard forms.

- **Dashboard**: sums and numbers of invoices by state.
- **Clients**: list with a search box, a client has buttons for its invoices and for a new one.
- **Invoices**: list with a search box, which finds a state too (`Overdue`). An invoice has its items, amounts and total are calculated. An item is opened with a double click, the total is updated when the invoice is saved.

Status goes only forward: Draft, Sent, Paid (StateMachine dimension). Only drafts can be edited (Security dimension). `Overdue` is calculated, it is not stored.

| Role | Can do |
|------|--------|
| Manager | everything |
| Accountant | sees clients and invoices, marks sent invoices as paid |

Invoices refer to the client by name, a new name of a client is written to its invoices (Change dimension). A client with invoices can not be deleted.

Demo users are in `Database/Users`. Replace their passwords before a real deployment.

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"InvoiceManager"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["InvoiceManager"]`, add `"FractalPlatform.InvoiceManager.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
