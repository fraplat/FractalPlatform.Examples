using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;

namespace FractalPlatform.Inventory
{
    public class InventoryApplication : BaseApplication
    {
        private bool _isNew;

        private class Movement
        {
            public string MovementType { get; set; }
            public string Quantity { get; set; }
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
        }

        private static decimal ToDecimal(string value) =>
            decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var result) ? result : 0;

        // Stock is always calculated from the whole journal of movements
        private decimal GetStock(string product) =>
            DocsWhere("Movements", "{'Product':@Product}", product)
                .Select<Movement>()
                .Sum(x => x.MovementType == "Receipt" ? ToDecimal(x.Quantity) : -ToDecimal(x.Quantity));

        private bool IsLowStock(Product product) => GetStock(product.Name) < ToDecimal(product.MinStock);

        private Product[] GetProducts() => DocsOf("Products").Select<Product>();

        private decimal GetStockValue() => GetProducts().Sum(x => GetStock(x.Name) * ToDecimal(x.Price));

        private bool Open(WantQuery docs) => docs.Any() ? docs.OpenForm() : MessageBox("Nothing here yet.");

        private bool LowStock()
        {
            var products = GetProducts().Where(IsLowStock).ToList();

            return products.Any() ? products.Skip(1)
                                            .Aggregate(DocsWhere("Products", "{'Name':@Name}", products[0].Name),
                                                       (query, x) => query.OrWhere("{'Name':@Name}", x.Name))
                                            .OpenForm() :
                                    MessageBox("All products are above the minimum.");
        }

        private bool NewDoc(string collName, string json, params object[] values)
        {
            _isNew = true;

            return CreateNewDocFor(collName, collName).SetDocument(json, values).OpenForm(onClose: result => _isNew = false);
        }

        // CSV with a byte order mark is opened by Excel as a table, a text starting with = would be a formula
        private bool Report()
        {
            var rows = GetProducts().Select(x => new[] { x.SKU, x.Name, x.Supplier, x.Unit, x.Price, x.MinStock, x.Stock, IsLowStock(x) ? "Yes" : "No" })
                                    .Prepend(new[] { "SKU", "Product", "Supplier", "Unit", "Price", "Minimum stock", "Stock", "Below minimum" })
                                    .Append(new[] { "Total value", GetStockValue().ToString(CultureInfo.InvariantCulture) })
                                    .Select(row => string.Join(",", row.Select(x => $"\"{x?.TrimStart('=', '+', '-', '@').Replace("\"", "\"\"")}\"")));

            var file = Convert.ToBase64String(Encoding.UTF8.GetBytes('\uFEFF' + string.Join("\r\n", rows)));

            return new { File = $"<a download='stock-{GetNowDate():yyyy-MM-dd}.csv' href='data:text/csv;base64,{file}'>Download the stock report</a>" }
                .ToCollection("Report")
                .SetUIDimension("{'Style':'Save:false','File':{'ControlType':'Label'}}")
                .OpenForm();
        }

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "Products" => Open(DocsOf("Products")),
                "LowStock" => LowStock(),
                "NewProduct" => NewDoc("Products", "{'SKU':'','Name':'','Supplier':'','Unit':'pcs','Price':0,'MinStock':0}"),
                "Suppliers" => Open(DocsOf("Suppliers")),
                "NewSupplier" => NewDoc("Suppliers", "{'Name':'','ContactPerson':'','Email':'','Phone':''}"),
                "Movements" => Open(DocsOf("Movements").ExtendUIDimension("{'ReadOnly':true}")),
                "NewMovement" => NewDoc("Movements",
                                        "{'Date':@Date,'Product':'','MovementType':'Receipt','Quantity':1,'Comment':''}",
                                        GetNowDate().ToString("yyyy-MM-dd")),
                "Report" => Report(),
                _ => base.OnEventDimension(info)
            };

        // Movements refer to the product by name, products refer to the supplier by name
        public override bool OnChangeDimension(ChangeInfo info) =>
            info.ChangeName == "RenameProduct" ?
                DocsWhere("Movements", "{'Product':@OldName}", info.BeforeValue).Update("{'Product':@NewName}", info.AfterValue) :
                DocsWhere("Products", "{'Supplier':@OldName}", info.BeforeValue).Update("{'Supplier':@NewName}", info.AfterValue);

        public override List<string> OnEnumDimension(EnumInfo info) =>
            DocsOf(info.Variable).Values("{'Name':$}").OrderBy(x => x).ToList();

        private bool IsQuantityAllowed(ComputedInfo info)
        {
            var quantity = ToDecimal(info.AttrValue.ToString());

            return quantity > 0 &&
                   (info.FindFirstValue("MovementType") != "Shipment" || quantity <= GetStock(info.FindFirstValue("Product")));
        }

        // While any user filters a list, info.Collection gives only found values, so formulas read the stored product
        private Product GetProduct(ComputedInfo info) => DocsWhere("Products", info.DocID).SelectOne<Product>();

        // IsUnique does not see other documents in the form of a new one. Names are shown in lists, quotes break them
        private bool IsUnique(ComputedInfo info) =>
            !info.AttrValue.ToString().Any("<\"'".Contains) &&
            !(_isNew && DocsWhere(info.Collection.Name, "{'" + info.AttrPath.LastPath + "':@Value}", info.AttrValue).Any());

        public override object OnComputedDimension(ComputedInfo info) =>
            info.Variable switch
            {
                "ProductCount" => DocsOf("Products").Count(),
                "BelowMinimum" => GetProducts().Count(IsLowStock),
                "StockValue" => GetStockValue().ToString("N2", CultureInfo.InvariantCulture),
                "Stock" => GetStock(GetProduct(info).Name),
                "IsLowStock" => IsLowStock(GetProduct(info)),
                "Quantity" => IsQuantityAllowed(info),
                "NoTagsOrQuotes" => !info.AttrValue.ToString().Any("<\"".Contains), // standard forms print values as is
                "UniqueWithoutQuotes" => IsUnique(info),
                _ => base.OnComputedDimension(info)
            };

        public override void OnStart() => FirstDocOf("Dashboard").OpenForm();
    }
}
