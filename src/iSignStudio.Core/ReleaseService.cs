using System.Security.Cryptography;

namespace iSignStudio.Core;

public sealed class ReleaseService(string? bundledAssets = null)
{
    const string ReleaseUrl = "https://github.com/JosssphZhou/poki/releases/download/app-0.4.2-beta.2/";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    static readonly Asset Ipa = new("Poki-external-0.4.2-1515.ipa", 48_848_716,
        "aac44b6f2de0a35f90e79568ebe3830dee419747def8733907bd547dbb7b46a4");
    static readonly Asset Signing = new("Poki-signing.zip", 1_106,
        "54a3eba4acab5656b17bc4f368963953dd8f4fa4810716a52bf7e9fb15d48c57");

    public async Task<string> DownloadPokiAsync(string directory, CancellationToken ct = default)
    {
        Directory.CreateDirectory(directory);
        foreach (var asset in new[] { Signing, Ipa })
        {
            var destination = Path.Combine(directory, asset.Name);
            if (await MatchesAsync(destination, asset, ct)) continue;

            var partial = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                var bundled = bundledAssets is null ? null : Path.Combine(bundledAssets, asset.Name);
                if (bundled is not null && await MatchesAsync(bundled, asset, ct))
                    File.Copy(bundled, partial);
                else
                    await DownloadAsync(asset, partial, ct);

                if (!await MatchesAsync(partial, asset, ct))
                    throw new InvalidDataException("Poki 官方文件未通过大小或 SHA-256 校验。");
                File.Move(partial, destination, overwrite: true);
            }
            finally { File.Delete(partial); }
        }
        return Path.Combine(directory, Ipa.Name);
    }

    static async Task DownloadAsync(Asset asset, string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseUrl + asset.Name);
        request.Headers.UserAgent.ParseAdd("iSignStudio/0.1");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var file = File.Create(path);
        await response.Content.CopyToAsync(file, ct);
    }

    static async Task<bool> MatchesAsync(string path, Asset asset, CancellationToken ct)
    {
        if (!File.Exists(path)) return false;
        await using var file = File.OpenRead(path);
        if (file.Length != asset.Size) return false;
        var digest = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
        return digest.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    sealed record Asset(string Name, long Size, string Sha256);
}
