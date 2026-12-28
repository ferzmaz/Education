using Android.App;
using Android.Content;
using Android.Gms.Auth.Api.Identity;
using Android.Gms.Common.Apis;
using Android.Gms.Extensions;
using AndroidX.Activity.Result;
using AndroidX.Activity.Result.Contract;
using Education.Core;

namespace Education.Mobile;

// Signing in through the phone's own Google services. They know this program by its name and signature,
// ask the learner once and keep the permission themselves: nothing secret is stored here.
public static class GoogleAccount
{
    private static readonly HttpClient web = new() { Timeout = TimeSpan.FromMinutes(2) }; private static string pass = "";
    private static TaskCompletionSource<Intent?>? asking; private static ActivityResultLauncher? launcher;
    public static readonly GoogleStore Drive = new(web, Token);

    // Android allows this only while the screen is being created.
    public static void Prepare(AndroidX.Activity.ComponentActivity activity) => launcher = activity.RegisterForActivityResult(new ActivityResultContracts.StartIntentSenderForResult(), new Answer());
    private sealed class Answer : Java.Lang.Object, IActivityResultCallback
    {
        public void OnActivityResult(Java.Lang.Object? result) { var got = (ActivityResult?)result; asking?.TrySetResult(got?.ResultCode == (int)Result.Ok ? got.Data : null); }
    }
    private static AuthorizationRequest Request() => AuthorizationRequest.InvokeBuilder().SetRequestedScopes([new Scope(GoogleSignIn.Scope)]).Build();
    private static async Task<AuthorizationResult> Ask(IAuthorizationClient client)
    {
        try { return await client.Authorize(Request()).AsAsync<AuthorizationResult>(); }
        catch (Exception ex) when (Find(ex) is { } api) { throw Kind(api); }
    }
    private static ApiException? Find(Exception? ex) { for (; ex != null; ex = ex.InnerException) if (ex is ApiException api) return api; return null; }
    private static CloudException Kind(ApiException ex) => new(ex.StatusCode switch { CommonStatusCodes.NetworkError or CommonStatusCodes.Timeout => "Network", CommonStatusCodes.Canceled => "Cancelled", CommonStatusCodes.SignInRequired or CommonStatusCodes.InvalidAccount or CommonStatusCodes.ResolutionRequired => "SignIn", _ => "Refused" }, ex);

    public static async Task<string?> SignIn()
    {
        var activity = Platform.CurrentActivity ?? throw new RuleException("InvalidState"); var client = Identity.GetAuthorizationClient(activity); var result = await Ask(client);
        if (result.HasResolution)
        {
            asking?.TrySetResult(null); asking = new(); launcher!.Launch(new IntentSenderRequest.Builder(result.PendingIntent!.IntentSender).Build()); if (await asking.Task is not { } data) return null;
            try { result = client.GetAuthorizationResultFromIntent(data); } catch (Exception ex) when (Find(ex) is { } api) { throw Kind(api); }
        }
        if (result.AccessToken is not { Length: > 0 } token || !result.GrantedScopes.Contains(GoogleSignIn.Scope)) throw new CloudException("NoFolder"); pass = token;
        try { return await Drive.Address(default); } catch (CloudException ex) { Program.Log(ex); return ""; } // Only shown on the page.
    }
    // Works in the background too. If Google wants to ask something, the page offers to sign in again.
    private static Task<string> Token(bool fresh, CancellationToken stop) => MainThread.InvokeOnMainThreadAsync(async () =>
    {
        var client = Identity.GetAuthorizationClient(Android.App.Application.Context); if (fresh && pass.Length > 0) { try { await client.ClearToken(ClearTokenRequest.InvokeBuilder().SetToken(pass).Build()).AsAsync(); } catch (Exception ex) when (Find(ex) != null) { } pass = ""; }
        var result = await Ask(client).WaitAsync(stop); if (result.HasResolution || result.AccessToken is not { Length: > 0 } token) throw new CloudException("SignIn"); return pass = token;
    });
    // The next sign-in asks for the account again.
    public static async Task SignOut() { pass = ""; try { await Identity.GetSignInClient(Android.App.Application.Context).SignOut().AsAsync(); } catch (Exception ex) { Program.Log(ex); } }
}
