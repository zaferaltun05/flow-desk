using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace FlowDesk.Core;

public sealed record HttpReply(int Status, string Body);

/// <summary>HTTP steps. Only http and https, bounded size, and user headers never follow a redirect to another host.</summary>
public static class Http
{
    public const int MaxBody = 10_000_000;
    public const long MaxDownload = 4L << 30;
    private const int MaxRedirects = 5;
    public static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD"];

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, // followed by hand below, so that headers can be dropped
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(20),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    { Timeout = Timeout.InfiniteTimeSpan }; // the step's own time limit applies

    public static Uri Address(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0)
            throw new FlowException("error.urlInvalid", ("url", url));
        return uri;
    }

    /// <summary>Lines are split before values are filled in, so a value cannot add a header.</summary>
    public static List<(string Name, string Value)> Headers(string text, IReadOnlyDictionary<string, string> vars)
    {
        var list = new List<(string, string)>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var cut = line.IndexOf(':');
            var name = cut > 0 ? line[..cut].Trim() : "";
            var value = cut > 0 ? Template.Fill(line[(cut + 1)..].Trim(), vars) : "";
            if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || value.Any(char.IsControl)) throw new FlowException("error.headerInvalid", ("name", name.Length > 0 ? name : line));
            list.Add((name, value));
        }
        return list;
    }

    public static async Task<HttpReply> SendAsync(string method, string url, IReadOnlyList<(string Name, string Value)> headers, string body, CancellationToken stop)
    {
        using var response = await FollowAsync(method, Address(url), headers, body, stop);
        await using var stream = await response.Content.ReadAsStreamAsync(stop);
        using var memory = new MemoryStream();
        await CopyAsync(stream, memory, MaxBody, stop);
        var text = Encoding(response.Content.Headers.ContentType).GetString(memory.GetBuffer(), 0, (int)memory.Length).TrimStart('\uFEFF');
        var status = (int)response.StatusCode;
        return status < 400 ? new(status, text) : throw new FlowException("error.httpStatus", ("code", $"{status}"), ("detail", text.Length > 300 ? text[..300] + "…" : text));
    }

    /// <summary>Writes to a part file first; the final name appears only when the download is complete.</summary>
    public static async Task DownloadAsync(string url, string path, string mode, CancellationToken stop)
    {
        var uri = Address(url);
        FileOps.CheckWrite(path, mode);
        path = FileOps.Full(path);
        using var response = await FollowAsync("GET", uri, [], "", stop);
        if (!response.IsSuccessStatusCode) throw new FlowException("error.httpStatus", ("code", $"{(int)response.StatusCode}"), ("detail", ""));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + "." + Ids.New() + ".part";
        try
        {
            await using (var input = await response.Content.ReadAsStreamAsync(stop))
            await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 17, FileOptions.Asynchronous))
                await CopyAsync(input, output, MaxDownload, stop);
            File.Move(part, path, mode == "overwrite");
        }
        catch { File.Delete(part); throw; }
    }

    private static async Task<HttpResponseMessage> FollowAsync(string method, Uri uri, IReadOnlyList<(string Name, string Value)> headers, string body, CancellationToken stop)
    {
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), uri);
            if (body.Length > 0 && method is not ("GET" or "HEAD")) request.Content = new StringContent(body, System.Text.Encoding.UTF8, body.TrimStart() is ['{' or '[', ..] ? "application/json" : "text/plain");
            request.Headers.UserAgent.ParseAdd("FlowDesk");
            foreach (var (name, value) in headers)
            {
                if (request.Content is not null && name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase)) { request.Content.Headers.Remove(name); request.Content.Headers.TryAddWithoutValidation(name, value); }
                else { request.Headers.Remove(name); request.Headers.TryAddWithoutValidation(name, value); }
            }
            HttpResponseMessage response;
            try { response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop); }
            catch (HttpRequestException ex) { throw new FlowException("error.httpFailed", ("host", uri.Host), ("detail", ex.InnerException?.Message ?? ex.Message)); }

            var code = (int)response.StatusCode;
            if (code is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } location) return response;
            response.Dispose();
            var next = Address(new Uri(uri, location).AbsoluteUri);
            if (hop >= MaxRedirects || (uri.Scheme == "https" && next.Scheme == "http")) throw new FlowException("error.httpRedirect", ("url", next.AbsoluteUri));
            if (next.Authority != uri.Authority)
            {
                headers = [];
                // A body may hold secrets as well; it is only ever sent to the host the user named.
                if (code is 307 or 308 && body.Length > 0) throw new FlowException("error.httpRedirect", ("url", next.AbsoluteUri));
            }
            if (code == 303 || (code is 301 or 302 && method == "POST")) { method = method == "HEAD" ? "HEAD" : "GET"; body = ""; }
            uri = next;
        }
    }

    private static async Task CopyAsync(Stream from, Stream to, long max, CancellationToken stop)
    {
        var buffer = new byte[1 << 16];
        long total = 0;
        try
        {
            for (int n; (n = await from.ReadAsync(buffer, stop)) > 0;)
            {
                if ((total += n) > max) throw new FlowException("error.httpTooLarge", ("max", $"{max / 1_000_000}"));
                await to.WriteAsync(buffer.AsMemory(0, n), stop);
            }
        }
        catch (HttpIOException ex) { throw new FlowException("error.httpFailed", ("host", ""), ("detail", ex.Message)); }
    }

    private static Encoding Encoding(MediaTypeHeaderValue? type)
    {
        try { return type?.CharSet is { Length: > 0 } name ? System.Text.Encoding.GetEncoding(name.Trim('"')) : System.Text.Encoding.UTF8; }
        catch (ArgumentException) { return System.Text.Encoding.UTF8; }
    }
}

public static class JsonPath
{
    /// <summary>Reads a value such as items[0].name. A list becomes one line per item, so that "For each" can use it.</summary>
    public static string Read(string json, string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var at = doc.RootElement;
            foreach (var part in path.Trim().Replace("[", ".[").Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                if (part[0] == '[')
                {
                    if (!part.EndsWith(']') || !int.TryParse(part[1..^1], out var i) || at.ValueKind != JsonValueKind.Array || i < 0 || i >= at.GetArrayLength()) throw new FlowException("error.jsonPath", ("path", path));
                    at = at[i];
                }
                else if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(part, out at)) throw new FlowException("error.jsonPath", ("path", path));
            }
            return at.ValueKind == JsonValueKind.Array ? string.Join('\n', at.EnumerateArray().Select(Text)) : Text(at);
        }
        catch (JsonException) { throw new FlowException("error.jsonInvalid"); }
    }

    private static string Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString()!,
        JsonValueKind.Null => "",
        JsonValueKind.Object or JsonValueKind.Array => JsonSerializer.Serialize(e, new JsonSerializerOptions(Json.Options) { WriteIndented = false }),
        _ => e.GetRawText(),
    };
}
