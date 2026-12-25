using FractalPlatform.Sandbox.Api;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Controls the page in WebView2 by the DevTools protocol of Chromium: real clicks, screenshots, errors and time.
    /// </summary>
    public class Browser
    {
        public const int DEFAULT_WIDTH = 1280;

        public const int DEFAULT_HEIGHT = 800;

        private const int MOBILE_WIDTH = 768; //the same limit as in most layouts

        private const int MAX_IMAGE_HEIGHT = 16000; //Chromium can not draw a bigger one

        private const int NAVIGATION_TIMEOUT_IN_MS = 30000;

        private const int REQUESTS_TIMEOUT_IN_MS = 3000;

        private const int START_TIMEOUT_IN_MS = 150; //scripts of a page can submit its form a bit later than a click

        private const int EXIT_TIMEOUT_IN_MS = 5000;

        private const int MAX_ERRORS = 100;

        private static readonly string[] _typedInputs = { "text", "password", "email", "number", "tel", "url", "search", "textarea" };

        private static readonly string[] _clickedInputs = { "checkbox", "radio", "button", "submit", "reset", "image", "file" };

        private class Request
        {
            public string Url { get; init; }

            public string Method { get; init; }

            public double StartTime { get; init; }

            public double? EndTime { get; set; }

            public int? Status { get; set; }

            public long Size { get; set; }
        }

        private readonly SemaphoreSlim _lock = new SemaphoreSlim(1); //one window, so actions are executed one by one

        private readonly Control _window;

        //all fields below are used only in the thread of the window
        private readonly HashSet<ulong> _navigations = new HashSet<ulong>();

        private readonly Dictionary<string, Request> _requests = new Dictionary<string, Request>();

        private readonly List<JObject> _errors = new List<JObject>();

        private readonly JArray _dialogs = new JArray();

        private readonly JArray _newWindows = new JArray();

        private CoreWebView2 _core;

        private int _processId = -1;

        private int _navigationCount;

        private int _width = DEFAULT_WIDTH;

        private int _height = DEFAULT_HEIGHT;

        private Dictionary<string, double> _metrics;

        private JObject _profile;

        public Browser(Control window)
        {
            _window = window;
        }

        public async Task Init(CoreWebView2 core)
        {
            _core = core;

            _processId = (int)core.BrowserProcessId;

            _core.NavigationStarting += (sender, e) =>
            {
                _navigations.Add(e.NavigationId);

                _navigationCount++;
            };

            _core.NavigationCompleted += (sender, e) => _navigations.Remove(e.NavigationId);

            _core.NewWindowRequested += (sender, e) =>
            {
                e.Handled = true; //nobody can control another window

                _newWindows.Add(e.Uri);
            };

            Subscribe("Page.javascriptDialogOpening", OnDialog);

            Subscribe("Runtime.exceptionThrown", x => AddError(
                "script",
                (string)(x.SelectToken("exceptionDetails.exception.description") ?? x.SelectToken("exceptionDetails.text")),
                (string)x.SelectToken("exceptionDetails.url"),
                (int?)x.SelectToken("exceptionDetails.lineNumber") + 1));

            Subscribe("Runtime.consoleAPICalled", OnConsole);

            Subscribe("Log.entryAdded", OnLog);

            Subscribe("Network.requestWillBeSent", OnRequest);

            Subscribe("Network.responseReceived", OnResponse);

            Subscribe("Network.loadingFinished", x => EndRequest(
                x,
                (long?)x["encodedDataLength"] ?? 0));

            Subscribe("Network.loadingFailed", OnRequestFailed);

            foreach (var domain in new[] { "Page", "Runtime", "Log", "Network", "Performance" })
            {
                await Call($"{domain}.enable");
            }

            await Call(
                "Emulation.setFocusEmulationEnabled",
                new { enabled = true });

            await ApplySize(
                _width,
                _height);
        }

        private void Subscribe(
            string eventName,
            Action<JObject> handler)
        {
            _core.GetDevToolsProtocolEventReceiver(eventName).DevToolsProtocolEventReceived += (sender, e) => handler(JObject.Parse(e.ParameterObjectAsJson));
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

        #region Requests of the API

        /// <summary>
        /// Executes an action, waits until the page is ready and measures it.
        /// </summary>
        /// <param name="prepare">Finds an element for the action</param>
        /// <param name="start">Called right before the action</param>
        /// <param name="readServer">Work of the application for this action, it is added to the profile</param>
        /// <returns>What happened in the browser</returns>
        public Task<JObject> Act(
            string name,
            Func<Task<JObject>> prepare,
            Func<JObject, Task> action,
            Action start,
            Func<double, JObject> readServer)
        {
            return Run(async () =>
            {
                //a wrong request does not change errors and profile of the previous action
                var item = prepare != null ? await prepare() : null;

                _requests.Clear();

                _errors.Clear();

                _dialogs.Clear();

                _newWindows.Clear();

                _metrics = await ReadMetrics();

                var navigationCount = _navigationCount;

                start();

                var stopwatch = Stopwatch.StartNew();

                JObject server;

                try
                {
                    await action(item);

                    await WaitPage(navigationCount);
                }
                finally
                {
                    server = readServer(stopwatch.Elapsed.TotalMilliseconds);
                }

                var time = stopwatch.Elapsed.TotalMilliseconds;

                var isNavigated = _navigationCount > navigationCount;

                _profile = await ReadProfile(
                    name,
                    time,
                    isNavigated,
                    server);

                var result = new JObject
                {
                    ["action"] = name,
                    ["ms"] = Round(time),
                    ["isNewPage"] = isNavigated,
                    ["url"] = _core.Source,
                    ["errors"] = new JArray(_errors)
                };

                if (_dialogs.Count > 0)
                {
                    result["dialogs"] = _dialogs.DeepClone();
                }

                if (_newWindows.Count > 0)
                {
                    result["newWindows"] = _newWindows.DeepClone();
                }

                return result;
            });
        }

        public Task Navigate(string url)
        {
            _core.Navigate(url);

            return Task.CompletedTask;
        }

        /// <returns>An element which a user can click, otherwise the request is refused</returns>
        public Task<JObject> Find(
            string selector,
            string text) => Evaluate(
                BrowserScripts.FIND,
                new { selector, text });

        /// <returns>An element which a user can type into, otherwise the request is refused</returns>
        public async Task<JObject> FindField(
            string selector,
            string text)
        {
            var item = await Find(
                selector,
                text);

            selector = (string)item["selector"];

            var tag = (string)item["tag"];

            var type = (string)item["type"];

            if ((bool)item["isReadOnly"])
            {
                throw new ApiException($"Element {selector} is read only.");
            }

            if (tag == "input" && _clickedInputs.Contains(type))
            {
                throw new ApiException($"Element {selector} has the type {type}, use POST /browser/click.{(type == "file" ? " A file is sent by POST /event." : string.Empty)}");
            }

            if (tag is not ("input" or "textarea" or "select") && !(bool)item["isEditable"])
            {
                throw new ApiException($"Element {selector} is {tag}, a user can not type into it.");
            }

            return item;
        }

        public async Task Click(
            JObject item,
            string button,
            int count)
        {
            await SendMouse("mouseMoved", item, "none", 0);

            for (var i = 1; i <= count; i++) //a double click is the second click with the number 2
            {
                await SendMouse("mousePressed", item, button, i);

                await SendMouse("mouseReleased", item, button, i);
            }
        }

        public async Task Type(
            JObject item,
            string value,
            string key)
        {
            var selector = (string)item["selector"];

            var tag = (string)item["tag"];

            var type = (string)item["type"];

            if (tag == "select" || (tag == "input" && !_typedInputs.Contains(type)))
            {
                await Evaluate(
                    BrowserScripts.SET_VALUE,
                    new { selector, value });
            }
            else
            {
                await Evaluate(
                    BrowserScripts.SELECT_TEXT,
                    new { selector });

                if (string.IsNullOrEmpty(value))
                {
                    await PressKey("Delete", 46, null);
                }
                else
                {
                    await Call(
                        "Input.insertText",
                        new { text = value });
                }
            }

            if (key == null)
            {
                await Evaluate(BrowserScripts.BLUR); //the event change is raised when a user leaves the control
            }
            else
            {
                await PressKey("Enter", 13, "\r");
            }
        }

        public Task SetSize(
            int? width,
            int? height)
        {
            _width = width ?? DEFAULT_WIDTH;

            _height = height ?? DEFAULT_HEIGHT;

            return ApplySize(
                _width,
                _height);
        }

        /// <param name="width">Size for this screenshot only, null is the current size</param>
        public Task<byte[]> ReadScreenshot(
            int? width,
            int? height,
            bool isFullPage,
            string selector)
        {
            return RunWithSize(width, height, async () =>
            {
                object clip = null;

                if (selector != null)
                {
                    var area = await Evaluate(
                        BrowserScripts.AREA,
                        new { selector });

                    clip = new
                    {
                        x = (double)area["x"],
                        y = (double)area["y"],
                        width = (double)area["width"],
                        height = Math.Min((double)area["height"], MAX_IMAGE_HEIGHT),
                        scale = 1
                    };
                }
                else if (isFullPage)
                {
                    var size = (await Call("Page.getLayoutMetrics"))["cssContentSize"];

                    clip = new
                    {
                        x = 0,
                        y = 0,
                        width = (double)size["width"],
                        height = Math.Min((double)size["height"], MAX_IMAGE_HEIGHT),
                        scale = 1
                    };
                }

                var result = await Call(
                    "Page.captureScreenshot",
                    new
                    {
                        format = "png",
                        captureBeyondViewport = clip != null,
                        clip
                    });

                return Convert.FromBase64String((string)result["data"]);
            });
        }

        public Task<JObject> ReadLayout(
            int? width,
            int? height,
            bool isTextsIncluded)
        {
            return RunWithSize(width, height, () => Evaluate(
                BrowserScripts.LAYOUT,
                new
                {
                    width = width ?? _width,
                    height = height ?? _height,
                    isTextsIncluded,
                    isMobile = (width ?? _width) < MOBILE_WIDTH
                }));
        }

        public Task<JObject> ReadErrors() => Run(() => Task.FromResult(new JObject
        {
            ["total"] = _errors.Count,
            ["errors"] = new JArray(_errors)
        }));

        public Task<JObject> ReadProfile() => Run(() => Task.FromResult(_profile));

        /// <summary>
        /// Can be called from any thread: pages are made in threads of the web server.
        /// </summary>
        public void AddApplicationError(Exception ex) => _window.BeginInvoke(() => AddError(
            "application",
            $"{ex.Message} {ex.StackTrace?.Split('\n').First().Trim()}", //the full text is in the console of Sandbox
            null,
            null));

        #endregion

        #region Threads and waiting

        private async Task<T> Run<T>(Func<Task<T>> func)
        {
            await _lock.WaitAsync();

            try
            {
                var source = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

                _window.BeginInvoke(async () =>
                {
                    try
                    {
                        source.SetResult(await func());
                    }
                    catch (Exception ex)
                    {
                        source.SetException(ex);
                    }
                });

                return await source.Task;
            }
            finally
            {
                _lock.Release();
            }
        }

        private Task<T> RunWithSize<T>(
            int? width,
            int? height,
            Func<Task<T>> func)
        {
            return Run(async () =>
            {
                if (width == null && height == null)
                {
                    await Evaluate(BrowserScripts.WAIT_FRAME);

                    return await func();
                }

                await ApplySize(
                    width ?? _width,
                    height ?? _height);

                try
                {
                    return await func();
                }
                finally
                {
                    await ApplySize(
                        _width,
                        _height);
                }
            });
        }

        private async Task ApplySize(
            int width,
            int height)
        {
            await Call(
                "Emulation.setDeviceMetricsOverride",
                new
                {
                    width,
                    height,
                    deviceScaleFactor = 1, //pixels of a screenshot are the same as coordinates of elements
                    mobile = width < MOBILE_WIDTH
                });

            await Evaluate(BrowserScripts.WAIT_FRAME);
        }

        private async Task WaitPage(int navigationCount)
        {
            var stopwatch = Stopwatch.StartNew();

            while (_navigationCount == navigationCount && stopwatch.ElapsedMilliseconds < START_TIMEOUT_IN_MS)
            {
                await Task.Delay(5);
            }

            while (_navigations.Count > 0)
            {
                if (stopwatch.ElapsedMilliseconds > NAVIGATION_TIMEOUT_IN_MS)
                {
                    throw new TimeoutException($"The page is not loaded in {NAVIGATION_TIMEOUT_IN_MS / 1000} seconds: {_core.Source}");
                }

                await Task.Delay(5);
            }

            //requests of scripts, a video or a stream can be never finished
            stopwatch.Restart();

            while (_requests.Values.Any(x => x.EndTime == null) && stopwatch.ElapsedMilliseconds < REQUESTS_TIMEOUT_IN_MS)
            {
                await Task.Delay(5);
            }

            await Evaluate(BrowserScripts.WAIT_FRAME);
        }

        #endregion

        #region DevTools protocol

        private async Task<JObject> Call(
            string method,
            object parameters = null)
        {
            var json = JsonConvert.SerializeObject(
                parameters ?? new object(),
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

            return JObject.Parse(await _core.CallDevToolsProtocolMethodAsync(
                method,
                json));
        }

        private async Task<JObject> Evaluate(
            string script,
            object args = null)
        {
            var response = await Call(
                "Runtime.evaluate",
                new
                {
                    expression = $"(async args => {{ {BrowserScripts.LIBRARY}\n{script}\n }})({JsonConvert.SerializeObject(args ?? new object())})",
                    awaitPromise = true,
                    returnByValue = true
                });

            if (response["exceptionDetails"] != null)
            {
                throw new InvalidOperationException($"Script of Sandbox failed on the page: {response.SelectToken("exceptionDetails.exception.description")}");
            }

            var result = (JObject)response.SelectToken("result.value");

            if (result["error"] != null)
            {
                throw new ApiException((string)result["error"]);
            }

            return result;
        }

        private Task SendMouse(
            string type,
            JObject item,
            string button,
            int clickCount)
        {
            return Call(
                "Input.dispatchMouseEvent",
                new
                {
                    type,
                    x = (double)item["x"],
                    y = (double)item["y"],
                    button,
                    clickCount
                });
        }

        private async Task PressKey(
            string key,
            int code,
            string text)
        {
            await Call(
                "Input.dispatchKeyEvent",
                new
                {
                    type = text != null ? "keyDown" : "rawKeyDown",
                    key,
                    code = key,
                    windowsVirtualKeyCode = code,
                    text
                });

            await Call(
                "Input.dispatchKeyEvent",
                new
                {
                    type = "keyUp",
                    key,
                    code = key,
                    windowsVirtualKeyCode = code
                });
        }

        #endregion

        #region Events of the page

        //a dialog stops the page until it is closed, so it is accepted like a user clicks OK
        private async void OnDialog(JObject info)
        {
            _dialogs.Add(new JObject
            {
                ["type"] = info["type"],
                ["message"] = info["message"]
            });

            try
            {
                await Call(
                    "Page.handleJavaScriptDialog",
                    new
                    {
                        accept = true,
                        promptText = (string)info["defaultPrompt"]
                    });
            }
            catch (Exception ex)
            {
                WebSessionManager.LogError(ex);
            }
        }

        private void OnConsole(JObject info)
        {
            if ((string)info["type"] is "error" or "assert")
            {
                AddError(
                    "console",
                    string.Join(' ', info["args"].Select(x => (string)x["value"] ?? (string)x["description"])),
                    (string)info.SelectToken("stackTrace.callFrames[0].url"),
                    (int?)info.SelectToken("stackTrace.callFrames[0].lineNumber") + 1);
            }
        }

        private void OnLog(JObject info)
        {
            var entry = info["entry"];

            if ((string)entry["level"] == "error" && (string)entry["source"] != "network") //requests have their own events
            {
                AddError(
                    (string)entry["source"],
                    (string)entry["text"],
                    (string)entry["url"],
                    (int?)entry["lineNumber"] + 1);
            }
        }

        private void OnRequest(JObject info)
        {
            var url = (string)info.SelectToken("request.url");

            if (url.StartsWith("data:", StringComparison.Ordinal) || url.StartsWith("blob:", StringComparison.Ordinal))
            {
                return;
            }

            var id = (string)info["requestId"];

            var time = (double)info["timestamp"];

            //a redirect has the same id, it is a separate line of the profile
            if (_requests.Remove(id, out var previous))
            {
                previous.EndTime = time;

                previous.Status = (int?)info.SelectToken("redirectResponse.status");

                _requests[$"{id}-{_requests.Count}"] = previous;
            }

            _requests[id] = new Request
            {
                Url = url,
                Method = (string)info.SelectToken("request.method"),
                StartTime = time
            };
        }

        private void OnResponse(JObject info)
        {
            if (!_requests.TryGetValue((string)info["requestId"], out var request))
            {
                return;
            }

            request.Status = (int)info.SelectToken("response.status");

            if (request.Status >= 400 && !request.Url.EndsWith("/favicon.ico", StringComparison.Ordinal)) //the browser asks it itself
            {
                AddError(
                    "network",
                    $"{request.Status} {request.Method}",
                    request.Url,
                    null);
            }
        }

        private void OnRequestFailed(JObject info)
        {
            if (_requests.TryGetValue((string)info["requestId"], out var request) && (bool?)info["canceled"] != true)
            {
                AddError(
                    "network",
                    (string)info["errorText"],
                    request.Url,
                    null);
            }

            EndRequest(
                info,
                0);
        }

        private void EndRequest(
            JObject info,
            long size)
        {
            if (_requests.TryGetValue((string)info["requestId"], out var request))
            {
                request.EndTime = (double)info["timestamp"];

                request.Size = size;
            }
        }

        private void AddError(
            string source,
            string message,
            string url,
            int? line)
        {
            if (_errors.Count == MAX_ERRORS)
            {
                return;
            }

            var error = new JObject
            {
                ["source"] = source,
                ["message"] = message
            };

            if (!string.IsNullOrEmpty(url))
            {
                error["url"] = url;
            }

            if (line != null)
            {
                error["line"] = line;
            }

            _errors.Add(error);
        }

        #endregion

        #region Profile

        private async Task<Dictionary<string, double>> ReadMetrics()
        {
            var result = await Call("Performance.getMetrics");

            return result["metrics"].ToDictionary(
                x => (string)x["name"],
                x => (double)x["value"]);
        }

        private async Task<JObject> ReadProfile(
            string name,
            double time,
            bool isNavigated,
            JObject server)
        {
            var metrics = await ReadMetrics();

            //another process of the browser can open the page, then its values start from zero
            var isSameProcess = metrics["TaskDuration"] >= _metrics["TaskDuration"];

            double GetDifference(string metric) => metrics[metric] - (isSameProcess ? _metrics[metric] : 0);

            double GetTime(string metric) => Round(GetDifference(metric) * 1000);

            var requests = _requests.Values.OrderBy(x => x.StartTime).ToList();

            return new JObject
            {
                ["action"] = name,
                ["ms"] = Round(time),
                ["server"] = server,
                ["page"] = isNavigated ? await Evaluate(BrowserScripts.TIMINGS) : null,
                ["browser"] = new JObject
                {
                    ["scriptMs"] = GetTime("ScriptDuration"),
                    ["styleMs"] = GetTime("RecalcStyleDuration"),
                    ["layoutMs"] = GetTime("LayoutDuration"),
                    ["layoutCount"] = GetDifference("LayoutCount"),
                    ["totalMs"] = GetTime("TaskDuration"),
                    ["memoryMb"] = Round(metrics["JSHeapUsedSize"] / 1024 / 1024)
                },
                ["requests"] = new JArray(requests.Select(x => new JObject
                {
                    ["url"] = x.Url,
                    ["method"] = x.Method,
                    ["status"] = x.Status,
                    ["ms"] = x.EndTime != null ? Round((x.EndTime.Value - x.StartTime) * 1000) : null,
                    ["bytes"] = x.Size
                }))
            };
        }

        private static double Round(double value) => Math.Round(value, 1);

        #endregion
    }
}
