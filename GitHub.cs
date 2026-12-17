using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace ZapretGUI;

public sealed record ReleaseInfo(string Version, string ZipUrl, string PageUrl);

public static class GitHub
{
    const string Api = "https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/latest";
    public const string ReleasesPage = "https://github.com/Flowseal/zapret-discord-youtube/releases/latest";
    static readonly HttpClient Http = Create();
    static HttpClient Create()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("ZapretGUI");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static async Task<ReleaseInfo?> GetLatestAsync()
    {
        try
        {
            using var resp = await Http.GetAsync(Api);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var r = doc.RootElement;
            string ver = (r.GetProperty("tag_name").GetString() ?? "").TrimStart('v');
            string zip = "";
            foreach (var a in r.GetProperty("assets").EnumerateArray())
                if ((a.GetProperty("name").GetString() ?? "").EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                { zip = a.GetProperty("browser_download_url").GetString() ?? ""; break; }
            return new ReleaseInfo(ver, zip, ReleasesPage);
        }
        catch { return null; }
    }

    public static async Task<string> DownloadZipAsync(string url, IProgress<string>? progress = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ZapretGUI");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "zapret-latest.zip");
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? 0;
        await using var src = await resp.Content.ReadAsStreamAsync();
        await using var dst = File.Create(file);
        var buf = new byte[81920]; long read = 0; int n;
        while ((n = await src.ReadAsync(buf)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n));
            read += n;
            if (total > 0) progress?.Report($"Загрузка… {read * 100 / total}%");
        }
        return file;
    }

    public static string Extract(string zip, string target)
    {
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.CreateDirectory(target);
        ZipFile.ExtractToDirectory(zip, target);
        if (File.Exists(Path.Combine(target, "service.bat"))) return target;
        foreach (var sub in Directory.GetDirectories(target))
            if (File.Exists(Path.Combine(sub, "service.bat"))) return sub;
        return target;
    }

    public static void MigrateUserData(string oldRoot, string newRoot)
    {
        try
        {
            var oldLists = Path.Combine(oldRoot, "lists"); var newLists = Path.Combine(newRoot, "lists");
            if (Directory.Exists(oldLists) && Directory.Exists(newLists))
                foreach (var f in Directory.GetFiles(oldLists, "*-user.txt"))
                    File.Copy(f, Path.Combine(newLists, Path.GetFileName(f)), true);

            var oldUtils = Path.Combine(oldRoot, "utils"); var newUtils = Path.Combine(newRoot, "utils");
            if (Directory.Exists(oldUtils) && Directory.Exists(newUtils))
            {
                foreach (var name in new[] { "game_filter.enabled", "youtube_ws.enabled", "check_updates.enabled" })
                {
                    var src = Path.Combine(oldUtils, name);
                    if (File.Exists(src)) File.Copy(src, Path.Combine(newUtils, name), true);
                }
                var oldRes = Path.Combine(oldUtils, "test results"); var newRes = Path.Combine(newUtils, "test results");
                if (Directory.Exists(oldRes))
                {
                    Directory.CreateDirectory(newRes);
                    foreach (var f in Directory.GetFiles(oldRes)) File.Copy(f, Path.Combine(newRes, Path.GetFileName(f)), true);
                }
            }
        }
        catch { }
    }
}