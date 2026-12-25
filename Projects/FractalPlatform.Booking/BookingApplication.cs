using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
using FractalPlatform.Common;
using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;

namespace FractalPlatform.Booking
{
    public class BookingApplication : DashboardApplication
    {
        private const int BookingDays = 14;       // how far ahead a visit can be booked
        private const int SlotStepMin = 15;       // free time is offered with this step
        private const int PaymentTimeoutMin = 35; // the provider requires at least 30 minutes
        private const int HoldTimeoutMin = 45;    // not paid booking keeps the slot longer than the payment lives

        private bool _isNew;

        private class Service
        {
            public string DurationMin { get; set; }
            public string Price { get; set; }
            public string Deposit { get; set; }
        }

        private class WorkingPeriod
        {
            public string DayOfWeek { get; set; }
            public string From { get; set; }
            public string To { get; set; }
        }

        private class Barber
        {
            public List<WorkingPeriod> WorkingHours { get; set; }
        }

        private class Visit
        {
            public string Name { get; set; }
            public string Phone { get; set; }
            public string Service { get; set; }
            public string Barber { get; set; }
            public string Date { get; set; }
            public string Time { get; set; }
            public string DurationMin { get; set; }
            public string Status { get; set; }
            public string CreatedOn { get; set; }
            public string PaymentSession { get; set; }
        }

        private static double ToNumber(string value) =>
            double.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var result) ? result : 0;

        private static DateTime ToDate(string value) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var result) ? result : DateTime.MinValue;

        private static DateTime GetStart(Visit visit) => ToDate(visit.Date).Date + ToDate(visit.Time).TimeOfDay;

        private static DateTime GetEnd(Visit visit) => GetStart(visit).AddMinutes(ToNumber(visit.DurationMin));

        private static string FormatDate(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string FormatTime(DateTime value) => value.ToString("HH:mm", CultureInfo.InvariantCulture);

        // While any user filters a list, info.Collection gives only found values, so formulas read the stored booking too
        private Visit GetVisit(uint bookingID) => DocsWhere("Bookings", bookingID).SelectOne<Visit>();

        // Not paid booking keeps the slot only for the time of payment
        private bool IsHoldExpired(Visit visit) =>
            visit.Status == "Pending" && ToDate(visit.CreatedOn).AddMinutes(HoldTimeoutMin) < GetNowDate();

        private IEnumerable<Visit> GetActiveVisits(string barber) =>
            DocsWhere("Bookings", "{'Barber':@Barber}", barber)
                .Select<Visit>()
                .Where(x => x.Status != "Cancelled" && !IsHoldExpired(x));

        // Free slots are working hours of the barber minus active bookings, the whole service has to fit in
        private List<DateTime> GetFreeSlots(string service, string barber)
        {
            var duration = ToNumber(DocsWhere("Services", "{'Name':@Name}", service).Value("{'DurationMin':$}"));

            if (duration <= 0)
                return new List<DateTime>();

            var visits = GetActiveVisits(barber).ToList();
            var workingHours = DocsWhere("Barbers", "{'Name':@Name}", barber).SelectOne<Barber>()?.WorkingHours ?? new List<WorkingPeriod>();

            IEnumerable<DateTime> GetSlots(DateTime day, WorkingPeriod period)
            {
                for (var start = day.AddHours(ToNumber(period.From));
                     start.AddMinutes(duration) <= day.AddHours(ToNumber(period.To));
                     start = start.AddMinutes(SlotStepMin))
                {
                    if (start > GetNowDate() && !visits.Any(x => GetStart(x) < start.AddMinutes(duration) && start < GetEnd(x)))
                        yield return start;
                }
            }

            return Enumerable.Range(0, BookingDays)
                             .Select(x => GetNowDate().Date.AddDays(x))
                             .SelectMany(day => workingHours.Where(x => x.DayOfWeek == day.DayOfWeek.ToString())
                                                            .SelectMany(x => GetSlots(day, x)))
                             .Distinct()
                             .OrderBy(x => x)
                             .ToList();
        }

        #region Public screens

        private bool Home() =>
            new { NewBooking = DocsOf("Services").Any() && DocsOf("Barbers").Any() ? "Book a visit" : null }
                .ToCollection("Home")
                .SetToArrayPath(DocsOf("Services").ToStorage("{'Name':$,'DurationMin':$,'Price':$,'Deposit':$}"), "Services")
                .SetToArrayPath(DocsOf("Barbers").ToStorage("{'Name':$,'Photo':$}"), "Barbers")
                .SetUIDimension("{'Layout':'Home','IsRawPage':true}")
                .OpenForm();

        private bool NewBooking() =>
            FirstDocOf("NewBooking").ToCollection().OpenForm(onSave: result =>
            {
                var visit = result.Collection.GetFirstDoc().SelectOne<Visit>();

                // The slot could be taken while the client was filling the form
                if (GetFreeSlots(visit.Service, visit.Barber).Contains(GetStart(visit)))
                {
                    AddBooking(visit);
                }
                else
                {
                    MessageBox("This time is not free. Please choose another one.",
                               "Booking",
                               MessageBoxButtonType.Ok,
                               onClose: x => NewBooking());
                }
            });

        private bool AddBooking(Visit visit)
        {
            var service = DocsWhere("Services", "{'Name':@Name}", visit.Service).SelectOne<Service>();
            var accessKey = Guid.NewGuid().ToString("N");

            var (session, url) = Integrations.IsTestMode(this) ?
                (null, null) :
                Integrations.CreatePayment(this,
                                           $"Deposit: {visit.Service}",
                                           (decimal)ToNumber(service.Deposit),
                                           $"Confirm-{accessKey}",
                                           DateTime.Now.AddMinutes(PaymentTimeoutMin));

            if (!Integrations.IsTestMode(this) && (string.IsNullOrEmpty(session) || string.IsNullOrEmpty(url)))
                return MessageBox("Online payment is not available now, the visit is not booked. Please try again later.");

            var bookingID = AddDoc("Bookings", new
            {
                ClientName = visit.Name,
                Phone = NormalizePhone(visit.Phone),
                visit.Service,
                visit.Barber,
                Date = FormatDate(GetStart(visit)),
                Time = FormatTime(GetStart(visit)),
                DurationMin = ToNumber(service.DurationMin),
                Price = ToNumber(service.Price),
                Deposit = ToNumber(service.Deposit),
                Currency = Integrations.GetCurrency(this),
                Status = "Pending",
                DepositPaid = false,
                ReminderSent = false,
                CreatedOn = GetNowDate(),
                AccessKey = accessKey,
                PaymentSession = session ?? "",
                PaymentUrl = url ?? ""
            }
            .ToJson());

            return OpenBooking(bookingID);
        }

        private bool OpenBooking(uint bookingID)
        {
            var visit = GetVisit(bookingID);
            var canPay = visit.Status == "Pending" && !IsHoldExpired(visit);
            var isTestMode = Integrations.IsTestMode(this);

            return DocsWhere("Bookings", bookingID)
                       .ExtendUIDimension(DQL("{'Layout':'Booking','IsRawPage':true,'Status':{'ReadOnly':true},'PaymentUrl':{'Visible':@CanPay},'PayDeposit':{'Visible':@IsTestPayment}}",
                                              canPay && !isTestMode,
                                              canPay && isTestMode))
                       .OpenForm();
        }

        private bool PayDeposit(uint bookingID)
        {
            SetPaid(bookingID);
            CloseForm();

            return OpenBooking(bookingID);
        }

        // The client returns from the payment page by a link with the secret key of the booking
        private bool ConfirmBooking(string accessKey)
        {
            var booking = DocsWhere("Bookings", "{'AccessKey':@AccessKey}", accessKey);

            if (!booking.Any())
                return Home();

            var bookingID = booking.GetFirstID(); // the query object gives another document after the next query

            CheckPayment(bookingID);

            return OpenBooking(bookingID);
        }

        #endregion

        #region Payment and reminders

        private bool SetPaid(uint bookingID) => DocsWhere("Bookings", bookingID).Update("{'Status':'Paid','DepositPaid':true}");

        // Returns false when it is not known whether the deposit is paid
        private bool CheckPayment(uint bookingID)
        {
            var visit = GetVisit(bookingID);

            if (visit.Status != "Pending" || string.IsNullOrEmpty(visit.PaymentSession))
                return true;

            var isPaid = Integrations.IsPaid(this, visit.PaymentSession);

            if (isPaid == true)
            {
                SetPaid(bookingID);
            }

            return isPaid != null;
        }

        // Runs every hour: confirms or releases not paid bookings and sends reminders for tomorrow
        public override bool OnTimerDimension(TimerInfo info)
        {
            foreach (var bookingID in DocsWhere("Bookings", "{'Status':'Pending'}").GetDocIDs())
            {
                if (CheckPayment(bookingID) && IsHoldExpired(GetVisit(bookingID)))
                {
                    DocsWhere("Bookings", bookingID).Update("{'Status':'Cancelled'}");
                }
            }

            foreach (var bookingID in DocsWhere("Bookings", "{'Status':'Paid','ReminderSent':false}").GetDocIDs())
            {
                var visit = GetVisit(bookingID);

                if (GetStart(visit).Date == GetNowDate().Date.AddDays(1) &&
                    Integrations.SendSms(this,
                                         visit.Phone,
                                         $"Reminder: {visit.Service} with {visit.Barber} tomorrow at {FormatTime(GetStart(visit))}."))
                {
                    DocsWhere("Bookings", bookingID).Update("{'ReminderSent':true}");
                }
            }

            return true;
        }

        #endregion

        #region Staff screens

        private bool Open(WantQuery docs) => docs.Any() ? docs.OpenForm() : MessageBox("Nothing here yet.");

        // Barber sees own visits only, owner sees everything
        private bool Visits(int? day)
        {
            var visits = Context.User.HasRole("Owner") ? DocsOf("Bookings") :
                                                         DocsWhere("Bookings", "{'Barber':@Barber}", Context.User.Name);

            return Open(day == null ? visits : visits.AndWhere("{'Date':@Date}", FormatDate(GetNowDate().AddDays(day.Value))));
        }

        // A list behind a form does not see changes made by queries
        private bool ReopenList(string collName)
        {
            CloseAllForms();
            OnLogin(null);

            return Open(DocsOf(collName));
        }

        private bool NewDoc(string collName, string json)
        {
            _isNew = true;

            return CreateNewDocFor(collName, collName).SetDocument(json).OpenForm(onClose: result => _isNew = false);
        }

        private bool Remove(EventInfo info) =>
            MessageBoxYesNo("Delete this document? Booked visits stay in the schedule.", "Delete", onSave: result =>
            {
                DelDoc(info.Collection.Name, info.DocID);
                ReopenList(info.Collection.Name);
            });

        #endregion

        #region Dimensions

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "NewBooking" => NewBooking(),
                "PayDeposit" => PayDeposit(info.DocID),
                "Today" => Visits(0),
                "Tomorrow" => Visits(1),
                "AllVisits" => Visits(null),
                "Services" => Open(DocsOf("Services")),
                "NewService" => NewDoc("Services", "{'Name':'','DurationMin':30,'Price':20,'Deposit':5}"),
                "Barbers" => Open(DocsOf("Barbers")),
                "NewBarber" => NewDoc("Barbers", "{'Name':'','Photo':'','WorkingHours':[{'DayOfWeek':'Monday','From':9,'To':17}]}"),
                "Remove" => Remove(info),
                _ => base.OnEventDimension(info)
            };

        public override bool OnSecurityDimension(SecurityInfo info)
        {
            return info.Variable switch
            {
                "CanPayInTestMode" => Integrations.IsTestMode(this) && GetVisit(info.DocID) is { Status: "Pending" } visit && !IsHoldExpired(visit),
                "CanRemoveBarber" => !GetActiveVisits(DocsWhere("Barbers", info.DocID).Value("{'Name':$}")).Any(x => GetEnd(x) > GetNowDate()),
                _ => base.OnSecurityDimension(info)
            };
        }

        // Bookings and logins refer to services and barbers by name
        public override bool OnChangeDimension(ChangeInfo info)
        {
            if (info.ChangeName == "RenameService")
                return DocsWhere("Bookings", "{'Service':@OldName}", info.BeforeValue).Update("{'Service':@NewName}", info.AfterValue);

            DocsWhere("Users", "{'Name':@OldName,'Roles':[Any,'Barber']}", info.BeforeValue).Update("{'Name':@NewName}", info.AfterValue);

            return DocsWhere("Bookings", "{'Barber':@OldName}", info.BeforeValue).Update("{'Barber':@NewName}", info.AfterValue);
        }

        private static List<string> GetNextStatuses(string status) =>
            status switch
            {
                null => new() { "Pending" },
                "Pending" => new() { "Pending", "Paid", "Cancelled" },
                "Paid" => new() { "Paid", "Completed", "Cancelled", "NoShow" },
                _ => new() { status }
            };

        public override List<string> OnEnumDimension(EnumInfo info)
        {
            string GetValue(string attrName) => info.Collection.GetDoc(info.DocID).Value("{'" + attrName + "':$}");

            List<DateTime> GetSlots() => GetFreeSlots(GetValue("Service"), GetValue("Barber"));

            return info.Variable switch
            {
                "Services" or "Barbers" => DocsOf(info.Variable).Values("{'Name':$}").OrderBy(x => x).ToList(),
                "FreeDates" => GetSlots().Select(FormatDate).Distinct().ToList(),
                "FreeTimes" => GetSlots().Where(x => x.Date == ToDate(GetValue("Date")).Date).Select(FormatTime).ToList(),
                "NextStatuses" => GetNextStatuses(DocsWhere("Bookings", info.DocID).Value("{'Status':$}")),
                _ => base.OnEnumDimension(info)
            };
        }

        private static string NormalizePhone(string value) => new string(value.Where(x => !" -()".Contains(x)).ToArray());

        private static bool IsPhone(string value) =>
            value.StartsWith("+") && value.Length >= 10 && value.Length <= 16 && value.Skip(1).All(char.IsAsciiDigit);

        // IsUnique does not see other documents in the form of a new one. Names are shown in lists, quotes break them
        private bool IsUnique(ComputedInfo info) =>
            !info.AttrValue.ToString().Any("<\"'".Contains) &&
            !(_isNew && DocsWhere(info.Collection.Name, "{'Name':@Name}", info.AttrValue).Any());

        // Barber signs in by name, so it can not be the name of the owner or a role
        private bool IsBarberName(string value) =>
            !new[] { "Owner", "Barber", "Guest", "System" }.Contains(value, StringComparer.OrdinalIgnoreCase) &&
            !DocsWhere("Users", "{'Roles':[Any,'Owner']}").Values("{'Name':$}").Contains(value, StringComparer.OrdinalIgnoreCase);

        private string GetMessage(Visit visit) =>
            visit.Status switch
            {
                "Paid" => "You are booked. We will send an SMS one day before the visit.",
                "Completed" => "Thank you for the visit",
                "Pending" when !IsHoldExpired(visit) => "Pay the deposit to confirm the visit. The time is kept for you for 30 minutes.",
                _ => "This booking is no longer active. Please book another time."
            };

        public override object OnComputedDimension(ComputedInfo info)
        {
            var value = info.AttrValue.ToString();

            return info.Variable switch
            {
                "Message" => GetMessage(GetVisit(info.DocID)),
                "Deposit" => ToNumber(value) <= ToNumber(info.FindFirstValue("Price")),
                "UniqueBarberWithoutQuotes" => IsUnique(info) && IsBarberName(value),
                "Phone" => IsPhone(NormalizePhone(value)),
                "PhotoUrl" => value == "" || value.StartsWith("https://") && !value.Any("\"'<>".Contains),
                "NoTagsOrQuotes" => !value.Any("<\"".Contains), // pages print values as is
                "UniqueWithoutQuotes" => IsUnique(info),
                _ => base.OnComputedDimension(info)
            };
        }

        #endregion

        public override void OnLogin(FormResult result) => FirstDocOf("Dashboard").OpenForm();

        public override void OnStart()
        {
            var tag = Context.UrlTag ?? "";

            if (tag.StartsWith("Confirm-"))
            {
                ConfirmBooking(tag.Substring("Confirm-".Length));
            }
            else if (tag != "Schedule")
            {
                Home();
            }
            else if (TryAutoLogin())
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
