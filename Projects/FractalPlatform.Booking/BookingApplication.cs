using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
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

        // Data collected by the wizard
        private string _service;
        private string _barber;
        private string _date;
        private string _time;

        private uint _bookingID;
        private uint _barberID;
        private DateTime? _day;

        private class Service
        {
            public string Name { get; set; }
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
            public string Name { get; set; }
            public string Photo { get; set; }
            public List<WorkingPeriod> WorkingHours { get; set; }
        }

        private class Visit
        {
            public string ClientName { get; set; }
            public string Phone { get; set; }
            public string Service { get; set; }
            public string Barber { get; set; }
            public string Date { get; set; }
            public string Time { get; set; }
            public string DurationMin { get; set; }
            public string Price { get; set; }
            public string Deposit { get; set; }
            public string Status { get; set; }
            public string ReminderSent { get; set; }
            public string CreatedOn { get; set; }
            public string AccessKey { get; set; }
            public string PaymentSession { get; set; }
            public string PaymentUrl { get; set; }
            public DateTime Start => ToDate(Date).Date + ToTime(Time);
            public DateTime End => Start.AddMinutes((double)ToDecimal(DurationMin));
        }

        #region Helpers

        private string Role => DocsWhere("Users", "{'Name':@UserName}").Value("{'Role':$}");

        private bool IsOwner => !Context.User.IsGuest && Role == "Owner";

        private bool IsBarber => !Context.User.IsGuest && Role == "Barber";

        private static bool TryDecimal(string value, out decimal result) =>
            decimal.TryParse(value?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out result);

        private static decimal ToDecimal(string value) => TryDecimal(value, out var result) ? result : 0;

        private static bool TryDate(string value, out DateTime result) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);

        private static DateTime ToDate(string value) => TryDate(value, out var result) ? result : DateTime.MinValue;

        private static TimeSpan ToTime(string value) => ToDate(value).TimeOfDay;

        private static string FormatDate(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        private static string FormatTime(DateTime value) => value.ToString("HH:mm", CultureInfo.InvariantCulture);

        private static string FormatVisit(DateTime value) => value.ToString("ddd, dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

        private string FormatMoney(string value) =>
            $"{ToDecimal(value).ToString("N2", CultureInfo.InvariantCulture)} {Integrations.GetCurrency(this)}";

        // Layout aliases print values as is, so user text is escaped here
        private static string Html(string value) =>
            (value ?? "").Replace("&", "&amp;")
                         .Replace("<", "&lt;")
                         .Replace(">", "&gt;")
                         .Replace("\"", "&quot;")
                         .Replace("'", "&#39;");

        private static uint GetRowID(EventInfo info) =>
            uint.Parse(info.Collection
                           .GetWhere(info.AttrPath)
                           .Value("{'Rows':[{'ID':$}]}"));

        private Collection NewStaffPage(string layout, object page) =>
            page.ToCollection(layout)
                .ExtendDocument(DQL("{'NavSchedule':'Schedule','NavServices':@Services,'NavBarbers':@Barbers,'Logout':'Logout','Me':@Me}",
                                    IsOwner ? "Services" : null,
                                    IsOwner ? "Barbers" : null,
                                    Html($"{Context.User.Name} ({Role})")))
                .SetUIDimension("{'Layout':'" + layout + "','IsRawPage':true}");

        private bool AccessDenied() => MessageBox("This action is not available.", "Access denied");

        #endregion

        #region Data

        private List<(uint ID, Service Service)> GetServices() =>
            DocsOf("Services").GetDocIDs()
                              .Select(x => (ID: x, Service: DocsWhere("Services", x).SelectOne<Service>()))
                              .OrderBy(x => x.Service.Name)
                              .ToList();

        private List<(uint ID, Barber Barber)> GetBarbers() =>
            DocsOf("Barbers").GetDocIDs()
                             .Select(x => (ID: x, Barber: DocsWhere("Barbers", x).SelectOne<Barber>()))
                             .OrderBy(x => x.Barber.Name)
                             .ToList();

        private Visit GetVisit(uint bookingID) => DocsWhere("Bookings", bookingID).SelectOne<Visit>();

        private List<(uint ID, Visit Visit)> GetVisits() =>
            DocsOf("Bookings").GetDocIDs()
                              .Select(x => (ID: x, Visit: GetVisit(x)))
                              .OrderBy(x => x.Visit.Start)
                              .ToList();

        // Not paid booking keeps the slot only for the time of payment
        private bool IsHoldExpired(Visit visit) =>
            visit.Status == "Pending" && ToDate(visit.CreatedOn).AddMinutes(HoldTimeoutMin) < GetNowDate();

        private bool IsActive(Visit visit) =>
            visit.Status == "Paid" || visit.Status == "Pending" && !IsHoldExpired(visit);

        private bool HasFutureVisits(Func<Visit, bool> filter) =>
            GetVisits().Any(x => IsActive(x.Visit) && x.Visit.End > GetNowDate() && filter(x.Visit));

        #endregion

        #region Free slots

        // Free slots are working hours of the barber minus active bookings, the whole service has to fit in
        private List<DateTime> GetFreeSlots()
        {
            var service = GetServices().Select(x => x.Service).FirstOrDefault(x => x.Name == _service);
            var barber = GetBarbers().Select(x => x.Barber).FirstOrDefault(x => x.Name == _barber);
            var slots = new List<DateTime>();

            if (service == null || barber?.WorkingHours == null || ToDecimal(service.DurationMin) <= 0)
                return slots;

            var now = GetNowDate();
            var duration = TimeSpan.FromMinutes((double)ToDecimal(service.DurationMin));

            var visits = GetVisits().Select(x => x.Visit)
                                    .Where(x => x.Barber == _barber && x.Status != "Cancelled" && !IsHoldExpired(x))
                                    .ToList();

            for (var day = now.Date; day < now.Date.AddDays(BookingDays); day = day.AddDays(1))
            {
                foreach (var period in barber.WorkingHours.Where(x => x.DayOfWeek == day.DayOfWeek.ToString()))
                {
                    var periodEnd = day + ToTime(period.To);

                    for (var start = day + ToTime(period.From); start + duration <= periodEnd; start = start.AddMinutes(SlotStepMin))
                    {
                        if (start > now && !visits.Any(x => x.Start < start + duration && start < x.End))
                        {
                            slots.Add(start);
                        }
                    }
                }
            }

            return slots.Distinct()
                        .OrderBy(x => x)
                        .ToList();
        }

        private List<string> GetFreeDates() =>
            GetFreeSlots().Select(x => FormatDate(x))
                          .Distinct()
                          .ToList();

        private List<string> GetFreeTimes() =>
            GetFreeSlots().Where(x => FormatDate(x) == _date)
                          .Select(x => FormatTime(x))
                          .ToList();

        #endregion

        #region Public screens

        private bool Home()
        {
            CloseAllForms();

            var services = GetServices();
            var barbers = GetBarbers();

            return new
            {
                StartBooking = services.Any() && barbers.Any() ? "Book" : null
            }
            .ToCollection("Home")
            .SetUIDimension("{'Layout':'Home','IsRawPage':true}")
            .MergeToArrayPath(services.Select(x => new
            {
                Name = Html(x.Service.Name),
                Duration = $"{x.Service.DurationMin} min",
                Price = FormatMoney(x.Service.Price),
                Deposit = FormatMoney(x.Service.Deposit)
            }), "PriceList")
            .MergeToArrayPath(barbers.Select(x => new
            {
                Name = Html(x.Barber.Name),
                Photo = string.IsNullOrEmpty(x.Barber.Photo) ? null : Html(x.Barber.Photo),
                Letter = string.IsNullOrEmpty(x.Barber.Photo) ? Html(x.Barber.Name.Substring(0, 1)) : null
            }), "Team")
            .OpenForm();
        }

        private bool BookingWizard()
        {
            _service = _barber = _date = _time = null;

            return FirstDocOf("NewBooking").ToCollection().OpenForm(onSave: result =>
                AddBooking(result.FindFirstValue("ClientName"), result.FindFirstValue("Phone")));
        }

        private bool AddBooking(string clientName, string phone)
        {
            var service = GetServices().Select(x => x.Service).FirstOrDefault(x => x.Name == _service);

            // The slot could be taken while the client was filling the form
            if (service == null || !GetFreeTimes().Contains(_time))
            {
                return MessageBox("This time has just been taken. Please choose another one.",
                                  "Booking",
                                  MessageBoxButtonType.Ok,
                                  onClose: x => BookingWizard());
            }

            var accessKey = Guid.NewGuid().ToString("N");

            var bookingID = AddDoc("Bookings", new
            {
                ClientName = clientName,
                Phone = NormalizePhone(phone),
                Service = service.Name,
                Barber = _barber,
                Date = _date,
                Time = _time,
                DurationMin = ToDecimal(service.DurationMin),
                Price = ToDecimal(service.Price),
                Deposit = ToDecimal(service.Deposit),
                Status = "Pending",
                DepositPaid = false,
                ReminderSent = false,
                CreatedOn = GetNowDate(),
                AccessKey = accessKey,
                PaymentSession = "",
                PaymentUrl = ""
            }
            .ToJson());

            if (!Integrations.IsTestMode(this))
            {
                var payment = Integrations.CreatePayment(this,
                                                         $"Deposit: {service.Name}",
                                                         ToDecimal(service.Deposit),
                                                         $"Confirm-{bookingID}-{accessKey}",
                                                         DateTime.Now.AddMinutes(PaymentTimeoutMin));

                if (string.IsNullOrEmpty(payment.Session) || string.IsNullOrEmpty(payment.Url))
                {
                    DelDoc("Bookings", bookingID);

                    return MessageBox("Online payment is not available now, the visit is not booked. Please try again later.",
                                      "Booking",
                                      MessageBoxButtonType.Ok,
                                      onClose: x => Home());
                }

                DocsWhere("Bookings", bookingID).Update("{'PaymentSession':@Session,'PaymentUrl':@Url}",
                                                        payment.Session,
                                                        payment.Url);
            }

            return BookingConfirmation(bookingID);
        }

        private bool BookingConfirmation(uint bookingID)
        {
            CloseAllForms();

            _bookingID = bookingID;

            var visit = GetVisit(bookingID);
            var canPay = visit.Status == "Pending" && !IsHoldExpired(visit);

            var (title, hint) = visit.Status switch
            {
                "Paid" => ("You are booked", "The deposit is paid. We will send an SMS one day before the visit."),
                "Pending" when canPay => ("One step left", "Pay the deposit to confirm the visit. The time is kept for you for 30 minutes."),
                "Completed" => ("Thank you for the visit", "See you next time."),
                _ => ("The visit is not booked", "This booking is no longer active. Please book another time.")
            };

            return new
            {
                Title = title,
                Hint = hint,
                Service = Html(visit.Service),
                Barber = Html(visit.Barber),
                Visit = FormatVisit(visit.Start),
                Client = Html(visit.ClientName),
                Price = FormatMoney(visit.Price),
                Deposit = FormatMoney(visit.Deposit),
                PaymentUrl = canPay && !string.IsNullOrEmpty(visit.PaymentUrl) ? Html(visit.PaymentUrl) : null,
                PayTestDeposit = canPay && Integrations.IsTestMode(this) ? "Pay" : null
            }
            .ToCollection("BookingConfirmation")
            .SetUIDimension("{'Layout':'BookingConfirmation','IsRawPage':true}")
            .OpenForm();
        }

        // The client returns from the payment page by a link with the secret key of the booking
        private bool ConfirmBooking(string tag)
        {
            var parts = tag.Split('-');

            if (parts.Length != 3 ||
                !uint.TryParse(parts[1], out var bookingID) ||
                !DocsOf("Bookings").GetDocIDs().Contains(bookingID) ||
                GetVisit(bookingID).AccessKey != parts[2])
            {
                return Home();
            }

            CheckPayment(bookingID);

            return BookingConfirmation(bookingID);
        }

        #endregion

        #region Statuses

        private static bool CanMoveStatus(string from, string to) =>
            from switch
            {
                "Pending" => to == "Paid" || to == "Cancelled",
                "Paid" => to == "Completed" || to == "Cancelled" || to == "NoShow",
                _ => false
            };

        private bool MoveStatus(uint bookingID, string status)
        {
            if (!CanMoveStatus(GetVisit(bookingID).Status, status))
                return false;

            DocsWhere("Bookings", bookingID).Update("{'Status':@Status}", status);

            if (status == "Paid")
            {
                DocsWhere("Bookings", bookingID).Update("{'DepositPaid':true}");
            }

            return true;
        }

        // Returns false when it is not known whether the deposit is paid
        private bool CheckPayment(uint bookingID)
        {
            var visit = GetVisit(bookingID);

            if (visit.Status != "Pending" || string.IsNullOrEmpty(visit.PaymentSession))
                return true;

            var isPaid = Integrations.IsPaid(this, visit.PaymentSession);

            if (isPaid == true)
            {
                MoveStatus(bookingID, "Paid");
            }

            return isPaid != null;
        }

        private bool PayTestDeposit()
        {
            var visit = GetVisit(_bookingID);

            if (!Integrations.IsTestMode(this) || IsHoldExpired(visit) || !MoveStatus(_bookingID, "Paid"))
                return AccessDenied();

            return BookingConfirmation(_bookingID);
        }

        private bool SetStatus(uint bookingID, string status)
        {
            if (!CanSee(GetVisit(bookingID)) || !MoveStatus(bookingID, status))
                return AccessDenied();

            return Schedule();
        }

        private bool CancelVisit(uint bookingID) =>
            MessageBoxYesNo("Cancel this visit? The deposit is not refunded automatically.",
                            "Cancel visit",
                            onSave: result => SetStatus(bookingID, "Cancelled"));

        #endregion

        #region Staff screens

        // Barber sees own bookings only, owner sees everything
        private bool CanSee(Visit visit) => IsOwner || IsBarber && visit.Barber == Context.User.Name;

        private bool Schedule()
        {
            CloseAllForms();

            var day = _day ?? GetNowDate().Date;

            var rows = GetVisits().Where(x => CanSee(x.Visit) && x.Visit.Start.Date == day && !IsHoldExpired(x.Visit))
                                  .Select(x => new
                                  {
                                      x.ID,
                                      Period = $"{FormatTime(x.Visit.Start)} - {FormatTime(x.Visit.End)}",
                                      Client = Html(x.Visit.ClientName),
                                      Phone = Html(x.Visit.Phone),
                                      Service = Html(x.Visit.Service),
                                      Barber = Html(x.Visit.Barber),
                                      BookingStatus = x.Visit.Status == "NoShow" ? "No show" : x.Visit.Status,
                                      SetCompleted = CanMoveStatus(x.Visit.Status, "Completed") ? "Completed" : null,
                                      SetNoShow = CanMoveStatus(x.Visit.Status, "NoShow") ? "NoShow" : null,
                                      SetCancelled = CanMoveStatus(x.Visit.Status, "Cancelled") ? "Cancelled" : null
                                  })
                                  .ToList();

            return NewStaffPage("Schedule", new
            {
                Day = FormatDate(day),
                DayText = day.ToString("ddd, dd MMM yyyy", CultureInfo.InvariantCulture),
                PrevDay = "Previous",
                NextDay = "Next",
                ShowDay = "Show",
                EmptyText = rows.Any() ? null : "No visits on this day."
            })
            .MergeToArrayPath(rows, "Rows")
            .OpenForm();
        }

        private bool ShowDay(DateTime day)
        {
            _day = day.Date;

            return Schedule();
        }

        private bool Services()
        {
            if (!IsOwner)
                return Schedule();

            CloseAllForms();

            return NewStaffPage("Services", new
            {
                AddService = "Add service"
            })
            .MergeToArrayPath(GetServices().Select(x => new
            {
                x.ID,
                Name = Html(x.Service.Name),
                Duration = $"{x.Service.DurationMin} min",
                Price = FormatMoney(x.Service.Price),
                Deposit = FormatMoney(x.Service.Deposit),
                EditService = "Edit",
                DeleteService = "Delete"
            }), "Rows")
            .OpenForm();
        }

        private static string FormatPeriod(WorkingPeriod period) =>
            $"{period.DayOfWeek.Substring(0, 3)} {FormatTime(ToDate(period.From))}-{FormatTime(ToDate(period.To))}";

        private bool Barbers()
        {
            if (!IsOwner)
                return Schedule();

            CloseAllForms();

            return NewStaffPage("Barbers", new
            {
                AddBarber = "Add barber"
            })
            .MergeToArrayPath(GetBarbers().Select(x => new
            {
                x.ID,
                Name = Html(x.Barber.Name),
                Hours = x.Barber.WorkingHours?.Any() == true ? string.Join(", ", x.Barber.WorkingHours.Select(FormatPeriod)) : "Not set",
                OpenBarber = "Open"
            }), "Rows")
            .OpenForm();
        }

        private List<WorkingPeriod> GetWorkingHours() =>
            DocsWhere("Barbers", _barberID).SelectOne<Barber>().WorkingHours ?? new List<WorkingPeriod>();

        private bool OpenBarber(uint barberID)
        {
            if (!IsOwner)
                return AccessDenied();

            CloseAllForms();

            _barberID = barberID;

            return NewStaffPage("Barber", new
            {
                Name = Html(DocsWhere("Barbers", barberID).Value("{'Name':$}")),
                EditBarber = "Edit",
                DeleteBarber = "Delete",
                AddHours = "Add hours"
            })
            .MergeToArrayPath(GetWorkingHours().Select((x, i) => new
            {
                ID = i + 1,
                Day = x.DayOfWeek,
                TimeFrom = FormatTime(ToDate(x.From)),
                TimeTo = FormatTime(ToDate(x.To)),
                EditHours = "Edit",
                DeleteHours = "Delete"
            }), "Rows")
            .OpenForm();
        }

        #endregion

        #region Owner actions

        // Deposit can not be bigger than the price
        private void FixDeposit(uint serviceID)
        {
            var service = DocsWhere("Services", serviceID).SelectOne<Service>();

            if (ToDecimal(service.Deposit) > ToDecimal(service.Price))
            {
                DocsWhere("Services", serviceID).Update("{'Deposit':@Deposit}", ToDecimal(service.Price));
            }
        }

        private bool AddService() =>
            !IsOwner ? AccessDenied() :
                       CreateNewDocFor("NewService", "Services").OpenForm(onSave: result =>
                       {
                           FixDeposit(result.TargetDocID);

                           Services();
                       });

        private bool EditService(uint serviceID)
        {
            if (!IsOwner)
                return AccessDenied();

            var oldName = DocsWhere("Services", serviceID).Value("{'Name':$}");

            return DocsWhere("Services", serviceID).OpenForm(onSave: result =>
            {
                var newName = DocsWhere("Services", serviceID).Value("{'Name':$}");

                if (newName != oldName) // bookings refer to the service by name
                {
                    DocsWhere("Bookings", "{'Service':@Service}", oldName).Update("{'Service':@Service}", newName);
                }

                FixDeposit(serviceID);

                Services();
            });
        }

        private bool DeleteService(uint serviceID)
        {
            if (!IsOwner)
                return AccessDenied();

            return MessageBoxYesNo("Delete this service? Booked visits stay in the schedule.",
                                   "Delete service",
                                   onSave: result =>
                                   {
                                       DelDoc("Services", serviceID);

                                       Services();
                                   });
        }

        private bool AddBarber() =>
            !IsOwner ? AccessDenied() :
                       CreateNewDocFor("NewBarber", "Barbers").OpenForm(onSave: result => OpenBarber(result.TargetDocID));

        private bool EditBarber()
        {
            if (!IsOwner)
                return AccessDenied();

            var barberID = _barberID;
            var oldName = DocsWhere("Barbers", barberID).Value("{'Name':$}");

            return DocsWhere("Barbers", barberID).OpenForm(onSave: result =>
            {
                var newName = DocsWhere("Barbers", barberID).Value("{'Name':$}");

                if (newName != oldName) // bookings and the login refer to the barber by name
                {
                    DocsWhere("Bookings", "{'Barber':@Barber}", oldName).Update("{'Barber':@Barber}", newName);
                    DocsWhere("Users", "{'Role':'Barber','Name':@Name}", oldName).Update("{'Name':@Name}", newName);
                }

                OpenBarber(barberID);
            });
        }

        private bool DeleteBarber()
        {
            if (!IsOwner)
                return AccessDenied();

            var barberID = _barberID;
            var name = DocsWhere("Barbers", barberID).Value("{'Name':$}");

            if (HasFutureVisits(x => x.Barber == name))
                return MessageBox("This barber has upcoming visits. Cancel them first.", "Delete barber");

            return MessageBoxYesNo("Delete this barber?",
                                   "Delete barber",
                                   onSave: result =>
                                   {
                                       DelDoc("Barbers", barberID);

                                       Barbers();
                                   });
        }

        private void SaveWorkingHours(uint barberID, IEnumerable<WorkingPeriod> periods)
        {
            var items = periods.OrderBy(x => ((int)Enum.Parse<DayOfWeek>(x.DayOfWeek) + 6) % 7) // week starts on Monday
                               .ThenBy(x => ToTime(x.From))
                               .ToList();

            var barber = DocsWhere("Barbers", barberID);

            barber.Delete("{'WorkingHours':[$]}");

            foreach (var item in items)
            {
                barber.Update("{'WorkingHours':[Add,{'DayOfWeek':@Day,'From':@TimeFrom,'To':@TimeTo}]}",
                              item.DayOfWeek,
                              FormatTime(ToDate(item.From)),
                              FormatTime(ToDate(item.To)));
            }
        }

        private bool EditHours(int index)
        {
            if (!IsOwner)
                return AccessDenied();

            var barberID = _barberID;
            var periods = GetWorkingHours();
            var form = FirstDocOf("NewWorkingHours").ToCollection();

            if (index >= 0)
            {
                form.ExtendDocument(DQL("{'DayOfWeek':@Day,'From':@TimeFrom,'To':@TimeTo}",
                                        periods[index].DayOfWeek,
                                        FormatTime(ToDate(periods[index].From)),
                                        FormatTime(ToDate(periods[index].To))));
            }

            return form.OpenForm(onSave: result =>
            {
                var period = new WorkingPeriod
                {
                    DayOfWeek = result.FindFirstValue("DayOfWeek"),
                    From = result.FindFirstValue("From"),
                    To = result.FindFirstValue("To")
                };

                if (!TryDate(period.From, out var timeFrom) ||
                    !TryDate(period.To, out var timeTo) ||
                    timeFrom.TimeOfDay >= timeTo.TimeOfDay)
                {
                    MessageBox("The end has to be later than the start.",
                               "Working hours",
                               MessageBoxButtonType.Ok,
                               onClose: x => EditHours(index));

                    return;
                }

                if (index >= 0)
                {
                    periods[index] = period;
                }
                else
                {
                    periods.Add(period);
                }

                SaveWorkingHours(barberID, periods);

                OpenBarber(barberID);
            });
        }

        private bool DeleteHours(int index)
        {
            if (!IsOwner)
                return AccessDenied();

            SaveWorkingHours(_barberID, GetWorkingHours().Where((x, i) => i != index));

            return OpenBarber(_barberID);
        }

        #endregion

        #region Events

        public override bool OnEventDimension(EventInfo info) =>
            info.Action switch
            {
                "StartBooking"   => BookingWizard(),
                "PayTestDeposit" => PayTestDeposit(),
                "PrevDay"        => ShowDay((_day ?? GetNowDate()).AddDays(-1)),
                "NextDay"        => ShowDay((_day ?? GetNowDate()).AddDays(1)),
                "ShowDay"        => ShowDay(TryDate(info.FindFirstValue("Day"), out var day) ? day : GetNowDate()),
                "SetCompleted"   => SetStatus(GetRowID(info), "Completed"),
                "SetNoShow"      => SetStatus(GetRowID(info), "NoShow"),
                "SetCancelled"   => CancelVisit(GetRowID(info)),
                "AddService"     => AddService(),
                "EditService"    => EditService(GetRowID(info)),
                "DeleteService"  => DeleteService(GetRowID(info)),
                "AddBarber"      => AddBarber(),
                "OpenBarber"     => OpenBarber(GetRowID(info)),
                "EditBarber"     => EditBarber(),
                "DeleteBarber"   => DeleteBarber(),
                "AddHours"       => EditHours(-1),
                "EditHours"      => EditHours((int)GetRowID(info) - 1),
                "DeleteHours"    => DeleteHours((int)GetRowID(info) - 1),
                _ => base.OnEventDimension(info)
            };

        // Keeps the choice of the finished wizard page, the next pages depend on it
        public override bool OnMovePageDimension(MoveInfo info)
        {
            if (info.Collection.Name != "NewBooking" || !info.IsNextPage)
                return true;

            switch (info.CurrentPage)
            {
                case 1:
                    _service = info.FindFirstValue("Service");

                    return GetServices().Any(x => x.Service.Name == _service) || AskChoice("Choose a service first.");
                case 2:
                    _barber = info.FindFirstValue("Barber");

                    return GetFreeDates().Any() || AskChoice("This barber has no free time in the next two weeks. Please choose another one.");
                case 3:
                    _date = info.FindFirstValue("Date");

                    return GetFreeTimes().Any() || AskChoice("Choose a day first.");
                case 4:
                    _time = info.FindFirstValue("Time");

                    return GetFreeTimes().Contains(_time) || AskChoice("This time is not free. Please choose another one.");
                default:
                    return true;
            }
        }

        // Shows the message and keeps the wizard on the same page
        private bool AskChoice(string message)
        {
            MessageBox(message, "Booking");

            return false;
        }

        // Runs every hour: confirms or releases not paid bookings and sends reminders for tomorrow
        public override bool OnTimerDimension(TimerInfo info)
        {
            if (info.Action != "CheckBookings")
                return base.OnTimerDimension(info);

            foreach (var item in GetVisits().Where(x => x.Visit.Status == "Pending"))
            {
                if (CheckPayment(item.ID) && IsHoldExpired(GetVisit(item.ID)))
                {
                    MoveStatus(item.ID, "Cancelled");
                }
            }

            var tomorrow = GetNowDate().Date.AddDays(1);

            foreach (var item in GetVisits().Where(x => x.Visit.Status == "Paid" &&
                                                        x.Visit.Start.Date == tomorrow &&
                                                        !(bool.TryParse(x.Visit.ReminderSent, out var isSent) && isSent)))
            {
                var text = $"Reminder: {item.Visit.Service} with {item.Visit.Barber} tomorrow at {FormatTime(item.Visit.Start)}.";

                if (Integrations.SendSms(this, item.Visit.Phone, text))
                {
                    DocsWhere("Bookings", item.ID).Update("{'ReminderSent':true}");
                }
            }

            return true;
        }

        #endregion

        #region Dimensions

        public override List<string> OnEnumDimension(EnumInfo info) =>
            info.Variable switch
            {
                "Services"  => GetServices().Select(x => x.Service.Name).ToList(),
                "Barbers"   => GetBarbers().Select(x => x.Barber.Name).ToList(),
                "FreeDates" => GetFreeDates(),
                "FreeTimes" => GetFreeTimes(),
                _ => base.OnEnumDimension(info)
            };

        private bool IsUnique(ComputedInfo info, string collName)
        {
            var docIDs = DocsWhere(collName, "{'Name':@Name}", info.AttrValue.ToString()).GetDocIDs();

            return info.Collection.Name == collName ? docIDs.All(x => x == info.DocID) : !docIDs.Any();
        }

        // Barber signs in by name, so it can not be the name of the owner
        private bool IsUniqueBarber(ComputedInfo info) =>
            IsUnique(info, "Barbers") &&
            !DocsWhere("Users", "{'Role':'Owner','Name':@Name}", info.AttrValue.ToString()).Any();

        private static string NormalizePhone(string value) =>
            new string((value ?? "").Where(x => !" -()".Contains(x)).ToArray());

        private static bool IsPhone(string value)
        {
            var phone = NormalizePhone(value);

            return phone.StartsWith("+") &&
                   phone.Length >= 10 &&
                   phone.Length <= 16 &&
                   phone.Skip(1).All(x => x >= '0' && x <= '9');
        }

        private static bool IsPhotoUrl(string value) =>
            string.IsNullOrEmpty(value) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

        // Validation formulas like @Phone are resolved here
        public override object OnComputedDimension(ComputedInfo info) =>
            info.Variable switch
            {
                "UniqueService"  => IsUnique(info, "Services"),
                "UniqueBarber"   => IsUniqueBarber(info),
                "Phone"          => IsPhone(info.AttrValue.ToString()),
                "PhotoUrl"       => IsPhotoUrl(info.AttrValue.ToString()),
                "PositiveNumber" => TryDecimal(info.AttrValue.ToString(), out var number) && number > 0,
                "Duration"       => int.TryParse(info.AttrValue.ToString(), out var minutes) && minutes >= 5 && minutes <= 600,
                _ => base.OnComputedDimension(info)
            };

        #endregion

        #region Login

        private bool OpenLogin() =>
            FirstDocOf("Login").ToCollection().OpenForm(onSave: result =>
            {
                if (TryLogin(result.FindFirstValue("Name"), result.FindFirstValue("Password")))
                {
                    OpenStaffPage();
                }
                else
                {
                    MessageBox("Wrong name or password.",
                               "Sign in",
                               MessageBoxButtonType.Ok,
                               onClose: x => OpenLogin());
                }
            });

        private bool OpenStaffPage() =>
            Context.UrlTag switch
            {
                "Services" => Services(),
                "Barbers" => Barbers(),
                _ => Schedule()
            };

        public override void OnStart()
        {
            var tag = Context.UrlTag ?? "";

            if (tag == "Schedule" || tag == "Services" || tag == "Barbers")
            {
                if (TryAutoLogin())
                {
                    OpenStaffPage();
                }
                else
                {
                    OpenLogin();
                }
            }
            else if (tag.StartsWith("Confirm-"))
            {
                ConfirmBooking(tag);
            }
            else
            {
                Home();
            }
        }

        #endregion
    }
}
