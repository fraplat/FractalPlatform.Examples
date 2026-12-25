using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;

namespace FractalPlatform.InvoiceManager
{
    public class InvoiceManagerApplication : DashboardApplication
    {
        private bool _isRenaming;
        private bool _isNew;

        private class LineItem
        {
            public string Qty { get; set; }
            public string Price { get; set; }
            public decimal Amount => ToDecimal(Qty) * ToDecimal(Price);
        }

        private class Invoice
        {
            public string DueDate { get; set; }
            public string Status { get; set; }
            public List<LineItem> LineItems { get; set; }
            public decimal Total => LineItems?.Sum(x => x.Amount) ?? 0;
            public string NextStatus => Status == "Draft" ? "Sent" : "Paid";
        }

        private static decimal ToDecimal(string value) =>
            decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var result) ? result : 0;

        private static DateTime ToDate(string value) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var result) ? result.Date : DateTime.MinValue;

        private static string GetClient(EventInfo info) => info.Collection.Name == "Clients" ? info.FindFirstValue("Name") : "";

        // While any user filters a list, info.Collection gives only found values, so formulas read the stored invoice
        private Invoice GetInvoice(uint invoiceID) => DocsWhere("Invoices", invoiceID).SelectOne<Invoice>();

        private string GetState(Invoice invoice) =>
            invoice.Status == "Sent" && ToDate(invoice.DueDate) < GetNowDate().Date ? "Overdue" : invoice.Status;

        private string GetSum(string state)
        {
            var invoices = DocsOf("Invoices").Select<Invoice>().Where(x => GetState(x) == state).ToList();

            return $"{invoices.Sum(x => x.Total).ToString("N2", CultureInfo.InvariantCulture)} ({invoices.Count})";
        }

        private bool Open(WantQuery docs) => docs.Any() ? docs.OpenForm() : MessageBox("Nothing here yet.");

        // A list behind a form does not see changes made by queries
        private bool ReopenList(string collName)
        {
            CloseAllForms();
            OnLogin(null);

            return Open(DocsOf(collName));
        }

        private bool NewClient()
        {
            _isNew = true;

            return CreateNewDocFor("Clients", "Clients")
                .SetDocument("{'Name':'','Company':'','Email':'','Phone':''}")
                .OpenForm(onClose: result => _isNew = false);
        }

        private bool NewInvoice(string client)
        {
            _isNew = true;

            return CreateNewDocFor("Invoices", "Invoices")
                .SetDocument("{'Client':@Client,'Date':@Date,'DueDate':@DueDate,'Status':'Draft','LineItems':[{'Description':'New item','Qty':1,'Price':0}]}",
                             client,
                             GetNowDate().ToString("yyyy-MM-dd"),
                             GetNowDate().AddDays(14).ToString("yyyy-MM-dd"))
                .OpenForm(onClose: result => _isNew = false);
        }

        private bool MoveStatus(EventInfo info)
        {
            SaveForm(); // changed items

            var invoice = DocsWhere("Invoices", info.DocID);

            invoice.Update("{'Status':@Status}", invoice.SelectOne<Invoice>().NextStatus);

            return ReopenList(info.Collection.Name);
        }

        private bool Remove(EventInfo info) =>
            MessageBoxYesNo("Delete this document?", "Delete", onSave: result =>
            {
                DelDoc(info.Collection.Name, info.DocID);
                ReopenList(info.Collection.Name);
            });

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "Clients" => Open(DocsOf("Clients")),
                "Invoices" => Open(DocsOf("Invoices")),
                "ClientInvoices" => Open(DocsWhere("Invoices", "{'Client':@Client}", GetClient(info))),
                "NewClient" => NewClient(),
                "NewInvoice" => NewInvoice(GetClient(info)),
                "NextStatus" => MoveStatus(info),
                "RemoveClient" or "RemoveInvoice" => Remove(info),
                _ => base.OnEventDimension(info)
            };

        // Only drafts can be changed, sent and paid invoices are read only.
        // While a new invoice is filled in, formulas get the first stored invoice
        private bool IsDraft(SecurityInfo info) =>
            Context.User.HasRole("Manager") &&
            (_isNew || (DocsWhere("Invoices", info.DocID).Value("{'Status':$}") ?? "Draft") == "Draft");

        private bool CanMoveStatus(SecurityInfo info)
        {
            var invoice = GetInvoice(info.DocID);

            return invoice.Status == "Sent" || invoice.Total > 0 && IsDraft(info);
        }

        public override bool OnSecurityDimension(SecurityInfo info) =>
            info.Variable switch
            {
                "CanWrite" => info.OperationType == OperationType.Read || _isRenaming || IsDraft(info),
                "IsDraft" => IsDraft(info),
                "CanMoveStatus" => CanMoveStatus(info),
                "CanRemoveClient" => Context.User.HasRole("Manager") &&
                                     !DocsWhere("Invoices", "{'Client':@Client}", DocsWhere("Clients", info.DocID).Value("{'Name':$}")).Any(),
                _ => base.OnSecurityDimension(info)
            };

        // Invoices refer to the client by name
        public override bool OnChangeDimension(ChangeInfo info)
        {
            _isRenaming = true;
            DocsWhere("Invoices", "{'Client':@OldName}", info.BeforeValue).Update("{'Client':@NewName}", info.AfterValue);
            _isRenaming = false;

            return true;
        }

        public override List<string> OnEnumDimension(EnumInfo info) =>
            info.Variable switch
            {
                "Clients" => DocsOf("Clients").Values("{'Name':$}"),
                _ => base.OnEnumDimension(info)
            };

        private static decimal GetLineValue(ComputedInfo info, string attrName) =>
            ToDecimal(info.Collection.GetWhere(info.AttrPath).Value("{'LineItems':[{'" + attrName + "':$}]}"));

        // IsUnique does not see other clients in the form of a new one. Names are shown in lists, quotes break them
        private bool IsUnique(string name) =>
            !name.Any("<\"'".Contains) && !(_isNew && DocsWhere("Clients", "{'Name':@Name}", name).Any());

        public override object OnComputedDimension(ComputedInfo info) =>
            info.Variable switch
            {
                "InvoiceNo" => $"INV-{info.DocID:0000}",
                "Amount" => GetLineValue(info, "Qty") * GetLineValue(info, "Price"),
                "Total" => GetInvoice(info.DocID).Total,
                "State" => GetState(GetInvoice(info.DocID)),
                "NextStatus" => $"Mark as {GetInvoice(info.DocID).NextStatus}",
                "SumByState" => GetSum(info.AttrPath.LastPath),
                "DueDate" => ToDate(info.AttrValue.ToString()) >= ToDate(info.FindFirstValue("Date")),
                "Positive" => ToDecimal(info.AttrValue.ToString()) > 0,
                "NoTagsOrQuotes" => !info.AttrValue.ToString().Any("<\"".Contains), // standard forms print values as is
                "UniqueWithoutQuotes" => IsUnique(info.AttrValue.ToString()),
                _ => base.OnComputedDimension(info)
            };

        public override void OnLogin(FormResult result) => FirstDocOf("Dashboard").OpenForm();

        public override void OnStart()
        {
            if (TryAutoLogin())
            {
                OnLogin(null);
            }
            else
            {
                Login();
            }
        }
    }
}
