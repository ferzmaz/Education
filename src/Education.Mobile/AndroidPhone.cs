using Android.Content;
using Android.OS;
using Android.Views;
using Education.Core;
using Education.Mobile.UI;

namespace Education.Mobile;

public sealed class AndroidPhone(Engine engine) : IPhone
{
    private static Context Context => Android.App.Application.Context; private string background = "#141414"; private bool dark = true; private readonly Reminders reminders = new(engine);
    public string Version => AppInfo.VersionString;
#if EMULATOR
    private const string Releases = "http://10.0.2.2:5199"; // The automatic check offers a signed update from the computer.
#else
    private const string? Releases = null;
#endif
    public Updater Updates { get; } = new(new HttpClient(new SocketsHttpHandler()) { Timeout = Timeout.InfiniteTimeSpan }, Path.Combine(FileSystem.CacheDirectory, "updates"), i => i.Android, AppVersion.Current, Releases);
    private long looked; private readonly UpdateNotice notice = new(engine);
    public Task LookForUpdate(bool now = false) => Look(now, false);
    public Task LookBehind() => Look(true, true); // While the program is closed.
    private async Task Look(bool now, bool behind)
    {
        if (now || looked == 0 || System.Environment.TickCount64 - looked >= Updates.Pause.TotalMilliseconds) await Ask();
        try { Announce(behind); } catch (Exception ex) { Log(ex); }
    }
    private void Announce(bool behind)
    {
        if (Updates.Available is not { } info) { if (Updates.State == UpdateState.Current) notice.Clear(); return; }
        behind |= !Root.Active; // The program may have been left while GitHub was asked.
        if (!notice.News.Fresh(info) || behind && DateTime.Now.Hour is < 9 or >= 22) return; // Nobody is woken for this.
        if (notice.Allowed) { notice.Show(info); notice.News.Told(info); }
        // Without the permission the question itself is the message, but never in the middle of an answer.
        else if (!behind && Program.Ui.Now.Screen != "study" && Program.Ui.Sheets.Count == 0) { notice.News.Told(info); Program.Open(ui => ui.Update()); }
    }
    public void ClearNews() => notice.Clear();
    // Since Android 13 messages need a permission. New learners are asked once, at the first start.
    public async Task AskOnce()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu || notice.News.Asked || notice.Allowed) return; notice.News.MarkAsked();
        try { await Permissions.RequestAsync<Permissions.PostNotifications>(); } catch (Exception ex) { Log(ex); }
    }
    private async Task Ask()
    {
        looked = System.Environment.TickCount64;
        try { await Updates.Check(); if (Updates.State == UpdateState.Current) Updates.Clean(); } catch (Exception ex) { Log(ex); }
    }
    public bool CanInstall => Context.PackageManager!.CanRequestPackageInstalls();
    public void AllowInstall() => Start(new Intent(Android.Provider.Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + Context.PackageName)));
    // Android shows its own question and accepts only a package with the same signature.
    public void Install(string file)
    {
        var address = AndroidX.Core.Content.FileProvider.GetUriForFile(Context, Context.PackageName + ".fileProvider", new Java.IO.File(file));
        Start(new Intent(Intent.ActionView).SetDataAndType(address, "application/vnd.android.package-archive").AddFlags(ActivityFlags.GrantReadUriPermission));
    }
    public void OpenPage(string address) => Start(new Intent(Intent.ActionView, Android.Net.Uri.Parse(address)));
    public void Log(Exception ex) => Program.Log(ex);
    public void Leave() => Platform.CurrentActivity?.MoveTaskToBack(true);
    public async Task<string?> Scan(string hint)
    {
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted) throw new RuleException("CameraDenied");
        var page = new ScanPage(hint); await Microsoft.Maui.Controls.Application.Current!.Windows[0].Page!.Navigation.PushModalAsync(page); return await page.Result;
    }
    public Task<string?> SignIn() => GoogleAccount.SignIn();
    public Task SignOut() => GoogleAccount.SignOut();
    public Task ShareFile(string path, string title) => Share.Default.RequestAsync(new ShareFileRequest(title, new ShareFile(path, "application/octet-stream")));
    public async Task<string?> PickBackup()
    {
        var file = await FilePicker.Default.PickAsync(); if (file == null) return null; string copy = Path.Combine(FileSystem.CacheDirectory, "picked.education-backup"); await using var from = await file.OpenReadAsync(); await using var to = File.Create(copy); await from.CopyToAsync(to); return copy;
    }
    public Task Copy(string text) => Clipboard.Default.SetTextAsync(text);

    (bool Allowed, bool Battery) IPhone.Reminders() => (reminders.Available, ((PowerManager)Context.GetSystemService(Context.PowerService)!).IsIgnoringBatteryOptimizations(Context.PackageName));
    public async Task<bool> AskReminders() { if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu) await Permissions.RequestAsync<Permissions.PostNotifications>(); return reminders.Available; }
    public void OpenReminderSettings() => Start(new Intent(Android.Provider.Settings.ActionAppNotificationSettings).PutExtra(Android.Provider.Settings.ExtraAppPackage, Context.PackageName));
    public void OpenBatterySettings() { try { Start(new Intent(Android.Provider.Settings.ActionRequestIgnoreBatteryOptimizations, Android.Net.Uri.Parse("package:" + Context.PackageName))); } catch (ActivityNotFoundException) { Start(new Intent(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings)); } }
    private static void Start(Intent intent) => (Platform.CurrentActivity ?? throw new RuleException("InvalidState")).StartActivity(intent);
    public void TestReminder(string title, string text) => reminders.Test(title, text);
    public void DueChanged() { reminders.Update(); SyncJob.Schedule(); }

    public void ShowBars(string color, bool isDark) { background = color; dark = isDark; Paint(); }
    public void Paint()
    {
        MainPage.Current?.Paint(background); if (Platform.CurrentActivity?.Window is not { } window) return; window.DecorView.SetBackgroundColor(Android.Graphics.Color.ParseColor(background));
        if (AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView) is { } bars) { bars.AppearanceLightStatusBars = !dark; bars.AppearanceLightNavigationBars = !dark; }
    }
}
