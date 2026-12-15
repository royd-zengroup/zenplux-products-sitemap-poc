using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ZenShop.Sitemaps.SimpleMvcSitemap;

/// <summary>
/// SimpleMvcSitemap.Core only produces MVC ActionResults, meant to be returned from a controller on each request.
/// To use it in a daily file job, we execute the result against a stand-alone HttpContext whose response body is a file.
/// </summary>
internal static class ActionResultFile
{
    private static readonly IServiceProvider NoServices = new ServiceCollection().BuildServiceProvider();

    public static async Task WriteAsync(ActionResult result, string path)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var http = new DefaultHttpContext { RequestServices = NoServices };
        http.Response.Body = file;
        await result.ExecuteResultAsync(new ActionContext(http, new RouteData(), new ActionDescriptor()));
        if (http.Response.StatusCode != StatusCodes.Status200OK)
            throw new InvalidOperationException($"SimpleMvcSitemap returned HTTP {http.Response.StatusCode} for {Path.GetFileName(path)}.");
    }
}
