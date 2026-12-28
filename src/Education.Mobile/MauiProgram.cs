using Microsoft.AspNetCore.Components.WebView.Maui;
using ZXing.Net.Maui.Controls;

namespace Education.Mobile;

public static class MauiProgram
{
    public static MauiApp Create()
    {
        Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => Program.Log(e.Exception); TaskScheduler.UnobservedTaskException += (_, e) => { Program.Log(e.Exception); e.SetObserved(); };
#if EMULATOR
        Android.Webkit.WebView.SetWebContentsDebuggingEnabled(true); // Lets the automatic check press buttons. Not in the phone package.
#endif
        var builder = MauiApp.CreateBuilder(); builder.UseMauiApp<App>().UseBarcodeReader(); builder.Services.AddMauiBlazorWebView(); builder.Services.AddSingleton(_ => Program.Ui); return builder.Build();
    }
}

public sealed class App : Application
{
    protected override Window CreateWindow(IActivationState? state)
    {
        try { _ = Program.Ui; return new Window(new MainPage()) { Title = "Education" }; }
        catch (Exception ex)
        {
            // The data could not be opened. Nothing is deleted or created anew.
            Program.Log(ex); return new Window(new ContentPage { BackgroundColor = Color.FromArgb("#141414"), Content = new ScrollView { Padding = 24, Content = new Label { TextColor = Colors.White, Text = "Не удалось открыть данные Education. Они не изменены.\n\nCould not open the Education data. It was not changed.\n\n" + ex.Message } } });
        }
    }
}

public sealed class MainPage : ContentPage
{
    public static MainPage? Current { get; private set; }
    public readonly BlazorWebView Web = new() { HostPage = "wwwroot/index.html" };
    public MainPage()
    {
        Current = this; SafeAreaEdges = SafeAreaEdges.All; Web.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Education.Mobile.UI.Root) }); Content = Web;
        Web.BlazorWebViewInitialized += (_, e) => { var s = e.WebView.Settings; s.TextZoom = 100; s.SetSupportZoom(false); e.WebView.OverScrollMode = Android.Views.OverScrollMode.Never; e.WebView.VerticalScrollBarEnabled = false; Program.Phone.Paint(); };
        Paint("#141414");
    }
    public void Paint(string color) { BackgroundColor = Web.BackgroundColor = Color.FromArgb(color); if (Web.Handler?.PlatformView is Android.Webkit.WebView view) view.SetBackgroundColor(Android.Graphics.Color.ParseColor(color)); }
}
