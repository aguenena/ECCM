using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Eccm.Web.Services;

/// <summary>
/// Credential files in the private container eccm-credentials of appeccmst (Entra auth only, shared key is off).
/// The app identity needs Storage Blob Data Contributor (read / write) and, for index tags, Storage Blob Data Owner.
/// Tagging is best-effort: the nightly `sp_to_eccm.py --lifecycle-only` re-tags status / tier_target anyway.
/// </summary>
public sealed partial class BlobStore
{
    private readonly ConcurrentDictionary<string, BlobServiceClient> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly DefaultAzureCredential _credential;
    private readonly ILogger<BlobStore> _log;

    public string DefaultAccount { get; }
    public string DefaultContainer { get; }

    public BlobStore(IConfiguration config, ILogger<BlobStore> log)
    {
        _log = log;
        var url = config["Eccm:BlobAccountUrl"] ?? "https://appeccmst.blob.core.windows.net";
        DefaultAccount = new Uri(url).Host.Split('.')[0];
        DefaultContainer = config["Eccm:BlobContainer"] ?? "eccm-credentials";
        var mi = config["Eccm:ManagedIdentityClientId"];
        _credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            ManagedIdentityClientId = string.IsNullOrWhiteSpace(mi) ? null : mi
        });
    }

    private BlobServiceClient Service(string account) =>
        _clients.GetOrAdd(account, a => new BlobServiceClient(new Uri($"https://{a}.blob.core.windows.net"), _credential));

    public BlobClient Client(string account, string container, string path) =>
        Service(account).GetBlobContainerClient(container).GetBlobClient(path);

    public sealed record Uploaded(string Account, string Container, string Path, long Size, string Sha256);

    /// <summary>Uploads a file (buffered, the app accepts up to 20 MB). Never overwrites: a clash gets a numbered name.</summary>
    public async Task<Uploaded> UploadAsync(string path, Stream content, string? contentType,
                                            IDictionary<string, string>? tags = null, CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        ms.Position = 0;
        var sha = Convert.ToHexString(SHA256.HashData(ms)).ToLowerInvariant();
        ms.Position = 0;

        var container = Service(DefaultAccount).GetBlobContainerClient(DefaultContainer);
        var blob = container.GetBlobClient(path);
        for (var i = 2; (await blob.ExistsAsync(ct)).Value; i++)
        {
            var dir = path.Contains('/') ? path[..(path.LastIndexOf('/') + 1)] : "";
            var file = Path.GetFileNameWithoutExtension(path) + $" ({i})" + Path.GetExtension(path);
            blob = container.GetBlobClient(dir + file);
        }

        await blob.UploadAsync(ms, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType },
            Metadata = new Dictionary<string, string> { ["sha256"] = sha, ["source"] = "eccm-web" },
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }
        }, ct);

        if (tags is { Count: > 0 })
        {
            try { await blob.SetTagsAsync(tags.ToDictionary(t => t.Key, t => TagValue(t.Value)), cancellationToken: ct); }
            catch (RequestFailedException ex) { _log.LogWarning(ex, "Blob tags not set on {Path} (needs Storage Blob Data Owner)", blob.Name); }
        }

        return new Uploaded(DefaultAccount, DefaultContainer, blob.Name, ms.Length, sha);
    }

    public sealed record Opened(Stream Content, string ContentType, long? Length);

    /// <summary>Opens a blob for download. Returns null + a message when the file is in Archive (offline) or missing.</summary>
    public async Task<(Opened? File, string? Problem)> OpenAsync(string account, string container, string path, CancellationToken ct = default)
    {
        var blob = Client(account, container, path);
        try
        {
            var props = await blob.GetPropertiesAsync(cancellationToken: ct);
            if (string.Equals(props.Value.AccessTier, "Archive", StringComparison.OrdinalIgnoreCase))
                return (null, string.IsNullOrEmpty(props.Value.ArchiveStatus)
                    ? "This file is archived (offline). Ask an ECCM admin to rehydrate it; that takes several hours."
                    : $"This file is being rehydrated from Archive ({props.Value.ArchiveStatus}). Try again later.");
            var dl = await blob.DownloadStreamingAsync(new BlobDownloadOptions(), ct);
            return (new Opened(dl.Value.Content, props.Value.ContentType ?? "application/octet-stream", props.Value.ContentLength), null);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return (null, "The file is not in Blob storage.");
        }
        catch (RequestFailedException ex) when (ex.Status == 403)
        {
            _log.LogError(ex, "Blob access denied for {Account}/{Container}/{Path}", account, container, path);
            return (null, "The app has no access to the storage account (needs Storage Blob Data Reader / Contributor on appeccmst).");
        }
    }

    /// <summary>Blob path segment / tag value: keep letters, digits and . - _ only.</summary>
    public static string Safe(string? s, int max = 120)
    {
        var v = SafeRx().Replace((s ?? "").Trim(), "_");
        return v.Length > max ? v[..max] : v;
    }

    /// <summary>Tag values allow a-z A-Z 0-9 space + - . / : = _ and up to 256 characters.</summary>
    public static string TagValue(string? s)
    {
        var v = TagRx().Replace(s ?? "", "_");
        return v.Length > 256 ? v[..256] : v;
    }

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex SafeRx();

    [GeneratedRegex(@"[^A-Za-z0-9 +\-./:=_]")]
    private static partial Regex TagRx();
}
