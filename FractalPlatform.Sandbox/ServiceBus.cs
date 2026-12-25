using System;
using FractalPlatform.Database.Engine;
using FractalPlatform.Database.Engine.Info;

namespace FractalPlatform.Sandbox
{
    /// <summary>
    /// Sandbox runs one application, so there are no other applications to share a database or messages with.
    /// </summary>
    public class ServiceBus : IUserSessions
    {
        public FractalPlatformInstance GetOrCreateInstance(string appName)
        {
            throw new NotSupportedException($"Sandbox runs one application, '{appName}' is not available.");
        }

        public FractalPlatformInstance GetOrCreateInstance(
            Context context,
            string appName,
            string workingFolder,
            string dbName)
        {
            var instance = new FractalPlatformInstance();

            instance.Init(context, workingFolder, dbName);

            return instance;
        }

        public bool SendMessage(MessageInfo info)
        {
            return false;
        }
    }
}
