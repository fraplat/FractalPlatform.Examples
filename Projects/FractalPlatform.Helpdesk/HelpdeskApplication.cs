using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;

namespace FractalPlatform.Helpdesk
{
    public class HelpdeskApplication : DashboardApplication
    {
        private string _statusFilter = "All";
        private uint _ticketID;

        private class TicketMessage
        {
            public string Author { get; set; }
            public string Text { get; set; }
            public string OnDate { get; set; }
        }

        private class Ticket
        {
            public string Number { get; set; }
            public string Subject { get; set; }
            public string Description { get; set; }
            public string CreatedOn { get; set; }
            public string Customer { get; set; }
            public string AssignedTo { get; set; }
            public string Priority { get; set; }
            public string Status { get; set; }
            public List<TicketMessage> Messages { get; set; }
        }

        #region Helpers

        private string Role => DocsWhere("Users", "{'Name':@UserName}").Value("{'Role':$}");

        private bool IsManager => !Context.User.IsGuest && Role == "Manager";

        private bool IsAgent => !Context.User.IsGuest && Role == "Agent";

        private bool IsCustomer => !Context.User.IsGuest && Role == "Customer";

        private static string FormatDate(string value) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ?
                date.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture) : "-";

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
            page.ExtendDocument(DQL("{'NavDashboard':@Dashboard,'NavTickets':'Tickets','Logout':'Logout','Me':@Me}",
                                    IsManager ? "Dashboard" : null,
                                    Html($"{Context.User.Name} ({Role})")));

        #endregion

        #region Tickets

        private Ticket GetTicket(uint docID) => DocsWhere("Tickets", docID).SelectOne<Ticket>();

        // Customer sees own tickets, agent sees assigned tickets, manager sees everything
        private bool CanSee(Ticket ticket) =>
            IsManager ||
            IsAgent && ticket.AssignedTo == Context.User.Name ||
            IsCustomer && ticket.Customer == Context.User.Name;

        private List<(uint ID, Ticket Ticket)> GetTickets() =>
            DocsOf("Tickets").GetDocIDs()
                             .Select(x => (ID: x, Ticket: GetTicket(x)))
                             .Where(x => CanSee(x.Ticket))
                             .OrderByDescending(x => x.ID)
                             .ToList();

        private static object GetTicketRow((uint ID, Ticket Ticket) item) =>
            new
            {
                ID = item.ID,
                item.Ticket.Number,
                Subject = Html(item.Ticket.Subject),
                Customer = Html(item.Ticket.Customer),
                Agent = GetAgentName(item.Ticket),
                item.Ticket.Priority,
                TicketStatus = item.Ticket.Status,
                CreatedOn = FormatDate(item.Ticket.CreatedOn),
                OpenTicket = "Open"
            };

        private static string GetAgentName(Ticket ticket) =>
            string.IsNullOrEmpty(ticket.AssignedTo) ? "Not assigned" : Html(ticket.AssignedTo);

        // Status moves only forward, Closed is available only after Resolved
        private static string GetNextStatus(string status) =>
            status switch
            {
                "New" => "InProgress",
                "InProgress" => "Resolved",
                "Resolved" => "Closed",
                _ => null
            };

        private bool CanMoveStatus(Ticket ticket) =>
            !IsCustomer && CanSee(ticket) && GetNextStatus(ticket.Status) != null;

        private bool CanAssign(Ticket ticket) => IsManager && ticket.Status != "Closed";

        private bool CanReply(Ticket ticket) => CanSee(ticket) && ticket.Status != "Closed";

        #endregion

        #region Screens

        private bool Dashboard()
        {
            if (!IsManager)
                return Tickets();

            CloseAllForms();

            var tickets = GetTickets();

            bool IsUnassigned(Ticket ticket) => string.IsNullOrEmpty(ticket.AssignedTo) && ticket.Status != "Closed";

            return AddNavigation(FirstDocOf("Dashboard").ToCollection().ExtendDocument(new
            {
                CountOpen = tickets.Count(x => x.Ticket.Status == "New"),
                CountInProgress = tickets.Count(x => x.Ticket.Status == "InProgress"),
                CountResolved = tickets.Count(x => x.Ticket.Status == "Resolved"),
                CountUnassigned = tickets.Count(x => IsUnassigned(x.Ticket))
            }
            .ToJson()))
            .MergeToArrayPath(tickets.Where(x => IsUnassigned(x.Ticket)).Select(GetTicketRow), "Rows")
            .OpenForm();
        }

        private bool Tickets()
        {
            CloseAllForms();

            var filters = new[] { "All", "New", "InProgress", "Resolved", "Closed" }
                .Select(x => new
                {
                    SetFilter = x,
                    Active = x == _statusFilter ? "active" : "inactive"
                });

            var rows = GetTickets().Where(x => _statusFilter == "All" || _statusFilter == x.Ticket.Status)
                                   .Select(GetTicketRow);

            return AddNavigation(new
            {
                AddTicket = IsCustomer ? "New ticket" : null
            }
            .ToCollection("TicketList"))
            .MergeToArrayPath(filters, "Filters")
            .MergeToArrayPath(rows, "Rows")
            .SetUIDimension("{'Layout':'Tickets','IsRawPage':true}")
            .OpenForm();
        }

        private bool OpenTicket(uint ticketID)
        {
            var ticket = GetTicket(ticketID);

            if (!CanSee(ticket))
                return AccessDenied();

            CloseAllForms();

            _ticketID = ticketID;

            var messages = (ticket.Messages ?? new List<TicketMessage>()).Select(x => new
            {
                Author = Html(x.Author),
                Text = Html(x.Text),
                OnDate = FormatDate(x.OnDate)
            });

            return AddNavigation(FirstDocOf("TicketDetail").ToCollection().ExtendDocument(new
            {
                ticket.Number,
                Subject = Html(ticket.Subject),
                Description = Html(ticket.Description),
                CreatedOn = FormatDate(ticket.CreatedOn),
                Customer = Html(ticket.Customer),
                AssignedTo = ticket.AssignedTo ?? "",
                Agent = GetAgentName(ticket),
                ticket.Priority,
                TicketStatus = ticket.Status,
                Assign = CanAssign(ticket) ? "Assign" : null,
                SendReply = CanReply(ticket) ? "Send reply" : null,
                NextStatus = !CanMoveStatus(ticket) ? null : ticket.Status switch
                {
                    "New" => "Start work",
                    "InProgress" => "Mark as resolved",
                    _ => "Close ticket"
                }
            }
            .ToJson()))
            .MergeToArrayPath(messages, "Conversation")
            .OpenForm();
        }

        #endregion

        #region Actions

        private bool AccessDenied() => MessageBox("This action is not available.", "Access denied");

        private bool AddTicket() =>
            !IsCustomer ? AccessDenied() :
                          CreateNewDocFor("NewTicket", "Tickets").OpenForm(onSave: result =>
                          {
                              DocsWhere("Tickets", result.TargetDocID).Update("{'Number':@Number}", $"T-{result.TargetDocID:0000}");

                              OpenTicket(result.TargetDocID);
                          });

        private bool MoveStatus()
        {
            var ticket = GetTicket(_ticketID);

            if (!CanMoveStatus(ticket))
                return AccessDenied();

            DocsWhere("Tickets", _ticketID).Update("{'Status':@Status}", GetNextStatus(ticket.Status));

            return OpenTicket(_ticketID);
        }

        private bool Assign(EventInfo info)
        {
            var agent = info.FindFirstValue("AssignedTo");

            if (string.IsNullOrEmpty(agent))
                return MessageBox("Choose an agent first.", "Assign");

            if (!CanAssign(GetTicket(_ticketID)) || !GetAgents().Contains(agent))
                return AccessDenied();

            DocsWhere("Tickets", _ticketID).Update("{'AssignedTo':@Agent}", agent);

            return OpenTicket(_ticketID);
        }

        private bool SendReply(EventInfo info)
        {
            var text = info.FindFirstValue("Reply");

            if (string.IsNullOrWhiteSpace(text))
                return MessageBox("Write a reply first.", "Reply");

            if (!CanReply(GetTicket(_ticketID)))
                return AccessDenied();

            DocsWhere("Tickets", _ticketID)
                .Update("{'Messages':[Add,{'Author':@Author,'OnDate':@Date,'Text':@Text}]}",
                        Context.User.Name,
                        GetNowDate(),
                        text);

            return OpenTicket(_ticketID);
        }

        private bool SetFilter(EventInfo info)
        {
            _statusFilter = info.AttrValue.ToString();

            return Tickets();
        }

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "OpenTicket" => OpenTicket(GetRowID(info, "Rows")),
                "SetFilter"  => SetFilter(info),
                "AddTicket"  => AddTicket(),
                "NextStatus" => MoveStatus(),
                "Assign"     => Assign(info),
                "SendReply"  => SendReply(info),
                _ => base.OnEventDimension(info)
            };

        #endregion

        #region Dimensions

        private List<string> GetAgents() => DocsWhere("Users", "{'Role':'Agent'}").Values("{'Name':$}");

        public override List<string> OnEnumDimension(EnumInfo info) =>
            info.Variable switch
            {
                "Agents" => GetAgents().Prepend("").ToList(),
                _ => base.OnEnumDimension(info)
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
                "Tickets" => Tickets(),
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
