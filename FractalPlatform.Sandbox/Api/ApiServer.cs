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
                "GET /context": "user, roles, url tag, date and opened forms",
                "POST /stop": "stop the process"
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

        private readonly Action _stop;

        private readonly WebApplication _webApp;

        public string UrlAddress { get; }

        public ApiServer(
            ApiSessions sessions,
            Action stop)
        {
            _sessions = sessions;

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

            JObject result;

            try
            {
                result = await Execute(request);

                if (result["error"] is JObject)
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

        private async Task<JObject> Execute(HttpRequest request)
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

            if (IsRoute(request, "GET", "/sessions"))
            {
                return _sessions.ReadSessions(
                    session,
                    request.Query["documents"] != "false");
            }

            if (IsRoute(request, "POST", "/start"))
            {
                return _sessions.Start(await ReadBody<StartRequest>(request));
            }

            if (IsRoute(request, "POST", "/event"))
            {
                var eventRequest = await ReadBody<EventRequest>(request);

                return _sessions.Execute(
                    eventRequest.Session,
                    x => x.Raise(eventRequest));
            }

            if (IsRoute(request, "POST", "/stop"))
            {
                return new JObject { ["ok"] = true };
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
