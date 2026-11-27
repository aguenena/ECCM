using System.Reflection;
using Eccm.Web.Auth;

namespace Eccm.Web.Services;

/// <summary>Version shown in the side rail and on Admin > Release log. One source: &lt;Version&gt; in Eccm.Web.csproj
/// (set by ASP\new_release.ps1). In Azure release.ps1 also sets ECCM_RELEASE_VERSION / _COMMIT / _IMAGE.</summary>
public static class EccmInfo
{
    public static readonly string Version =
        Env("ECCM_RELEASE_VERSION")
        ?? typeof(EccmInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    /// <summary>Git commit of the running release (null on a local run).</summary>
    public static readonly string? Commit = Env("ECCM_RELEASE_COMMIT");
    public static readonly string? Image = Env("ECCM_RELEASE_IMAGE");

    private static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
}

/// <summary>
/// ECCM 0.2.0: the user guides linked from the Help group of the side rail (same as LEMS / W&amp;M).
/// Letter PDFs kept in Blob storage, container Eccm:GuidesContainer (default eccm-guides) on the ECCM storage account,
/// uploaded by ASP\upload_guides.ps1. The file names carry no version, so a new guide replaces the old one and the links
/// never change. Any signed-in account may read them (also from /me); streamed through the app, never a direct blob link.
/// </summary>
public static class EccmGuides
{
    public sealed record Guide(string Key, string Title, string FileName, string Icon)
    {
        public string Url => "/guides/" + Key;
    }

    public static readonly IReadOnlyList<Guide> All =
    [
        new("user-guide", "User guide", "ECCM - User Guide (Letter).pdf", "guide"),
        new("cheat-sheet", "Cheat sheet", "ECCM - Cheat Sheet (Letter).pdf", "cheat"),
    ];

    public static Guide? Find(string key) => All.FirstOrDefault(g => string.Equals(g.Key, key, StringComparison.OrdinalIgnoreCase));

    public static void MapEccmGuides(this WebApplication app)
    {
        app.MapGet("/guides/{key}", async (string key, HttpContext http, IConfiguration config, BlobStore blobs, ILoggerFactory logs) =>
        {
            var g = Find(key);
            if (g is null) return Results.NotFound();
            var container = config["Eccm:GuidesContainer"] ?? "eccm-guides";
            var (file, problem) = await blobs.OpenAsync(blobs.DefaultAccount, container, g.FileName, http.RequestAborted);
            if (file is null)
            {
                logs.CreateLogger("EccmGuides").LogWarning("Guide {Key} could not be read from {Container}/{File}: {Problem}", key, container, g.FileName, problem);
                return Results.Problem($"The {g.Title} is not available yet ({problem}). Ask the ECCM administrator to upload it with ASP\\upload_guides.ps1.",
                                       statusCode: 404, title: g.Title);
            }
            http.Response.Headers.CacheControl = "no-cache";
            return Results.Stream(file.Content, "application/pdf", enableRangeProcessing: false);   // no file name = shown in the browser
        }).RequireAuthorization(EccmRoles.SelfPolicy);
    }
}
