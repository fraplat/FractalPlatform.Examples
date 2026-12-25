using FractalPlatform.Sandbox.Web;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Requests of the API which work with the page in the browser. Forms and the page belong to one user session.
    /// </summary>
    public class BrowserApi
    {
        private const int MIN_SIZE = 200;

        private const int MAX_SIZE = 4000;

        private static readonly string[] _buttons = { "left", "right" };

        private readonly ApiSessions _sessions;

        private readonly WebServer _server;

        private readonly Browser _browser;

        public BrowserApi(
            ApiSessions sessions,
            WebServer server,
            Browser browser)
        {
            _sessions = sessions;

            _server = server;

            _browser = browser;
        }

        /// <summary>
        /// The browser opens the first page, so the application is started by it, not by the API.
        /// </summary>
        public Task<JObject> Start(StartRequest request)
        {
            CheckSession(request.Session);

            _sessions.Open(request);

            var tag = string.IsNullOrEmpty(request.Tag) ? string.Empty : $"&tag={WebUtility.UrlEncode(request.Tag)}";

            return Act(
                "start",
                null,
                x => _browser.Navigate($"{_server.UrlAddress}/?ns=1{tag}"));
        }

        /// <summary>
        /// Raises an event without the page, then shows the active form in the browser.
        /// </summary>
        public async Task<JObject> Raise(EventRequest request)
        {
            CheckSession(request.Session);

            string url = null;

            var result = _sessions.Execute(
                null,
                x =>
                {
                    var result = x.Raise(request);

                    url = x.GetActiveFormUrl();

                    return result;
                });

            await _browser.Act(
                $"open {url}",
                null,
                x => _browser.Navigate(_server.UrlAddress + url),
                _server.ResetStatistics,
                x => _server.ReadStatistics());

            return result;
        }

        /// <summary>
        /// Opens the active form again: changes of its layout are visible without a new start.
        /// </summary>
        public Task<JObject> Reload()
        {
            var url = _sessions.Execute(
                null,
                x => x.GetActiveFormUrl());

            return Act(
                "reload",
                null,
                x => _browser.Navigate(_server.UrlAddress + url));
        }

        public Task<JObject> Click(ClickRequest request)
        {
            CheckTarget(request);

            var button = _buttons.FirstOrDefault(x => x.Equals(request.Button ?? "left", StringComparison.OrdinalIgnoreCase));

            if (button == null)
            {
                throw new ApiException($"Unknown button '{request.Button}'. Use {string.Join(" or ", _buttons)}.");
            }

            if (request.Count is < 1 or > 2)
            {
                throw new ApiException("'count' is 1 for a click or 2 for a double click.");
            }

            return Act(
                $"click {request.Selector ?? request.Text}",
                () => _browser.Find(
                    request.Selector,
                    request.Text),
                item => _browser.Click(
                    item,
                    button,
                    request.Count));
        }

        public Task<JObject> Type(TypeRequest request)
        {
            CheckTarget(request);

            if (request.Value == null)
            {
                throw new ApiException("'value' is required, an empty string clears the control.");
            }

            if (request.Key != null && !request.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
            {
                throw new ApiException("'key' can be only Enter.");
            }

            return Act(
                $"type {request.Selector ?? request.Text}",
                () => _browser.FindField(
                    request.Selector,
                    request.Text),
                item => _browser.Type(
                    item,
                    request.Value,
                    request.Key));
        }

        public Task<JObject> SetSize(SizeRequest request)
        {
            CheckSize(
                request.Width,
                request.Height);

            return Act(
                $"size {request.Width ?? Browser.DEFAULT_WIDTH}x{request.Height ?? Browser.DEFAULT_HEIGHT}",
                null,
                x => _browser.SetSize(
                    request.Width,
                    request.Height));
        }

        public Task<byte[]> ReadScreenshot(
            int? width,
            int? height,
            bool isFullPage,
            string selector)
        {
            CheckSize(
                width,
                height);

            return _browser.ReadScreenshot(
                width,
                height,
                isFullPage,
                selector);
        }

        public Task<JObject> ReadLayout(
            int? width,
            int? height,
            bool isTextsIncluded)
        {
            CheckSize(
                width,
                height);

            return _browser.ReadLayout(
                width,
                height,
                isTextsIncluded);
        }

        public Task<JObject> ReadErrors() => _browser.ReadErrors();

        public Task<JObject> ReadProfile() => _browser.ReadProfile();

        /// <returns>The same answer as POST /event has, with the property "browser"</returns>
        private async Task<JObject> Act(
            string name,
            Func<Task<JObject>> prepare,
            Func<JObject, Task> action)
        {
            var browser = await _browser.Act(
                name,
                prepare,
                action,
                () =>
                {
                    _sessions.Execute<object>(
                        null,
                        x =>
                        {
                            x.StartProfile();

                            return null;
                        });

                    _server.ResetStatistics();
                },
                time =>
                {
                    var server = _server.ReadStatistics();

                    server["events"] = _sessions.Execute(
                        null,
                        x => x.StopProfile(
                            name,
                            time));

                    return server;
                });

            var result = _sessions.Execute(
                null,
                x => x.GetActiveForm());

            if (browser["errors"].Any(x => (string)x["source"] == "application"))
            {
                result["ok"] = false;
            }

            result["browser"] = browser;

            return result;
        }

        private static void CheckSession(string session)
        {
            if (!string.IsNullOrWhiteSpace(session) && !session.Equals(ApiSessions.MAIN_SESSION, StringComparison.OrdinalIgnoreCase))
            {
                throw new ApiException($"There is only one window in the Web mode, so the only session is '{ApiSessions.MAIN_SESSION}'. Several users work with InterfaceType=None.");
            }
        }

        private static void CheckTarget(TargetRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Selector) == string.IsNullOrWhiteSpace(request.Text))
            {
                throw new ApiException("One of 'selector' and 'text' is required. GET /browser/layout returns selectors of the page.");
            }
        }

        private static void CheckSize(
            int? width,
            int? height)
        {
            if (width is < MIN_SIZE or > MAX_SIZE || height is < MIN_SIZE or > MAX_SIZE)
            {
                throw new ApiException($"'width' and 'height' have to be from {MIN_SIZE} to {MAX_SIZE}.");
            }
        }
    }
}
