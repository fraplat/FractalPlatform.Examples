using FractalPlatform.Sandbox.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Threading.Tasks;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// REST service for AI agents: it shows the active form as JSON and raises its events.
    /// </summary>
    public sealed class ApiServer : IDisposable
    {
        private const string JSON_TYPE = "application/json";

        private const string HELP = """
            {
              "about": "Runs a Fractal Platform application without UI. Read a form, raise an event, check the returned form. Full guide: Docs/Sandbox.md",
              "endpoints": {
                "GET /": "this help",
                "POST /start": "open the application as a new guest. Body, all is optional: {\"tag\":\"part of the address after ?tag=\", \"now\":\"2026-01-31T10:00:00\", \"resetDatabase\":true, \"session\":\"olga\"}. Without session it opens the session \"main\" again, another name adds one more user on the same database",
                "GET /form": "active form. ?form=Name - another opened form, ?hidden=true - also controls which the user can not see",
                "POST /event": "raise an event of a form or a control, returns the form which is active after it",
                "GET /document": "JSON document of the collection which is the source of the form. ?form=Name",
                "GET /dimensions": "settings of all dimensions of this collection. ?form=Name, ?type=Validation",
                "GET /database": "stored data: collections with the number of documents. ?collection=Users - its documents as they are saved, for any user. &docID=1 - one document, &skip=100&take=100 - a part of a big collection, 100 documents by default",
                "GET /sessions": "all user sessions: user, roles and the stack of opened forms with documents of their collections. ?session=olga - one session, ?documents=false - without documents",
                "GET /profile": "events of the application (OnEventDimension, OnComputedDimension, OnOpenForm...) which were called by the last POST /start or POST /event: order, time, parameters, results. ?event=OnComputedDimension - one event, ?calls=true - also calls of methods like DocsWhere with results",
                "POST /profile/dimensions": "turn on profiling of dimensions for next actions of all sessions: {} - the whole database, {\"collections\":[\"Tickets\"]} - only these collections, {\"enabled\":false} - turn it off",
                "GET /profile/dimensions": "dimensions which were called by the last action: order, number of calls, time, who stopped the chain. ?minMs=5 - without short calls",
                "GET /dimensions/order": "order of dimensions for each operation of the storage, nothing is executed. ?collection=Tickets, &operation=Update2",
                "GET /logs": "messages which the application wrote by Log(...), requests and answers of REST, validation errors, for all actions since the start. ?after=12 - only new ones, the number is last of the previous answer, ?text=REST - with this text, ?session=olga, ?take=100, ?full=true - long messages are not cut",
                "GET /context": "user, roles, url tag, date and opened forms",
                "POST /stop": "stop the process"
              },
              "scenario": {
                "about": "only for --InterfaceType=None: records an AutoTesting scenario for FractalPortal. Between start and stop use POST /event as usual, each event is a step",
                "POST /scenario/start": "open the application on a fresh database and start the recording: {\"name\":\"Shop - Buy\"}. Optional: \"description\", \"tag\", \"now\", \"checkResult\":\"AttrsAndValuesTheSame\" (None, NoExceptions, PageNameTheSame, CountAttrsTheSame, AttrsTheSame), \"runEvery\":\"Never\" (Day, Week, Month)",
                "GET /scenario": "recorded steps",
                "POST /scenario/stop": "finish the recording. Body: {}",
                "POST /scenario/cancel": "forget the scenario. Body: {}",
                "POST /scenario/publish": "send the scenario and its database to the server from BaseUrl. An application which is not there is deployed first. Body: {}"
              },
              "browser": {
                "about": "only for --InterfaceType=Web --Api=true: the real page of the active form. selector is a CSS selector, instead of it text finds an element by its caption",
                "GET /browser/screenshot": "PNG image. ?width=390&height=844 - another size of the screen, ?full=true - the whole page, ?selector=#frm - one element",
                "GET /browser/layout": "problems of the layout (outside of the screen, covered, cut text, broken images, names which are not replaced) and elements which a user can click with selectors and positions. ?width=390, ?texts=true - also texts",
                "POST /browser/click": "real click: {\"text\":\"Save\"} or {\"selector\":\"#btnSave\"}. \"count\":2 - double click, \"button\":\"right\" - context menu",
                "POST /browser/type": "{\"selector\":\"[name=Title]\",\"value\":\"text\"} - replaces a value, chooses an item of a list or a date. \"key\":\"Enter\" - presses it after the text",
                "POST /browser/reload": "open the page of the active form again, for example after a change of its layout",
                "POST /browser/size": "size of the screen for next requests: {\"width\":390,\"height\":844}, {} - back to 1280x800",
                "GET /browser/errors": "errors since the last action: scripts, console, requests with a status 400 and more, errors of the application",
                "GET /browser/profile": "time of the last action: server, html rendering, events of the application, loading of the page, scripts, styles, layout, all requests"
              },
              "sessions": "\"session\" in the body of POST /event and ?session= in every GET choose a user session, the default is \"main\"",
              "events": {
                "form": "save, update, refresh, cancel, nextPage, prevPage, page (value), filter (value), language (value), theme (value)",
                "control": "click, change, menu (action), open (index), addRow, deleteRow (index), sort (column). For a grid also: click (index, column), menu (index, action)"
              },
              "examples": [
                {"event":"click","control":"NewTask"},
                {"event":"save","values":{"Title":"First task","IsDone":true}},
                {"event":"open","control":"Tasks","index":0},
                {"event":"menu","control":"Tasks","index":0,"action":"Remove"},
                {"event":"filter","value":"text"},
                {"event":"save","files":[{"control":"Photo","name":"a.png","base64":"iVBORw0KGgo="}]}
              ]
            }
            """;

        private static readonly JsonSerializerSettings _serializerSettings = new JsonSerializerSettings
        {
            MissingMemberHandling = MissingMemberHandling.Error, //mistake in a name must not be ignored
            DateParseHandling = DateParseHandling.None
        };

        private readonly ApiSessions _sessions;

        private readonly BrowserApi _browser;

        private readonly ScenarioPublisher _publisher;

        private readonly Action _stop;

        private readonly WebApplication _webApp;

        public string UrlAddress { get; }

        /// <param name="browser">Null when the application works without a browser</param>
        public ApiServer(
            ApiSessions sessions,
            BrowserApi browser,
            ScenarioPublisher publisher,
            Action stop)
        {
            _sessions = sessions;

            _browser = browser;

            _publisher = publisher;

            _stop = stop;

            _webApp = LocalHost.Create(out var urlAddress);

            UrlAddress = urlAddress;

            _webApp.Run(HandleRequest);
        }

        public void Start() => _webApp.StartAsync().GetAwaiter().GetResult();

        public void Dispose() => ((IDisposable)_webApp).Dispose();

        private async Task HandleRequest(HttpContext context)
        {
            var request = context.Request;

            var statusCode = StatusCodes.Status200OK;

            JObject result = null;

            byte[] image = null;

            try
            {
                CheckRequest(request);

                if (IsRoute(request, "GET", "/browser/screenshot"))
                {
                    image = await FindBrowser().ReadScreenshot(
                        ReadNumber(request, "width"),
                        ReadNumber(request, "height"),
                        request.Query["full"] == "true",
                        request.Query["selector"]);
                }
                else
                {
                    result = await Execute(request);
                }

                if (result?["error"] is JObject)
                {
                    statusCode = StatusCodes.Status500InternalServerError;
                }
            }
            catch (Exception ex) when (ex is ApiException or JsonException)
            {
                statusCode = StatusCodes.Status400BadRequest;

                result = CreateError(
                    "BadRequest",
                    ex.Message);
            }
            catch (Exception ex)
            {
                WebSessionManager.LogError(ex);

                statusCode = StatusCodes.Status500InternalServerError;

                result = CreateError(
                    ex.GetType().Name,
                    ex.Message);
            }

            Console.WriteLine($"{request.Method} {request.Path}{request.QueryString} {statusCode}");

            context.Response.StatusCode = statusCode;

            if (image != null)
            {
                context.Response.ContentType = "image/png";

                await context.Response.Body.WriteAsync(image);

                return;
            }

            context.Response.ContentType = $"{JSON_TYPE}; charset=utf-8";

            await context.Response.WriteAsync(result.ToString(Formatting.Indented));

            if (IsRoute(request, "POST", "/stop") && statusCode == StatusCodes.Status200OK)
            {
                await context.Response.CompleteAsync();

                _stop();
            }
        }

        private static JObject CreateError(
            string code,
            string message)
        {
            return new JObject
            {
                ["ok"] = false,
                ["error"] = new JObject
                {
                    ["code"] = code,
                    ["message"] = message
                }
            };
        }

        private static bool IsRoute(
            HttpRequest request,
            string method,
            string path)
        {
            return request.Method == method &&
                   request.Path.Value.TrimEnd('/').Equals(path.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
        }

        private static void CheckRequest(HttpRequest request)
        {
            //service has no authorization, so a page of another site opened in a browser must not reach it
            if (request.Host.Host is not ("127.0.0.1" or "localhost"))
            {
                throw new ApiException("Only 127.0.0.1 and localhost are allowed as a host.");
            }

            if (HttpMethods.IsPost(request.Method) && request.ContentType?.StartsWith(JSON_TYPE, StringComparison.OrdinalIgnoreCase) != true)
            {
                throw new ApiException($"POST needs the header 'Content-Type: {JSON_TYPE}'.");
            }

        }

        private BrowserApi FindBrowser() => _browser ?? throw new ApiException("There is no browser. Start Sandbox with --InterfaceType=Web --Api=true.");

        private async Task<JObject> Execute(HttpRequest request)
        {
            string session = request.Query["session"];

            string form = request.Query["form"];

            if (IsRoute(request, "GET", "/"))
            {
                return JObject.Parse(HELP);
            }

            if (IsRoute(request, "GET", "/form"))
            {
                return _sessions.Execute(
                    session,
                    x => x.GetForm(
                        form,
                        request.Query["hidden"] == "true"));
            }

            if (IsRoute(request, "GET", "/document"))
            {
                return _sessions.Execute(
                    session,
                    x => x.GetDocuments(form));
            }

            if (IsRoute(request, "GET", "/dimensions"))
            {
                return _sessions.Execute(
                    session,
                    x => x.GetDimensions(
                        form,
                        request.Query["type"]));
            }

            if (IsRoute(request, "GET", "/database"))
            {
                string collection = request.Query["collection"];

                var docID = ReadNumber(request, "docID");

                var skip = ReadNumber(request, "skip");

                var take = ReadNumber(request, "take");

                if (collection == null && (docID ?? skip ?? take) != null)
                {
                    throw new ApiException("'docID', 'skip' and 'take' need 'collection', for example /database?collection=Users&docID=1.");
                }

                return _sessions.Execute(
                    session,
                    x => x.GetDatabase(
                        collection,
                        (uint?)docID,
                        skip ?? 0,
                        take));
            }

            if (IsRoute(request, "GET", "/context"))
            {
                return _sessions.Execute(
                    session,
                    x => x.GetContext());
            }

            if (IsRoute(request, "GET", "/profile"))
            {
                return _sessions.Execute(
                    session,
                    x => x.GetProfile(
                        request.Query["event"],
                        request.Query["calls"] == "true"));
            }

            if (IsRoute(request, "GET", "/profile/dimensions"))
            {
                var minMs = ReadNumber(
                    request,
                    "minMs");

                return _sessions.Execute(
                    session,
                    x => x.GetDimensionsProfile(minMs ?? 0));
            }

            if (IsRoute(request, "POST", "/profile/dimensions"))
            {
                var profileRequest = await ReadBody<ProfileDimensionsRequest>(request);

                return _sessions.Execute(
                    session,
                    x => x.SetDimensionsProfile(profileRequest));
            }

            if (IsRoute(request, "GET", "/dimensions/order"))
            {
                string collection = request.Query["collection"];

                if (collection == null)
                {
                    throw new ApiException("'collection' is required, for example /dimensions/order?collection=Users.");
                }

                return _sessions.Execute(
                    session,
                    x => x.GetDimensionsOrder(
                        collection,
                        request.Query["operation"]));
            }

            if (IsRoute(request, "GET", "/logs"))
            {
                return _sessions.ReadLogs(
                    session,
                    ReadNumber(request, "after"),
                    request.Query["text"],
                    ReadNumber(request, "take"),
                    request.Query["full"] == "true");
            }

            if (IsRoute(request, "GET", "/sessions"))
            {
                return _sessions.ReadSessions(
                    session,
                    request.Query["documents"] != "false");
            }

            if (IsRoute(request, "POST", "/start"))
            {
                var startRequest = await ReadBody<StartRequest>(request);

                return _browser != null ?
                        await _browser.Start(startRequest) :
                        _sessions.Start(startRequest);
            }

            if (request.Path.StartsWithSegments("/scenario"))
            {
                return await ExecuteScenario(request);
            }

            if (IsRoute(request, "POST", "/event"))
            {
                var eventRequest = await ReadBody<EventRequest>(request);

                return _browser != null ?
                        await _browser.Raise(eventRequest) :
                        _sessions.Execute(
                            eventRequest.Session,
                            x => x.Raise(eventRequest));
            }

            if (IsRoute(request, "GET", "/browser/layout"))
            {
                return await FindBrowser().ReadLayout(
                    ReadNumber(request, "width"),
                    ReadNumber(request, "height"),
                    request.Query["texts"] == "true");
            }

            if (IsRoute(request, "GET", "/browser/errors"))
            {
                return await FindBrowser().ReadErrors();
            }

            if (IsRoute(request, "GET", "/browser/profile"))
            {
                return await FindBrowser().ReadProfile();
            }

            if (IsRoute(request, "POST", "/browser/click"))
            {
                return await FindBrowser().Click(await ReadBody<ClickRequest>(request));
            }

            if (IsRoute(request, "POST", "/browser/type"))
            {
                return await FindBrowser().Type(await ReadBody<TypeRequest>(request));
            }

            if (IsRoute(request, "POST", "/browser/reload"))
            {
                return await FindBrowser().Reload();
            }

            if (IsRoute(request, "POST", "/browser/size"))
            {
                return await FindBrowser().SetSize(await ReadBody<SizeRequest>(request));
            }

            if (IsRoute(request, "POST", "/stop"))
            {
                return new JObject { ["ok"] = true };
            }

            throw new ApiException($"{request.Method} {request.Path} is not found. GET / returns the list of endpoints.");
        }

        private async Task<JObject> ExecuteScenario(HttpRequest request)
        {
            if (_browser != null)
            {
                throw new ApiException("Scenarios are recorded only with --InterfaceType=None.");
            }

            if (IsRoute(request, "GET", "/scenario"))
            {
                return _sessions.ReadScenario();
            }

            if (IsRoute(request, "POST", "/scenario/start"))
            {
                return _sessions.StartScenario(await ReadBody<ScenarioStartRequest>(request));
            }

            if (IsRoute(request, "POST", "/scenario/stop"))
            {
                return _sessions.StopScenario();
            }

            if (IsRoute(request, "POST", "/scenario/cancel"))
            {
                return _sessions.CancelScenario();
            }

            if (IsRoute(request, "POST", "/scenario/publish"))
            {
                var recording = _sessions.GetStoppedScenario();

                var result = await _publisher.Publish(recording);

                _sessions.RemoveScenario(recording); //after an error it can be published again

                return result;
            }

            throw new ApiException($"{request.Method} {request.Path} is not found. GET / returns the list of endpoints.");
        }

        private static int? ReadNumber(
            HttpRequest request,
            string name)
        {
            string value = request.Query[name];

            if (value == null)
            {
                return null;
            }

            if (!int.TryParse(value, out var result) || result < 0)
            {
                throw new ApiException($"'{name}' has to be a number, 0 or more.");
            }

            return result;
        }

        private static async Task<T> ReadBody<T>(HttpRequest request) where T : new()
        {
            using var reader = new StreamReader(request.Body);

            var json = await reader.ReadToEndAsync();

            var result = JsonConvert.DeserializeObject<T>(
                json,
                _serializerSettings);

            return result ?? new T();
        }
    }
}
