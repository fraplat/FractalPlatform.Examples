using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using FractalPlatform.Client.Api;
using FractalPlatform.Client.App;
using FractalPlatform.Client.Sessions;
using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Dimensions.Timer;
using FractalPlatform.Database.Engine;
using FractalPlatform.Sandbox.Api;
using FractalPlatform.Sandbox.Web;
using Newtonsoft.Json;

namespace FractalPlatform.Sandbox
{
    internal class Program
    {
        public static string BaseUrl { get; private set; }

        public static string AppName { get; private set; }

        public static string DeploymentKey {get; private set; }

        /// <summary>
        /// Folders of the project, tests work with a copy of the database.
        /// </summary>
        public static SourceFolder[] SourceFolders { get; private set; } = Array.Empty<SourceFolder>();

        public static bool NeedRestartApp { get; set; } = false;
        
        static string FindAssemblyPath(string assemblyName)
        {
            var solutionPath = Utils.GetSolutionPath();

            var path = @$"{solutionPath}\{assemblyName}";

            if (Directory.Exists(path))
            {
                return path;
            }

            path = @$"{solutionPath}\Projects\{assemblyName}";

            if (Directory.Exists(path))
            {
                return path;
            }

            return null;
        }

        static string GetAssemblyName(string assemblyFile) => assemblyFile.Replace(".dll", "");

        static string FindResourcePath(string assemblyName, string appName)
        {
            var solutionPath = Utils.GetSolutionPath();

            //the whole name, otherwise Chat is found in FractalPlatform.CorpChat
            if (assemblyName.Equals($"FractalPlatform.{appName}", StringComparison.OrdinalIgnoreCase))
            {
                var path = @$"{solutionPath}\{assemblyName}";

                if (Directory.Exists(path))
                {
                    return path;
                }

                path = @$"{solutionPath}\Projects\{assemblyName}";

                if (Directory.Exists(path))
                {
                    return path;
                }

                return null;
            }
            else //Examples format dll
            {
                var path = @$"{solutionPath}\{assemblyName}\Applications\{appName}";

                if (Directory.Exists(path))
                {
                    return path;
                }

                path = @$"..\{solutionPath}\{assemblyName}\Applications\{appName}";

                if (Directory.Exists(path))
                {
                    return path;
                }

                return null;
            }
        }

        //a local server builds the project again when a scenario is published, so the file must not be locked
        static Assembly LoadWithoutLock(string filePath)
        {
            static Assembly load(string path)
            {
                var symbolsPath = Path.ChangeExtension(path, ".pdb");

                return Assembly.Load(
                    File.ReadAllBytes(path),
                    File.Exists(symbolsPath) ? File.ReadAllBytes(symbolsPath) : null);
            }

            var folder = Path.GetDirectoryName(filePath);
            var loaded = new ConcurrentDictionary<string, Assembly>(); //the same dll loaded twice has different types

            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
            {
                var path = Path.Combine(folder, $"{new AssemblyName(e.Name).Name}.dll");

                return File.Exists(path) ? loaded.GetOrAdd(path, load) : null;
            };

            return load(filePath);
        }

        static bool IsAssemblyHasApp(string assemblyFile, string appName)
        {
            var assemblyName = GetAssemblyName(assemblyFile);

            return FindResourcePath(assemblyName, appName) != null;
        }

        static void RunTimers(
            BaseApplication app,
            Func<bool> isRunning)
        {
            var collections = app.Instance.Databases
                                          .SelectMany(x => x.Collections)
                                          .Where(x => x.HasDimension(DimensionType.Timer))
                                          .ToList();

            if (collections.Any())
            {
                ThreadPool.QueueUserWorkItem(x =>
                {
                    Thread.Sleep(TimeSpan.FromSeconds(10));

                    while (isRunning())
                    {
                        foreach (var collection in collections)
                        {
                            lock (app.Instance) //web requests are handled in other threads
                            {
                                var dimension = (TimerDimension)collection.GetDimension(DimensionType.Timer);

                                dimension.DoCalls(
                                    app.Context,
                                    collection);
                            }
                        }

                        Thread.Sleep(TimeSpan.FromSeconds(30));
                    }
                });
            }
        }

        //FractalPlatform.Obfuscator can remove code of html rendering, then methods are "return null"
        static void CheckRenderSupport()
        {
            var render = typeof(BaseRenderForm).GetMethod(nameof(BaseRenderForm.Render));

            if (render.GetMethodBody().GetILAsByteArray().Length <= 2)
            {
                throw new InvalidOperationException("Web interface is not available: html rendering is removed from FractalPlatform.Client.dll in the Bin folder. Use a full build of the platform or set 'InterfaceType': 'Win' in appsettings.json.");
            }
        }

        static UserSession CreateSession(
            Type type,
            string workingFolder,
            FractalPlatformInstance instance,
            string dbName,
            string urlTag)
        {
            var app = (BaseApplication)Activator.CreateInstance(type);

            var userSession = new UserSession { Application = app };

            app.Init(userSession.SessionID,
                     userSession.WindowID,
                     workingFolder,
                     instance,
                     null,
                     userSession,
                     new ServiceBus(),
                     dbName);

            app.Context.UrlTag = urlTag;

            return userSession;
        }

        static void RunWeb(
            Type type,
            Options options,
            string workingFolder,
            string dbName,
            string filesPath)
        {
            var userSession = CreateSession(
                type,
                workingFolder,
                null,
                dbName,
                options.UrlTag);

            var app = userSession.Application;

            using var server = new WebServer(app.Name, filesPath);

            server.SetSession(new WebSessionManager(userSession));

            server.Start();

            Console.WriteLine($"Start {AppName} application on {server.UrlAddress} ...");

            var isRunning = true;

            RunTimers(
                app,
                () => isRunning);

            Application.EnableVisualStyles();

            Application.Run(new WebForm(AppName, server.UrlAddress));

            isRunning = false;
        }

        /// <summary>
        /// The same pages as RunWeb shows, but the browser is controlled by the API.
        /// </summary>
        static void RunWebApi(
            Type type,
            Options options,
            string workingFolder,
            string dbName,
            string filesPath)
        {
            using var databaseCopy = new DatabaseCopy(
                workingFolder,
                dbName);

            var isStopped = false;

            using var webServer = new WebServer(type.Name.Replace("Application", ""), filesPath);

            Browser browser = null;

            var sessions = CreateSessions(
                type,
                databaseCopy,
                dbName,
                () => isStopped,
                x => webServer.SetSession(new WebSessionManager(
                    x,
                    browser.AddApplicationError)),
                null);

            WebForm window = null;

            WebViewWindow browserWindow = null;

            ApiServer apiServer = null;

            BrowserApi browserApi = null;

            Application.EnableVisualStyles();

            window = new WebForm(
                AppName,
                webServer.UrlAddress,
                !options.ShowWindow,
                databaseCopy.BrowserFolder,
                async core =>
                {
                    browserWindow.Init(core);

                    await browser.Init();

                    await browserApi.Start(new StartRequest { Tag = options.UrlTag });

                    apiServer.Start();

                    WriteApiAddress(apiServer);
                });

            browserWindow = new WebViewWindow(window);

            browser = new Browser(browserWindow);

            browserApi = new BrowserApi(
                sessions,
                webServer,
                browser);

            apiServer = new ApiServer(
                sessions,
                browserApi,
                null,
                () => window.BeginInvoke(window.Close));

            Console.CancelKeyPress += (sender, e) =>
            {
                e.Cancel = true; //temporary folders have to be removed

                window.BeginInvoke(window.Close);
            };

            webServer.Start();

            using (apiServer)
            {
                Application.Run(window);
            }

            isStopped = true;

            browserWindow.WaitExit();
        }

        static void WriteApiAddress(ApiServer server) => Console.WriteLine($"API of {AppName} application is ready on {server.UrlAddress}, GET / shows help. Press Ctrl+C to stop.");

        static ApiSessions CreateSessions(
            Type type,
            DatabaseCopy databaseCopy,
            string dbName,
            Func<bool> isStopped,
            Action<UserSession> onCreated,
            Func<string> createSnapshot)
        {
            FractalPlatformInstance activeInstance = null;

            return new ApiSessions((request, instance) =>
            {
                var userSession = CreateSession(
                    type,
                    instance == null ? databaseCopy.Create(request.SnapshotPath) : null,
                    instance,
                    dbName,
                    request.Tag);

                var app = userSession.Application;

                if (request.Now != null)
                {
                    app.InternalContext.IsAutoTesting = true; //the platform overrides the date only in this mode

                    app.InternalContext.OverrideNowDate = request.Now;
                }

                if (instance == null) //timers of the previous database are stopped
                {
                    var newInstance = activeInstance = app.Instance;

                    RunTimers(
                        app,
                        () => !isStopped() && activeInstance == newInstance);
                }

                onCreated?.Invoke(userSession);

                return userSession;
            },
            createSnapshot: createSnapshot);
        }

        static void RunNone(
            Type type,
            Options options,
            string workingFolder,
            string dbName,
            string assemblyFile)
        {
            using var databaseCopy = new DatabaseCopy(
                workingFolder,
                dbName);

            using var stopEvent = new ManualResetEventSlim();

            var sessions = CreateSessions(
                type,
                databaseCopy,
                dbName,
                () => stopEvent.IsSet,
                null,
                databaseCopy.CreateSnapshot);

            using var server = new ApiServer(
                sessions,
                null,
                new ScenarioPublisher(
                    options.BaseUrl,
                    options.DeploymentKey,
                    assemblyFile),
                stopEvent.Set);

            Console.CancelKeyPress += (sender, e) =>
            {
                e.Cancel = true; //temporary folders have to be removed

                stopEvent.Set();
            };

            var result = sessions.Start(new StartRequest { Tag = options.UrlTag });

            server.Start();

            Console.WriteLine(result.SelectToken("form.name") is { } formName ?
                                $"Active form is '{formName}'." :
                                "Application doesn't have opened forms.");
            WriteApiAddress(server);

            stopEvent.Wait();
        }

        //for example --AppName=TaskTracker --InterfaceType=None, then appsettings.json is not changed
        static void ReadArguments(
            string[] args,
            Options options)
        {
            foreach (var arg in args)
            {
                var parts = arg.Split('=', 2);

                switch (parts.Length == 2 ? parts[0] : null)
                {
                    case "--AppName":
                        options.AppName = parts[1];
                        break;
                    case "--InterfaceType":
                        options.InterfaceType = Enum.Parse<InterfaceType>(parts[1], true);
                        break;
                    case "--BaseUrl":
                        options.BaseUrl = parts[1];
                        break;
                    case "--UrlTag":
                        options.UrlTag = parts[1];
                        break;
                    case "--Api":
                        options.Api = bool.Parse(parts[1]);
                        break;
                    case "--ShowWindow":
                        options.ShowWindow = bool.Parse(parts[1]);
                        break;
                    default:
                        throw new ArgumentException($"Unknown argument '{arg}'. Use --AppName=, --InterfaceType=, --BaseUrl=, --UrlTag=, --Api=true or --ShowWindow=true.");
                }
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            try
            {
                Console.BackgroundColor = ConsoleColor.Black;
                Console.ForegroundColor = ConsoleColor.Green;

                var appSettings = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));

                var options = JsonConvert.DeserializeObject<Options>(appSettings);

                ReadArguments(
                    args,
                    options);

                Program.BaseUrl = options.BaseUrl;

                Program.AppName = options.AppName;

                Program.DeploymentKey = options.DeploymentKey;

                var solutionPath = Utils.GetSolutionPath();

                var assemblyFile = options.Assemblies.FirstOrDefault(assembly => IsAssemblyHasApp(assembly, options.AppName));

                if (assemblyFile == null)
                {
                    throw new InvalidOperationException($"'{AppName}' application is not found in assemblies.");
                }

                var assemblyName = GetAssemblyName(assemblyFile);

#if DEBUG
                var filePath = @$"{FindAssemblyPath(assemblyName)}\bin\Debug\net11.0\{assemblyFile}";
#else
            var filePath = @$"{FindAssemblyPath(assemblyName)}\bin\Release\net11.0\{assemblyFile}";
#endif

                var assembly = options.InterfaceType == InterfaceType.None ?
                                LoadWithoutLock(filePath) :
                                Assembly.LoadFrom(filePath);

                Type type;
                string workingFolder;
                string dbPath;
                string dbName;

                if (assemblyName == "FractalPlatform.Examples")
                {
                    type = assembly.GetType($"{assemblyName}.Applications.{AppName}.{AppName}Application");
                    workingFolder = @$"{solutionPath}\{assemblyName}\Databases";
                    dbName = AppName.Replace("Application", "");
                    dbPath = @$"{workingFolder}\{dbName}";
                    Context.WebRootPath = @$"{solutionPath}\{assemblyName}";
                }
                else //Projects folder
                {
                    type = assembly.GetType($"{assemblyName}.{AppName}Application");
                    workingFolder = @$"{solutionPath}\Projects\{assemblyName}";
                    dbName = "Database";
					dbPath = @$"{workingFolder}\Database";
                    Context.WebRootPath = @$"{solutionPath}\Projects\{assemblyName}";
                }

                if (options.InterfaceType != InterfaceType.Win)
                {
                    var isWeb = options.InterfaceType == InterfaceType.Web;

                    if (isWeb)
                    {
                        CheckRenderSupport();
                    }

                    var layoutsPath = $@"{Context.WebRootPath}\Layouts";
                    var filesPath = $@"{Context.WebRootPath}\Files";

                    if (assemblyName == "FractalPlatform.Examples") //one folder for all examples
                    {
                        layoutsPath = $@"{layoutsPath}\{AppName}";
                        filesPath = $@"{filesPath}\{AppName}";
                    }

                    SourceFolders = new[]
                    {
                        new SourceFolder("Code", FindResourcePath(assemblyName, AppName)),
                        new SourceFolder("Database", dbPath),
                        new SourceFolder("Layouts", layoutsPath),
                        new SourceFolder("Files", filesPath)
                    };

                    using var webFolder = new WebFolder(type.Name.Replace("Application", ""), layoutsPath, filesPath);

                    Context.WebRootPath = webFolder.WebRootPath;
                    Context.InstanceName = "sandbox";
                    Context.InstancePath = string.Empty;
                    Context.InstanceUrl = string.Empty;

                    var existingDbName = Directory.Exists(dbPath) ? dbName : null;

                    Console.WriteLine($"Init {AppName} application ...");

                    if (isWeb && options.Api)
                    {
                        RunWebApi(
                            type,
                            options,
                            workingFolder,
                            existingDbName,
                            filesPath);
                    }
                    else if (isWeb)
                    {
                        RunWeb(
                            type,
                            options,
                            workingFolder,
                            existingDbName,
                            filesPath);
                    }
                    else
                    {
                        RunNone(
                            type,
                            options,
                            workingFolder,
                            existingDbName,
                            assemblyFile);
                    }

                    Console.WriteLine("Application closed.");
                    Console.ResetColor();

                    return;
                }

                while (true)
                {
                    var sessionID = Guid.NewGuid();

                    var windowID = Guid.NewGuid();

					var formFactory = new WinFormsFactory();

                    var serviceBus = new ServiceBus();

                    var app = (BaseApplication)Activator.CreateInstance(type);

                    Console.WriteLine($"Init {options.AppName} application ...");

                    app.Init(sessionID,
                             windowID,
                             workingFolder,
                             null,
                             null,
                             formFactory,
                             serviceBus,
                             Directory.Exists(dbPath) ? dbName : null);

                    RunTimers(
                        app,
                        () => app.Context.FormFactory.HasForms);

                    app.Context.UrlTag = options.UrlTag;

                    if (!NeedRestartApp)
                    {
                        Console.WriteLine($"Start {options.AppName} application ...");
                    }
                    else
                    {
                        Console.WriteLine($"Restart {options.AppName} application ...");
                    }

                    app.Start();

                    Console.WriteLine("Application closed.");

                    if (!NeedRestartApp)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"Error: {ex.Message}");

                Environment.ExitCode = 1;
            }

            Console.ResetColor();
        }
    }
}
