using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using System;
using System.IO;
using System.Threading.Tasks;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Local web server, it is available only on this computer.
    /// </summary>
    public sealed class WebServer : IDisposable
    {
        private readonly WebSessionManager _sessionManager;

        private readonly WebApplication _webApp;

        public string UrlAddress { get; }

        public WebServer(
            WebSessionManager sessionManager,
            string appName,
            string filesPath)
        {
            _sessionManager = sessionManager;

            _webApp = LocalHost.Create(out var urlAddress);

            UrlAddress = urlAddress;

            UseFiles(Path.Combine(AppContext.BaseDirectory, "Web", "wwwroot"), string.Empty);

            UseFiles(filesPath, $"/files/{appName}");

            _webApp.Run(HandleRequest);
        }

        public void Start() => _webApp.StartAsync().GetAwaiter().GetResult();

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
