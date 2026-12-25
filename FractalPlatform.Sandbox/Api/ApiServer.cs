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
                "POST /start": "open the application as a new guest. Body, all is optional: {\"tag\":\"part of the address after ?tag=\", \"now\":\"2026-01-31T10:00:00\", \"resetDatabase\":true}",
                "GET /form": "active form. ?form=Name - another opened form, ?hidden=true - also controls which the user can not see",
                "POST /event": "raise an event of a form or a control, returns the form which is active after it",
                "GET /document": "JSON document of the collection which is the source of the form. ?form=Name",
                "GET /dimensions": "settings of all dimensions of this collection. ?form=Name, ?type=Validation",
                "GET /context": "user, roles, url tag, date and opened forms",
                "POST /stop": "stop the process"
              },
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

        private readonly ApiSession _session;

        private readonly Action _stop;

        private readonly WebApplication _webApp;

        public string UrlAddress { get; }

        public ApiServer(
            ApiSession session,
            Action stop)
        {
            _session = session;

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

            string form = request.Query["form"];

            if (IsRoute(request, "GET", "/"))
            {
                return JObject.Parse(HELP);
            }

            if (IsRoute(request, "GET", "/form"))
            {
                return _session.GetForm(
                    form,
                    request.Query["hidden"] == "true");
            }

            if (IsRoute(request, "GET", "/document"))
            {
                return _session.GetDocuments(form);
            }

            if (IsRoute(request, "GET", "/dimensions"))
            {
                return _session.GetDimensions(
                    form,
                    request.Query["type"]);
            }

            if (IsRoute(request, "GET", "/context"))
            {
                return _session.GetContext();
            }

            if (IsRoute(request, "POST", "/start"))
            {
                return _session.Start(await ReadBody<StartRequest>(request));
            }

            if (IsRoute(request, "POST", "/event"))
            {
                return _session.Raise(await ReadBody<EventRequest>(request));
            }

            if (IsRoute(request, "POST", "/stop"))
            {
                return new JObject { ["ok"] = true };
            }

            throw new ApiException($"{request.Method} {request.Path} is not found. GET / returns the list of endpoints.");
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
