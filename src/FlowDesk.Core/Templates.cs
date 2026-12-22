namespace FlowDesk.Core;

/// <summary>Starter workflows. Texts come from the interface language; every template is validated by a test.</summary>
public static class Templates
{
    public static readonly string[] Names = ["sortDownloads", "archiveCsv", "dailyFolder", "renameByDate", "workspace", "siteCheck"];

    public static Workflow Create(string name, bool turkish)
    {
        string T(string tr, string en) => turkish ? tr : en;
        var b = new Builder();
        switch (name)
        {
            case "sortDownloads":
                b.Flow.Name = T("İndirilenleri düzenle", "Sort downloads");
                b.Add("file.list", ("folder", "{{downloads}}"), ("pattern", "*.pdf;*.docx;*.xlsx;*.jpg;*.png;*.zip"), ("into", "files"));
                b.Add("logic.foreach", ("items", "{{files}}"), ("item", "file"));
                b.In("body").Add("file.move", ("from", "{{file}}"), ("to", @"{{downloads}}\{{file|ext}}"), ("ifExists", "rename"));
                b.Back("out").Add("notify", ("text", T("{{files_count}} dosya düzenlendi", "{{files_count}} files sorted")));
                break;
            case "archiveCsv":
                b.Flow.Name = T("Yeni CSV dosyalarını arşivle", "Archive new CSV files");
                b.Flow.Variables = [new("triggerFile", "")];
                b.Flow.Trigger = new() { Kind = "file", Folder = Template.Fill("{{downloads}}", new Dictionary<string, string>()), Pattern = "*.csv" };
                b.Add("logic.if", ("left", "{{triggerFile}}"), ("op", "isNotEmpty"));
                b.In("true").Add("file.copy", ("from", "{{triggerFile}}"), ("to", T(@"{{documents}}\CSV arşivi\{{today}}", @"{{documents}}\CSV archive\{{today}}")), ("ifExists", "rename"));
                break;
            case "dailyFolder":
                b.Flow.Name = T("Günlük çalışma klasörü", "Daily work folder");
                b.Flow.Trigger = new() { Kind = "daily", Time = "09:00" };
                b.Add("folder.create", ("path", T(@"{{documents}}\Günlük\{{today}}", @"{{documents}}\Daily\{{today}}")));
                b.Add("logic.if", ("left", T(@"{{lastPath}}\notlar.txt", @"{{lastPath}}\notes.txt")), ("op", "fileMissing"));
                b.In("true").Add("file.write", ("path", T(@"{{lastPath}}\notlar.txt", @"{{lastPath}}\notes.txt")), ("text", T("{{today}} notları", "Notes for {{today}}")), ("mode", "create"));
                break;
            case "renameByDate":
                b.Flow.Name = T("Dosya adlarına tarih ekle", "Add the date to file names");
                b.Add("file.list", ("folder", T(@"{{documents}}\Taramalar", @"{{documents}}\Scans")), ("pattern", "*.pdf"), ("into", "files"));
                b.Add("logic.foreach", ("items", "{{files}}"), ("item", "file"));
                b.In("body").Add("logic.if", ("left", "{{file|name}}"), ("op", "startsWith"), ("right", "{{today}}"));
                b.In("false").Add("file.rename", ("path", "{{file}}"), ("name", "{{today}} {{file|name}}"));
                break;
            case "workspace":
                b.Flow.Name = T("Çalışma ortamını aç", "Open my workspace");
                b.Add("app.start", ("program", "notepad.exe"));
                b.Add("app.start", ("program", "{{documents}}"));
                b.Add("notify", ("text", T("Çalışma ortamı hazır", "Workspace is ready")));
                break;
            case "siteCheck":
                b.Flow.Name = T("Site erişimini kontrol et", "Check that a site answers");
                b.Flow.Trigger = new() { Kind = "interval", Minutes = 15 };
                b.Flow.Variables = [new("site", "https://example.com")];
                b.Add("http.request", ("method", "GET"), ("url", "{{site}}"));
                b.Retry(2, 5).In("error").Add("notify", ("text", T("{{site}} yanıt vermiyor", "{{site}} does not answer")));
                b.Add("file.write", ("path", T(@"{{documents}}\site-kesintileri.txt", @"{{documents}}\site-outages.txt")), ("text", "{{today}} {{time}} {{site}}"), ("mode", "append"));
                break;
            default: throw new FlowException("error.templateMissing");
        }
        return b.Flow;
    }

    private sealed class Builder
    {
        public readonly Workflow Flow = new();
        private Node _last;
        private Node? _loop;
        private string _port = "out";
        private double _x = 60, _y = 160;

        public Builder() => Flow.Nodes.Add(_last = new Node { Type = "start", X = _x, Y = _y });

        public Builder Add(string type, params (string Key, string Value)[] props)
        {
            _x += 250;
            var node = new Node { Type = type, X = _x, Y = _y, Props = NodeCatalog.Find(type)!.Fields.ToDictionary(f => f.Key, f => f.Default) };
            foreach (var (k, v) in props) node.Props[k] = v;
            Flow.Nodes.Add(node);
            Flow.Edges.Add(new(_last.Id, _port, node.Id));
            (_last, _port) = (node, "out");
            return this;
        }
        public Builder Retry(int count, double delay) { (_last.Retries, _last.RetryDelaySeconds) = (count, delay); return this; }
        public Builder In(string port) { if (port == "body") _loop = _last; _port = port; _y += port is "body" ? 130 : 0; return this; }
        public Builder Back(string port) { _last = _loop!; _port = port; _x = _last.X; _y = _last.Y; return this; }
    }
}
