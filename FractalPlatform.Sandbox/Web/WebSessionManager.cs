using FractalPlatform.Client.Api;
using FractalPlatform.Client.Sessions;
using FractalPlatform.Client.UI.DOM.Controls;
using FractalPlatform.Common.Debuging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Runs one application in one user session and translates browser requests to its forms.
    /// It is the same approach as UserSessionManager in FractalPlatform.MAUI.
    /// </summary>
    public class WebSessionManager : FormActions
    {
        private const string LOCAL_IP = "127.0.0.1";

        private readonly Action<Exception> _onError;

        private double _totalMs;

        private double _renderMs;

        /// <param name="onError">Called for each error of the application, can be null</param>
        public WebSessionManager(
            UserSession userSession,
            Action<Exception> onError = null) : base(userSession)
        {
            _onError = onError;
        }

        public bool NeedReloadForm
        {
            get
            {
                lock (UserSession.Application.Instance)
                {
                    return UserSession.HasForms && UserSession.ActiveForm.NeedReloadData;
                }
            }
        }

        /// <summary>
        /// Next items of the long list, script.js requests them when the user opens the list or looks for a text.
        /// </summary>
        public ControlData LoadControlData(
            string control,
            string text,
            string skip)
        {
            lock (UserSession.Application.Instance)
            {
                if (!UserSession.HasForms)
                {
                    return null;
                }

                return UserSession.ActiveForm.LoadControlData(
                    control,
                    text,
                    Math.Max(ParseInt(skip) ?? 0, 0));
            }
        }

        public WebResult Get(
            string form,
            IQueryCollection query)
        {
            return Execute(query["tag"], () =>
            {
                var click = query["click"].ToString();

                var index = ParseInt(query["index"]);

                var page = ParseInt(query["page"]);

                var filter = query["filter"].ToString();

                if (string.IsNullOrEmpty(form) ||
                    query["ns"] == "1" ||
                    !HasForm(form))
                {
                    StartApplication();
                }

                //form can be not available after start, for example when user has to login first
                if (!string.IsNullOrEmpty(form) &&
                    HasForm(form) &&
                    !OpenByUrl(form, click, index, page, filter))
                {
                    return RedirectToStart();
                }

                if (!UserSession.HasForms)
                {
                    return WebResult.Html(WebPage.RenderMessage("Application doesn't have opened forms."));
                }

                if (UserSession.Context.HasDimensionStates)
                {
                    UserSession.SaveData();

                    UserSession.ReloadData();
                }

                UserSession.RefreshForm();

                if (page == null && UserSession.ActiveForm.GetCurrentPage() != null)
                {
                    return RedirectToActiveForm();
                }

                return RenderActiveForm();
            });
        }

        public WebResult Post(
            string form,
            IFormCollection formCollection)
        {
            var formData = formCollection.ToDictionary(x => x.Key, x => JoinNotEmpty(x.Value));

            return Execute(null, () =>
            {
                var btn = GetBtn(formData);

                if (!UserSession.HasForms || string.IsNullOrEmpty(btn))
                {
                    return RedirectToStart();
                }

                UserSession.EnsureForm(form, formData.GetValueOrDefault("docID"), formData.GetValueOrDefault("parentKey"));

                UserSession.ParseScroll(formData.GetValueOrDefault("Scroll"));

                bool needRedirect;

                if (btn == "EditRow")
                {
                    OpenRow(formData);

                    needRedirect = true;
                }
                else
                {
                    needRedirect = DoAction(
                        btn,
                        formData,
                        formCollection.Files.Select(x => new ApiFile
                        {
                            FileName = x.FileName,
                            ContentType = x.ContentType,
                            Length = x.Length,
                            CopyTo = x.CopyTo
                        }).ToList());
                }

                if (!UserSession.HasForms) //the last form is closed
                {
                    return RedirectToStart();
                }

                if (!UserSession.ActiveForm.HasValidationErrors)
                {
                    UserSession.NeedRefreshForm();
                }
                else
                {
                    LogValidationErrors();
                }

                if (needRedirect)
                {
                    return RedirectToActiveForm();
                }

                UserSession.RefreshForm();

                return RenderActiveForm();
            });
        }

        //script.js posts the link of the row when the form has entered values. Only the web server keeps these values.
        private void OpenRow(Dictionary<string, string> formData)
        {
            var editKeyAndIndex = formData["EditKey"].Split(';');

            Click(
                editKeyAndIndex[0],
                ParseInt(editKeyAndIndex.ElementAtOrDefault(1)));
        }

        private WebResult Execute(
            string tag,
            Func<WebResult> action)
        {
            //browser sends requests in parallel, but a session has only one stack of forms
            lock (UserSession.Application.Instance)
            {
                var stopwatch = Stopwatch.StartNew();

                UserSession.SetUserContext(tag, LOCAL_IP, false, null);

                try
                {
                    using (DebugManager.StartProfiler(
                        UserSession.Application.Name,
                        "request"))
                    {
                        return ExecuteWithErrors(action);
                    }
                }
                finally
                {
                    _totalMs += stopwatch.Elapsed.TotalMilliseconds;
                }
            }
        }

        private WebResult ExecuteWithErrors(Func<WebResult> action)
        {
            try
            {
                return action();
            }
            catch (Exception ex)
            {
                LogError(ex);

                _onError?.Invoke(ex);

                if (!HandleError(ex))
                {
                    return WebResult.Html(WebPage.RenderError(ex));
                }
            }

            //application handled the error, show the form which it left
            try
            {
                if (!UserSession.HasForms)
                {
                    return RedirectToStart();
                }

                UserSession.RefreshForm();

                return RenderActiveForm();
            }
            catch (Exception ex)
            {
                LogError(ex);

                _onError?.Invoke(ex);

                return WebResult.Html(WebPage.RenderError(ex));
            }
        }

        public void ResetStatistics()
        {
            lock (UserSession.Application.Instance)
            {
                _totalMs = 0;

                _renderMs = 0;
            }
        }

        /// <returns>Time of all requests since the reset and the part of it which was spent for html</returns>
        public (double TotalMs, double RenderMs) ReadStatistics()
        {
            lock (UserSession.Application.Instance)
            {
                return (_totalMs, _renderMs);
            }
        }

        private void StartApplication()
        {
            //forms are dropped, not closed: new session must not call handlers of the previous one
            UserSession.ActiveForms.Clear();

            UserSession.Application.Start();
        }

        private bool HasForm(string form) => UserSession.ActiveForms.Any(x => x.ActiveForm.Name == form);

        private WebResult RenderActiveForm()
        {
            UserSession.ActiveRenderForm.Scroll = UserSession.Scroll;

            var stopwatch = Stopwatch.StartNew();

            try
            {
                return WebResult.Html(UserSession.ActiveForm.HasLayout ?
                                        UserSession.ActiveRenderForm.Render() :
                                        WebPage.Render(UserSession));
            }
            finally
            {
                _renderMs += stopwatch.Elapsed.TotalMilliseconds;
            }
        }

        private WebResult RedirectToStart()
        {
            return WebResult.Redirect(UserSession.Application.Name,
                                      null,
                                      ("ns", "1"),
                                      ("tag", UserSession.Context.UrlTag));
        }

        private WebResult RedirectToActiveForm()
        {
            var activeForm = UserSession.ActiveForm;

            return WebResult.Redirect(UserSession.Application.Name,
                                      activeForm.Name,
                                      ("ns", "0"),
                                      ("page", activeForm.GetCurrentPage()?.ToString()),
                                      ("filter", activeForm.Filter),
                                      ("tag", UserSession.Context.UrlTag));
        }

        private static int? ParseInt(string value) => int.TryParse(value, out var result) ? result : null;

        //own layouts repeat service fields like EditKey, only one of them has a value
        private static string JoinNotEmpty(StringValues values) => string.Join(",", values.Where(x => !string.IsNullOrEmpty(x)));

        /// <returns>false when all forms are closed</returns>
        private bool OpenByUrl(
            string form,
            string click,
            int? index,
            int? page,
            string filter)
        {
            //find parent form
            while (UserSession.ActiveForm.Name != form)
            {
                if (!UserSession.CloseForm()) //application does not allow to close the form
                {
                    return true;
                }

                if (!UserSession.HasForms)
                {
                    return false;
                }
            }

            UserSession.ActiveForm.RefreshForm();

            if (!string.IsNullOrEmpty(click))
            {
                Click(click, index);
            }
            else if (page != null)
            {
                MovePage(page.Value);
            }

            if (!UserSession.HasForms)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(filter))
            {
                UserSession.ActiveForm.OnFilterChanged(filter);
            }

            return true;
        }

        private string GetBtn(Dictionary<string, string> formData)
        {
            if (formData.ContainsKey("btn"))
                return formData["btn"];

            if (formData.ContainsKey("sbtn"))
                return formData["sbtn"];

            return null;
        }
    }
}
