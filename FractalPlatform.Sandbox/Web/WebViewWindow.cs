using FractalPlatform.Client.Api;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Page in WebView2 which is controlled by the API.
    /// </summary>
    public class WebViewWindow : IBrowserWindow
    {
        private const int EXIT_TIMEOUT_IN_MS = 5000;

        private readonly Control _window;

        private readonly HashSet<ulong> _navigations = new HashSet<ulong>();

        private CoreWebView2 _core;

        private int _processId = -1;

        public string Url => _core.Source;

        public int NavigationCount { get; private set; }

        public bool IsLoading => _navigations.Count > 0;

        public WebViewWindow(Control window)
        {
            _window = window;
        }

        public void Init(CoreWebView2 core)
        {
            _core = core;

            _processId = (int)core.BrowserProcessId;

            _core.NavigationStarting += (sender, e) =>
            {
                _navigations.Add(e.NavigationId);

                NavigationCount++;
            };

            _core.NavigationCompleted += (sender, e) => _navigations.Remove(e.NavigationId);
        }

        public void Post(Action action) => _window.BeginInvoke(action);

        public void Navigate(string url) => _core.Navigate(url);

        public Task<string> Call(
            string method,
            string parameters) => _core.CallDevToolsProtocolMethodAsync(
                method,
                parameters);

        public void Subscribe(
            string eventName,
            Action<string> handler)
        {
            _core.GetDevToolsProtocolEventReceiver(eventName).DevToolsProtocolEventReceived += (sender, e) => handler(e.ParameterObjectAsJson);
        }

        public void SubscribeNewWindow(Action<string> handler)
        {
            _core.NewWindowRequested += (sender, e) =>
            {
                e.Handled = true; //nobody can control another window

                handler(e.Uri);
            };
        }

        /// <summary>
        /// The browser is another process, it holds its folder for some time after the window is closed.
        /// </summary>
        public void WaitExit()
        {
            try
            {
                using var process = Process.GetProcessById(_processId);

                process.WaitForExit(EXIT_TIMEOUT_IN_MS);
            }
            catch (ArgumentException)
            {
                //the process is already closed
            }
        }
    }
}
