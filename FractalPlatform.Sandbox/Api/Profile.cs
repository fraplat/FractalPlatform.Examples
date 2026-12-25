using FractalPlatform.Client.UI;
using FractalPlatform.Common.Debuging;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Query;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Events of BaseApplication and calls of its methods which were made by one action of a user.
    /// The platform collects them for FractalStudio.
    /// </summary>
    public class Profile
    {
        private const int MAX_TEXT_LENGTH = 500;

        private const int MAX_ITEMS = 10;

        private class Node
        {
            public DebugEventInfo Start { get; set; }

            public DebugEventInfo End { get; set; }

            public List<Node> Children { get; } = new List<Node>();

            public double Time => End != null ? (End.OnDate - Start.OnDate).TotalMilliseconds : 0;

            public double SelfTime => Math.Max(0, Time - Children.Sum(x => x.Time));
        }

        private readonly string _action;

        private readonly double _time;

        private readonly DebugInfo _debugInfo;

        private Profile(
            string action,
            double time,
            DebugInfo debugInfo)
        {
            _action = action;

            _time = time;

            _debugInfo = debugInfo;
        }

        /// <summary>
        /// Forgets everything collected before, the records keep collections of closed forms in memory.
        /// </summary>
        public static void Start(string appName)
        {
            DebugManager.RegisterAppName(appName);

            DebugManager.Clear(appName);

            DebugManager.HandleInfo(
                appName,
                x => x.IsDebugCalls = true);
        }

        public static Profile Stop(
            string appName,
            string action,
            double time)
        {
            Profile result = null;

            DebugManager.HandleInfo(
                appName,
                x => result = new Profile(
                    action,
                    time,
                    x));

            DebugManager.Clear(appName); //next records go to a new object

            return result;
        }

        /// <param name="minMs">Shorter calls are not shown</param>
        public JObject ReadDimensions(
            Context context,
            double minMs) => DimensionsProfiler.Read(
                context,
                _action,
                _debugInfo.Profile,
                minMs);

        /// <param name="eventName">Shows only this event with everything inside of it, null shows all</param>
        public JObject Read(
            string eventName,
            bool isCallsIncluded)
        {
            var roots = CreateTree(_debugInfo.Events);

            var events = GetAll(roots).Where(x => !x.Start.IsCallMethodEvent)
                                      .ToList();

            if (eventName != null)
            {
                roots = events.Where(x => x.Start.EventName.Equals(eventName, StringComparison.OrdinalIgnoreCase))
                              .ToList();

                if (roots.Count == 0)
                {
                    throw new ApiException($"Event '{eventName}' was not called by the last action. Called events: {string.Join(", ", events.Select(x => x.Start.EventName).Distinct())}.");
                }
            }

            var summary = events.GroupBy(x => x.Start.EventName)
                                .Select(x => new
                                {
                                    Name = x.Key,
                                    Count = x.Count(),
                                    SelfTime = x.Sum(y => y.SelfTime),
                                    MaxTime = x.Max(y => y.Time)
                                })
                                .OrderByDescending(x => x.SelfTime)
                                .Select(x => new JObject
                                {
                                    ["event"] = x.Name,
                                    ["count"] = x.Count,
                                    ["selfMs"] = Round(x.SelfTime),
                                    ["maxMs"] = Round(x.MaxTime)
                                });

            var result = new JObject
            {
                ["action"] = _action,
                ["ms"] = Round(_time),
                ["summary"] = new JArray(summary),
                ["events"] = new JArray(roots.Select(ReadNode))
            };

            if (isCallsIncluded)
            {
                result["calls"] = new JArray(_debugInfo.Calls.Select(ReadCall));
            }

            return result;
        }

        private static List<Node> CreateTree(List<DebugEventInfo> events)
        {
            var root = new Node();

            var stack = new Stack<Node>();

            stack.Push(root);

            foreach (var info in events)
            {
                if (info.IsStartEvent || info.IsCallMethodEvent)
                {
                    var node = new Node { Start = info };

                    stack.Peek().Children.Add(node);

                    if (info.IsStartEvent)
                    {
                        stack.Push(node);
                    }
                }
                else if (stack.Any(x => x.Start?.EventName == info.EventName))
                {
                    //an event which threw an error does not have the end
                    while (stack.Peek().Start.EventName != info.EventName)
                    {
                        stack.Pop();
                    }

                    stack.Pop().End = info;
                }
            }

            return root.Children;
        }

        private static IEnumerable<Node> GetAll(IEnumerable<Node> nodes) => nodes.SelectMany(x => GetAll(x.Children).Prepend(x));

        private static JObject ReadNode(Node node)
        {
            if (node.Start.IsCallMethodEvent)
            {
                return new JObject
                {
                    ["method"] = node.Start.EventName,
                    ["params"] = ReadValue(node.Start.InputInfo)
                };
            }

            var result = new JObject { ["event"] = node.Start.EventName };

            if (node.End != null)
            {
                result["ms"] = Round(node.Time);
            }
            else
            {
                result["isInterrupted"] = true;
            }

            if (node.Start.InputInfo != null)
            {
                result["info"] = ReadValue(node.Start.InputInfo);
            }

            if (node.End?.ReturnResult != null)
            {
                result["result"] = ReadValue(node.End.ReturnResult);
            }

            if (node.Children.Count > 0)
            {
                result["inside"] = new JArray(node.Children.Select(ReadNode));
            }

            return result;
        }

        private static JObject ReadCall(DebugCallInfo call)
        {
            return new JObject
            {
                ["method"] = call.Method,
                ["args"] = new JArray(call.Args.Select(ReadValue)),
                ["result"] = ReadValue(call.Result)
            };
        }

        private static JToken ReadValue(object value)
        {
            try
            {
                switch (value)
                {
                    case null:
                        return JValue.CreateNull();
                    case string text:
                        return Cut(text);
                    case BaseInfo info:
                        return info.GetDebugInfo() is string infoText ? Cut(infoText) : ToJson(info.GetDebugInfo());
                    case byte[] bytes:
                        return $"{bytes.Length} bytes";
                    case BaseQuery or WantQuery or Collection:
                        return value.GetType().Name; //reading of a query would run it again
                    case IEnumerable items:
                        var values = items.Cast<object>().ToList();

                        return values.Count <= MAX_ITEMS ?
                                new JArray(values.Select(ReadValue)) :
                                new JArray(values.Take(MAX_ITEMS).Select(ReadValue).Append($"... {values.Count} items"));
                    default:
                        return value.GetType().IsPrimitive || value is decimal or DateTime or Enum ?
                                ToJson(value) :
                                Cut(value.ToString());
                }
            }
            catch (Exception ex) //a record can refer to an object without some of its values
            {
                return $"{value.GetType().Name}: {ex.Message}";
            }
        }

        private static JToken ToJson(object value)
        {
            var serializer = new JsonSerializer();

            serializer.Converters.Add(new Newtonsoft.Json.Converters.StringEnumConverter());

            return JToken.FromObject(value, serializer);
        }

        private static string Cut(string text) => text.Length <= MAX_TEXT_LENGTH ? text : $"{text.Substring(0, MAX_TEXT_LENGTH)}... {text.Length} characters";

        private static double Round(double value) => Math.Round(value, 2);
    }
}
