using System.Collections.Generic;

namespace FractalPlatform.Sandbox
{
    public class Options
    {
        public string BaseUrl { get; set; }

        public string AppName { get; set; }

		public string DeploymentKey { get; set; }

		public string UrlTag { get; set; }

		public InterfaceType InterfaceType { get; set; } = InterfaceType.Win;

        /// <summary>
        /// REST API for the Web interface, None always has it. The window is hidden and the database is a temporary copy.
        /// </summary>
        public bool Api { get; set; }

        /// <summary>
        /// Shows the window which is controlled by the API.
        /// </summary>
        public bool ShowWindow { get; set; }

        public List<string> Assemblies { get; set; }
    }
}
