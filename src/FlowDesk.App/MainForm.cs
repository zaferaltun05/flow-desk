using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using FlowDesk.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace FlowDesk.App;

/// <summary>The window: hosts the page, forwards messages to <see cref="Studio"/> and owns the tray icon.</summary>
internal sealed class MainForm : Form, IHost
{
    private const string AppHost = "app.flowdesk.invalid";
    private const int StopHotkey = 1;

    private readonly string _data;
    private readonly Studio _studio;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly NotifyIcon _tray = new() { Text = "FlowDesk" };
    private bool _exiting, _hinted;

    public MainForm(Store store, string data)
    {
        _data = data;
        Text = "FlowDesk";
        using (var ico = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!) Icon = new Icon(ico);
        MinimumSize = LogicalToDeviceUnits(new Size(1000, 640));
        Size = LogicalToDeviceUnits(new Size(1320, 840));
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_web);
        _studio = new Studio(store, this);
        SettingsChanged();
        _tray.Icon = Icon;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        _tray.Visible = true;
    }

    // ---- window ----------------------------------------------------------------------------------

    private bool Turkish => _studio.Setting("language") switch { "tr" => true, "en" => false, _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" };
    private string T(string tr, string en) => Turkish ? tr : en;

    public void SettingsChanged() => OnUi(() =>
    {
        var dark = _studio.Setting("theme") switch
        {
            "dark" => true, "light" => false,
            _ => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0,
        };
        BackColor = _web.DefaultBackgroundColor = ColorTranslator.FromHtml(dark ? "#14161F" : "#F4F1EA");
        var value = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref value, sizeof(int));
        var menu = new ContextMenuStrip();
        menu.Items.Add(T("FlowDesk'i aç", "Open FlowDesk"), null, (_, _) => ShowWindow());
        menu.Items.Add(T("Çalışan akışları durdur", "Stop running workflows"), null, (_, _) => _studio.StopAll());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(T("Çıkış", "Exit"), null, (_, _) => Exit());
        _tray.ContextMenuStrip?.Dispose();
        _tray.ContextMenuStrip = menu;
        return true;
    });

    public void ShowWindow()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void Exit()
    {
        if (_studio.AnyRunning)
        {
            ShowWindow();
            if (MessageBox.Show(this, T("Çalışan bir akış var. Durdurup çıkılsın mı?", "A workflow is running. Stop it and exit?"), "FlowDesk", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        }
        _exiting = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (_studio.Setting("closeToTray") == "true")
            {
                Hide();
                if (!_hinted) Notify("FlowDesk", T("Zamanlanmış akışlar için arka planda çalışıyor. Çıkmak için simgeye sağ tıklayın.", "Still running for scheduled workflows. Right-click the icon to exit."));
                _hinted = true;
            }
            else BeginInvoke(Exit);
            return;
        }
        _tray.Visible = false;
        _studio.Dispose();
        base.OnFormClosing(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Ctrl+Alt+F12 stops everything, also while a workflow is using the mouse and keyboard.
        RegisterHotKey(Handle, StopHotkey, 0x1 | 0x2 | 0x4000, 0x7B);
    }

    protected override void WndProc(ref System.Windows.Forms.Message m)
    {
        if (m.Msg == 0x312 && m.WParam == StopHotkey) _studio.StopAll();
        base.WndProc(ref m);
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_data, "webview"));
            await _web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, T("Microsoft Edge WebView2 gerekli. Microsoft'un sitesinden ücretsiz kurulabilir.", "Microsoft Edge WebView2 Runtime is required. It is free from the Microsoft website."), "FlowDesk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _exiting = true;
            Close();
            return;
        }
        var cw = _web.CoreWebView2;
        cw.Settings.AreDevToolsEnabled = false;
        cw.Settings.AreDefaultContextMenusEnabled = false;
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.IsZoomControlEnabled = false;
        cw.Settings.AreBrowserAcceleratorKeysEnabled = false;
        cw.Settings.IsGeneralAutofillEnabled = false;
        cw.Settings.IsPasswordAutosaveEnabled = false;
        cw.SetVirtualHostNameToFolderMapping(AppHost, Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);
        cw.NewWindowRequested += (_, a) => a.Handled = true;
        cw.NavigationStarting += (_, a) => a.Cancel = !a.Uri.StartsWith($"https://{AppHost}/", StringComparison.OrdinalIgnoreCase);
        cw.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
        cw.DownloadStarting += (_, a) => a.Cancel = true;
        cw.WebMessageReceived += (_, a) => { if (a.Source.StartsWith($"https://{AppHost}/", StringComparison.OrdinalIgnoreCase)) _ = AnswerAsync(a.WebMessageAsJson); };
        cw.Navigate($"https://{AppHost}/index.html");
    }

    // ---- bridge ----------------------------------------------------------------------------------

    private async Task AnswerAsync(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var id = doc.RootElement.GetProperty("id").GetInt32();
        try
        {
            var method = doc.RootElement.GetProperty("method").GetString()!;
            var args = doc.RootElement.GetProperty("params").Clone();
            var result = await Task.Run(() => _studio.CallAsync(method, args));
            Send(new { id, result });
        }
        catch (FlowException ex) { Send(new { id, error = ex.Info }); }
        catch (Exception ex) { Send(new { id, error = Core.Message.Of("error.system", ("detail", ex.Message)) }); }
    }

    private void Send(object message)
    {
        var json = Json.Write(message);
        OnUi(() => { if (!IsDisposed && _web.CoreWebView2 is { } cw) cw.PostWebMessageAsJson(json); return true; });
    }

    public void Post(string name, object data) => Send(new { @event = name, data });

    private Task<TResult> OnUi<TResult>(Func<TResult> f)
    {
        if (!InvokeRequired) return Task.FromResult(f());
        var done = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { BeginInvoke(() => { try { done.SetResult(f()); } catch (Exception ex) { done.SetException(ex); } }); }
        catch (InvalidOperationException) { done.SetCanceled(); } // the window is closing
        return done.Task;
    }

    // ---- IHost -----------------------------------------------------------------------------------

    public string Version { get; } = typeof(MainForm).Assembly.GetName().Version!.ToString(3);
    public string DataFolder => _data;

    public Task<string> GetClipboardAsync() => OnUi(() => Clipboard.ContainsText() ? Clipboard.GetText() : "");
    public Task SetClipboardAsync(string text) => OnUi(() => { if (text.Length == 0) Clipboard.Clear(); else Clipboard.SetText(text); return true; });
    public void Notify(string title, string text) => OnUi(() => { _tray.ShowBalloonTip(5000, title, text.Length == 0 ? " " : text.Length > 250 ? text[..250] : text, ToolTipIcon.None); return true; });

    public Task<string?> PickFileAsync(string? filter) => OnUi(() =>
    {
        using var d = new OpenFileDialog { CheckFileExists = true, DereferenceLinks = false, Filter = filter == "flow" ? "FlowDesk (*.flowdesk.json)|*.flowdesk.json;*.json" : T("Bütün dosyalar", "All files") + "|*.*" };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    });
    public Task<string?> PickFolderAsync() => OnUi(() =>
    {
        using var d = new FolderBrowserDialog();
        return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
    });
    public Task<string?> PickSaveAsync(string fileName) => OnUi(() =>
    {
        using var d = new SaveFileDialog { FileName = fileName, Filter = "FlowDesk (*.flowdesk.json)|*.flowdesk.json" };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    });
    public async Task<(int X, int Y)> PickPointAsync()
    {
        await Task.Delay(3000);
        return await OnUi(() => (Cursor.Position.X, Cursor.Position.Y));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tray.Dispose(); _studio.Dispose(); }
        base.Dispose(disposing);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
}
