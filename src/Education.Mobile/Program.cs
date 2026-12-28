using Education.Core;
using Education.Mobile.UI;

namespace Education.Mobile;

// One set of data for the screens, the reminders and the background exchange. Used on the main thread only.
public static class Program
{
    private static readonly object gate = new(); private static Ui? ui; private static AndroidPhone? phone; private static long seen;
    public static string Folder => Path.Combine(Android.App.Application.Context.FilesDir!.AbsolutePath, "data");
    public static AndroidPhone Phone { get { _ = Ui; return phone!; } }
    public static Ui Ui
    {
        get
        {
            lock (gate)
            {
                if (ui != null) return ui; Directory.CreateDirectory(Folder); bool first = !File.Exists(Path.Combine(Folder, "education.sqlite")); var data = new Database(Folder); var engine = new Engine(data); if (first) FirstStart.ChooseLanguage(engine, System.Globalization.CultureInfo.CurrentUICulture); string file = Path.Combine(Folder, "sync.json");
                SyncLinkSettings? link = null; try { link = SafeFile.ReadJson<SyncLinkSettings>(file, Log); } catch (InvalidDataException ex) { Log(ex); } // The words open anyway; the computer has to be connected again.
                bool made = link == null; link ??= new();
                void Save() => SafeFile.WriteJson(file, link);
                if (made) Save(); // The device number has to stay the same.
                var agent = new SyncAgent(engine, link, Save, $"{Android.OS.Build.Manufacturer} {Android.OS.Build.Model}".Trim(), MainThread.InvokeOnMainThreadAsync, GoogleAccount.Drive, AtHome);
                phone = new AndroidPhone(engine); ui = new Ui(data, engine, phone, agent); return ui;
            }
        }
    }
    // On mobile data the computer cannot be near.
    private static bool AtHome() { try { return Connectivity.Current.ConnectionProfiles.Any(p => p is ConnectionProfile.WiFi or ConnectionProfile.Ethernet); } catch (Exception) { return true; } }
    public static async void Open(Func<Ui, Task> action) { try { await action(Ui); } catch (Exception ex) { Log(ex); } }
    public static async void Foreground(bool on)
    {
        try
        {
            Root.Active = on; if (on) { Phone.DueChanged(); SyncJob.Schedule(); UpdateJob.Schedule(); Ui.Refresh(); _ = News(); if (Ui.Sync.Paired) await Ui.Sync.Run(); }
            else { if (Ui.Leaving != null) await Ui.Leaving(); if (Ui.Sync.Paired && (Ui.Sync.Pending || Ui.Sync.State == SyncState.Waiting)) await Ui.Sync.Run(now: true); }
        }
        catch (Exception ex) { Log(ex); }
    }
    private static async Task News() { try { await Phone.AskOnce(); await Phone.LookForUpdate(); } catch (Exception ex) { Log(ex); } }
    // Woken by an alarm or by the system: first asks the computer, a review may already be done there.
    public static async Task Background(TimeSpan limit)
    {
        try { if (Ui.Sync.Paired) { using var stop = new CancellationTokenSource(limit); await Ui.Sync.Run(stop: stop.Token).WaitAsync(limit + TimeSpan.FromSeconds(1)); } } catch (Exception ex) when (ex is OperationCanceledException or TimeoutException) { } catch (Exception ex) { Log(ex); }
        try { Phone.DueChanged(); } catch (Exception ex) { Log(ex); }
    }
    public static void Log(Exception ex)
    {
        Android.Util.Log.Error("Education", ex.ToString()); if (Environment.TickCount64 - seen < 50) return; seen = Environment.TickCount64;
        try { string file = Path.Combine(Folder, "errors.log"); if (File.Exists(file) && new FileInfo(file).Length > 512 * 1024) File.Move(file, file + ".previous", true); File.AppendAllText(file, DateTimeOffset.UtcNow + " " + ex + "\n"); } catch (IOException) { }
    }
}
