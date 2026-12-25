using FractalPlatform.Common.Enums;
using FractalPlatform.Common.Exceptions;
using FractalPlatform.Database.Engine;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Windows.Forms;

namespace FractalPlatform.Sandbox
{
	/// <summary>
	/// Hot keys which work in both interfaces: deploy the application and pull its sources.
	/// </summary>
	public static class StudioCommands
	{
		public const string Hint = "Ctrl+D deploy web application | Ctrl+P pull sources from Fractal Studio";

		public static bool IsCommand(KeyEventArgs e) => e.Control && (e.KeyCode == Keys.D || e.KeyCode == Keys.P);

		public static void Execute(Keys key)
		{
			if (key == Keys.D)
			{
				Deploy();
			}
			else if (key == Keys.P)
			{
				Pull();
			}
		}

		private static void UnzipToFolder(Stream zipStream, string outputFolder)
		{
			using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Read))
			{
				foreach (var entry in archive.Entries)
				{
					var filePath = $"{outputFolder}{entry.FullName}";

					var directory = Path.GetDirectoryName(filePath);

					if (!Directory.Exists(directory))
						Directory.CreateDirectory(directory);

					if (string.IsNullOrEmpty(entry.Name))
						continue;

					entry.ExtractToFile(filePath, overwrite: true);
				}
			}
		}

		private static bool DownloadAndExtractFiles(string baseUrl,
									string appName,
									DownloadFileType fileType,
									string deploymentKey,
									ref bool isFilesNotExists)
		{
			var url = $"{baseUrl}/{appName}/DownloadFile/?fileType={fileType}";

			using (var client = new HttpClient())
			{
				client.DefaultRequestHeaders.Add("DeploymentKey", deploymentKey);

				using (var response = client.GetAsync(url).Result)
				{
					if (response.IsSuccessStatusCode)
					{
						// Read the content as a stream
						using (var stream = response.Content.ReadAsStreamAsync().Result)
						{
							// Define the output folder
							string directoryPath;
							if (fileType == DownloadFileType.Database)
							{
								directoryPath = $@"{Utils.GetSolutionPath()}{Constants.Slash}Projects{Constants.Slash}FractalPlatform.{appName}{Constants.Slash}Database";
							}
							else if (fileType == DownloadFileType.Files)
							{
								directoryPath = $@"{Utils.GetSolutionPath()}{Constants.Slash}Projects{Constants.Slash}FractalPlatform.{appName}{Constants.Slash}Files";
							}
							else if (fileType == DownloadFileType.Layouts)
							{
								directoryPath = $@"{Utils.GetSolutionPath()}{Constants.Slash}Projects{Constants.Slash}FractalPlatform.{appName}{Constants.Slash}Layouts";
							}
							else if (fileType == DownloadFileType.Code)
							{
								directoryPath = $@"{Utils.GetSolutionPath()}{Constants.Slash}Projects{Constants.Slash}FractalPlatform.{appName}";
							}
							else
							{
								throw new BaseException(1245, $"File type {fileType} is not recognized.");
							}

							if (Directory.Exists(directoryPath))
							{
								UnzipToFolder(stream, directoryPath);
							}
							return true;
						}
					}
					else
					{
						isFilesNotExists = (response.StatusCode == System.Net.HttpStatusCode.NotFound);

						return false;
					}
				}
			}
		}

		private static void Deploy()
		{
#if DEBUG
			var workingDirectory = @$"{Utils.GetSolutionPath()}\FractalPlatform.Deployment\bin\Debug\net11.0";
#else
			var workingDirectory = @$"{Utils.GetSolutionPath()}\FractalPlatform.Deployment\bin\Release\net11.0";
#endif

			using var proc = Process.Start(new ProcessStartInfo
			{
				UseShellExecute = true,
				WorkingDirectory = workingDirectory,
				FileName = "FractalPlatform.Deployment.exe",
				Arguments = Program.AppName
			});

			proc?.WaitForExit();

			MessageBox.Show("Project deployed successfuly. Please click Refresh link in Fractal Studio.",
							"Deploy project",
							MessageBoxButtons.OK,
							MessageBoxIcon.Information);
		}

		private static void Pull()
		{
			var isFilesNotExists = false;

			DownloadAndExtractFiles(Program.BaseUrl,
									Program.AppName,
									DownloadFileType.Database,
									Program.DeploymentKey,
									ref isFilesNotExists);

			DownloadAndExtractFiles(Program.BaseUrl,
									Program.AppName,
									DownloadFileType.Layouts,
									Program.DeploymentKey,
									ref isFilesNotExists);

			DownloadAndExtractFiles(Program.BaseUrl,
									Program.AppName,
									DownloadFileType.Files,
									Program.DeploymentKey,
									ref isFilesNotExists);

			DownloadAndExtractFiles(Program.BaseUrl,
									Program.AppName,
									DownloadFileType.Code,
									Program.DeploymentKey,
									ref isFilesNotExists);

			MessageBox.Show("Project updated successfuly.",
							"Pull project from Fractal Studio",
							MessageBoxButtons.OK,
							MessageBoxIcon.Information);
		}
	}
}
