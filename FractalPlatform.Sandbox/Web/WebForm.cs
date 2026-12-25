using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Window with a browser which shows the application.
    /// </summary>
    public class WebForm : Form
    {
        private readonly WebView2 _webView = new WebView2();

        private readonly string _url;

        private readonly string _browserFolder;

        private readonly Func<CoreWebView2, Task> _onReady;

        protected override bool ShowWithoutActivation => _onReady != null;

        public WebForm(
            string appName,
            string url)
        {
            _url = url;

            Text = $"{appName} | {url} | {StudioCommands.Hint}";
            ClientSize = new Size(1280, 800);
            StartPosition = FormStartPosition.CenterScreen;

            _webView.Dock = DockStyle.Fill;
            _webView.KeyDown += WebView_KeyDown;

            Controls.Add(_webView);
        }

        /// <summary>
        /// Window for the API: it does not open a page itself.
        /// </summary>
        /// <param name="browserFolder">Folder for cookies and cache of the browser</param>
        public WebForm(
            string appName,
            string url,
            bool isHidden,
            string browserFolder,
            Func<CoreWebView2, Task> onReady) : this(appName, url)
        {
            _browserFolder = browserFolder;

            _onReady = onReady;

            if (isHidden) //pages of a window which is not shown are not drawn, so it is outside of all screens
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(SystemInformation.VirtualScreen.Left - Width - 100, SystemInformation.VirtualScreen.Top);
                ShowInTaskbar = false;
            }
        }

        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (_onReady != null)
            {
                await OpenForApi();

                return;
            }

            try
            {
                await _webView.EnsureCoreWebView2Async();

                _webView.CoreWebView2.Navigate(_url);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Cannot start WebView2: {ex.Message}\n\nThe application is available in a browser: {_url}",
                                "Web interface",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Error);
            }
        }

        private async Task OpenForApi()
        {
            try
            {
                //the browser must draw pages of a window which is behind other windows or outside of the screen
                var environment = await CoreWebView2Environment.CreateAsync(
                    null,
                    _browserFolder,
                    new CoreWebView2EnvironmentOptions("--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding"));

                await _webView.EnsureCoreWebView2Async(environment);

                await _onReady(_webView.CoreWebView2);
            }
            catch (Exception ex)
            {
                WebSessionManager.LogError(ex);

                Close();
            }
        }

        private void WebView_KeyDown(object sender, KeyEventArgs e)
        {
            if (StudioCommands.IsCommand(e))
            {
                e.Handled = true; //do not open bookmarks or printing of the browser

                //message boxes are not allowed inside of an event of WebView2
                BeginInvoke(() => StudioCommands.Execute(e.KeyCode));
            }
        }
    }
}
