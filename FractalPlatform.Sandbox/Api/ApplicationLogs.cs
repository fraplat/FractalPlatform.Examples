using FractalPlatform.Common.Debuging;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Messages which the application and the platform wrote by the method Log. The platform collects them for FractalStudio,
    /// but the profile clears them before each action, so they are moved here.
    /// </summary>
    public class ApplicationLogs
    {
        private const int MAX_RECORDS = 1000;

        private const int MAX_TEXT_LENGTH = 500;

        private const int DEFAULT_TAKE = 100;

        //DebugInfo keeps each line as html for FractalStudio
        private static readonly Regex _line = new Regex("^<span style='color:[^']*'>(.*)</span>$", RegexOptions.Compiled);

        private record LogRecord(
            int Number,
            DateTime OnDate,
            string Session,
            string Action,
            string Message);

        private readonly object _lock = new object();

        private readonly Queue<LogRecord> _records = new Queue<LogRecord>();

        private int _lastNumber;

        /// <param name="session">Null when messages do not belong to an action: a timer or a refresh of a form</param>
        public void Collect(
            string appName,
            string session,
            string action)
        {
            var lines = new List<string>();

            DebugManager.HandleInfo(
                appName,
                x =>
                {
                    lines.AddRange(x.Logs);

                    x.Logs.Clear();
                });

            lock (_lock)
            {
                foreach (var message in ReadMessages(lines))
                {
                    _records.Enqueue(new LogRecord(
                        ++_lastNumber,
                        DateTime.Now,
                        session,
                        action,
                        message));

                    if (_records.Count > MAX_RECORDS)
                    {
                        _records.Dequeue();
                    }
                }
            }
        }

        /// <param name="after">Number of the last message which is already read</param>
        /// <param name="text">Returns only messages with this text</param>
        public JObject Read(
            string session,
            int? after,
            string text,
            int? take,
            bool isFull)
        {
            lock (_lock)
            {
                var records = _records.Where(x => x.Number > (after ?? 0) &&
                                                  (string.IsNullOrEmpty(session) || session.Equals(x.Session, StringComparison.OrdinalIgnoreCase)) &&
                                                  (string.IsNullOrEmpty(text) || x.Message.Contains(text, StringComparison.OrdinalIgnoreCase)))
                                      .ToList();

                return new JObject
                {
                    ["total"] = records.Count,
                    ["last"] = _lastNumber,
                    ["logs"] = new JArray(records.TakeLast(take ?? DEFAULT_TAKE).Select(x => new JObject
                    {
                        ["number"] = x.Number,
                        ["time"] = x.OnDate.ToString("s", CultureInfo.InvariantCulture),
                        ["session"] = x.Session,
                        ["action"] = x.Action,
                        ["message"] = isFull ? x.Message : Cut(x.Message)
                    }))
                };
            }
        }

        //an empty line is the end of a message
        private static IEnumerable<string> ReadMessages(List<string> lines)
        {
            var message = new List<string>();

            foreach (var line in lines)
            {
                if (line.Length > 0)
                {
                    message.Add(_line.Replace(line, "$1"));
                }
                else
                {
                    yield return string.Join('\n', message);

                    message.Clear();
                }
            }
        }

        private static string Cut(string text) => text.Length <= MAX_TEXT_LENGTH ? text : $"{text.Substring(0, MAX_TEXT_LENGTH)}... {text.Length} characters";
    }
}
