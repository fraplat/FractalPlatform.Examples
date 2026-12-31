using FractalPlatform.Client.Api;
using FractalPlatform.Client.Sessions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Local web server, it is available only on this computer.
    /// </summary>
    public sealed class WebServer : IApiPages, IDisposable
    {
        private volatile WebSessionManager _sessionManager;

        private readonly WebApplication _webApp;

        public string UrlAddress { get; }

        public WebServer(
            string appName,
            string filesPath)
        {
            _webApp = LocalHost.Create(out var urlAddress);

            UrlAddress = urlAddress;

            UseFiles(Path.Combine(AppContext.BaseDirectory, "Web", "wwwroot"), string.Empty);

            UseFiles(filesPath, $"/files/{appName}");

            _webApp.Run(HandleRequest);
        }

        public void Start() => _webApp.StartAsync().GetAwaiter().GetResult();

        /// <summary>
        /// Next requests are handled by this session. It has to be called before the first request.
        /// </summary>
        public void SetSession(WebSessionManager sessionManager) => _sessionManager = sessionManager;

        public bool IsSingleSession => true;

        public string GetStartUrl(string tag) => $"{UrlAddress}/?ns=1{(string.IsNullOrEmpty(tag) ? string.Empty : $"&tag={WebUtility.UrlEncode(tag)}")}";

        public string GetActiveFormUrl(UserSession userSession)
        {
            return UrlAddress + (userSession.HasForms ?
                                    WebResult.Redirect(
                                        userSession.Application.Name,
                                        userSession.ActiveForm.Name,
                                        ("ns", "0")).RedirectUrl :
                                    "/?ns=1");
        }

        //pages of this server do not use cookies and always show the last session
        public Task Prepare(
            Browser browser,
            UserSession userSession) => Task.CompletedTask;

        public UserSession FindSession(Guid windowID) => null;

        public void ResetStatistics() => _sessionManager.ResetStatistics();

        public JObject ReadStatistics()
        {
            var (totalMs, renderMs) = _sessionManager.ReadStatistics();

            return new JObject
            {
                ["ms"] = Math.Round(totalMs, 1),
                ["renderMs"] = Math.Round(renderMs, 1)
            };
        }

        public void Dispose() => ((IDisposable)_webApp).Dispose();

        private void UseFiles(
            string path,
            string requestPath)
        {
            _webApp.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(path),
                RequestPath = requestPath,
                ServeUnknownFileTypes = true,
                OnPrepareResponse = x => x.Context.Response.Headers.CacheControl = "no-cache" //developer changes these files
            });
        }

        private async Task HandleRequest(HttpContext context)
        {
            var request = context.Request;

            var response = context.Response;

            var isPost = HttpMethods.IsPost(request.Method);

            if (!isPost && !HttpMethods.IsGet(request.Method))
            {
                response.StatusCode = StatusCodes.Status405MethodNotAllowed;

                return;
            }

            //address is /{app}/{form}
            var segments = request.Path.Value.Split('/', StringSplitOptions.RemoveEmptyEntries);

            if (segments.Length > 0 && segments[^1].Equals("NeedReloadForm", StringComparison.OrdinalIgnoreCase))
            {
                await response.WriteAsync(_sessionManager.NeedReloadForm ? "true" : "false");

                return;
            }

            if (segments.Length > 0 && segments[^1].Equals("GetControlData", StringComparison.OrdinalIgnoreCase))
            {
                var data = _sessionManager.LoadControlData(
                    request.Query["control"],
                    request.Query["text"],
                    request.Query["skip"]);

                if (data == null)
                {
                    response.StatusCode = StatusCodes.Status404NotFound;

                    return;
                }

                response.Headers.CacheControl = "no-store";

                await response.WriteAsJsonAsync(new
                {
                    items = data.Items,
                    hasMore = data.HasMore
                });

                return;
            }

            if (segments.Length > 2 || (segments.Length > 0 && segments[^1].Contains('.')))
            {
                response.StatusCode = StatusCodes.Status404NotFound; //static file is not found

                return;
            }

            var form = segments.Length > 1 ? segments[1] : null;

            Console.WriteLine($"{request.Method} {request.Path}{request.QueryString}");

            WebResult result;

            if (isPost)
            {
                var formCollection = await request.ReadFormAsync(new FormOptions
                {
                    ValueLengthLimit = int.MaxValue,
                    MultipartBodyLengthLimit = long.MaxValue
                });

                result = _sessionManager.Post(form, formCollection);
            }
            else
            {
                result = _sessionManager.Get(form, request.Query);
            }

            if (result.RedirectUrl != null)
            {
                response.Redirect(result.RedirectUrl);
            }
            else
            {
                response.ContentType = "text/html; charset=utf-8";

                response.Headers.CacheControl = "no-store";

                await response.WriteAsync(result.Content);
            }
        }
    }
}
