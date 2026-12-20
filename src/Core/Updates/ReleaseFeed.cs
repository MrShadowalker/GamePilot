using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace GamePilot.Core;

public sealed record ReleaseInfo(string Channel, string Version, string Notes, long Size, string Hash)
{
    public System.Version Number => System.Version.Parse(Version);
    public string Zip => $"GamePilot-{Version}-win-x64.zip";
    public Uri Download => new($"https://github.com/MrShadowalker/GamePilot/releases/download/v{Version}/{Zip}");
    public bool Newer => Number > ReleaseFeed.Current;
}

public static class ReleaseFeed
{
    record Signed(string Payload, string Signature);
    public static Version Current => new(typeof(ReleaseFeed).Assembly.GetName().Version!.ToString(3));
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5), MaxResponseContentBufferSize = 32768 };
    public static ReleaseInfo Verify(byte[] json, string channel)
    {
        var envelope = JsonSerializer.Deserialize<Signed>(json) ?? throw new InvalidDataException();
        using var reader = new StreamReader(typeof(ReleaseFeed).Assembly.GetManifestResourceStream("GamePilot.publisher")!);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(reader.ReadToEnd()), out _);
        byte[] bytes = Convert.FromBase64String(envelope.Payload);
        if (!key.VerifyData(bytes,Convert.FromBase64String(envelope.Signature),HashAlgorithmName.SHA256))
            throw new InvalidDataException("更新清单签名无效。");
        var info = JsonSerializer.Deserialize<ReleaseInfo>(bytes) ?? throw new InvalidDataException();
        if (info.Channel != channel || info.Number.ToString(3) != info.Version ||
            info.Size is < 0 or > 268435456 || (info.Newer && info.Size == 0) ||
            (info.Size != 0 && (info.Hash.Length != 64 || !info.Hash.All(char.IsAsciiHexDigit))))
            throw new InvalidDataException("版本信息不完整。");
        return info;
    }
    public static async Task<ReleaseInfo> Check(bool preview, CancellationToken token)
    {
        string channel = preview ? "preview" : "stable";
        Exception? failure = null;
        foreach (string root in new[] {
            "https://raw.githubusercontent.com/MrShadowalker/GamePilot/master/updates/",
            "https://gitee.com/Mr_Shadowalker/GamePilot/raw/master/updates/" })
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                using var reply = await Http.GetAsync(root + channel + ".json?check=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds()/300, timeout.Token);
                reply.EnsureSuccessStatusCode();
                return Verify(await reply.Content.ReadAsByteArrayAsync(timeout.Token),channel);
            }
            catch (Exception ex) when (!token.IsCancellationRequested) { failure = ex; }
        }
        throw new IOException("无法验证更新，请检查网络后重试。",failure);
    }
    public static void VerifyZip(ReleaseInfo info, string file)
    {
        using var stream = File.OpenRead(file);
        if (info.Size == 0 || stream.Length != info.Size ||
            !Convert.ToHexString(SHA256.HashData(stream)).Equals(info.Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("安装包校验失败。");
    }
    public static async Task<string> Fetch(ReleaseInfo info, string folder, CancellationToken token, IProgress<long>? progress = null)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, info.Hash + ".partial");
        long offset = File.Exists(path) ? new FileInfo(path).Length : 0;
        if (offset > info.Size) { File.Delete(path); offset = 0; }
        progress?.Report(offset);
        if (offset != info.Size)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,info.Download);
            if (offset > 0 && offset < info.Size) request.Headers.Range = new RangeHeaderValue(offset,null);
            using var response = await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme != "https") throw new InvalidDataException();
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                if (response.Content.Headers.ContentRange?.From != offset || response.Content.Headers.ContentRange.Length != info.Size) throw new InvalidDataException();
            }
            else offset = 0;
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using var output = new FileStream(path,offset == 0 ? FileMode.Create : FileMode.Append,FileAccess.Write,FileShare.None,65536,true);
            byte[] buffer = new byte[65536];
            int n;
            while ((n = await input.ReadAsync(buffer,token)) > 0)
            {
                if (output.Length + n > info.Size) throw new InvalidDataException();
                await output.WriteAsync(buffer.AsMemory(0,n),token);
                progress?.Report(output.Length);
            }
            if (output.Length < info.Size) throw new IOException("下载中断，可继续下载。");
        }
        try { VerifyZip(info,path); }
        catch (InvalidDataException) { File.Delete(path); throw; }
        return path;
    }
    public static string Stage(ReleaseInfo info, string file, string root)
    {
        using var locked = File.OpenRead(file);
        VerifyZip(info,file);
        using var zip = new ZipArchive(locked,ZipArchiveMode.Read);
        var prefix = "GamePilot-" + info.Version + "/";
        if (zip.Entries.Count > 5000 || zip.Entries.Sum(e => e.Length) > 536870912 ||
            zip.Entries.Any(e => !e.FullName.Replace('\\','/').StartsWith(prefix,StringComparison.Ordinal) ||
                e.FullName.Contains(':') || e.FullName.Replace('\\','/').Split('/').Contains("..")))
            throw new InvalidDataException("安装包目录无效。");
        string dest = Path.Combine(root,Guid.NewGuid().ToString("N"));
        zip.ExtractToDirectory(dest);
        var exe = Path.Combine(dest,"GamePilot-" + info.Version,"GamePilot.exe");
        if (!File.Exists(exe) || System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion?.Split('+')[0] != info.Version)
            throw new InvalidDataException("安装包版本不匹配。");
        return exe;
    }
}
