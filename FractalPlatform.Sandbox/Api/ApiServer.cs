using FractalPlatform.Client.Api;
using FractalPlatform.Sandbox.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Gives the API on this computer only. Requests are the same as on the server, but the deployment key is not checked.
    /// </summary>
    public sealed class ApiServer : IApiHost, IDisposable
    {
        private readonly ScenarioPublisher _publisher;

        private readonly Action _stop;

        private readonly WebApplication _webApp;

        public string UrlAddress { get; }

        public string About => "Runs a Fractal Platform application without UI. Read a form, raise an event, check the returned form. Full guide: Docs/Sandbox.md";

        public BrowserApi Browser { get; }

        /// <param name="browser">Null when the application works without web pages</param>
        /// <param name="publisher">Null when scenarios are not recorded</param>
        /// <param name="stop">Called by POST /stop when the answer is already sent</param>
        public ApiServer(
            ApiSessions sessions,
            BrowserApi browser,
            ScenarioPublisher publisher,
            Action stop)
        {
            Browser = browser;

            _publisher = publisher;

            _stop = stop;

            _webApp = LocalHost.Create(out var urlAddress);

            UrlAddress = urlAddress;

            var handler = new ApiHandler(
                sessions,
                this);

            _webApp.Run(x => HandleRequest(
                handler,
                x));
        }

        private static async Task HandleRequest(
            ApiHandler handler,
            HttpContext context)
        {
            var request = context.Request;

            var response = await handler.HandleRequest(new ApiRequest
            {
                Method = request.Method,
                Path = request.Path.Value,
                Query = request.Query.ToDictionary(
                    x => x.Key,
                    x => x.Value.ToString(),
                    StringComparer.OrdinalIgnoreCase),
                Host = request.Host.Host,
                ContentType = request.ContentType,
                ReadBody = async () =>
                {
                    using var reader = new StreamReader(request.Body);

                    return await reader.ReadToEndAsync();
                }
            });

            context.Response.StatusCode = response.StatusCode;

            context.Response.ContentType = response.ContentType;

            await context.Response.Body.WriteAsync(response.Body);

            if (response.OnSent != null)
            {
                await context.Response.CompleteAsync();

                response.OnSent();
            }
        }

        public void Start() => _webApp.StartAsync().GetAwaiter().GetResult();

        public void Dispose() => ((IDisposable)_webApp).Dispose();

        public void CheckRequest(ApiRequest request)
        {
            //the deployment key is not checked here, so a page of another site opened in a browser must not reach the service
            if (request.Host is not ("127.0.0.1" or "localhost"))
            {
                throw new ApiException("Only 127.0.0.1 and localhost are allowed as a host.");
            }
        }

        public Task<BrowserApi> OpenBrowser() => Browser != null ?
                                                    Task.FromResult(Browser) :
                                                    throw new ApiException("There is no browser. Start Sandbox with --InterfaceType=Web --Api=true.");

        public IEnumerable<SourceFolder> SourceFolders => Program.SourceFolders;

        public Task<JObject> Deploy(ApiRequest request) => throw new ApiException("Sandbox runs files of the project, nothing is deployed to it. After a change of C# call POST /stop, build the project and start Sandbox again. Data and dimensions are read again by POST /start with {\"resetDatabase\":true}, layouts by POST /browser/reload.");

        public Task<JObject> PublishScenario(ScenarioRecording recording) => _publisher.Publish(recording);

        public void Stop() => _stop();
    }
}
