using Microsoft.Web.WebView2.WinForms;
using System;
using System.Drawing;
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

        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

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
