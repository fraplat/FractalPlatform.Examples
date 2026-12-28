using FractalPlatform.Client.Sessions;
using FractalPlatform.Client.Testing;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Scenario of AutoTesting which is recorded now or waits for the publishing.
    /// Steps are the same as a browser makes: after a redirect it opens the page by one more request.
    /// </summary>
    public class ScenarioRecording
    {
        private readonly ScenarioRecorder _recorder;

        public Scenario Scenario => _recorder.Scenario;

        /// <summary>
        /// Database before the first step.
        /// </summary>
        public string DatabasePath { get; }

        public bool IsStopped { get; set; }

        /// <summary>
        /// The step which ended with an error, such scenario can not pass.
        /// </summary>
        public string Error { get; private set; }

        public ScenarioRecording(
            Scenario scenario,
            string databasePath)
        {
            _recorder = new ScenarioRecorder(scenario);

            DatabasePath = databasePath;
        }

        public void AddStart(UserSession userSession) => _recorder.AddIndex(
            Scenario.AppName,
            null,
            null,
            null,
            null,
            true,
            userSession.Context.UrlTag);

        public void AddIndex(
            UserSession userSession,
            string formName,
            string click,
            int? index,
            int? page) => _recorder.AddIndex(
                Scenario.AppName,
                formName,
                click,
                index,
                page,
                false,
                userSession.Context.UrlTag);

        public void AddAction(
            string formName,
            string btn,
            Dictionary<string, string> formData,
            IEnumerable<string> files) => _recorder.AddAction(
                Scenario.AppName,
                formName,
                btn,
                formData,
                files);

        /// <summary>
        /// Called when the last request is completed and its form is refreshed.
        /// </summary>
        /// <param name="needRedirect">The browser is redirected to the active form</param>
        public void Complete(
            UserSession userSession,
            bool needRedirect)
        {
            if (!userSession.HasForms) //the browser starts the application again, this is not a step of the user
            {
                return;
            }

            var form = userSession.ActiveForm;

            var page = (int?)form.GetCurrentPage();

            var lastStep = Scenario.Steps.Last();

            if (lastStep.Action == ScenarioRecorder.DO_ACTION && !needRedirect)
            {
                _recorder.SetPage(
                    form,
                    null);

                return;
            }

            if (lastStep.Action == ScenarioRecorder.INDEX_ACTION)
            {
                _recorder.SetPage(
                    form,
                    null);

                if (lastStep.Page != null || page == null)
                {
                    return;
                }
            }

            AddIndex(
                userSession,
                form.Name,
                null,
                null,
                page);

            _recorder.SetPage(
                form,
                null);
        }

        public void Fail(string message) => Error ??= $"Step {Scenario.Steps.Count}: {message}";

        public JObject Read()
        {
            return new JObject
            {
                ["ok"] = Error == null,
                ["name"] = Scenario.Name,
                ["application"] = Scenario.AppName,
                ["now"] = Scenario.OnDate.ToString("s", CultureInfo.InvariantCulture),
                ["checkResult"] = Scenario.CheckResult.ToString(),
                ["runEvery"] = Scenario.RunEvery.ToString(),
                ["status"] = IsStopped ? "stopped" : "recording",
                ["failedStep"] = Error,
                ["steps"] = new JArray(Scenario.Steps.Select(x => new JObject
                {
                    ["number"] = x.Number,
                    ["action"] = x.Action,
                    ["form"] = x.Form,
                    ["button"] = x.Button,
                    ["click"] = x.Click,
                    ["index"] = x.Index,
                    ["page"] = x.Page,
                    ["values"] = x.SubmitItems != null ? new JObject(x.SubmitItems.Select(y => new JProperty(y.Key, y.Value))) : null,
                    ["files"] = x.Files != null && x.Files.Count > 0 ? new JArray(x.Files) : null,
                    ["result"] = x.PageResult?.PageName
                }))
            };
        }
    }
}
