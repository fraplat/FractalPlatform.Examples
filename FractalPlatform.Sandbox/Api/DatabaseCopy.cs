using FractalPlatform.Sandbox.Web;
using System;
using System.IO;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Tests change data, so they work with a temporary copy and the database of the project stays as it is.
    /// </summary>
    public sealed class DatabaseCopy : IDisposable
    {
        private static readonly string _basePath = Path.Combine(Path.GetTempPath(), "FractalPlatform.Sandbox.Databases");

        private readonly string _rootPath = Path.Combine(_basePath, Environment.ProcessId.ToString());

        /// <summary>
        /// Folder of the browser, it is removed together with the database.
        /// </summary>
        public string BrowserFolder => Path.Combine(_rootPath, "browser");

        private readonly string _workingFolder;

        private readonly string _dbName;

        private int _number;

        public DatabaseCopy(
            string workingFolder,
            string dbName)
        {
            _workingFolder = workingFolder;

            _dbName = dbName;

            RemoveOldFolders();
        }

        /// <returns>Working folder with a fresh copy, the previous one can be still used by a timer</returns>
        /// <param name="snapshotPath">Null copies the database of the project</param>
        public string Create(string snapshotPath = null)
        {
            var workingFolder = Path.Combine(_rootPath, (++_number).ToString());

            Directory.CreateDirectory(workingFolder);

            if (_dbName != null)
            {
                Copy(
                    snapshotPath ?? Path.Combine(_workingFolder, _dbName),
                    Path.Combine(workingFolder, _dbName));
            }

            return workingFolder;
        }

        /// <returns>Files of the database which are not changed by the application</returns>
        public string CreateSnapshot()
        {
            var path = Path.Combine(_rootPath, $"snapshot{++_number}");

            Directory.CreateDirectory(path);

            if (_dbName != null)
            {
                Copy(
                    Path.Combine(_workingFolder, _dbName),
                    path);
            }

            return path;
        }

        private static void Copy(
            string sourcePath,
            string targetPath)
        {
            Directory.CreateDirectory(targetPath);

            foreach (var path in Directory.GetFiles(sourcePath))
            {
                File.Copy(
                    path,
                    Path.Combine(targetPath, Path.GetFileName(path)));
            }

            foreach (var path in Directory.GetDirectories(sourcePath))
            {
                Copy(
                    path,
                    Path.Combine(targetPath, Path.GetFileName(path)));
            }
        }

        //process can be killed, then its folder is not removed
        private void RemoveOldFolders()
        {
            if (!Directory.Exists(_basePath))
            {
                return;
            }

            foreach (var path in Directory.GetDirectories(_basePath))
            {
                if (int.TryParse(Path.GetFileName(path), out var processId) &&
                    (processId == Environment.ProcessId || !WebFolder.IsRunning(processId)))
                {
                    Remove(path);
                }
            }
        }

        public void Dispose() => Remove(_rootPath);

        private static void Remove(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Cannot remove temporary folder '{path}'. {ex.Message}");
            }
        }
    }
}
