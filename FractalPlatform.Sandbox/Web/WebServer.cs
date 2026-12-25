using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Local web server, it is available only on this computer.
    /// </summary>
    public sealed class WebServer : IDisposable
    {
        private const int FIRST_PORT = 8123;

        private const int MAX_ATTEMPTS = 100;

        private readonly WebSessionManager _sessionManager;

        private readonly WebApplication _webApp;

        public string UrlAddress { get; }

        public WebServer(
            WebSessionManager sessionManager,
            string appName,
            string filesPath)
        {
            _sessionManager = sessionManager;

            var port = FindPort();

            UrlAddress = $"http://127.0.0.1:{port}";

            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());

            builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
            {
                options.Listen(IPAddress.Loopback, port);

                options.Limits.MaxRequestBodySize = null; //size of files is checked by WebSessionManager
            });

            _webApp = builder.Build();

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

        private static int FindPort()
        {
            for (int port = FIRST_PORT; port < FIRST_PORT + MAX_ATTEMPTS; port++)
            {
                try
                {
                    using var listener = new TcpListener(IPAddress.Loopback, port);

                    listener.Start();

                    return port;
                }
                catch (SocketException)
                {
                    //port is used, try the next one
                }
            }

            throw new InvalidOperationException($"Ports {FIRST_PORT}-{FIRST_PORT + MAX_ATTEMPTS - 1} are not available.");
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
