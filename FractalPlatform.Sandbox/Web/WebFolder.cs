using System;
using System.Diagnostics;
using System.IO;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// The platform reads layouts from Layouts\{App} and files from wwwroot\files\{App}, but projects keep them
    /// in own folders. This class makes a temporary folder with the structure of the web server, where these two
    /// folders are links to the project. So changed layouts are visible at once and uploaded files stay in the project.
    /// </summary>
    public sealed class WebFolder : IDisposable
    {
        private static readonly string _basePath = Path.Combine(Path.GetTempPath(), "FractalPlatform.Sandbox");

        private readonly string _rootPath = Path.Combine(_basePath, Environment.ProcessId.ToString());

        private readonly string _layoutsLink;

        private readonly string _filesLink;

        public string WebRootPath => Path.Combine(_rootPath, "wwwroot");

        public WebFolder(
            string appName,
            string layoutsPath,
            string filesPath)
        {
            RemoveOldFolders();

            _layoutsLink = Path.Combine(_rootPath, "Layouts", appName);

            _filesLink = Path.Combine(WebRootPath, "files", appName);

            Directory.CreateDirectory(Path.GetDirectoryName(_layoutsLink));

            Directory.CreateDirectory(Path.GetDirectoryName(_filesLink));

            if (Directory.Exists(layoutsPath))
            {
                CreateLink(_layoutsLink, layoutsPath);
            }

            Directory.CreateDirectory(filesPath); //application can upload its first file

            CreateLink(_filesLink, filesPath);
        }

        //process can be stopped by debugger, then its folder is not removed
        private static void RemoveOldFolders()
        {
            if (!Directory.Exists(_basePath))
            {
                return;
            }

            foreach (var path in Directory.GetDirectories(_basePath))
            {
                if (int.TryParse(Path.GetFileName(path), out var processId) &&
                    (processId == Environment.ProcessId || !IsRunning(processId)))
                {
                    Remove(path);
                }
            }
        }

        private static bool IsRunning(int processId)
        {
            try
            {
                using var process = Process.GetProcessById(processId);

                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        //junction, because a symbolic link needs administrator rights or the developer mode
        private static void CreateLink(
            string linkPath,
            string targetPath)
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{linkPath}\" \"{Path.GetFullPath(targetPath)}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            var error = process.StandardError.ReadToEnd();

            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                throw new IOException($"Cannot create link to '{targetPath}'. {error}");
            }
        }

        public void Dispose() => Remove(_rootPath);

        //only links and empty folders are removed, files of the project are never touched
        private static void Remove(string path)
        {
            try
            {
                if (new DirectoryInfo(path).LinkTarget == null)
                {
                    foreach (var subPath in Directory.GetDirectories(path))
                    {
                        Remove(subPath);
                    }
                }

                Directory.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Cannot remove temporary folder '{path}'. {ex.Message}");
            }
        }
    }
}
