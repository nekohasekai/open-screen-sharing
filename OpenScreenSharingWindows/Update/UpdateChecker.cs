using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;

namespace Io.Nekohasekai.ScreenSharing.Update;

[JsonConverter(typeof(CamelCaseEnumJsonConverter<UpdateTrack>))]
public enum UpdateTrack
{
    Stable,
    Nightly,
}

public sealed record AvailableUpdate(
    UpdateTrack Track,
    string Version,
    int Build,
    string Notes,
    Uri Page,
    Uri Package,
    string AssetName,
    long Size);

internal sealed record Release(
    [property: JsonPropertyName("html_url")] Uri HtmlUrl,
    string? Body,
    IReadOnlyList<ReleaseAsset> Assets);

internal sealed record ReleaseAsset(string Name, Uri Url, long Size);

internal sealed record ReleaseMetadata(WindowsBuild? Windows);

internal sealed record WindowsBuild(string Version, int Build);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UpdateTrack))]
[JsonSerializable(typeof(UpdateTrack?))]
[JsonSerializable(typeof(Release))]
[JsonSerializable(typeof(ReleaseMetadata))]
internal sealed partial class UpdateJsonContext : JsonSerializerContext;

public static class UpdateChecker
{
    private static readonly string CurrentVersion = AssemblyMetadata("MarketingVersion");
    private static readonly int CurrentBuild = int.Parse(AssemblyMetadata("BuildNumber"));
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly Uri StableEndpoint = new("https://api.github.com/repos/nekohasekai/open-screen-sharing/releases/latest");
    private static readonly Uri NightlyEndpoint = new("https://api.github.com/repos/nekohasekai/open-screen-sharing/releases/tags/nightly");

    public static async Task<AvailableUpdate?> CheckAsync(
        UpdateTrack track,
        string token,
        CancellationToken cancellationToken = default)
    {
        var endpoint = track == UpdateTrack.Nightly ? NightlyEndpoint : StableEndpoint;
        using var request = CreateRequest(endpoint, token, "application/vnd.github+json");
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        Validate(response);
        var release = (await response.Content.ReadFromJsonAsync(UpdateJsonContext.Default.Release, cancellationToken).ConfigureAwait(false))!;

        if (release.Assets.FirstOrDefault(asset => asset.Name == "metadata.json") is not { } metadataAsset)
        {
            return null;
        }
        using var metadataRequest = CreateRequest(metadataAsset.Url, token, "application/octet-stream");
        using var metadataResponse = await Http.SendAsync(metadataRequest, cancellationToken).ConfigureAwait(false);
        Validate(metadataResponse);
        var metadata = (await metadataResponse.Content.ReadFromJsonAsync(UpdateJsonContext.Default.ReleaseMetadata, cancellationToken).ConfigureAwait(false))!;
        if (metadata.Windows is not { } windows || windows.Build <= CurrentBuild)
        {
            return null;
        }

        var architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        var kind = Installation.Scope == InstallationScope.Portable ? "portable.zip" : "setup.exe";
        var assetName = $"OpenScreenSharing-{architecture}-{kind}";
        if (release.Assets.FirstOrDefault(asset => asset.Name == assetName) is not { } package)
        {
            return null;
        }
        return new AvailableUpdate(
            Track: track,
            Version: windows.Version,
            Build: windows.Build,
            Notes: release.Body ?? "",
            Page: release.HtmlUrl,
            Package: package.Url,
            AssetName: package.Name,
            Size: package.Size);
    }

    public static async Task<string> DownloadAsync(
        AvailableUpdate update,
        string token,
        Action<double> progress)
    {
        var directory = AppDirectory.Updates;
        Directory.CreateDirectory(directory);
        var current = update;
        var refreshed = false;

        while (true)
        {
            var path = Path.Combine(directory, current.Build.ToString(), current.AssetName);
            if (File.Exists(path) && new FileInfo(path).Length == current.Size)
            {
                progress(1.0);
                return path;
            }
            AppDirectory.DeleteContents(directory);

            using var request = CreateRequest(current.Package, token, "application/octet-stream");
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound && !refreshed)
            {
                refreshed = true;
                if (await CheckAsync(current.Track, token).ConfigureAwait(false) is { } latest &&
                    latest.Package != current.Package)
                {
                    current = latest;
                    continue;
                }
            }
            Validate(response);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var partialPath = path + ".part";
            try
            {
                using var readCancellation = new CancellationTokenSource();
                await using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var destination = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                var buffer = new byte[81920];
                long downloaded = 0;
                while (true)
                {
                    readCancellation.CancelAfter(ReadTimeout);
                    int read;
                    try
                    {
                        read = await source.ReadAsync(buffer, readCancellation.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw new TimeoutException($"No data received for {ReadTimeout.TotalSeconds} seconds.");
                    }
                    if (read == 0)
                    {
                        break;
                    }
                    await destination.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                    downloaded += read;
                    progress(current.Size > 0 ? Math.Min((double)downloaded / current.Size, 1.0) : 1.0);
                }
            }
            catch
            {
                File.Delete(partialPath);
                throw;
            }
            File.Move(partialPath, path, overwrite: true);
            return path;
        }
    }

    private static HttpRequestMessage CreateRequest(Uri url, string token, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        if (token.Length > 0)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return request;
    }

    private static void Validate(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new MessageError($"HTTP {(int)response.StatusCode}: {response.ReasonPhrase ?? response.StatusCode.ToString()}");
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = ConnectTimeout,
        });
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OpenScreenSharingWindows", CurrentVersion));
        return client;
    }

    private static string AssemblyMetadata(string key) =>
        typeof(UpdateChecker).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(attribute => attribute.Key == key)
            .Value!;
}
