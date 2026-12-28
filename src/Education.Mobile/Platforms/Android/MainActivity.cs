using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Activity;

namespace Education.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask, WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.FontScale | ConfigChanges.Locale | ConfigChanges.LayoutDirection)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "education", DataHost = "pair")]
public sealed class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? saved) { base.OnCreate(saved); GoogleAccount.Prepare(this); OnBackPressedDispatcher.AddCallback(this, new Back(this)); if (saved == null) Open(Intent); }
    protected override void OnNewIntent(Intent? intent) { base.OnNewIntent(intent); Open(intent); }
    protected override void OnResume() { base.OnResume(); Program.Foreground(true); }
    protected override void OnPause() { Program.Foreground(false); base.OnPause(); }
    private static void Open(Intent? intent)
    {
        if (intent?.GetStringExtra("folder") is { } folder && Guid.TryParse(folder, out var id)) Program.Open(ui => ui.OpenFolder(id));
        else if (intent?.GetStringExtra("update") is { } version)
        {
            // The list of recent programs repeats an old press. That is no consent.
            Program.Phone.ClearNews(); if ((intent.Flags & ActivityFlags.LaunchedFromHistory) == 0) Program.Open(ui => ui.Update(version.Length == 0 ? null : version));
        }
        else if (intent is { Action: Intent.ActionView, DataString: { Length: > 0 } link }) Program.Open(ui => ui.OpenLink(link));
    }
    private sealed class Back(MainActivity activity) : OnBackPressedCallback(true)
    {
        public override async void HandleOnBackPressed()
        {
            try { if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page is { } page && page.Navigation.ModalStack.Count > 0) { await page.Navigation.PopModalAsync(); return; } if (!await Program.Ui.Back()) activity.MoveTaskToBack(true); }
            catch (Exception ex) { Program.Log(ex); }
        }
    }
}
