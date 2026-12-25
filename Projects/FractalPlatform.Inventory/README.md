# Inventory

Stock of a small warehouse.

- **Dashboard**: number of products, stock value, products below the minimum.
- **Products**, **Suppliers**: lists and forms.
- **Movements**: journal of receipts and shipments with filters. A shipment bigger than the stock is rejected.
- **Report**: current stock with export to Excel.

Stock is always recalculated from the journal of movements. `ExcelReport.cs` builds the .xlsx file.

# Run

- Open `FractalPlatform_Examples.sln` and build the solution, the project is in the `Projects` folder.
- Local run: set `"AppName"` to `"Inventory"` in `FractalPlatform.Sandbox/appsettings.json` and start `FractalPlatform.Sandbox`.
- Fractal Cloud: in `FractalPlatform.Deployment/appsettings.json` set `"AppNames"` to `["Inventory"]`, add `"FractalPlatform.Inventory.dll"` to `"Assemblies"` and start `FractalPlatform.Deployment`.
