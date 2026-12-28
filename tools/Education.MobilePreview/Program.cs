using Education.Core;
using Education.Mobile.UI;

// --data <folder>: a separate test folder. Refused for the live database, like every other diagnostic tool.
string folder = DataLocation.Resolve(AppContext.BaseDirectory, args.SkipWhile(a => a != "--data").Skip(1).FirstOrDefault() ?? "", true).DataDirectory;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], ApplicationName = "Education.MobilePreview", EnvironmentName = "Development" });
builder.WebHost.UseUrls("http://127.0.0.1:5188"); builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddRazorComponents().AddInteractiveServerComponents(o => o.DetailedErrors = true);
builder.Services.AddSingleton(new Database(folder)); builder.Services.AddSingleton(s => new Engine(s.GetRequiredService<Database>())); builder.Services.AddSingleton<IPhone, FakePhone>();
builder.Services.AddSingleton(s => new SyncAgent(s.GetRequiredService<Engine>(), new SyncLinkSettings(), () => { }, "Preview", f => Task.FromResult(f())));
builder.Services.AddScoped<Ui>();
var app = builder.Build(); app.MapStaticAssets(); app.UseAntiforgery(); app.MapRazorComponents<Education.MobilePreview.Page>().AddInteractiveServerRenderMode(); app.Run();

sealed class FakePhone : IPhone
{
    public string Version => "preview"; public Updater? Updates => null; public Task LookForUpdate(bool now = false) => Task.CompletedTask; public bool CanInstall => true; public void AllowInstall() { } public void Install(string file) { } public void OpenPage(string address) { } public Task<string?> Scan(string hint) => Task.FromResult<string?>(null); public Task<string?> SignIn() => Task.FromResult<string?>("preview@example.com"); public Task SignOut() => Task.CompletedTask; public Task ShareFile(string path, string title) => Task.CompletedTask; public Task<string?> PickBackup() => Task.FromResult<string?>(null); public Task Copy(string text) => Task.CompletedTask;
    public (bool Allowed, bool Battery) Reminders() => (true, false); public Task<bool> AskReminders() => Task.FromResult(true); public void OpenReminderSettings() { } public void OpenBatterySettings() { } public void TestReminder(string title, string text) { } public void DueChanged() { } public void ShowBars(string background, bool dark) { } public void Leave() { } public void Log(Exception ex) => Console.WriteLine(ex);
}
