using FlowDesk.Core;

namespace FlowDesk.App;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // A "data" folder next to the program makes the installation portable.
        var portable = Path.Combine(AppContext.BaseDirectory, "data");
        var data = Environment.GetEnvironmentVariable("FLOWDESK_DATA") is { Length: > 0 } chosen ? Path.GetFullPath(chosen)
            : Directory.Exists(portable) ? portable
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowDesk");
        Directory.CreateDirectory(data);

        // One instance per data folder: two would run every schedule twice.
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToLowerInvariant())))[..16];
        using var mutex = new Mutex(true, $"Local\\FlowDesk-{id}", out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\FlowDesk-show-{id}");
        if (!first) { show.Set(); return 0; }

        ApplicationConfiguration.Initialize();
        Store store;
        try { store = new Store(Path.Combine(data, "flowdesk.db")); }
        catch (Exception ex)
        {
            MessageBox.Show($"FlowDesk could not open its data file.\nFlowDesk veri dosyasını açamadı.\n\n{data}\n{ex.Message}", "FlowDesk", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        using (store)
        using (var form = new MainForm(store, data))
        {
            var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => { try { form.BeginInvoke(form.ShowWindow); } catch (InvalidOperationException) { } }, null, -1, false);
            Application.Run(form);
            wait.Unregister(null);
        }
        return 0;
    }
}
