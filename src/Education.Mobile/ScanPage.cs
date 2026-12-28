using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace Education.Mobile;

public sealed class ScanPage : ContentPage
{
    private readonly TaskCompletionSource<string?> result = new(); private readonly CameraBarcodeReaderView camera;
    public Task<string?> Result => result.Task;
    public ScanPage(string hint)
    {
        BackgroundColor = Colors.Black; camera = new CameraBarcodeReaderView { Options = new BarcodeReaderOptions { Formats = BarcodeFormat.QrCode, AutoRotate = true, Multiple = false, TryHarder = true }, IsDetecting = true };
        camera.BarcodesDetected += (_, e) => { if (e.Results?.FirstOrDefault()?.Value is { } text && text.StartsWith("education://", StringComparison.Ordinal)) MainThread.BeginInvokeOnMainThread(() => Close(text)); };
        var close = new Button { Text = "✕", FontSize = 22, TextColor = Colors.White, BackgroundColor = Color.FromArgb("#99000000"), WidthRequest = 54, HeightRequest = 54, CornerRadius = 27, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start, Margin = 16 }; close.Clicked += (_, _) => Close(null);
        var text = new Border { Background = Color.FromArgb("#B0000000"), StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 }, Padding = new Thickness(18, 12), Margin = 26, VerticalOptions = LayoutOptions.End, HorizontalOptions = LayoutOptions.Center, Content = new Label { Text = hint, TextColor = Colors.White, FontSize = 16, HorizontalTextAlignment = TextAlignment.Center } };
        var frame = new Border { WidthRequest = 250, HeightRequest = 250, Stroke = Color.FromArgb("#F5873A"), StrokeThickness = 4, BackgroundColor = Colors.Transparent, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 24 }, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
        Content = new Grid { Children = { camera, frame, text, close } };
    }
    private async void Close(string? text) { if (!result.TrySetResult(text)) return; camera.IsDetecting = false; if (Navigation.ModalStack.Contains(this)) await Navigation.PopModalAsync(); }
    protected override void OnDisappearing() { base.OnDisappearing(); camera.IsDetecting = false; result.TrySetResult(null); }
}
