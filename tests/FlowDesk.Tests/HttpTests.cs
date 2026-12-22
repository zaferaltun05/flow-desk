using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FlowDesk.Core;

namespace FlowDesk.Tests;

/// <summary>A real HTTP server on the loopback address.</summary>
internal sealed class WebServer : IDisposable
{
    private readonly HttpListener _listener = new();
    public string Url { get; }
    public readonly ConcurrentQueue<(string Method, string Path, WebHeaderCollection Headers, string Body)> Seen = new();

    public WebServer(Action<HttpListenerContext> answer)
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); Url = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/"; }
        _listener.Prefixes.Add(Url);
        _listener.Start();
        _ = Task.Run(async () =>
        {
            while (_listener.IsListening)
            {
                HttpListenerContext c;
                try { c = await _listener.GetContextAsync(); } catch (Exception) { return; }
                using var reader = new StreamReader(c.Request.InputStream);
                Seen.Enqueue((c.Request.HttpMethod, c.Request.RawUrl!, new WebHeaderCollection { c.Request.Headers }, reader.ReadToEnd()));
                try { answer(c); c.Response.Close(); } catch (Exception) { }
            }
        });
    }
    public static void Text(HttpListenerContext c, int status, string text)
    {
        c.Response.StatusCode = status;
        c.Response.OutputStream.Write(Encoding.UTF8.GetBytes(text));
    }
    public void Dispose() => _listener.Close();
}

public class HttpTests
{
    private static async Task<string> Fails(Flow f) => (await Assert.ThrowsAsync<RunFailedException>(() => Run.Go(f))).Error.Key;
    private static Flow One(string type, params (string, string)[] props) => new Flow().Add("n", type, props).Chain("start", "n");

    [Fact]
    public async Task Request_sends_method_headers_and_body_and_json_is_read()
    {
        using var web = new WebServer(c => WebServer.Text(c, 201, """{"items":[{"ad":"Çay"},{"ad":"Şeker"}],"n":2}"""));
        var flow = new Flow().Var("key", "s3cret").Var("name", "a \"b\"")
            .Add("r", "http.request", ("method", "POST"), ("url", web.Url + "x?q={{name|url}}"), ("headers", "X-Key: {{key}}\nContent-Type: application/json"), ("body", """{"n":"{{name|json}}"}"""))
            .Add("j", "json.read", ("path", "items[1].ad"), ("into", "ad"))
            .Add("all", "json.read", ("path", "items"), ("into", "list"))
            .Add("s", "var.set", ("name", "done"), ("value", "{{ad}} {{response_status}}")).Add("w", "wait", ("seconds", "0"))
            .Chain("start", "r", "j", "all", "s", "w");
        var rec = await Run.Go(flow);
        Assert.Equal("Şeker 201", rec.Last["done"]);
        Assert.Equal(2, rec.Last["list"].Split('\n').Length);
        var seen = Assert.Single(web.Seen);
        Assert.Equal(("POST", "/x?q=a%20%22b%22", "s3cret", "application/json"), (seen.Method, seen.Path, seen.Headers["X-Key"], seen.Headers["Content-Type"]));
        Assert.Equal("a \"b\"", JsonPath.Read(seen.Body, "n"));
        // Secrets in headers and bodies must not reach the history.
        Assert.DoesNotContain(rec.Steps, s => s.NodeId == "r" && Json.Write(s.Summary).Contains("s3cret"));
        Assert.DoesNotContain("headers", rec.Steps[0].Summary.Args.Keys);
    }

    [Fact]
    public async Task Error_status_is_retried_then_goes_to_the_error_branch()
    {
        var n = 0;
        using var web = new WebServer(c => WebServer.Text(c, ++n < 3 ? 503 : 200, "ok"));
        var flow = One("http.request", ("url", web.Url));
        (flow["n"].Retries, flow["n"].RetryDelaySeconds) = (2, 0);
        Assert.Equal(["retry", "retry", "ok"], (await Run.Go(flow)).Steps.Select(s => s.Status));

        using var broken = new WebServer(c => WebServer.Text(c, 404, "nope"));
        var branch = One("http.request", ("url", broken.Url)).Add("e", "notify", ("text", "x")).Link("n", "error", "e");
        Assert.Equal("n e", (await Run.Go(branch)).Order);
        Assert.Equal("error.httpStatus", await Fails(One("http.request", ("url", broken.Url))));
    }

    [Fact]
    public async Task Redirect_to_another_host_does_not_get_the_users_headers()
    {
        using var other = new WebServer(c => WebServer.Text(c, 200, "there"));
        using var web = new WebServer(c => { if (c.Request.RawUrl == "/same") WebServer.Text(c, 200, "here"); else { c.Response.StatusCode = 302; c.Response.RedirectLocation = c.Request.RawUrl == "/a" ? "/same" : other.Url; } });
        await Run.Go(One("http.request", ("url", web.Url + "a"), ("headers", "X-Key: s3cret")));
        Assert.Equal("s3cret", web.Seen.Last().Headers["X-Key"]);
        await Run.Go(One("http.request", ("url", web.Url + "b"), ("headers", "X-Key: s3cret\nAuthorization: Bearer s3cret")));
        var seen = Assert.Single(other.Seen);
        Assert.Null(seen.Headers["X-Key"]);
        Assert.Null(seen.Headers["Authorization"]);
    }

    [Fact]
    public async Task Endless_redirect_stops()
    {
        using var web = new WebServer(c => { c.Response.StatusCode = 302; c.Response.RedirectLocation = "/again"; });
        Assert.Equal("error.httpRedirect", await Fails(One("http.request", ("url", web.Url))));
        Assert.True(web.Seen.Count <= 7);
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://example.com/")]
    [InlineData("example.com")]
    [InlineData("https://user:pass@example.com/")]
    public async Task Only_plain_web_addresses_are_accepted(string url) => Assert.Equal("error.urlInvalid", await Fails(One("http.request", ("url", url))));

    [Fact]
    public async Task A_value_cannot_add_a_header()
    {
        var flow = new Flow().Var("v", "a\r\nX-Evil: 1").Add("n", "http.request", ("url", "http://localhost:9/"), ("headers", "X-A: {{v}}")).Chain("start", "n");
        Assert.Equal("error.headerInvalid", await Fails(flow));
    }

    [Fact]
    public async Task Too_large_answer_is_refused_and_slow_answer_times_out()
    {
        using var big = new WebServer(c => { var b = new byte[1 << 20]; for (var i = 0; i < 12; i++) c.Response.OutputStream.Write(b); });
        Assert.Equal("error.httpTooLarge", await Fails(One("http.request", ("url", big.Url))));
        using var slow = new WebServer(c => Thread.Sleep(4000));
        var flow = One("http.request", ("url", slow.Url));
        flow["n"].TimeoutSeconds = 1;
        Assert.Equal("error.timeout", await Fails(flow));
    }

    [Fact]
    public async Task Download_is_complete_or_leaves_nothing()
    {
        using var t = new TempFolder();
        var data = new byte[3_000_000];
        new Random(1).NextBytes(data);
        using var web = new WebServer(c =>
        {
            if (c.Request.RawUrl == "/ok") c.Response.OutputStream.Write(data);
            else { c.Response.ContentLength64 = data.Length; c.Response.OutputStream.Write(data, 0, 1000); c.Response.Abort(); }
        });
        await Run.Go(One("http.download", ("url", web.Url + "ok"), ("path", t.At(@"in\a.bin"))));
        Assert.Equal(data, File.ReadAllBytes(t.At(@"in\a.bin")));
        Assert.Equal("error.targetExists", await Fails(One("http.download", ("url", web.Url + "ok"), ("path", t.At(@"in\a.bin")))));
        await Fails(One("http.download", ("url", web.Url + "cut"), ("path", t.At(@"in\b.bin"))));
        Assert.Equal(["in", @"in\a.bin"], t.All);
    }

    [Fact]
    public async Task Dry_run_sends_nothing()
    {
        using var t = new TempFolder();
        using var web = new WebServer(c => WebServer.Text(c, 200, "{}"));
        var flow = new Flow().Add("r", "http.request", ("method", "DELETE"), ("url", web.Url)).Add("j", "json.read", ("path", "a")).Add("d", "http.download", ("url", web.Url), ("path", t.At("x"))).Chain("start", "r", "j", "d");
        var rec = await Run.Go(flow, RunMode.Dry);
        Assert.Equal(["preview", "ok", "preview"], rec.Steps.Select(s => s.Status));
        Assert.Empty(web.Seen);
        Assert.Empty(t.All);
    }

    [Theory]
    [InlineData("{\"a\":[1]}", "a[1]", "error.jsonPath")]
    [InlineData("{\"a\":1}", "a.b", "error.jsonPath")]
    [InlineData("<html>", "a", "error.jsonInvalid")]
    public void Json_errors_are_clear(string json, string path, string key) => Assert.Equal(key, Assert.Throws<FlowException>(() => JsonPath.Read(json, path)).Info.Key);
}
