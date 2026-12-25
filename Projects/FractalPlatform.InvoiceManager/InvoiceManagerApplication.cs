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
        private string _statusFilter = "All";
        private string _search = "";
        private uint _clientID;
        private uint _invoiceID;

        private class ClientItem
        {
            public string Name { get; set; }
            public string Email { get; set; }
            public string Phone { get; set; }
            public string Company { get; set; }
        }

        private class LineItem
        {
            public string No { get; set; }
            public string Description { get; set; }
            public string Qty { get; set; }
            public string Price { get; set; }
            public decimal Amount => Math.Round(ToDecimal(Qty) * ToDecimal(Price), 2);
        }

        private class InvoiceItem
        {
            public string Number { get; set; }
            public string Client { get; set; }
            public string Date { get; set; }
            public string DueDate { get; set; }
            public string Status { get; set; }
            public List<LineItem> LineItems { get; set; }
            public decimal Total => LineItems?.Sum(x => x.Amount) ?? 0;
        }

        #region Helpers

        private string Role => DocsWhere("Users", "{'Name':@UserName}").Value("{'Role':$}");

        private bool IsManager => !Context.User.IsGuest && Role == "Manager";

        private bool IsAccountant => !Context.User.IsGuest && Role == "Accountant";

        private static bool TryDecimal(string value, out decimal result) =>
            decimal.TryParse(value?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out result);

        private static decimal ToDecimal(string value) => TryDecimal(value, out var result) ? result : 0;

        private static bool TryDate(string value, out DateTime result) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);

        private static string FormatDate(string value) =>
            TryDate(value, out var date) ? date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : "-";

        private static string FormatMoney(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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

        private Collection AddNavigation(Collection page) =>
            page.ExtendDocument(DQL("{'NavDashboard':'Dashboard','NavClients':'Clients','NavInvoices':'Invoices','Me':@Me,'Logout':'Logout'}",
                                    Html($"{Context.User.Name} ({Role})")));

        private Collection NewPage(string layout, object page) =>
            AddNavigation(page.ToCollection(layout))
                .SetUIDimension("{'Layout':'" + layout + "','IsRawPage':true}");

        #endregion

        #region Data

        private bool IsOverdue(InvoiceItem invoice) =>
            invoice.Status != "Paid" &&
            TryDate(invoice.DueDate, out var dueDate) &&
            dueDate.Date < GetNowDate().Date;

        private InvoiceItem GetInvoice(uint docID) => DocsWhere("Invoices", docID).SelectOne<InvoiceItem>();

        private List<(uint ID, InvoiceItem Invoice)> GetInvoices() =>
            DocsOf("Invoices").GetDocIDs()
                              .Select(x => (x, GetInvoice(x)))
                              .ToList();

        private object GetInvoiceRow((uint ID, InvoiceItem Invoice) item)
        {
            var isOverdue = IsOverdue(item.Invoice);

            return new
            {
                ID = item.ID,
                item.Invoice.Number,
                Client = Html(item.Invoice.Client),
                Date = FormatDate(item.Invoice.Date),
                DueDate = FormatDate(item.Invoice.DueDate),
                StatusText = isOverdue ? $"{item.Invoice.Status}, overdue" : item.Invoice.Status,
                StatusClass = isOverdue ? "bad" : item.Invoice.Status == "Paid" ? "good" : "tag",
                Total = FormatMoney(item.Invoice.Total),
                OpenInvoice = "Open"
            };
        }

        // Keeps the stored amounts and total equal to quantity * price
        private void SaveLines(IEnumerable<LineItem> lines)
        {
            var items = lines.Select((x, i) => new
            {
                No = i + 1,
                x.Description,
                Qty = ToDecimal(x.Qty),
                Price = ToDecimal(x.Price),
                x.Amount
            })
            .ToList();

            var invoice = DocsWhere("Invoices", _invoiceID);

            invoice.Delete("{'LineItems':[$]}");

            foreach (var item in items)
            {
                invoice.Update("{'LineItems':[Add,{'No':@No,'Qty':@Qty,'Price':@Price,'Amount':@Amount,'Description':@Description}]}",
                               item.No,
                               item.Qty,
                               item.Price,
                               item.Amount,
                               item.Description);
            }

            invoice.Update("{'Total':@Total}", items.Sum(x => x.Amount));
        }

        #endregion

        #region Screens

        private bool Dashboard()
        {
            CloseAllForms();

            var invoices = GetInvoices();

            decimal Sum(Func<InvoiceItem, bool> where) => invoices.Where(x => where(x.Invoice)).Sum(x => x.Invoice.Total);

            int Count(Func<InvoiceItem, bool> where) => invoices.Count(x => where(x.Invoice));

            return AddNavigation(FirstDocOf("Dashboard").ToCollection().ExtendDocument(new
            {
                TotalSum = FormatMoney(Sum(x => true)),
                PaidSum = FormatMoney(Sum(x => x.Status == "Paid")),
                UnpaidSum = FormatMoney(Sum(x => x.Status == "Sent")),
                CountDraft = Count(x => x.Status == "Draft"),
                CountSent = Count(x => x.Status == "Sent"),
                CountPaid = Count(x => x.Status == "Paid"),
                CountOverdue = Count(IsOverdue)
            }
            .ToJson()))
            .MergeToArrayPath(invoices.Where(x => IsOverdue(x.Invoice)).Select(GetInvoiceRow), "Rows")
            .OpenForm();
        }

        private bool Clients()
        {
            CloseAllForms();

            var invoices = GetInvoices();

            bool IsFound(ClientItem client) =>
                new[] { client.Name, client.Company, client.Email }
                    .Any(x => x?.Contains(_search, StringComparison.OrdinalIgnoreCase) == true);

            var rows = DocsOf("Clients").GetDocIDs()
                                        .Select(x => (ID: x, Client: DocsWhere("Clients", x).SelectOne<ClientItem>()))
                                        .Where(x => IsFound(x.Client))
                                        .OrderBy(x => x.Client.Name)
                                        .Select(x => new
                                        {
                                            x.ID,
                                            Name = Html(x.Client.Name),
                                            Company = Html(x.Client.Company),
                                            Email = Html(x.Client.Email),
                                            Phone = Html(x.Client.Phone),
                                            CountInvoices = invoices.Count(y => y.Invoice.Client == x.Client.Name),
                                            OpenClient = "Open"
                                        });

            return NewPage("Clients", new
            {
                Search = Html(_search),
                Find = "Search",
                AddClient = IsManager ? "Add client" : null
            })
            .MergeToArrayPath(rows, "Rows")
            .OpenForm();
        }

        private bool OpenClient(uint clientID)
        {
            CloseAllForms();

            _clientID = clientID;

            var client = DocsWhere("Clients", clientID).SelectOne<ClientItem>();

            var invoices = GetInvoices().Where(x => x.Invoice.Client == client.Name).ToList();

            return NewPage("Client", new
            {
                Name = Html(client.Name),
                Company = Html(client.Company),
                Email = Html(client.Email),
                Phone = Html(client.Phone),
                TotalSum = FormatMoney(invoices.Sum(x => x.Invoice.Total)),
                EditClient = IsManager ? "Edit" : null,
                DeleteClient = IsManager && !invoices.Any() ? "Delete" : null,
                AddInvoice = IsManager ? "New invoice" : null
            })
            .MergeToArrayPath(invoices.Select(GetInvoiceRow), "Rows")
            .OpenForm();
        }

        private bool Invoices()
        {
            CloseAllForms();

            var filters = new[] { "All", "Draft", "Sent", "Paid", "Overdue" }
                .Select(x => new
                {
                    SetFilter = x,
                    Active = x == _statusFilter ? "active" : "inactive"
                });

            var rows = GetInvoices().Where(x => _statusFilter == "All" ||
                                                _statusFilter == x.Invoice.Status ||
                                                _statusFilter == "Overdue" && IsOverdue(x.Invoice))
                                    .Select(GetInvoiceRow);

            return NewPage("Invoices", new
            {
                AddInvoice = IsManager ? "New invoice" : null
            })
            .MergeToArrayPath(filters, "Filters")
            .MergeToArrayPath(rows, "Rows")
            .OpenForm();
        }

        private bool OpenInvoice(uint invoiceID)
        {
            CloseAllForms();

            _invoiceID = invoiceID;

            var invoice = GetInvoice(invoiceID);
            var isOverdue = IsOverdue(invoice);
            var canEdit = CanEditInvoice(invoice);

            var lines = (invoice.LineItems ?? new List<LineItem>()).Select(x => new
            {
                ID = x.No,
                Description = Html(x.Description),
                x.Qty,
                Price = FormatMoney(ToDecimal(x.Price)),
                Amount = FormatMoney(x.Amount),
                EditLine = canEdit ? "Edit" : null,
                DeleteLine = canEdit ? "Delete" : null
            });

            return NewPage("Invoice", new
            {
                invoice.Number,
                Client = Html(invoice.Client),
                Date = FormatDate(invoice.Date),
                DueDate = FormatDate(invoice.DueDate),
                StatusText = isOverdue ? $"{invoice.Status}, overdue" : invoice.Status,
                StatusClass = isOverdue ? "bad" : invoice.Status == "Paid" ? "good" : "plain",
                Total = FormatMoney(invoice.Total),
                EditInvoice = canEdit ? "Edit" : null,
                DeleteInvoice = canEdit ? "Delete" : null,
                AddLine = canEdit ? "Add item" : null,
                NextStatus = !CanMoveStatus(invoice) ? null : invoice.Status == "Draft" ? "Mark as sent" : "Mark as paid"
            })
            .MergeToArrayPath(lines, "Lines")
            .OpenForm();
        }

        #endregion

        #region Actions

        // Only drafts can be changed, sent and paid invoices are read only
        private bool CanEditInvoice(InvoiceItem invoice) => IsManager && invoice.Status == "Draft";

        private bool CanMoveStatus(InvoiceItem invoice) =>
            invoice.Status switch
            {
                "Draft" => IsManager && invoice.Total > 0,
                "Sent" => IsManager || IsAccountant,
                _ => false
            };

        private bool AccessDenied() => MessageBox("This action is not available.", "Access denied");

        private bool NextStatus()
        {
            var invoice = GetInvoice(_invoiceID);

            if (!CanMoveStatus(invoice))
                return AccessDenied();

            DocsWhere("Invoices", _invoiceID).Update("{'Status':@Status}", invoice.Status == "Draft" ? "Sent" : "Paid");

            return OpenInvoice(_invoiceID);
        }

        private bool AddClient() =>
            !IsManager ? AccessDenied() :
                         CreateNewDocFor("NewClient", "Clients").OpenForm(onSave: result => OpenClient(result.TargetDocID));

        private bool EditClient()
        {
            if (!IsManager)
                return AccessDenied();

            var clientID = _clientID;
            var oldName = DocsWhere("Clients", clientID).Value("{'Name':$}");

            return DocsWhere("Clients", clientID).OpenForm(onSave: result =>
            {
                var newName = DocsWhere("Clients", clientID).Value("{'Name':$}");

                if (newName != oldName) // invoices refer to the client by name
                {
                    DocsWhere("Invoices", "{'Client':@Client}", oldName).Update("{'Client':@Client}", newName);
                }

                OpenClient(clientID);
            });
        }

        private bool DeleteClient()
        {
            var clientID = _clientID;
            var name = DocsWhere("Clients", clientID).Value("{'Name':$}");

            if (!IsManager || GetInvoices().Any(x => x.Invoice.Client == name))
                return AccessDenied();

            return MessageBoxYesNo("Delete this client?",
                                   "Delete client",
                                   onSave: result =>
                                   {
                                       DelDoc("Clients", clientID);

                                       Clients();
                                   });
        }

        private bool AddInvoice(string client)
        {
            if (!IsManager)
                return AccessDenied();

            if (!DocsOf("Clients").Any())
                return MessageBox("Add a client first.", "New invoice");

            var today = GetNowDate();

            client ??= DocsOf("Clients").Values("{'Name':$}").OrderBy(x => x).First();

            return CreateNewDocFor("NewInvoice", "Invoices")
                .ExtendDocument(DQL("{'Date':@Date,'DueDate':@DueDate,'Client':@Client}",
                                    today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                    today.AddDays(14).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                    client))
                .OpenForm(onSave: result =>
                {
                    DocsWhere("Invoices", result.TargetDocID).Update("{'Number':@Number}", $"INV-{result.TargetDocID:0000}");

                    OpenInvoice(result.TargetDocID);
                });
        }

        private bool EditInvoice()
        {
            var invoiceID = _invoiceID;

            return !CanEditInvoice(GetInvoice(invoiceID)) ?
                AccessDenied() :
                DocsWhere("Invoices", invoiceID).OpenForm(onSave: result => OpenInvoice(invoiceID));
        }

        private bool DeleteInvoice()
        {
            var invoiceID = _invoiceID;

            if (!CanEditInvoice(GetInvoice(invoiceID)))
                return AccessDenied();

            return MessageBoxYesNo("Delete this invoice?",
                                   "Delete invoice",
                                   onSave: result =>
                                   {
                                       DelDoc("Invoices", invoiceID);

                                       Invoices();
                                   });
        }

        private bool EditLine(string lineNo)
        {
            var invoice = GetInvoice(_invoiceID);

            if (!CanEditInvoice(invoice))
                return AccessDenied();

            var lines = invoice.LineItems ?? new List<LineItem>();
            var line = lines.FirstOrDefault(x => x.No == lineNo);
            var form = FirstDocOf("NewLine").ToCollection();

            if (line != null)
            {
                form.ExtendDocument(DQL("{'Qty':@Qty,'Price':@Price,'Description':@Description}",
                                        ToDecimal(line.Qty),
                                        ToDecimal(line.Price),
                                        line.Description));
            }

            return form.OpenForm(onSave: result =>
            {
                if (line == null)
                {
                    line = new LineItem();
                    lines.Add(line);
                }

                line.Description = result.FindFirstValue("Description");
                line.Qty = result.FindFirstValue("Qty");
                line.Price = result.FindFirstValue("Price");

                SaveLines(lines);

                OpenInvoice(_invoiceID);
            });
        }

        private bool DeleteLine(string lineNo)
        {
            var invoice = GetInvoice(_invoiceID);

            if (!CanEditInvoice(invoice))
                return AccessDenied();

            SaveLines(invoice.LineItems.Where(x => x.No != lineNo).ToList());

            return OpenInvoice(_invoiceID);
        }

        private bool FindClients(EventInfo info)
        {
            _search = info.FindFirstValue("Search") ?? "";

            return Clients();
        }

        private bool SetFilter(EventInfo info)
        {
            _statusFilter = info.AttrValue.ToString();

            return Invoices();
        }

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "OpenClient"    => OpenClient(GetRowID(info, "Rows")),
                "OpenInvoice"   => OpenInvoice(GetRowID(info, "Rows")),
                "Find"          => FindClients(info),
                "SetFilter"     => SetFilter(info),
                "AddClient"     => AddClient(),
                "EditClient"    => EditClient(),
                "DeleteClient"  => DeleteClient(),
                "AddInvoice"    => AddInvoice(info.FindFirstValue("Name") != null ? DocsWhere("Clients", _clientID).Value("{'Name':$}") : null),
                "EditInvoice"   => EditInvoice(),
                "DeleteInvoice" => DeleteInvoice(),
                "NextStatus"    => NextStatus(),
                "AddLine"       => EditLine(null),
                "EditLine"      => EditLine(GetRowID(info, "Lines").ToString()),
                "DeleteLine"    => DeleteLine(GetRowID(info, "Lines").ToString()),
                _ => base.OnEventDimension(info)
            };

        #endregion

        #region Dimensions

        public override List<string> OnEnumDimension(EnumInfo info) =>
            info.Variable switch
            {
                "Clients" => DocsOf("Clients").Values("{'Name':$}").OrderBy(x => x).ToList(),
                _ => base.OnEnumDimension(info)
            };

        private bool IsUniqueClient(ComputedInfo info)
        {
            var name = info.AttrValue.ToString();

            var docIDs = DocsWhere("Clients", "{'Name':@Name}", name).GetDocIDs();

            return info.Collection.Name == "Clients" ? docIDs.All(x => x == info.DocID) : !docIDs.Any();
        }

        // Validation formulas like @UniqueClient are resolved here too
        public override object OnComputedDimension(ComputedInfo info) =>
            info.Variable switch
            {
                "UniqueClient"      => IsUniqueClient(info),
                "Email"             => info.AttrValue.IsEmpty || info.AttrValue.ToString().IndexOf('@') > 0,
                "PositiveNumber"    => TryDecimal(info.AttrValue.ToString(), out var qty) && qty > 0,
                "NotNegativeNumber" => TryDecimal(info.AttrValue.ToString(), out var price) && price >= 0,
                "DueDate"           => !TryDate(info.FindFirstValue("Date"), out var date) ||
                                       TryDate(info.AttrValue.ToString(), out var dueDate) && dueDate >= date,
                _ => base.OnComputedDimension(info)
            };

        #endregion

        #region Login

        private bool OpenLogin() =>
            FirstDocOf("Login").ToCollection().OpenForm(onSave: result =>
            {
                if (TryLogin(result.FindFirstValue("Name"), result.FindFirstValue("Password")))
                {
                    OpenStartPage();
                }
                else
                {
                    MessageBox("Wrong name or password.",
                               "Sign in",
                               MessageBoxButtonType.Ok,
                               onClose: x => OpenLogin());
                }
            });

        private bool OpenStartPage() =>
            Context.UrlTag switch
            {
                "Clients"  => Clients(),
                "Invoices" => Invoices(),
                _ => Dashboard()
            };

        public override void OnStart()
        {
            if (TryAutoLogin())
            {
                OpenStartPage();
            }
            else
            {
                OpenLogin();
            }
        }

        #endregion
    }
}
