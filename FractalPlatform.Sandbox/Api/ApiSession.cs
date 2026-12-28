using FractalPlatform.Client.App;
using FractalPlatform.Client.Sessions;
using FractalPlatform.Client.UI.DOM;
using FractalPlatform.Client.UI.DOM.Controls;
using FractalPlatform.Client.UI.DOM.Controls.Component;
using FractalPlatform.Client.UI.DOM.Controls.Grid;
using FractalPlatform.Common.Debuging;
using FractalPlatform.Common.Exceptions;
using FractalPlatform.Database.Engine;
using FractalPlatform.Sandbox.Web;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Translates requests of the API to forms of one user session.
    /// </summary>
    public class ApiSession
    {
        private static readonly string[] _valuesEvents = { "save", "update", "click", "change", "menu", "nextPage", "prevPage" };

        private static readonly string[] _controlEvents = { "click", "change", "menu", "open", "addRow", "deleteRow", "sort" };

        private static readonly string[] _formEvents = { "save", "update", "refresh", "cancel", "nextPage", "prevPage", "page", "filter", "language", "theme" };

        private readonly string _name;

        private readonly HeadlessSession _session;

        private readonly ApplicationLogs _logs;

        private Profile _profile;

        private ScenarioRecording _recording;

        public string AppName => _session.UserSession.Application.Name;

        public DateTime CreatedOn => _session.UserSession.OnCreatedDate;

        public ApiSession(
            string name,
            UserSession userSession,
            ApplicationLogs logs)
        {
            _name = name;

            _logs = logs;

            _session = new HeadlessSession(userSession);
        }

        public JObject Start()
        {
            return ExecuteWithProfile(
                x =>
                {
                    _recording?.AddStart(x);

                    x.Application.Start();

                    return _recording != null; //the page of a browser also reads calculated data again
                },
                "start");
        }

        /// <param name="recording">Null stops the recording</param>
        public void SetRecording(ScenarioRecording recording)
        {
            _recording = recording;

            _session.Manager.IsRecording = recording != null;
        }

        /// <summary>
        /// Reads the user and all opened forms, nothing is refreshed or changed.
        /// </summary>
        public JObject ReadState(bool isDocumentsIncluded)
        {
            //context of this session is set before its user is read
            return _session.Read(
                null,
                () => ReadState(
                    _session.UserSession,
                    isDocumentsIncluded));
        }

        private JObject ReadState(
            UserSession userSession,
            bool isDocumentsIncluded)
        {
            var forms = userSession.ActiveForms
                                   .Select(x => x.ActiveForm)
                                   .Select(form => _session.Read(
                                       form,
                                       () => FormReader.ReadFormState(
                                           form,
                                           isDocumentsIncluded)));

            var user = userSession.Context.User;

            return new JObject
            {
                ["session"] = _name,
                ["sessionID"] = userSession.SessionID,
                ["createdOn"] = CreatedOn.ToString("s", CultureInfo.InvariantCulture),
                ["lastAccessTime"] = userSession.LastAccessTime.ToString("s", CultureInfo.InvariantCulture),
                ["user"] = user.Name,
                ["roles"] = new JArray(user.Roles ?? new List<string>()),
                ["urlTag"] = userSession.Context.UrlTag,
                ["activeForm"] = userSession.HasForms ? userSession.ActiveForm.Name : null,
                ["forms"] = new JArray(forms)
            };
        }

        public JObject GetForm(
            string formName,
            bool isHiddenIncluded)
        {
            //only the active form is refreshed, forms below it wait until they are active again
            if (formName == null && _session.UserSession.HasForms)
            {
                return Execute(
                    x => false,
                    isHiddenIncluded);
            }

            return CreateResult(
                FindForm(formName),
                null,
                isHiddenIncluded);
        }

        public JObject GetDocuments(string formName) => ReadForm(
            formName,
            FormReader.ReadDocuments);

        public JObject GetDimensions(
            string formName,
            string type) => ReadForm(
                formName,
                form => FormReader.ReadDimensions(
                    form,
                    type));

        /// <param name="collection">Null returns the list of collections</param>
        public JObject GetDatabase(
            string collection,
            uint? docID,
            int skip,
            int? take)
        {
            return _session.Read(
                null,
                () => collection == null ?
                        DatabaseReader.ReadCollections(_session.UserSession.Context) :
                        DatabaseReader.ReadDocuments(
                            _session.UserSession.Context,
                            collection,
                            docID,
                            skip,
                            take));
        }

        public JObject GetContext()
        {
            return _session.Read(
                null,
                () => ReadContext(_session.UserSession));
        }

        public JObject Raise(EventRequest request)
        {
            var eventName = _controlEvents.Concat(_formEvents)
                                          .FirstOrDefault(x => x.Equals(request.Event, StringComparison.OrdinalIgnoreCase));

            if (eventName == null)
            {
                throw new ApiException($"Unknown event '{request.Event}'. Events of a control: {string.Join(", ", _controlEvents)}. Events of a form: {string.Join(", ", _formEvents)}.");
            }

            var form = FindForm(request.Form);

            if (request.Files.Count + request.Values.Count > 0 && !_valuesEvents.Contains(eventName))
            {
                throw new ApiException($"Event '{eventName}' does not post values. They are posted by: {string.Join(", ", _valuesEvents)}.");
            }

            //names are checked before the event, the platform ignores unknown ones
            var action = _session.Read(
                form,
                () => CreateAction(
                    form,
                    eventName,
                    request));

            return ExecuteWithProfile(
                userSession =>
                {
                    if (request.Form != null) //like a browser: forms above are closed
                    {
                        userSession.EnsureForm(
                            form.Name,
                            null,
                            null);
                    }

                    return action();
                },
                string.Join(' ', new[] { eventName, request.Control, request.Action, request.Value }.Where(x => !string.IsNullOrEmpty(x))));
        }

        private JObject ReadForm(
            string formName,
            Func<DOMForm, JObject> func)
        {
            var form = FindForm(formName);

            return _session.Read(
                form,
                () => func(form));
        }

        private JObject ExecuteWithProfile(
            Func<UserSession, bool> action,
            string actionName)
        {
            var app = _session.UserSession.Application;

            lock (app.Instance) //events of a timer must not get to this profile
            {
                StartProfile();

                var stopwatch = Stopwatch.StartNew();

                JObject result;

                using (DebugManager.StartProfiler(
                    app.Name,
                    actionName))
                {
                    result = Execute(
                        action,
                        false,
                        needRedirect => _recording?.Complete(
                            _session.UserSession,
                            needRedirect));

                    if (result["error"] is JObject error)
                    {
                        _recording?.Fail((string)error["message"]);
                    }
                }

                var time = stopwatch.Elapsed.TotalMilliseconds;

                CollectLogs(actionName);

                _profile = Profile.Stop(
                    app.Name,
                    actionName,
                    time);

                return result;
            }
        }

        /// <summary>
        /// Requests of a browser come in other threads, so nothing is locked and events of a timer can get to this profile.
        /// </summary>
        public void StartProfile()
        {
            CollectLogs(null); //the start of a profile clears them

            Profile.Start(_session.UserSession.Application.Name);
        }

        /// <param name="actionName">Null when messages were written between actions</param>
        public void CollectLogs(string actionName) => _logs.Collect(
            _session.UserSession.Application.Name,
            actionName != null ? _name : null,
            actionName);

        /// <returns>Summary of events</returns>
        public JToken StopProfile(
            string actionName,
            double time)
        {
            CollectLogs(actionName);

            _profile = Profile.Stop(
                _session.UserSession.Application.Name,
                actionName,
                time);

            return GetProfile(null, false)["summary"];
        }

        /// <summary>
        /// The active form as the last page shows it, without a refresh.
        /// </summary>
        public JObject GetActiveForm() => CreateResult(
            _session.UserSession.HasForms ? _session.UserSession.ActiveForm : null,
            null);

        public string GetActiveFormUrl()
        {
            var userSession = _session.UserSession;

            return userSession.HasForms ?
                    WebResult.Redirect(
                        userSession.Application.Name,
                        userSession.ActiveForm.Name,
                        ("ns", "0")).RedirectUrl :
                    "/?ns=1";
        }

        public JObject GetProfile(
            string eventName,
            bool isCallsIncluded)
        {
            return _session.Read(
                null,
                () => _profile.Read(
                    eventName,
                    isCallsIncluded));
        }

        public JObject SetDimensionsProfile(ProfileDimensionsRequest request) => _session.Read(
            null,
            () => DimensionsProfiler.SetScope(
                _session.UserSession.Context,
                request));

        public JObject GetDimensionsProfile(double minMs) => _session.Read(
            null,
            () => _profile.ReadDimensions(
                _session.UserSession.Context,
                minMs));

        public JObject GetDimensionsOrder(
            string collection,
            string operation)
        {
            var form = _session.UserSession.ActiveForms
                                           .Select(x => x.ActiveForm)
                                           .LastOrDefault(x => x.Collection.Name.Equals(collection, StringComparison.OrdinalIgnoreCase));

            return _session.Read(
                null,
                () => DimensionsProfiler.ReadOrder(
                    _session.UserSession.Context,
                    collection,
                    form?.Collection,
                    operation));
        }

        private JObject Execute(
            Func<UserSession, bool> action,
            bool isHiddenIncluded = false,
            Action<bool> onCompleted = null)
        {
            JObject error = null;

            _session.UserSession.LastAccessTime = DateTime.Now;

            try
            {
                _session.Execute(
                    action,
                    onCompleted);
            }
            catch (Exception ex)
            {
                error = ReadError(ex);

                _session.UserSession.Context.ResetError(); //next request must not fail because of this one
            }

            return CreateResult(
                _session.UserSession.HasForms ? _session.UserSession.ActiveForm : null,
                error,
                isHiddenIncluded);
        }

        private JObject ReadError(Exception ex)
        {
            WebSessionManager.LogError(ex);

            var isHandled = false;

            try
            {
                isHandled = _session.Manager.HandleError(ex); //OnError of the application
            }
            catch (Exception handlerException)
            {
                WebSessionManager.LogError(handlerException);
            }

            return new JObject
            {
                ["code"] = ex is BaseException baseException ? $"ER-{baseException.Code}" : ex.GetType().Name,
                ["message"] = ex.Message,
                ["isHandledByApplication"] = isHandled,
                ["stackTrace"] = ex is BaseException ? null : ex.StackTrace //the platform explains its errors, the full text is in the console
            };
        }

        private JObject CreateResult(
            DOMForm form,
            JObject error,
            bool isHiddenIncluded = false)
        {
            var userSession = _session.UserSession;

            return _session.Read(
                form,
                () =>
                {
                    var hasErrors = form != null && form.HasValidationErrors;

                    var result = new JObject
                    {
                        ["ok"] = error == null && !hasErrors,
                        ["session"] = _name,
                        ["user"] = userSession.Context.User.Name,
                        ["openForms"] = new JArray(userSession.ActiveForms.Select(x => x.ActiveForm.Name))
                    };

                    if (error != null)
                    {
                        result["error"] = error;
                    }

                    if (hasErrors)
                    {
                        result["validationErrors"] = FormReader.ReadValidationErrors(form);
                    }

                    result["form"] = form != null ?
                                        FormReader.ReadForm(
                                            form,
                                            isHiddenIncluded) :
                                        null;

                    return result;
                });
        }

        private DOMForm FindForm(string name)
        {
            var forms = _session.UserSession.ActiveForms;

            if (forms.Count == 0)
            {
                throw new ApiException("Application does not have opened forms: all of them are closed or the start failed. Call POST /start, it returns the error.");
            }

            if (name == null)
            {
                return _session.UserSession.ActiveForm;
            }

            var formInfo = forms.LastOrDefault(x => x.ActiveForm.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

            if (formInfo == null)
            {
                throw new ApiException($"Form '{name}' is not opened. Opened forms: {string.Join(", ", forms.Select(x => x.ActiveForm.Name))}.");
            }

            return formInfo.ActiveForm;
        }

        /// <summary>
        /// Makes the same post data as a browser does.
        /// </summary>
        private Func<bool> CreateAction(
            DOMForm form,
            string eventName,
            EventRequest request)
        {
            var manager = _session.Manager;

            var formData = new Dictionary<string, string>();

            foreach (var pair in request.Values)
            {
                formData[FindValueName(form, pair.Key)] = ToPostValue(pair.Value)?.Replace("\r\n", "\n")
                                                                               .Replace("\n", "\r\n"); //a browser always sends \r\n
            }

            var files = CreateFiles(
                form,
                request.Files,
                formData);

            Func<bool> post(string btn) => () =>
            {
                _recording?.AddAction(
                    form.Name,
                    btn,
                    formData,
                    files.Select(x => x.FileName));

                return manager.DoAction(
                    btn,
                    formData,
                    files);
            };

            switch (eventName)
            {
                case "save":
                    return post("Save");
                case "update":
                    return post("Update");
                case "refresh":
                    return post("Refresh");
                case "cancel":
                    return post("Cancel");
                case "nextPage":
                    Check(form.IsNextPageButtonVisible && form.IsNextPageButtonEnabled, "The form does not have a next page.");
                    return post("NextPage");
                case "prevPage":
                    Check(form.IsPrevPageButtonVisible && form.IsPrevPageButtonEnabled, "The form does not have a previous page.");
                    return post("PrevPage");
                case "page":
                    Check(form.GetCurrentPage() != null, "The form does not have pages.");
                    Check(int.TryParse(request.Value, out var page) && page >= 0, "Write number of the page to 'value'.");
                    return () =>
                    {
                        _recording?.AddIndex(
                            _session.UserSession,
                            form.Name,
                            null,
                            null,
                            page);

                        manager.MovePage(page);

                        return true;
                    };
                case "filter":
                    formData["FilterText"] = request.Value;
                    return post("Filter");
                case "language":
                    Check(!string.IsNullOrEmpty(request.Value), "Write the language to 'value', for example 'EN'.");
                    formData["UILanguage"] = request.Value;
                    return post("EditLanguage");
                case "theme":
                    Check(Enum.TryParse<ThemeType>(request.Value, true, out var theme), $"Write the theme to 'value': {string.Join(", ", Enum.GetNames<ThemeType>())}.");
                    formData["UITheme"] = theme.ToString();
                    return post("EditTheme");
            }

            Check(!string.IsNullOrEmpty(request.Control), $"Event '{eventName}' needs 'control'.");

            var control = FindControl(
                form,
                request.Control,
                out var name);

            var grid = control as GridDOMControl;

            Check(eventName is not ("click" or "change") || control is not ComponentDOMControl || name != control.Name,
                  $"'{name}' is a component, use the name of its part for this event, see 'parts'.");

            switch (eventName)
            {
                case "click":
                    Check(grid == null || name != grid.Name || request.Column != null, "Click on a grid needs 'index' and 'column' of the cell. To open a row use event 'open' with 'index'.");
                    formData["EditKey"] = grid != null && request.Column != null ? GetCellName(grid, GetIndex(request, grid), request.Column) : name;
                    return post("EventClick");
                case "change":
                    formData["EditKey"] = name;
                    return post("EventChange");
                case "menu":
                    Check(!string.IsNullOrEmpty(request.Action), "Event 'menu' needs 'action', see 'menu' of the control or of the row.");
                    Check(control.HasContextMenu, $"Control '{name}' does not have a menu.");
                    formData["EditKey"] = grid != null ? $"{name};{GetIndex(request, grid)}" : name;
                    formData["MenuAction"] = request.Action;
                    return post("MenuClick");
                case "open":
                    if (control is TextBoxDOMControl { HasSubForm: true })
                    {
                        formData["EditKey"] = name;

                        return post("[E]");
                    }

                    Check(grid != null || control is ComponentDOMControl, $"Control '{name}' can not be opened, it is '{control.ControlType}'.");

                    var openIndex = GetIndex(request, grid);

                    return () =>
                    {
                        _recording?.AddIndex(
                            _session.UserSession,
                            form.Name,
                            name,
                            openIndex,
                            null);

                        manager.Click(
                            name,
                            openIndex);

                        return true;
                    };
                case "addRow":
                    Check(grid != null, $"Control '{name}' is not a grid.");
                    formData["EditKey"] = name;
                    return post("Add");
                case "deleteRow":
                    Check(grid != null, $"Control '{name}' is not a grid.");
                    formData["EditKey"] = $"{name};{GetIndex(request, grid)}";
                    return post("Del");
                default: //sort
                    Check(grid != null && grid.HasSorting, $"Control '{name}' does not support sorting.");
                    Check(request.Column != null && grid.DataTable.Columns.Contains(request.Column), "Event 'sort' needs 'column', see 'columns' of the grid.");
                    formData["EditKey"] = $"{name};{grid.DataTable.Columns[request.Column].ColumnName}";
                    return post("SortGridColumn");
            }
        }

        private static void Check(
            bool condition,
            string message)
        {
            if (!condition)
            {
                throw new ApiException(message);
            }
        }

        private static int GetIndex(
            EventRequest request,
            GridDOMControl grid)
        {
            var index = request.Index;

            Check(index >= 0 && (grid == null || index < grid.DataTable.Rows.Count),
                  $"Event '{request.Event}' needs 'index' of a row{(grid != null ? $", the grid has {grid.DataTable.Rows.Count} rows, the first index is 0" : string.Empty)}.");

            return index.Value;
        }

        private static string GetCellName(
            GridDOMControl grid,
            int index,
            string column)
        {
            var form = grid.ParentForm;

            var rowKey = grid.GetParentKeyByIndex((uint)index);

            string result = null;

            form.Collection
                .DocumentStorage
                .ScanKeysAndValues2(form.Context,
                                    rowKey,
                                    (keyMap, attrValue, data) =>
                                    {
                                        if (keyMap.CountPathNamesPos > rowKey.CountPathNamesPos &&
                                            keyMap.GetPathName(rowKey.CountPathNamesPos).Equals(column, StringComparison.OrdinalIgnoreCase))
                                        {
                                            result = DOMControl.GetEscapedName(keyMap);
                                        }

                                        return result == null;
                                    },
                                    null,
                                    form.IsAllDocs ? rowKey.GetDocID2() : form.DocID);

            return result ?? throw new ApiException($"Row {index} of '{grid.Name}' does not have column '{column}'.");
        }

        /// <param name="controlName">Name for the platform, for a part of a component or a cell it is not the name of the control</param>
        private static DOMControl FindControl(
            DOMForm form,
            string name,
            out string controlName)
        {
            //the same rules as DOMControl.GetEscapedName
            var escapedName = name.Replace('[', '_')
                                  .Replace(']', '_')
                                  .Replace('\\', '_')
                                  .Replace(' ', '_')
                                  .ToLower();

            //group can have the same name as a control inside of it
            var controls = FormReader.GetControls(form)
                                     .OrderBy(x => x is GroupBoxDOMControl)
                                     .ToList();

            var control = controls.FirstOrDefault(x => x.Name == escapedName);

            if (control != null)
            {
                controlName = control.Name;

                return control;
            }

            var sameKeys = controls.Where(x => name.Equals(x.Key, StringComparison.OrdinalIgnoreCase))
                                   .ToList();

            if (sameKeys.Count == 1)
            {
                controlName = sameKeys[0].Name;

                return sameKeys[0];
            }

            if (sameKeys.Count > 1)
            {
                throw new ApiException($"Several controls have the key '{name}', use a name: {string.Join(", ", sameKeys.Select(x => x.Name))}.");
            }

            control = controls.FirstOrDefault(x => (x is ComponentDOMControl component &&
                                                    escapedName.StartsWith(x.Name) &&
                                                    FormReader.GetParts(component.Root).Any(y => y.Name == escapedName)) ||
                                                   (x is GridDOMControl &&
                                                    escapedName.StartsWith(x.Name) &&
                                                    form.FindControlIncludeCollection(keyMap => DOMControl.GetEscapedName(keyMap) == escapedName) != null));

            if (control != null)
            {
                controlName = escapedName;

                return control;
            }

            var names = controls.Where(x => x is not GroupBoxDOMControl && x.Visible)
                                .Select(x => x.Name);

            throw new ApiException($"Control '{name}' is not found on the form '{form.Name}'. Controls: {string.Join(", ", names)}.");
        }

        private static string FindValueName(
            DOMForm form,
            string name)
        {
            var control = FindControl(
                form,
                name,
                out var controlName);

            Check(control is not GridDOMControl || (form.HasLayout && controlName != control.Name),
                  $"'{name}' is a grid. Open its row and change the row there. Cells can be changed only on a form with a layout, by names like 'lines_0__count'.");

            Check(control.IsEditable || control is GridDOMControl,
                  $"Control '{controlName}' is '{control.ControlType}', it does not have a value to post.");

            return controlName;
        }

        private static string ToPostValue(JToken value)
        {
            return value.Type switch
            {
                JTokenType.Null => string.Empty,
                JTokenType.Boolean => value.Value<bool>() ? "true" : "false",
                JTokenType.Object or JTokenType.Array => value.ToString(Formatting.None),
                _ => Convert.ToString(
                    ((JValue)value).Value,
                    CultureInfo.InvariantCulture)
            };
        }

        private static FormFileCollection CreateFiles(
            DOMForm form,
            List<EventFile> files,
            Dictionary<string, string> formData)
        {
            var result = new FormFileCollection();

            foreach (var file in files)
            {
                Check(!string.IsNullOrEmpty(file.Control) && !string.IsNullOrEmpty(file.Name) && file.Base64 != null, "A file needs 'control', 'name' and 'base64'.");

                byte[] bytes;

                try
                {
                    bytes = Convert.FromBase64String(file.Base64);
                }
                catch (FormatException)
                {
                    throw new ApiException($"Content of the file '{file.Name}' is not base64.");
                }

                var name = FindValueName(
                    form,
                    file.Control);

                formData[name] = file.Name;

                result.Add(new FormFile(
                    new MemoryStream(bytes),
                    0,
                    bytes.Length,
                    name,
                    file.Name)
                {
                    Headers = new HeaderDictionary(),
                    ContentType = file.ContentType ?? "application/octet-stream"
                });
            }

            return result;
        }

        private JObject ReadContext(UserSession userSession)
        {
            var context = userSession.Context;

            var user = context.User;

            var hasForms = userSession.HasForms;

            return new JObject
            {
                ["application"] = userSession.Application.Name,
                ["session"] = _name,
                ["user"] = new JObject
                {
                    ["userID"] = user.UserID,
                    ["name"] = user.Name,
                    ["isGuest"] = user.IsGuest,
                    ["roles"] = new JArray(user.Roles ?? new List<string>()),
                    ["language"] = user.Language,
                    ["theme"] = user.Theme,
                    ["avatar"] = user.Avatar
                },
                ["urlTag"] = context.UrlTag,
                ["urlTags"] = new JArray(context.UrlTags),
                ["now"] = userSession.Application.GetNowDate().ToString("s", CultureInfo.InvariantCulture),
                ["isNowOverridden"] = context.IsAutoTesting && context.OverrideNowDate != null,
                ["clientIPAddress"] = context.ClientIPAddress,
                ["accessToken"] = context.AccessToken,
                ["autoLoginName"] = context.AutoLoginName,
                ["isMobileDevice"] = userSession.IsMobileDevice,
                ["isDeveloperMode"] = context.IsDeveloperMode,
                ["hasTopDomain"] = context.HasTopDomain,
                ["database"] = userSession.Application.DatabaseName,
                ["databaseID"] = context.CollIdentity.DatabaseID,
                ["collectionID"] = context.CollIdentity.CollectionID,
                ["dimensionType"] = context.CollIdentity.DimensionType.ToString(),
                ["rootDocumentID"] = context.RootDocumentID,
                ["instanceName"] = Context.InstanceName,
                ["instanceUrl"] = Context.InstanceUrl,
                ["filesPath"] = context.FilePath,
                ["error"] = context.Error?.ToString(),
                ["activeForm"] = hasForms ? userSession.ActiveForm.Name : null,
                ["openForms"] = new JArray(userSession.ActiveForms.Select(x => new JObject
                {
                    ["name"] = x.ActiveForm.Name,
                    ["docID"] = x.ActiveForm.IsAllDocs ? null : x.ActiveForm.DocID,
                    ["parentPath"] = x.ActiveForm.ParentKey.ToString()
                }))
            };
        }
    }
}
