using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CartoLite.Core;

namespace CartoLite.Desktop;

internal static class OnlineBasemap
{
    static readonly HttpClient Client = OnlineMap.CreateClient();
    static readonly string CacheRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CartoLite", "Basemap");
    sealed record CachedTile(byte[] Bytes, DateTimeOffset Expires, string? ETag, DateTimeOffset? LastModified);

    public static async Task<byte[]> GetTile(int z, int x, int y, CancellationToken token)
    {
        string path = Path.Combine(CacheRoot, FormattableString.Invariant($"{z}/{x}/{y}.json"));
        CachedTile? cached = null;
        try
        {
            if (File.Exists(path))
            {
                await using var file = File.OpenRead(path);
                cached = await JsonSerializer.DeserializeAsync<CachedTile>(file, cancellationToken: token);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        if (cached is not null && cached.Expires > DateTimeOffset.UtcNow) return cached.Bytes;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        using var request = new HttpRequestMessage(HttpMethod.Get,
            FormattableString.Invariant($"https://tile.openstreetmap.org/{z}/{x}/{y}.png"));
        if (EntityTagHeaderValue.TryParse(cached?.ETag, out var tag))
            request.Headers.IfNoneMatch.Add(tag);
        request.Headers.IfModifiedSince = cached?.LastModified;
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        bool unchanged = cached is not null && response.StatusCode == HttpStatusCode.NotModified;
        if (!unchanged) response.EnsureSuccessStatusCode();
        byte[] bytes = unchanged ? cached!.Bytes : await response.Content.ReadAsByteArrayAsync(deadline.Token);
        var cacheControl = response.Headers.CacheControl;
        var now = DateTimeOffset.UtcNow;
        var expires = cacheControl?.MaxAge is { } age
            ? now + age - (response.Headers.Age ?? TimeSpan.Zero)
            : response.Content.Headers.Expires ?? now.AddDays(7);
        if (cacheControl?.NoStore != true)
            await Save(path, new(bytes, cacheControl?.NoCache == true ? now : expires,
                response.Headers.ETag?.ToString() ?? (unchanged ? cached?.ETag : null),
                response.Content.Headers.LastModified ?? (unchanged ? cached?.LastModified : null)), token);
        return bytes;
    }

    static async Task Save(string path, CachedTile tile, CancellationToken token)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var file = File.Create(temp))
                await JsonSerializer.SerializeAsync(file, tile, cancellationToken: token);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
