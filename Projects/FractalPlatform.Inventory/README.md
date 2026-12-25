# Inventory

Stock of a small warehouse. No login, all screens are standard forms.

- **Dashboard**: number of products, products below the minimum, stock value.
- **Products**, **Suppliers**: lists with a search box and forms.
- **Stock movements**: read only journal of receipts and shipments. A shipment bigger than the stock is rejected.
- **Export**: current stock as a CSV file for Excel.

Stock is not stored: it is calculated from the journal of movements (Computed dimension). A new name of a product or a supplier is written to the documents which refer to it (Change dimension).

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"Inventory"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["Inventory"]`, add `"FractalPlatform.Inventory.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
