using System;
using System.Globalization;
using System.Text;
using FractalPlatform.Client.App;
using FractalPlatform.Client.UI;
using FractalPlatform.Database.Engine;

namespace FractalPlatform.Booking
{
    // Calls to external services: Stripe Checkout for deposits, Twilio for SMS.
    // Keys are stored in the Config collection, in test mode nothing is sent.
    public static class Integrations
    {
        private class Settings
        {
            public string IsTestMode { get; set; }
            public string SiteUrl { get; set; }
            public string Currency { get; set; }
            public string PaymentApiUrl { get; set; }
            public string PaymentApiKey { get; set; }
            public string SmsApiUrl { get; set; }
            public string SmsAccount { get; set; }
            public string SmsApiKey { get; set; }
            public string SmsFrom { get; set; }
        }

        private static Settings GetSettings(BaseApplication application) =>
            application.FirstDocOf("Config").SelectOne<Settings>();

        public static bool IsTestMode(BaseApplication application) =>
            bool.TryParse(GetSettings(application).IsTestMode, out var isTestMode) && isTestMode;

        public static string GetCurrency(BaseApplication application) => GetSettings(application).Currency;

        // Any network or provider error means that the call has failed
        private static string TryCall(
            BaseApplication application,
            string authorization,
            Func<string> call)
        {
            try
            {
                application.REST.Timeout = TimeSpan.FromSeconds(30);
                application.REST.AddHeader("Authorization", authorization);

                return call();
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                application.REST.RemoveHeader("Authorization");
            }
        }

        // Creates a payment page of the provider, returns empty session when it is not available
        public static (string Session, string Url) CreatePayment(
            BaseApplication application,
            string title,
            decimal amount,
            string returnTag,
            DateTime expiresOn)
        {
            var settings = GetSettings(application);
            var returnUrl = $"{settings.SiteUrl}/{application.Name}/?tag={returnTag}";

            var response = TryCall(application,
                                   $"Bearer {settings.PaymentApiKey}",
                                   () => application.REST.Post(settings.PaymentApiUrl,
                                                               "mode", "payment",
                                                               "success_url", returnUrl,
                                                               "cancel_url", returnUrl,
                                                               "expires_at", new DateTimeOffset(expiresOn).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                                                               "line_items[0][quantity]", "1",
                                                               "line_items[0][price_data][currency]", settings.Currency.ToLowerInvariant(),
                                                               "line_items[0][price_data][unit_amount]", decimal.Round(amount * 100).ToString("0", CultureInfo.InvariantCulture),
                                                               "line_items[0][price_data][product_data][name]", title));

            if (string.IsNullOrEmpty(response))
                return (null, null);

            var payment = response.ToCollection();

            return (payment.Value("{'id':$}"), payment.Value("{'url':$}"));
        }

        // Returns null when the provider did not answer
        public static bool? IsPaid(
            BaseApplication application,
            string session)
        {
            var settings = GetSettings(application);

            var response = TryCall(application,
                                   $"Bearer {settings.PaymentApiKey}",
                                   () => application.REST.Get($"{settings.PaymentApiUrl}/{Uri.EscapeDataString(session)}"));

            return string.IsNullOrEmpty(response) ? null :
                                                    response.ToCollection().Value("{'payment_status':$}") == "paid";
        }

        public static bool SendSms(
            BaseApplication application,
            string phone,
            string text)
        {
            var settings = GetSettings(application);

            if (IsTestMode(application))
                return true;

            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.SmsAccount}:{settings.SmsApiKey}"));

            var response = TryCall(application,
                                   $"Basic {credentials}",
                                   () => application.REST.Post($"{settings.SmsApiUrl}/{settings.SmsAccount}/Messages.json",
                                                               "To", phone,
                                                               "From", settings.SmsFrom,
                                                               "Body", text));

            return !string.IsNullOrEmpty(response);
        }
    }
}
