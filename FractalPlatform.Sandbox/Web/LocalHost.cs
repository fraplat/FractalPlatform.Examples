using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Net;
using System.Net.Sockets;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Creates web servers which are available only on this computer.
    /// </summary>
    public static class LocalHost
    {
        private const int FIRST_PORT = 8123;

        private const int MAX_ATTEMPTS = 100;

        public static WebApplication Create(out string urlAddress)
        {
            var socket = BindFreePort(out var port);

            urlAddress = $"http://127.0.0.1:{port}";

            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());

            builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
            {
                options.Listen(IPAddress.Loopback, port);

                options.Limits.MaxRequestBodySize = null; //size of files is checked by WebSessionManager
            });

            //the port is held from the search, another Sandbox which starts now can not take it
            builder.Services.Configure<SocketTransportOptions>(options => options.CreateBoundListenSocket = _ => socket);

            return builder.Build();
        }

        private static Socket BindFreePort(out int port)
        {
            for (port = FIRST_PORT; port < FIRST_PORT + MAX_ATTEMPTS; port++)
            {
                var socket = new Socket(
                    AddressFamily.InterNetwork,
                    SocketType.Stream,
                    ProtocolType.Tcp);

                try
                {
                    socket.Bind(new IPEndPoint(IPAddress.Loopback, port));

                    return socket;
                }
                catch (SocketException)
                {
                    socket.Dispose(); //port is used, try the next one
                }
            }

            throw new InvalidOperationException($"Ports {FIRST_PORT}-{FIRST_PORT + MAX_ATTEMPTS - 1} are not available.");
        }
    }
}
