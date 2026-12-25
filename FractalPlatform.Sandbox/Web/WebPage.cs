using FractalPlatform.Client.Sessions;
using FractalPlatform.Common.Exceptions;
using FractalPlatform.Database.Engine;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Standard page for forms without own layout, the same markup as Views/Home/Index.cshtml of the web server.
    /// </summary>
    public static class WebPage
    {
        public static string Render(UserSession userSession)
        {
            var form = userSession.ActiveForm;

            var renderForm = userSession.ActiveRenderForm;

            var app = userSession.Application;

            var theme = form.GetUserTheme();

            var themeUrl = form.IsCustomUserTheme() ? $"/files/{app.Name}/{theme}.css" : $"/css/{theme}.css";

            //body is rendered first, it can write messages to the application log
            var body = renderForm.Render();

            var html = $"""
                <!DOCTYPE html>
                <html lang="en">
                <head>
                    <meta charset="utf-8" />
                    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                    <title>{Encode(app.Name)}</title>
                    <link rel="stylesheet" href="/lib/bootstrap/dist/css/bootstrap.min.css" />
                    <link rel="stylesheet" href="/css/Site.css" />
                    <link rel="stylesheet" href="{Encode(themeUrl)}" />
                    {renderForm.RenderStyles()}
                    {renderForm.RenderLogs()}
                    {RenderAsyncReload(userSession)}
                </head>
                <body>
                    <main role="main" class="pb-3">
                        <div class="text-center">
                            <form id="frm" action="/{Encode(app.Name)}/{Encode(form.Name)}" enctype="multipart/form-data" method="post">
                                <input type="hidden" name="EditKey" value="" />
                                <input type="hidden" name="MenuAction" value="" />
                                <input type="hidden" id="Scroll" name="Scroll" value="" />
                                <input type="hidden" id="sbtn" name="sbtn" value="" />
                                <input type="hidden" id="docID" name="docID" value="{form.DocID}" />
                                <input type="hidden" id="parentKey" name="parentKey" value="{Encode(form.ParentKey.ToString())}" />
                                <input type="hidden" id="windowId" name="windowId" value="{app.WindowID}" />
                                <div style="width:100%;height:100%" align="center">
                                    <table id="Main" cellspacing="10" cellpadding="10" nowrap>
                                        <tr>
                                            <td id="tdTools" style="display:none;" align="left" nowrap></td>
                                            <td valign="top" align="right" nowrap>{RenderHeader(userSession)}</td>
                                        </tr>
                                        <tr>
                                            <td colspan="2">{body}</td>
                                        </tr>
                                        <tr>
                                            <td colspan="2" align="right">{RenderFooter(userSession)}</td>
                                        </tr>
                                    </table>
                                </div>
                            </form>
                        </div>
                    </main>
                    {renderForm.RenderScrollScript()}
                </body>
                </html>
                """;

            form.SaveLanguageKeys(app.Client);

            return html;
        }

        public static string RenderError(Exception ex)
        {
            var code = ex is BaseException baseException ? $"[ER-{baseException.Code}] " : string.Empty;

            return RenderMessage($"Something went wrong. Error: {code}{ex.Message}");
        }

        public static string RenderMessage(string message)
        {
            return $"""
                <!DOCTYPE html>
                <html lang="en">
                <head><meta charset="utf-8" /><title>Fractal Platform</title></head>
                <body style="background-color:black;color:white;font-family:sans-serif">
                    <p>{Encode(message)}</p>
                    <p><a href="/" style="color:lightblue">Restart application</a></p>
                </body>
                </html>
                """;
        }

        private static string Encode(string value) => WebUtility.HtmlEncode(value);

        private static string RenderAsyncReload(UserSession userSession)
        {
            var asyncReloadForm = userSession.ActiveForm.AsyncReloadForm;

            if (!asyncReloadForm.IsEnabled)
            {
                return string.Empty;
            }

            return $$"""
                <script>
                    setInterval(async () => {
                        const response = await fetch('/NeedReloadForm');

                        if (await response.text() === 'true') {
                            document.getElementById('btnRefresh')?.click();
                        }
                    }, {{asyncReloadForm.IntervalInSec * 1000}});
                </script>
                """;
        }

        private static string RenderHeader(UserSession userSession)
        {
            var form = userSession.ActiveForm;

            var sb = new StringBuilder();

            if (form.IsFilterButtonVisible)
            {
                sb.Append($"""<input type="text" name="FilterText" value="{Encode(form.Filter)}" /> """);
                sb.Append(RenderButton(userSession, "Filter", form.FilterButtonText));
            }

            if (form.IsThemeButtonVisible &&
                ((form.IsLoginPage && form.IsChooseThemeOnLoginPage) || form.IsChooseThemeOnAllPages))
            {
                sb.Append(RenderSelect("UITheme",
                                       "themeChanged(this)",
                                       form.Themes.Select(x => x.ToString()),
                                       form.GetUserTheme()));
            }

            if (form.IsLanguageButtonVisible &&
                ((form.IsLoginPage && form.IsChooseLanguageOnLoginPage) || form.IsChooseLanguageOnAllPages))
            {
                sb.Append(RenderSelect("UILanguage",
                                       "languageChanged(this)",
                                       form.Languages,
                                       form.Context.User.Language));
            }

            return sb.ToString();
        }

        private static string RenderFooter(UserSession userSession)
        {
            var form = userSession.ActiveForm;

            var renderForm = userSession.ActiveRenderForm;

            var sb = new StringBuilder();

            if (form.IsPrevPageButtonVisible)
            {
                sb.Append(RenderButton(userSession, "PrevPage", form.PrevPageButtonText, renderForm.OnClickPrevPageScript(), form.IsPrevPageButtonEnabled));
            }

            if (form.IsNextPageButtonVisible)
            {
                sb.Append(RenderButton(userSession, "NextPage", form.NextPageButtonText, renderForm.OnClickNextPageScript(), form.IsNextPageButtonEnabled));
            }

            if (form.IsRefreshButtonVisible)
            {
                sb.Append(RenderButton(userSession, "Refresh", form.RefreshButtonText));
            }

            if (form.IsUpdateButtonVisible)
            {
                sb.Append(RenderButton(userSession, "Update", form.UpdateButtonText));
            }

            if (form.IsSaveButtonVisible)
            {
                sb.Append(RenderButton(userSession, "Save", form.SaveButtonText));
            }

            if (form.IsCancelButtonVisible)
            {
                sb.Append(RenderButton(userSession, "Cancel", form.CancelButtonText));
            }

            return sb.ToString();
        }

        private static string RenderButton(
            UserSession userSession,
            string name,
            string text,
            string onClick = null,
            bool isEnabled = true)
        {
            var click = onClick != null ? $"onclick=\"{onClick}\"" : string.Empty;

            var disabled = !isEnabled ? "disabled" : string.Empty;

            return $"""<button type="submit" name="btn" value="{name}" id="btn{name}" style="min-width:90px;" {click} {disabled}>{Encode(userSession.ActiveForm.GetLocalizedValue(text))}</button> """;
        }

        private static string RenderSelect(
            string name,
            string onChange,
            IEnumerable<string> items,
            string selectedItem)
        {
            var options = items.Select(x => $"<option{(x == selectedItem ? " selected" : string.Empty)}>{Encode(x)}</option>");

            return $"""<select name="{name}" onchange="{onChange}">{string.Concat(options)}</select> """;
        }
    }
}
