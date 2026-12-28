using FractalPlatform.Client.Api;
using FractalPlatform.Client.Testing;
using FractalPlatform.Common.Enums;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Sends a scenario with its database to FractalPortal. An application which is not on the server yet is deployed before it.
    /// </summary>
    public class ScenarioPublisher
    {
        private readonly string _baseUrl;

        private readonly string _deploymentKey;

        private readonly string _assemblyFile;

        public ScenarioPublisher(
            string baseUrl,
            string deploymentKey,
            string assemblyFile)
        {
            _baseUrl = baseUrl?.TrimEnd('/');

            _deploymentKey = deploymentKey;

            _assemblyFile = assemblyFile;
        }

        public async Task<JObject> Publish(ScenarioRecording recording)
        {
            var scenario = recording.Scenario;

            var bytes = ScenarioPackage.Create(
                scenario,
                recording.DatabasePath);

            var isDeployed = false;

            var (status, answer) = await Send(
                scenario.AppName,
                bytes);

            if (status == HttpStatusCode.NotFound)
            {
                //404 of another address must not start a deployment
                if (!answer.Contains("is not deployed"))
                {
                    throw new ApiException($"{_baseUrl} does not accept scenarios: 404. Check 'BaseUrl' and the version of the platform on the server.");
                }

                await Deploy(scenario.AppName);

                isDeployed = true;

                (status, answer) = await Send(
                    scenario.AppName,
                    bytes);
            }

            if (status != HttpStatusCode.OK)
            {
                throw new ApiException($"The scenario is not published to {_baseUrl}{(isDeployed ? ", but the application is deployed" : string.Empty)}: {answer}");
            }

            return new JObject
            {
                ["ok"] = true,
                ["server"] = _baseUrl,
                ["scenario"] = scenario.Name,
                ["docID"] = ReadDocID(answer),
                ["steps"] = scenario.Steps.Count,
                ["isApplicationDeployed"] = isDeployed,
                ["note"] = isDeployed ?
                            "The application was not on the server, it is deployed. The scenario is not executed yet: FractalPortal -> Testing -> Scenarios -> Run Scenario." :
                            "Code of the application on the server is not changed. If it is older than the local one, the scenario can fail. The scenario is not executed yet: FractalPortal -> Testing -> Scenarios -> Run Scenario."
            };
        }

        //a server of an old version answers without the document
        private JToken ReadDocID(string answer)
        {
            if (string.IsNullOrWhiteSpace(answer))
            {
                throw new ApiException($"{_baseUrl} did not confirm the scenario. Check the version of the platform on the server.");
            }

            return JObject.Parse(answer)["docID"];
        }

        private async Task<(HttpStatusCode Status, string Answer)> Send(
            string appName,
            byte[] bytes)
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };

            client.DefaultRequestHeaders.Add("DeploymentKey", _deploymentKey);

            using var content = new MultipartFormDataContent
            {
                { new ByteArrayContent(bytes), "upload", $"{appName}_{Guid.NewGuid():N}.zip" }
            };

            try
            {
                using var response = await client.PostAsync(
                    $"{_baseUrl}/{appName}/UploadFile/?fileType={UploadFileType.Scenario}",
                    content);

                return (response.StatusCode, await response.Content.ReadAsStringAsync());
            }
            catch (HttpRequestException ex)
            {
                throw new ApiException($"{_baseUrl} is not available: {ex.Message}");
            }
        }

        private async Task Deploy(string appName)
        {
#if DEBUG
            var workingFolder = @$"{Utils.GetSolutionPath()}\FractalPlatform.Deployment\bin\Debug\net11.0";
#else
            var workingFolder = @$"{Utils.GetSolutionPath()}\FractalPlatform.Deployment\bin\Release\net11.0";
#endif

            var fileName = Path.Combine(workingFolder, "FractalPlatform.Deployment.exe");

            if (!File.Exists(fileName))
            {
                throw new ApiException($"'{appName}' is not on {_baseUrl} and it can not be deployed: build FractalPlatform.Deployment first.");
            }

            var startInfo = new ProcessStartInfo(fileName)
            {
                WorkingDirectory = workingFolder,
                UseShellExecute = false,
                RedirectStandardOutput = true
            };

            foreach (var argument in new[]
            {
                appName,
                _assemblyFile,
                _deploymentKey,
                _baseUrl,
                "true", //application
                "false", //sources instead of the assembly
                "true", //database
                "true", //the database is new
                "true", //files
                "false" //rebuild
            })
            {
                startInfo.ArgumentList.Add(argument);
            }

            Console.WriteLine($"Deploy {appName} application to {_baseUrl} ...");

            using var process = Process.Start(startInfo);

            var output = await process.StandardOutput.ReadToEndAsync();

            await process.WaitForExitAsync();

            Console.WriteLine(output);

            if (process.ExitCode != 0)
            {
                throw new ApiException($"'{appName}' is not on {_baseUrl} and its deployment failed, the scenario is not published. {output.Trim()}");
            }
        }
    }
}
