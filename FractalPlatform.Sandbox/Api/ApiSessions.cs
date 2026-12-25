using FractalPlatform.Client.Sessions;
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

        private FractalPlatformInstance _instance;

        /// <param name="createSession">Creates an application on the given database, null is a request for a fresh copy</param>
        public ApiSessions(Func<StartRequest, FractalPlatformInstance, UserSession> createSession)
        {
            _createSession = createSession;
        }

        /// <summary>
        /// Opens the application like a new visitor: new instance of the application, user is a guest.
        /// </summary>
        public JObject Start(StartRequest request)
        {
            lock (_lock)
            {
                return Create(request).Start();
            }
        }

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
