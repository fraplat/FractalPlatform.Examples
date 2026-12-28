using FractalPlatform.Client.App;
using FractalPlatform.Client.Sessions;
using FractalPlatform.Client.UI.DOM.Controls;
using FractalPlatform.Client.UI.DOM.Controls.Component;
using FractalPlatform.Client.UI.DOM.Controls.Grid;
using FractalPlatform.Common;
using FractalPlatform.Common.Debuging;
using FractalPlatform.Common.Enums;
using FractalPlatform.Common.Exceptions;
using FractalPlatform.Database.Dimensions;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;
using FractalPlatform.Database.Storages;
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
    public class WebSessionManager
    {
        private const string LOCAL_IP = "127.0.0.1";

        private const int MAX_LOAD_FILE_IN_MB = 32;

        private readonly UserSession _userSession;

        private readonly Action<Exception> _onError;

        /// <summary>
        /// Uploaded files work like in AutoTesting of the platform: their names are constant and they are not saved.
        /// </summary>
        public bool IsRecording { get; set; }

        private double _totalMs;

        private double _renderMs;

        /// <param name="onError">Called for each error of the application, can be null</param>
        public WebSessionManager(
            UserSession userSession,
            Action<Exception> onError = null)
        {
            _userSession = userSession;

            _onError = onError;
        }

        public bool NeedReloadForm
        {
            get
            {
                lock (_userSession.Application.Instance)
                {
                    return _userSession.HasForms && _userSession.ActiveForm.NeedReloadData;
                }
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

                if (!_userSession.HasForms)
                {
                    return WebResult.Html(WebPage.RenderMessage("Application doesn't have opened forms."));
                }

                if (_userSession.Context.HasDimensionStates)
                {
                    _userSession.SaveData();

                    _userSession.ReloadData();
                }

                _userSession.RefreshForm();

                if (page == null && _userSession.ActiveForm.GetCurrentPage() != null)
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

                if (!_userSession.HasForms || string.IsNullOrEmpty(btn))
                {
                    return RedirectToStart();
                }

                _userSession.EnsureForm(form, formData.GetValueOrDefault("docID"), formData.GetValueOrDefault("parentKey"));

                _userSession.ParseScroll(formData.GetValueOrDefault("Scroll"));

                var needRedirect = DoAction(
                    btn,
                    formData,
                    formCollection.Files);

                if (!_userSession.HasForms) //the last form is closed
                {
                    return RedirectToStart();
                }

                if (!_userSession.ActiveForm.HasValidationErrors)
                {
                    _userSession.NeedRefreshForm();
                }
                else
                {
                    LogValidationErrors();
                }

                if (needRedirect)
                {
                    return RedirectToActiveForm();
                }

                _userSession.RefreshForm();

                return RenderActiveForm();
            });
        }

        /// <returns>true when the browser has to be redirected to the active form</returns>
        public bool DoAction(
            string btn,
            Dictionary<string, string> formData,
            IFormFileCollection files)
        {
            var overrideFileNames = UploadFiles(formData, files);

            var needRedirect = false;

            if (!DoFormActions(btn, formData, overrideFileNames, ref needRedirect) &&
                !DoControlActions(btn, formData, overrideFileNames) &&
                !DoGridAndComponentActions(btn, formData))
            {
                throw new BaseException(1059);
            }

            return needRedirect;
        }

        private WebResult Execute(
            string tag,
            Func<WebResult> action)
        {
            //browser sends requests in parallel, but a session has only one stack of forms
            lock (_userSession.Application.Instance)
            {
                var stopwatch = Stopwatch.StartNew();

                _userSession.SetUserContext(tag, LOCAL_IP, false, null);

                try
                {
                    using (DebugManager.StartProfiler(
                        _userSession.Application.Name,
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
                if (!_userSession.HasForms)
                {
                    return RedirectToStart();
                }

                _userSession.RefreshForm();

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
            lock (_userSession.Application.Instance)
            {
                _totalMs = 0;

                _renderMs = 0;
            }
        }

        /// <returns>Time of all requests since the reset and the part of it which was spent for html</returns>
        public (double TotalMs, double RenderMs) ReadStatistics()
        {
            lock (_userSession.Application.Instance)
            {
                return (_totalMs, _renderMs);
            }
        }

        public bool HandleError(Exception ex)
        {
            var code = (ex as BaseException)?.Code ?? 0;

            var info = _userSession.HasForms ?
                        new ErrorInfo(_userSession.ActiveCollection,
                                      _userSession.ActiveFormParentAttrPath,
                                      _userSession.ActiveFormDocID,
                                      code,
                                      ex.Message,
                                      ex.StackTrace) :
                        new ErrorInfo(null,
                                      null,
                                      0,
                                      code,
                                      ex.Message,
                                      ex.StackTrace);

            return _userSession.Application.OnErrorWithDebug(info);
        }

        public static void LogError(Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Error: {ex}");
            Console.ForegroundColor = ConsoleColor.Green;
        }

        private void StartApplication()
        {
            //forms are dropped, not closed: new session must not call handlers of the previous one
            _userSession.ActiveForms.Clear();

            _userSession.Application.Start();
        }

        private bool HasForm(string form) => _userSession.ActiveForms.Any(x => x.ActiveForm.Name == form);

        private WebResult RenderActiveForm()
        {
            _userSession.ActiveRenderForm.Scroll = _userSession.Scroll;

            var stopwatch = Stopwatch.StartNew();

            try
            {
                return WebResult.Html(_userSession.ActiveForm.HasLayout ?
                                        _userSession.ActiveRenderForm.Render() :
                                        WebPage.Render(_userSession));
            }
            finally
            {
                _renderMs += stopwatch.Elapsed.TotalMilliseconds;
            }
        }

        private WebResult RedirectToStart()
        {
            return WebResult.Redirect(_userSession.Application.Name,
                                      null,
                                      ("ns", "1"),
                                      ("tag", _userSession.Context.UrlTag));
        }

        private WebResult RedirectToActiveForm()
        {
            var activeForm = _userSession.ActiveForm;

            return WebResult.Redirect(_userSession.Application.Name,
                                      activeForm.Name,
                                      ("ns", "0"),
                                      ("page", activeForm.GetCurrentPage()?.ToString()),
                                      ("filter", activeForm.Filter),
                                      ("tag", _userSession.Context.UrlTag));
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
            while (_userSession.ActiveForm.Name != form)
            {
                if (!_userSession.CloseForm()) //application does not allow to close the form
                {
                    return true;
                }

                if (!_userSession.HasForms)
                {
                    return false;
                }
            }

            _userSession.ActiveForm.RefreshForm();

            if (!string.IsNullOrEmpty(click))
            {
                Click(click, index);
            }
            else if (page != null)
            {
                MovePage(page.Value);
            }

            if (!_userSession.HasForms)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(filter))
            {
                _userSession.ActiveForm.OnFilterChanged(filter);
            }

            return true;
        }

        public void Click(
            string click,
            int? index)
        {
            var controls = _userSession.ActiveForm.Controls;

            var compDomControl = GetComponentControlBySubName(controls, click);

            if (index != null) //double click on a row
            {
                if (compDomControl != null)
                {
                    compDomControl.OnDoubleClick(_userSession,
                                                 index.Value,
                                                 _userSession.ActiveHandleResult,
                                                 _userSession.ActiveHandleCollIdentity);
                }
                else
                {
                    GetGridControlByName(controls, click)?.OnDoubleClick(_userSession,
                                                                         (uint)index.Value,
                                                                         _userSession.ActiveHandleResult,
                                                                         _userSession.ActiveHandleCollIdentity);
                }
            }
            else if (compDomControl != null)
            {
                compDomControl.OnClick(click);
            }
            else
            {
                var domControl = GetControlByName(controls, click);

                if (domControl != null)
                {
                    domControl.OnClick();
                }
                else
                {
                    GetGridControlBySubName(controls, click)?.OnClick(click);
                }
            }
        }

        public void MovePage(int page)
        {
            var currentPage = (int?)_userSession.ActiveForm.GetCurrentPage();

            if (currentPage == null || page == currentPage)
            {
                return;
            }

            if (page == currentPage + 1)
            {
                _userSession.ActiveForm.OnNextPageClick();
            }
            else if (page == currentPage - 1)
            {
                _userSession.ActiveForm.OnPrevPageClick();
            }
            else
            {
                _userSession.ActiveForm.OnMovePageClick((uint)page);
            }

            _userSession.NeedRefreshForm();
        }

        private Dictionary<string, string> UploadFiles(
            Dictionary<string, string> formData,
            IFormFileCollection uploads)
        {
            var overrideFileNames = new Dictionary<string, string>();

            var files = uploads.Where(x => !string.IsNullOrEmpty(x.FileName)).ToList();

            var fileInfos = files.Select(x =>
            {
                var newFileName = GetFileControlValue(_userSession.ActiveForm.Controls, formData, x.FileName);

                if (string.IsNullOrEmpty(newFileName))
                {
                    newFileName = IsRecording ?
                                    $"{FileHelper.CreateUniqueFileName(true)}.{System.IO.Path.GetExtension(x.FileName)}" : //the second dot is the same as in the platform
                                    $"{FileHelper.CreateUniqueFileName(false)}{System.IO.Path.GetExtension(x.FileName)}";
                }

                return new UploadFileInfo(x.FileName, newFileName, x.ContentType, x.Length);
            }).ToList();

            if (!_userSession.Application.OnUploadFiles(fileInfos))
            {
                return overrideFileNames;
            }

            for (int i = 0; i < fileInfos.Count; i++)
            {
                var fileInfo = fileInfos[i];

                if (fileInfo.Length > MAX_LOAD_FILE_IN_MB * 1024 * 1024)
                {
                    throw new BaseException(1058, $"File limit {MAX_LOAD_FILE_IN_MB} mb");
                }

                overrideFileNames[fileInfo.FileName] = fileInfo.NewFileName;

                if (IsRecording)
                {
                    continue;
                }

                var directory = _userSession.Application.GetFilesPath();

                System.IO.Directory.CreateDirectory(directory);

                using var fileStream = new System.IO.FileStream(System.IO.Path.Combine(directory, System.IO.Path.GetFileName(fileInfo.NewFileName)), System.IO.FileMode.Create);

                files[i].CopyTo(fileStream);
            }

            return overrideFileNames;
        }

        private string GetFileControlValue(List<DOMControl> controls,
                                       Dictionary<string, string> formData,
                                       string fileName)
        {
            foreach (var domControl in controls)
            {
                var name = domControl.Name;

                if (formData.ContainsKey(name) &&
                    formData[name] == fileName &&
                    !string.IsNullOrEmpty(domControl.Value))
                {
                    return domControl.Value;
                }

                var value = GetFileControlValue(domControl.Controls, formData, fileName);

                if (value != null)
                {
                    return value;
                }
            }

            return null;
        }

        private DOMControl GetControl(List<DOMControl> domControls,
                                      Func<DOMControl, bool> filter,
                                      bool allowDisabled = false)
        {
            foreach (var domControl in domControls)
            {
                if (domControl.Visible &&
                    (domControl.Enabled || allowDisabled))
                {
                    if (filter(domControl))
                        return domControl;

                    var subDOMControl = GetControl(domControl.Controls, filter, allowDisabled);

                    if (subDOMControl != null)
                        return subDOMControl;
                }
            }

            return null;
        }

        private ComponentDOMControl GetComponentControlBySubName(List<DOMControl> domControls, string name)
        {
            return (ComponentDOMControl)GetControl(domControls,
                                              domControl => name.StartsWith(domControl.Name) &&
                                                            domControl is ComponentDOMControl,
                                              true);
        }

        private DOMControl GetControlByName(List<DOMControl> domControls, string name)
        {
            return GetControl(domControls,
                              domControl => domControl.Name.Equals(name));
        }

        private GridDOMControl GetGridControlByName(List<DOMControl> domControls, string name)
        {
            return (GridDOMControl)GetControl(domControls,
                                              domControl => domControl.Name.Equals(name) &&
                                                            domControl is GridDOMControl,
                                              true);
        }

        private GridDOMControl GetGridControlBySubName(List<DOMControl> domControls, string name)
        {
            return (GridDOMControl)GetControl(domControls,
                                              domControl => name.StartsWith(domControl.Name) &&
                                                            domControl is GridDOMControl,
                                              true);
        }

        private TextBoxDOMControl GetTextControlByName(List<DOMControl> domControls, string name, bool allowDisabled = false)
        {
            return (TextBoxDOMControl)GetControl(domControls,
                                                 domControl => domControl.Name.Equals(name) &&
                                                               domControl is TextBoxDOMControl,
                                                 allowDisabled);
        }

        private void LogValidationErrors()
        {
            _userSession.Application.Log(string.Join(';', _userSession.ActiveForm.ValidationErrors));
        }

        private void SaveControls(Dictionary<string, string> formData,
                                  Dictionary<string, string> overrideFileNames,
                                  List<DOMControl> domControls)
        {
            foreach (var domControl in domControls)
            {
                var name = domControl.Name;

                if (domControl is ComponentDOMControl componentDOMControl)
                {
                    foreach (var form in formData.Where(x => x.Key.StartsWith(domControl.Name))) //search sub controls
                    {
                        var value = form.Value;

                        if (domControl.Value != value)
                        {
                            componentDOMControl.OnValueChanged(form.Key, new AttrValue(value));
                        }
                    }
                }
                else if (domControl.ParentForm.HasLayout && //grid controls can be editable only in layout
                         domControl is GridDOMControl gridDOMControl)
                {
                    foreach (var form in formData.Where(x => x.Key.StartsWith(domControl.Name))) //search sub controls
                    {
                        var value = form.Value;

                        gridDOMControl.OnValueChanged(form.Key, new AttrValue(value));
                    }
                }
                else
                {
                    if (formData.ContainsKey(name))
                    {
                        var value = formData[name];

                        if (overrideFileNames.ContainsKey(value))
                        {
                            value = overrideFileNames[value];
                        }

                        if (domControl.Value != value)
                        {
                            if (domControl is CheckBoxDOMControl)
                            {
                                domControl.OnValueChanged(new AttrValue(bool.Parse(value)));
                            }
                            else if (domControl is GroupBoxDOMControl)
                            {
                                //do nothing
                            }
                            else
                            {
                                //Do not inject values
                                if (!domControl.IsInjectAllowed && QueryHelper.IsJson(value))
                                {
                                    throw new BaseException(1046, $"Inject json in '{domControl.KeyMap}' control is not allowed. Did you miss Style:'Inject:true' style for the control ?");
                                }

                                domControl.OnValueChanged(new AttrValue(value));
                            }
                        }
                    }
                }

                SaveControls(formData, overrideFileNames, domControl.Controls);
            }
        }

        private string GetBtn(Dictionary<string, string> formData)
        {
            if (formData.ContainsKey("btn"))
                return formData["btn"];

            if (formData.ContainsKey("sbtn"))
                return formData["sbtn"];

            return null;
        }

        private bool DoFormActions(string btn,
                                   Dictionary<string, string> formData,
                                   Dictionary<string, string> overrideFileNames,
                                   ref bool needRedirect)
        {
            if (btn.Equals("Save"))
            {
                if (_userSession.ActiveForm.IsSaveButtonVisible)
                {
                    SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                    _userSession.ActiveForm.SaveForm();

                    _userSession.ActiveForm.FirstPage();

                    if (!_userSession.ActiveForm.HasValidationErrors)
                    {
                        var result = new FormResult(true,
                                                    _userSession.ActiveForm.Collection,
                                                    _userSession.ActiveForm.DocID);

                        if (_userSession.CloseForm(result))
                        {
                            if (result.NeedReloadData)
                            {
                                _userSession.ReloadData();
                            }

                            _userSession.NeedRefreshForm();

                            needRedirect = true;
                        }
                    }
                    else
                    {
                        LogValidationErrors();
                    }
                }
                else
                {
                    throw new BaseException(1048, "Save button is not visible");
                }

                return true;
            }
            else if (btn.Equals("Update"))
            {
                if (_userSession.ActiveForm.IsUpdateButtonVisible)
                {
                    SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                    _userSession.ActiveForm.SaveForm();

                    _userSession.ActiveForm.FirstPage();

                    if (!_userSession.ActiveForm.HasValidationErrors)
                    {
                        _userSession.ActiveForm.SaveData(_userSession.Application.Client);
                    }
                    else
                    {
                        LogValidationErrors();
                    }
                }
                else
                {
                    throw new BaseException(1253, "Update button is not visible");
                }

                return true;
            }
            else if (btn.Equals("Refresh"))
            {
                if (_userSession.ActiveForm.IsRefreshButtonVisible)
                {
                    _userSession.ReloadData();

                    _userSession.NeedRefreshForm();
                }
                else
                {
                    throw new BaseException(1254, "Refresh button is not visible");
                }

                return true;
            }
            else if (btn.Equals("Cancel"))
            {
                if (_userSession.ActiveForm.IsCancelButtonVisible)
                {
                    var result = new FormResult(false,
                                                _userSession.ActiveForm.Collection,
                                                _userSession.ActiveForm.DocID);

                    if (_userSession.CloseForm(result))
                    {
                        needRedirect = true;
                    }
                }
                else
                {
                    throw new BaseException(1049, "Cancel button is not visible");
                }

                return true;
            }
            else if (btn.Equals("Filter"))
            {
                if (_userSession.ActiveForm.IsFilterButtonVisible)
                {
                    var filter = formData.ContainsKey("FilterText") ? formData["FilterText"] : null;

                    _userSession.ActiveForm.OnFilterChanged(filter);

                    _userSession.NeedRefreshForm();

                    needRedirect = true;
                }
                else
                {
                    throw new BaseException(1050, "Filter button is not visible");
                }

                return true;
            }
            else if (btn.Equals("EditLanguage"))
            {
                var language = formData["UILanguage"];

                _userSession.SetUserLanguage(language);

                _userSession.NeedRefreshForm();

                return true;
            }
            else if (btn.Equals("EditTheme"))
            {
                var theme = Enum.Parse<ThemeType>(formData["UITheme"]);

                _userSession.SetUserTheme(theme);

                _userSession.NeedRefreshForm();

                return true;
            }
            else if (btn.Equals("EditDimensions"))
            {
                _userSession.ActiveForm.EditDimensions();

                _userSession.NeedRefreshForm();

                return true;
            }
            else if (btn.Equals("EditJson"))
            {
                _userSession.ActiveForm.EditJson();

                _userSession.NeedRefreshForm();

                return true;
            }
            else if (btn.Equals("PrevPage"))
            {
                if (_userSession.ActiveForm.IsEditableForm) //always wizard
                {
                    SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                    _userSession.ActiveForm.SaveForm();

                    if (!_userSession.ActiveForm.HasValidationErrors)
                    {
                        _userSession.ActiveForm.OnPrevPageClick();

                        _userSession.NeedRefreshForm();

                        needRedirect = true;
                    }
                    else
                    {
                        LogValidationErrors();
                    }
                }
                else
                {
                    _userSession.ActiveForm.OnPrevPageClick();

                    _userSession.NeedRefreshForm();

                    needRedirect = true;
                }

                return true;
            }
            else if (btn.Equals("NextPage"))
            {
                if (_userSession.ActiveForm.IsEditableForm) //always wizard
                {
                    SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                    _userSession.ActiveForm.SaveForm();

                    if (!_userSession.ActiveForm.HasValidationErrors)
                    {
                        _userSession.ActiveForm.OnNextPageClick();

                        _userSession.NeedRefreshForm();

                        needRedirect = true;
                    }
                    else
                    {
                        LogValidationErrors();
                    }
                }
                else
                {
                    _userSession.ActiveForm.OnNextPageClick();

                    _userSession.NeedRefreshForm();

                    needRedirect = true;
                }

                return true;
            }
            else
            {
                return false;
            }
        }

        private bool DoControlActions(string btn,
                                      Dictionary<string, string> formData,
                                      Dictionary<string, string> overrideFileNames)
        {
            if (btn.Equals("[E]"))
            {
                var editKey = formData["EditKey"];

                var domControl = GetTextControlByName(_userSession.ActiveForm.Controls, editKey, true);

                if (domControl != null)
                {
                    domControl.OnSubFormClick(_userSession);

                    if (_userSession.HasForms)
                    {
                        _userSession.ActiveForm.NeedRefreshForm = true;
                    }
                }
                else
                {
                    throw new BaseException(1051);
                }

                return true;
            }
            else if (btn.Equals("EventClick"))
            {
                var editKey = formData["EditKey"];

                var compDomControl = GetComponentControlBySubName(_userSession.ActiveForm.Controls, editKey);

                if (compDomControl != null)
                {
                    SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                    _userSession.ActiveForm.SaveForm(compDomControl);

                    if (!_userSession.ActiveForm.HasValidationErrors)
                    {
                        compDomControl.OnClick(editKey);
                    }
                    else
                    {
                        LogValidationErrors();
                    }
                }
                else
                {
                    var domControl = GetControlByName(_userSession.ActiveForm.Controls, editKey);

                    if (domControl != null)
                    {
                        SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                        _userSession.ActiveForm.SaveForm(domControl);

                        if (!_userSession.ActiveForm.HasValidationErrors)
                        {
                            domControl.OnClick();
                        }
                        else
                        {
                            LogValidationErrors();
                        }
                    }
                    else
                    {
                        var gridDomControl = GetGridControlBySubName(_userSession.ActiveForm.Controls, editKey);

                        if (gridDomControl != null)
                        {
                            SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                            _userSession.ActiveForm.SaveForm(gridDomControl);

                            if (!_userSession.ActiveForm.HasValidationErrors)
                            {
                                gridDomControl.OnClick(editKey);
                            }
                            else
                            {
                                LogValidationErrors();
                            }
                        }
                        else
                        {
                            throw new BaseException(1219, $"{editKey} control not found");
                        }
                    }
                }

                return true;
            }
            else if (btn.Equals("EventChange"))
            {
                var change = formData["EditKey"];

                var compDomControl = GetComponentControlBySubName(_userSession.ActiveForm.Controls, change);

                if (compDomControl != null)
                {
                    SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                    _userSession.ActiveForm.SaveForm(compDomControl);

                    if (!_userSession.ActiveForm.HasValidationErrors)
                    {
                        compDomControl.OnChange(change);
                    }
                    else
                    {
                        LogValidationErrors();
                    }
                }
                else
                {
                    var domControl = GetControlByName(_userSession.ActiveForm.Controls, change);

                    if (domControl != null)
                    {
                        SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                        _userSession.ActiveForm.SaveForm(domControl);

                        if (!_userSession.ActiveForm.HasValidationErrors)
                        {
                            domControl.OnChange();
                        }
                        else
                        {
                            LogValidationErrors();
                        }
                    }
                    else
                    {
                        throw new BaseException(1052);
                    }
                }

                return true;
            }
            else if (btn.Equals("MenuClick"))
            {
                var editKey = formData["EditKey"];
                var action = formData["MenuAction"];

                if (editKey.ToString().Contains(';')) //grid
                {
                    var editKeyAndIndex = editKey.ToString().Split(';');

                    var domControl = GetGridControlByName(_userSession.ActiveForm.Controls, editKeyAndIndex[0]);

                    if (domControl != null)
                    {
                        SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                        _userSession.ActiveForm.SaveForm(domControl);

                        var index = int.Parse(editKeyAndIndex[1]);

                        domControl.OnMenuClick(action, index);
                    }
                    else
                    {
                        throw new BaseException(1053);
                    }
                }
                else
                {
                    var compDomControl = GetComponentControlBySubName(_userSession.ActiveForm.Controls, editKey);

                    if (compDomControl != null)
                    {
                        SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                        _userSession.ActiveForm.SaveForm(compDomControl);

                        compDomControl.OnMenuClick(action);
                    }
                    else
                    {
                        var domControl = GetControlByName(_userSession.ActiveForm.Controls, editKey);

                        if (domControl != null)
                        {
                            SaveControls(formData, overrideFileNames, _userSession.ActiveForm.Controls);

                            _userSession.ActiveForm.SaveForm(domControl);

                            domControl.OnMenuClick(action);
                        }
                    }
                }

                return true;
            }
            else
            {
                return false;
            }
        }

        private bool DoGridAndComponentActions(string btn,
                                               Dictionary<string, string> formData)
        {
            if (btn.Equals("SortGridColumn"))
            {
                var editKey = formData["EditKey"];

                var editKeyAndColumnName = editKey.ToString().Split(';');

                var domControl = GetGridControlByName(_userSession.ActiveForm.Controls, editKeyAndColumnName[0]);

                if (domControl != null)
                {
                    domControl.OnSort(editKeyAndColumnName[1]);

                    _userSession.NeedRefreshForm();
                }
                else
                {
                    throw new BaseException(1054);
                }

                return true;
            }
            else if (btn.Equals("Add"))
            {
                var editKey = formData["EditKey"];

                var domControl = GetGridControlByName(_userSession.ActiveForm.Controls, editKey);

                if (domControl != null)
                {
                    domControl.OnAddClick(_userSession, _userSession.ActiveHandleResult);

                    _userSession.NeedRefreshForm();
                }
                else
                {
                    throw new BaseException(1055);
                }

                return true;
            }
            else if (btn.Equals("Del"))
            {
                var editKey = formData["EditKey"];

                if (!string.IsNullOrEmpty(editKey))
                {
                    var editKeyAndIndex = editKey.ToString().Split(';');

                    if (editKeyAndIndex.Length == 2)
                    {
                        var domControl = GetGridControlByName(_userSession.ActiveForm.Controls, editKeyAndIndex[0]);

                        if (domControl != null)
                        {
                            var index = int.Parse(editKeyAndIndex[1]);

                            domControl.OnDeleteClick(new List<int> { index }, _userSession.ActiveHandleResult);

                            _userSession.NeedRefreshForm();
                        }
                        else
                        {
                            throw new BaseException(1056);
                        }
                    }
                }

                return true;
            }
            else
            {
                return false;
            }
        }
    }
}
