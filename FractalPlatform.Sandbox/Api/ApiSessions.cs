using FractalPlatform.Client.Sessions;
using FractalPlatform.Client.Testing;
using FractalPlatform.Database.Engine;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// All user sessions of the application. They share one database, like windows of different users.
    /// </summary>
    public class ApiSessions
    {
        public const string MAIN_SESSION = "main";

        private readonly object _lock = new object();

        private readonly Dictionary<string, ApiSession> _sessions = new Dictionary<string, ApiSession>(StringComparer.OrdinalIgnoreCase);

        private readonly Func<StartRequest, FractalPlatformInstance, UserSession> _createSession;

        private readonly ApplicationLogs _logs = new ApplicationLogs();

        private readonly Func<string> _createSnapshot;

        private FractalPlatformInstance _instance;

        private ScenarioRecording _recording;

        /// <param name="createSession">Creates an application on the given database, null is a request for a fresh copy</param>
        /// <param name="createSnapshot">Copies the database of the project for a scenario</param>
        public ApiSessions(
            Func<StartRequest, FractalPlatformInstance, UserSession> createSession,
            Func<string> createSnapshot)
        {
            _createSession = createSession;

            _createSnapshot = createSnapshot;
        }

        /// <summary>
        /// Opens the application like a new visitor: new instance of the application, user is a guest.
        /// </summary>
        public JObject Start(StartRequest request)
        {
            lock (_lock)
            {
                if (_recording is { IsStopped: false })
                {
                    throw new ApiException("A scenario is recorded, it has only one session. Call POST /scenario/stop or POST /scenario/cancel first.");
                }

                return Create(request).Start();
            }
        }

        /// <summary>
        /// Opens the application on a fresh database and records next events of the user.
        /// </summary>
        public JObject StartScenario(ScenarioStartRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                throw new ApiException("'name' of the scenario is required.");
            }

            if (request.CheckResult == CheckResultType.PageContentTheSame)
            {
                throw new ApiException("'PageContentTheSame' is not supported: html is not rendered here. Use 'AttrsAndValuesTheSame'.");
            }

            lock (_lock)
            {
                if (_recording != null)
                {
                    throw new ApiException($"Scenario '{_recording.Scenario.Name}' is not published. Call POST /scenario/publish or POST /scenario/cancel first.");
                }

                var now = request.Now ?? DateTime.Now;

                now = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond); //the scenario keeps seconds only

                var snapshotPath = _createSnapshot();

                var session = Create(new StartRequest
                {
                    Tag = request.Tag,
                    Now = now,
                    ResetDatabase = true,
                    SnapshotPath = snapshotPath
                });

                _recording = new ScenarioRecording(
                    new Scenario
                    {
                        Name = request.Name,
                        Description = request.Description ?? string.Empty,
                        AppName = session.AppName,
                        OnDate = now,
                        CheckResult = request.CheckResult,
                        RunEvery = request.RunEvery
                    },
                    snapshotPath);

                session.SetRecording(_recording);

                return session.Start();
            }
        }

        public JObject ReadScenario()
        {
            lock (_lock)
            {
                return FindRecording().Read();
            }
        }

        public JObject StopScenario()
        {
            lock (_lock)
            {
                var recording = FindRecording();

                recording.IsStopped = true;

                FindSession(null).SetRecording(null);

                return recording.Read();
            }
        }

        public JObject CancelScenario()
        {
            lock (_lock)
            {
                var recording = FindRecording();

                FindSession(null).SetRecording(null);

                _recording = null;

                return new JObject
                {
                    ["ok"] = true,
                    ["canceled"] = recording.Scenario.Name
                };
            }
        }

        /// <returns>The recording which is ready for a server</returns>
        public ScenarioRecording GetStoppedScenario()
        {
            lock (_lock)
            {
                var recording = FindRecording();

                if (!recording.IsStopped)
                {
                    throw new ApiException("The scenario is still recorded. Call POST /scenario/stop first.");
                }

                if (recording.Error != null)
                {
                    throw new ApiException($"The scenario has an error and can not pass, record it again. {recording.Error}");
                }

                return recording;
            }
        }

        public void RemoveScenario(ScenarioRecording recording)
        {
            lock (_lock)
            {
                if (_recording == recording)
                {
                    _recording = null;
                }
            }
        }

        private ScenarioRecording FindRecording() => _recording ?? throw new ApiException("There is no scenario. Start it by POST /scenario/start with {\"name\":\"...\"}.");

        /// <summary>
        /// The same, but the application is started by the first request of a browser.
        /// </summary>
        public void Open(StartRequest request)
        {
            lock (_lock)
            {
                Create(request);
            }
        }

        private ApiSession Create(StartRequest request)
        {
            var name = string.IsNullOrWhiteSpace(request.Session) ? MAIN_SESSION : request.Session;

            var userSession = _createSession(
                request,
                request.ResetDatabase ? null : _instance);

            if (request.ResetDatabase)
            {
                _sessions.Clear(); //their forms show data of the previous database
            }

            _instance = userSession.Application.Instance;

            var session = new ApiSession(
                name,
                userSession,
                _logs);

            _sessions[name] = session;

            return session;
        }

        public T Execute<T>(
            string name,
            Func<ApiSession, T> func)
        {
            lock (_lock)
            {
                return func(FindSession(name));
            }
        }

        /// <param name="name">Null returns all sessions</param>
        public JObject ReadSessions(
            string name,
            bool isDocumentsIncluded)
        {
            lock (_lock)
            {
                var sessions = string.IsNullOrWhiteSpace(name) ? _sessions.Values.ToList() :
                                                                 new List<ApiSession> { FindSession(name) };

                return new JObject
                {
                    ["total"] = _sessions.Count,
                    ["sessions"] = new JArray(sessions.OrderBy(x => x.CreatedOn)
                                                      .Select(x => x.ReadState(isDocumentsIncluded)))
                };
            }
        }

        /// <param name="name">Null returns messages of all sessions and messages without a session</param>
        public JObject ReadLogs(
            string name,
            int? after,
            string text,
            int? take,
            bool isFull)
        {
            lock (_lock)
            {
                _sessions.Values.First().CollectLogs(null); //all sessions write to one place

                return _logs.Read(
                    name,
                    after,
                    text,
                    take,
                    isFull);
            }
        }

        private ApiSession FindSession(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                name = MAIN_SESSION;
            }

            if (!_sessions.TryGetValue(name, out var session))
            {
                throw new ApiException($"Session '{name}' is not opened. Opened sessions: {string.Join(", ", _sessions.Keys)}. To open it call POST /start with {{\"session\":\"{name}\"}}.");
            }

            return session;
        }
    }
}
