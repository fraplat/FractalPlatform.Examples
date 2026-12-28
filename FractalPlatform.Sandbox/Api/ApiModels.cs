using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Wrong request: nothing is executed, the message explains how to fix it.
    /// </summary>
    public class ApiException : Exception
    {
        public ApiException(string message) : base(message)
        {
        }
    }

    public class StartRequest
    {
        public string Session { get; set; }

        public string Tag { get; set; }

        public DateTime? Now { get; set; }

        public bool ResetDatabase { get; set; }

        /// <summary>
        /// Snapshot for the recording of a scenario, the fresh copy is made from it.
        /// </summary>
        [JsonIgnore]
        public string SnapshotPath { get; set; }
    }

    public class EventRequest
    {
        public string Session { get; set; }

        public string Event { get; set; }

        public string Form { get; set; }

        public string Control { get; set; }

        public int? Index { get; set; }

        public string Column { get; set; }

        public string Action { get; set; }

        public string Value { get; set; }

        public Dictionary<string, JToken> Values { get; set; } = new Dictionary<string, JToken>();

        public List<EventFile> Files { get; set; } = new List<EventFile>();
    }

    public class ProfileDimensionsRequest
    {
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Empty means the whole database.
        /// </summary>
        public List<string> Collections { get; set; } = new List<string>();
    }

    /// <summary>
    /// An element of the page: a CSS selector or its text.
    /// </summary>
    public abstract class TargetRequest
    {
        public string Selector { get; set; }

        public string Text { get; set; }
    }

    public class ClickRequest : TargetRequest
    {
        public string Button { get; set; }

        public int Count { get; set; } = 1;
    }

    public class TypeRequest : TargetRequest
    {
        public string Value { get; set; }

        public string Key { get; set; }
    }

    public class SizeRequest
    {
        public int? Width { get; set; }

        public int? Height { get; set; }
    }

    public class EventFile
    {
        public string Control { get; set; }

        public string Name { get; set; }

        public string ContentType { get; set; }

        public string Base64 { get; set; }
    }
}
