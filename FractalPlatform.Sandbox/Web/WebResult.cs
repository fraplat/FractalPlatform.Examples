using Microsoft.AspNetCore.Http.Extensions;
using System;
using System.Linq;

namespace FractalPlatform.Sandbox.Web
{
    /// <summary>
    /// Answer to the browser: a page or an address of the next page.
    /// </summary>
    public class WebResult
    {
        public string Content { get; private init; }

        public string RedirectUrl { get; private init; }

        public static WebResult Html(string content) => new WebResult { Content = content };

        public static WebResult Redirect(
            string app,
            string form,
            params (string Name, string Value)[] parameters)
        {
            var query = new QueryBuilder();

            foreach (var parameter in parameters.Where(x => !string.IsNullOrEmpty(x.Value)))
            {
                query.Add(parameter.Name, parameter.Value);
            }

            var path = $"/{Uri.EscapeDataString(app)}/";

            if (!string.IsNullOrEmpty(form))
            {
                path += $"{Uri.EscapeDataString(form)}/";
            }

            return new WebResult { RedirectUrl = path + query };
        }
    }
}
