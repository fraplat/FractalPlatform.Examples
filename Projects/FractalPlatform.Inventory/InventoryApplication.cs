using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;

namespace FractalPlatform.Inventory
{
    public class InventoryApplication : BaseApplication
    {
        private const string AllProducts = "All products";

        private bool _isLowStockOnly;
        private string _movementProduct = AllProducts;
        private string _dateFrom = "";
        private string _dateTo = "";

        private class Supplier
        {
            public string Name { get; set; }
            public string ContactPerson { get; set; }
            public string Email { get; set; }
            public string Phone { get; set; }
        }

        private class Product
        {
            public string SKU { get; set; }
            public string Name { get; set; }
            public string Supplier { get; set; }
            public string Unit { get; set; }
            public string Price { get; set; }
            public string MinStock { get; set; }
            public string Stock { get; set; }
            public decimal StockValue => ToDecimal(Stock) * ToDecimal(Price);
            public bool IsBelowMinimum => ToDecimal(Stock) < ToDecimal(MinStock);
        }

        private class Movement
        {
            public string Date { get; set; }
            public string Product { get; set; }
            public string MovementType { get; set; }
            public string Quantity { get; set; }
            public string Comment { get; set; }
        }

        #region Helpers

        private static bool TryDecimal(string value, out decimal result) =>
            decimal.TryParse(value?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out result);

        private static decimal ToDecimal(string value) => TryDecimal(value, out var result) ? result : 0;

        private static bool TryDate(string value, out DateTime result) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);

        private static string FormatDate(string value) =>
            TryDate(value, out var date) ? date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : "-";

        private static string FormatMoney(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

        private static string FormatNumber(string value) => ToDecimal(value).ToString("0.###", CultureInfo.InvariantCulture);

        // Layout aliases print values as is, so user text is escaped here
        private static string Html(string value) =>
            (value ?? "").Replace("&", "&amp;")
                         .Replace("<", "&lt;")
                         .Replace(">", "&gt;")
                         .Replace("\"", "&quot;")
                         .Replace("'", "&#39;");

        private static uint GetRowID(EventInfo info, string arrayName) =>
            uint.Parse(info.Collection
                           .GetWhere(info.AttrPath)
                           .Value("{'" + arrayName + "':[{'ID':$}]}"));

        private static Collection AddNavigation(Collection page) =>
            page.ExtendDocument("{'NavDashboard':'Dashboard','NavProducts':'Products','NavSuppliers':'Suppliers','NavMovements':'Movements','NavReport':'Stock report'}");

        private static Collection NewPage(string layout, object page) =>
            AddNavigation(page.ToCollection(layout))
                .SetUIDimension("{'Layout':'" + layout + "','IsRawPage':true}");

        #endregion

        #region Data

        private List<(uint ID, Product Product)> GetProducts() =>
            DocsOf("Products").GetDocIDs()
                              .Select(x => (ID: x, Product: DocsWhere("Products", x).SelectOne<Product>()))
                              .OrderBy(x => x.Product.Name)
                              .ToList();

        private static object GetProductRow((uint ID, Product Product) item) =>
            new
            {
                ID = item.ID,
                SKU = Html(item.Product.SKU),
                Name = Html(item.Product.Name),
                Supplier = Html(item.Product.Supplier),
                item.Product.Unit,
                Price = FormatMoney(ToDecimal(item.Product.Price)),
                Stock = FormatNumber(item.Product.Stock),
                MinStock = FormatNumber(item.Product.MinStock),
                StockValue = FormatMoney(item.Product.StockValue),
                StockClass = item.Product.IsBelowMinimum ? "bad" : "normal",
                EditProduct = "Edit"
            };

        private decimal GetStock(string product)
        {
            var movements = DocsWhere("Movements", "{'Product':@Product}", product).Select<Movement>();

            return movements.Sum(x => x.MovementType == "Receipt" ? ToDecimal(x.Quantity) : -ToDecimal(x.Quantity));
        }

        // Stock is always recalculated from the whole journal of movements
        private void UpdateStock(string product)
        {
            var stock = GetStock(product);
            var query = DocsWhere("Products", "{'Name':@Name}", product);

            query.Update("{'Stock':@Stock,'IsLowStock':@IsLow}",
                         stock,
                         stock < ToDecimal(query.Value("{'MinStock':$}")));
        }

        #endregion

        #region Screens

        private bool Dashboard()
        {
            CloseAllForms();

            var products = GetProducts();
            var lowStock = products.Where(x => x.Product.IsBelowMinimum).ToList();

            return AddNavigation(FirstDocOf("Dashboard").ToCollection().ExtendDocument(new
            {
                CountProducts = products.Count,
                CountLowStock = lowStock.Count,
                StockValue = FormatMoney(products.Sum(x => x.Product.StockValue))
            }
            .ToJson()))
            .MergeToArrayPath(lowStock.Select(GetProductRow), "Rows")
            .OpenForm();
        }

        private bool Products()
        {
            CloseAllForms();

            var filters = new[] { false, true }.Select(x => new
            {
                SetFilter = x ? "Below minimum" : "All",
                Active = x == _isLowStockOnly ? "active" : "inactive"
            });

            var rows = GetProducts().Where(x => !_isLowStockOnly || x.Product.IsBelowMinimum)
                                    .Select(GetProductRow);

            return NewPage("Products", new
            {
                AddProduct = "Add product"
            })
            .MergeToArrayPath(filters, "Filters")
            .MergeToArrayPath(rows, "Rows")
            .OpenForm();
        }

        private bool Suppliers()
        {
            CloseAllForms();

            var products = GetProducts();

            var rows = DocsOf("Suppliers").GetDocIDs()
                                          .Select(x => (ID: x, Supplier: DocsWhere("Suppliers", x).SelectOne<Supplier>()))
                                          .OrderBy(x => x.Supplier.Name)
                                          .Select(x => new
                                          {
                                              x.ID,
                                              Name = Html(x.Supplier.Name),
                                              ContactPerson = Html(x.Supplier.ContactPerson),
                                              Email = Html(x.Supplier.Email),
                                              Phone = Html(x.Supplier.Phone),
                                              CountProducts = products.Count(y => y.Product.Supplier == x.Supplier.Name),
                                              EditSupplier = "Edit"
                                          });

            return NewPage("Suppliers", new
            {
                AddSupplier = "Add supplier"
            })
            .MergeToArrayPath(rows, "Rows")
            .OpenForm();
        }

        private bool Movements()
        {
            CloseAllForms();

            bool IsFound(Movement movement) =>
                (_movementProduct == AllProducts || _movementProduct == movement.Product) &&
                TryDate(movement.Date, out var date) &&
                (!TryDate(_dateFrom, out var dateFrom) || date.Date >= dateFrom.Date) &&
                (!TryDate(_dateTo, out var dateTo) || date.Date <= dateTo.Date);

            var units = GetProducts().ToDictionary(x => x.Product.Name, x => x.Product.Unit);

            var rows = DocsOf("Movements").GetDocIDs()
                                          .Select(x => (ID: x, Movement: DocsWhere("Movements", x).SelectOne<Movement>()))
                                          .Where(x => IsFound(x.Movement))
                                          .OrderByDescending(x => TryDate(x.Movement.Date, out var date) ? date : DateTime.MinValue)
                                          .ThenByDescending(x => x.ID)
                                          .Select(x => new
                                          {
                                              Date = FormatDate(x.Movement.Date),
                                              ProductName = Html(x.Movement.Product),
                                              x.Movement.MovementType,
                                              Quantity = $"{(x.Movement.MovementType == "Receipt" ? "+" : "-")}{FormatNumber(x.Movement.Quantity)} {units.GetValueOrDefault(x.Movement.Product)}",
                                              Comment = Html(x.Movement.Comment)
                                          });

            return NewPage("Movements", new
            {
                Product = _movementProduct,
                DateFrom = _dateFrom,
                DateTo = _dateTo,
                Find = "Apply",
                AddMovement = "Add movement"
            })
            .SetDimension(DimensionType.Enum, new { Product = new { Items = GetNames("Products").Prepend(AllProducts) } }.ToJson())
            .MergeToArrayPath(rows, "Rows")
            .OpenForm();
        }

        private bool Report()
        {
            CloseAllForms();

            var products = GetProducts();
            var total = products.Sum(x => x.Product.StockValue);
            var date = GetNowDate().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var rows = new List<object[]>
            {
                new object[] { "SKU", "Product", "Supplier", "Unit", "Price", "Minimum stock", "Stock", "Value", "Below minimum" }
            };

            rows.AddRange(products.Select(x => new object[]
            {
                x.Product.SKU,
                x.Product.Name,
                x.Product.Supplier,
                x.Product.Unit,
                ToDecimal(x.Product.Price),
                ToDecimal(x.Product.MinStock),
                ToDecimal(x.Product.Stock),
                x.Product.StockValue,
                x.Product.IsBelowMinimum ? "Yes" : "No"
            }));

            rows.Add(new object[] { "Total", "", "", "", "", "", "", total, "" });

            return NewPage("Report", new
            {
                ReportDate = FormatDate(date),
                FileName = $"stock-report-{date}.xlsx",
                FileContent = Convert.ToBase64String(ExcelReport.Create("Stock report", rows)),
                Total = FormatMoney(total)
            })
            .MergeToArrayPath(products.Select(GetProductRow), "Rows")
            .OpenForm();
        }

        #endregion

        #region Actions

        private bool AddProduct()
        {
            if (!DocsOf("Suppliers").Any())
                return MessageBox("Add a supplier first.", "Product");

            return CreateNewDocFor("NewProduct", "Products").OpenForm(onSave: result =>
            {
                UpdateStock(result.FindFirstValue("Name"));

                Products();
            });
        }

        private bool EditProduct(uint productID)
        {
            var oldName = DocsWhere("Products", productID).Value("{'Name':$}");

            return DocsWhere("Products", productID).OpenForm(onSave: result =>
            {
                var newName = DocsWhere("Products", productID).Value("{'Name':$}");

                if (newName != oldName) // movements refer to the product by name
                {
                    DocsWhere("Movements", "{'Product':@Product}", oldName).Update("{'Product':@Product}", newName);
                }

                UpdateStock(newName);

                Products();
            });
        }

        private bool AddSupplier() =>
            CreateNewDocFor("NewSupplier", "Suppliers").OpenForm(onSave: result => Suppliers());

        private bool EditSupplier(uint supplierID)
        {
            var oldName = DocsWhere("Suppliers", supplierID).Value("{'Name':$}");

            return DocsWhere("Suppliers", supplierID).OpenForm(onSave: result =>
            {
                var newName = DocsWhere("Suppliers", supplierID).Value("{'Name':$}");

                if (newName != oldName) // products refer to the supplier by name
                {
                    DocsWhere("Products", "{'Supplier':@Supplier}", oldName).Update("{'Supplier':@Supplier}", newName);
                }

                Suppliers();
            });
        }

        private bool AddMovement(Movement movement)
        {
            if (!DocsOf("Products").Any())
                return MessageBox("Add a product first.", "Stock movement");

            return FirstDocOf("NewMovement").ToCollection().ExtendDocument(movement.ToJson()).OpenForm(onSave: result =>
            {
                var newMovement = result.Collection.GetFirstDoc().SelectOne<Movement>();
                var stock = GetStock(newMovement.Product);

                if (newMovement.MovementType == "Shipment" && ToDecimal(newMovement.Quantity) > stock)
                {
                    MessageBox($"Only {stock.ToString("0.###", CultureInfo.InvariantCulture)} in stock, the shipment is not saved.",
                               "Stock movement",
                               MessageBoxButtonType.Ok,
                               onClose: x => AddMovement(newMovement));

                    return;
                }

                AddDoc("Movements", result.Collection.ToJson());

                UpdateStock(newMovement.Product);

                Movements();
            });
        }

        private bool SetFilter(EventInfo info)
        {
            _isLowStockOnly = info.AttrValue.ToString() != "All";

            return Products();
        }

        private bool FindMovements(EventInfo info)
        {
            _movementProduct = info.FindFirstValue("Product");
            _dateFrom = info.FindFirstValue("DateFrom") ?? "";
            _dateTo = info.FindFirstValue("DateTo") ?? "";

            return Movements();
        }

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "SetFilter"    => SetFilter(info),
                "Find"         => FindMovements(info),
                "AddProduct"   => AddProduct(),
                "EditProduct"  => EditProduct(GetRowID(info, "Rows")),
                "AddSupplier"  => AddSupplier(),
                "EditSupplier" => EditSupplier(GetRowID(info, "Rows")),
                "AddMovement"  => AddMovement(new Movement
                {
                    Date = GetNowDate().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Product = GetNames("Products").FirstOrDefault(),
                    MovementType = "Receipt",
                    Quantity = "1",
                    Comment = ""
                }),
                _ => base.OnEventDimension(info)
            };

        #endregion

        #region Dimensions

        private List<string> GetNames(string collName) => DocsOf(collName).Values("{'Name':$}").OrderBy(x => x).ToList();

        public override List<string> OnEnumDimension(EnumInfo info) =>
            info.Variable switch
            {
                "Suppliers" => GetNames("Suppliers"),
                "Products"  => GetNames("Products"),
                _ => base.OnEnumDimension(info)
            };

        private bool IsUnique(ComputedInfo info, string collName, string attrName)
        {
            var docIDs = DocsWhere(collName, "{'" + attrName + "':@Value}", info.AttrValue.ToString()).GetDocIDs();

            return info.Collection.Name == collName ? docIDs.All(x => x == info.DocID) : !docIDs.Any();
        }

        // Validation formulas like @UniqueSKU are resolved here
        public override object OnComputedDimension(ComputedInfo info) =>
            info.Variable switch
            {
                "UniqueSupplier"    => IsUnique(info, "Suppliers", "Name"),
                "UniqueProduct"     => IsUnique(info, "Products", "Name"),
                "UniqueSKU"         => IsUnique(info, "Products", "SKU"),
                "Email"             => info.AttrValue.IsEmpty || info.AttrValue.ToString().IndexOf('@') > 0,
                "PositiveNumber"    => TryDecimal(info.AttrValue.ToString(), out var quantity) && quantity > 0,
                "NotNegativeNumber" => TryDecimal(info.AttrValue.ToString(), out var number) && number >= 0,
                _ => base.OnComputedDimension(info)
            };

        #endregion

        public override void OnStart()
        {
            switch (Context.UrlTag)
            {
                case "Products":
                    Products();
                    break;
                case "Suppliers":
                    Suppliers();
                    break;
                case "Movements":
                    Movements();
                    break;
                case "Report":
                    Report();
                    break;
                default:
                    Dashboard();
                    break;
            }
        }
    }
}
