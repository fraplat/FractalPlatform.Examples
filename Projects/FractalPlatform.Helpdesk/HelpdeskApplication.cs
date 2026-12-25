using System;
using System.Collections.Generic;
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
        private static readonly List<string> _statuses = new() { "New", "InProgress", "Resolved", "Closed" };

        private bool _isNew;

        // Customer sees own tickets, agent sees assigned tickets, manager sees everything
        private bool Tickets()
        {
            var tickets = Context.User.HasRole("Manager") ? DocsOf("Tickets") :
                          Context.User.HasRole("Agent") ? DocsWhere("Tickets", "{'AssignedTo':@UserName}") :
                                                          DocsWhere("Tickets", "{'Customer':@UserName}");

            return tickets.Any() ? tickets.OpenForm() : MessageBox("There are no tickets yet.");
        }

        // A list behind a form does not see changes made by queries
        private bool ReopenTickets()
        {
            CloseAllForms();
            OnLogin(null);

            return Tickets();
        }

        private bool NewTicket()
        {
            _isNew = true;

            return CreateNewDocFor("Tickets", "Tickets")
                .SetDocument("{'Subject':'','Description':'','Priority':'Normal','Customer':@Customer,'CreatedOn':@Date,'AssignedTo':'','Status':'New'}",
                             Context.User.Name,
                             GetNowDate())
                .ExtendUIDimension("{'AssignedTo':{'Visible':false},'Status':{'Visible':false}}")
                .OpenForm(onClose: result => _isNew = false);
        }

        private bool Reply(uint ticketID) =>
            FirstDocOf("NewReply").ToCollection().OpenForm(onSave: result =>
            {
                DocsWhere("Tickets", ticketID).Update("{'Messages':[Add,{'Author':@UserName,'OnDate':@Now,'Text':@Text}]}",
                                                      result.FindFirstValue("Text"));
                CloseForm(); // the ticket is opened again to show the reply
                DocsWhere("Tickets", ticketID).OpenForm(onSave: x => ReopenTickets());
            });

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "Tickets" => Tickets(),
                "NewTicket" => NewTicket(),
                "Reply" => Reply(info.DocID),
                _ => base.OnEventDimension(info)
            };

        // While a new ticket is filled in, formulas get ID of the first stored one.
        // While any user filters a list, info.Collection gives only found values, so the stored ticket is read
        private string GetStatus(uint ticketID) =>
            _isNew ? null : DocsWhere("Tickets", ticketID).Value("{'Status':$}");

        private bool CanWrite(SecurityInfo info, Func<string, bool> rule)
        {
            if (info.OperationType == OperationType.Read)
                return true;

            var status = GetStatus(info.DocID);

            return string.IsNullOrEmpty(status) || rule(status); // no status: the ticket is being created
        }

        public override bool OnSecurityDimension(SecurityInfo info) =>
            info.Variable switch
            {
                "CanEdit" => CanWrite(info, status => status == "New" && Context.User.HasRole("Customer")),
                "CanAssign" => CanWrite(info, status => status != "Closed" && Context.User.HasRole("Manager")),
                "CanMoveStatus" => CanWrite(info, status => !Context.User.HasRole("Customer")),
                "CanReply" => GetStatus(info.DocID) != "Closed",
                _ => base.OnSecurityDimension(info)
            };

        public override List<string> OnEnumDimension(EnumInfo info) =>
            info.Variable switch
            {
                "Agents" => DocsWhere("Users", "{'Roles':[Any,'Agent']}").Values("{'Name':$}").Prepend("").ToList(),
                "NextStatuses" => _statuses.Skip(Math.Max(0, _statuses.IndexOf(GetStatus(info.DocID))))
                                           .Take(2)
                                           .ToList(),
                _ => base.OnEnumDimension(info)
            };

        public override object OnComputedDimension(ComputedInfo info) =>
            info.Variable switch
            {
                "CountStatus" => DocsWhere("Tickets", "{'Status':@Status}", info.AttrPath.LastPath).Count(),
                "CountUnassigned" => DocsWhere("Tickets", "{'AssignedTo':'','Status':Not('Closed')}").Count(),
                "NoTagsOrQuotes" => !info.AttrValue.ToString().Any("<\"".Contains), // standard forms print values as is
                "NoTags" => !info.AttrValue.ToString().Contains('<'),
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
