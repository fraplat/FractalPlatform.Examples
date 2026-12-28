using FractalPlatform.Client.Testing;
using System;

namespace FractalPlatform.Sandbox.Api
{
    public class ScenarioStartRequest
    {
        public string Name { get; set; }

        public string Description { get; set; }

        public CheckResultType CheckResult { get; set; } = CheckResultType.AttrsAndValuesTheSame;

        public RunEveryType RunEvery { get; set; } = RunEveryType.Never;

        public string Tag { get; set; }

        public DateTime? Now { get; set; }
    }
}
