using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Education.Core;

namespace Education.Desktop;

// The computer's side of the exchange through the Google account. Switched off until the learner signs in.
public partial class App
{
    private static readonly HttpClient web=new(){Timeout=TimeSpan.FromMinutes(2)};
    private GoogleSignIn? google;private GoogleStore? drive;private CancellationTokenSource? signing;
    private long cloudNext,cloudLast,cloudFresh,cloudChanges=-1;private bool cloudBusy;private CancellationTokenSource cloudStop=new();private Task cloudTurn=Task.CompletedTask;
    public CloudHost? Cloud {get;private set;}
    public bool CloudReady=>google!=null;
    public bool SigningIn=>signing!=null;
    private string PermissionFile=>Path.Combine(Database.DataDirectory,"google.key");
    private void PrepareCloud()
    {
        try{if(GoogleClient.Read(Path.Combine(AppContext.BaseDirectory,"google.json")) is { } client)google=new GoogleSignIn(web,client);}catch(Exception ex){Log(ex);}
        if(google!=null)NewCloud();
    }
    private void NewCloud()
    {
        // The permission is read once: a turn that has begun never continues with another account.
        string keep="";try{var record=Permission();keep=record.Keep;if(syncSettings.Permission!=record.Id){if(record.Account.Length==0||syncSettings.Account!=record.Account)syncSettings.DropCloud();syncSettings.Permission=record.Id;syncSettings.Account=record.Account;SaveSync();}}catch(CloudException){}
        drive=new GoogleStore(web,(fresh,stop)=>keep.Length==0?Task.FromException<string>(new CloudException("SignIn")):google!.Token(keep,stop,fresh));
        Cloud=new CloudHost(drive,syncSettings,SaveSync,(device,request)=>Dispatcher.InvokeAsync(()=>Exchange(device,request)).Task,device=>Dispatcher.InvokeAsync(()=>{window?.FlushDraft();return Engine.Mail(device);}).Task,device=>Engine.SyncOrder(device),()=>Engine.SyncTag,()=>Engine.Now,WayHome,()=>Engine.Generation){Log=Log};
        Cloud.Changed+=()=>Dispatcher.BeginInvoke(()=>window?.SyncChanged());cloudNext=0;
    }
    private async Task DropCloud(){cloudStop.Cancel();try{await cloudTurn;}catch(Exception ex){Log(ex);}cloudStop=new();}
    // Readable only for this Windows user.
    private sealed record GooglePermission(string Keep,string Account,Guid Id);
    private GooglePermission Permission()
    {
        try{if(File.Exists(PermissionFile))return DataJson.Read<GooglePermission>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(PermissionFile),null,DataProtectionScope.CurrentUser)));}
        catch(Exception ex) when(ex is CryptographicException or System.Text.Json.JsonException){Log(ex);}
        throw new CloudException("SignIn");
    }
    // A phone that signed in also learns the direct way, if the home network is switched on here.
    private SyncNear? WayHome(Guid id)
    {
        if(Sync is not {Running:true}||SyncAllowed!=true||SyncWire.Networks().Select(n=>n.Address.ToString()).FirstOrDefault() is not { } address)return null;bool made=false;string key;
        lock(syncSettings){var device=syncSettings.Devices.FirstOrDefault(d=>d.Id==id);if(device==null)return null;if(device.CloudKey.Length==0){device.CloudKey=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));made=true;}key=device.CloudKey;}
        if(made)SaveSync();return new(){Key=key,Address=address,Port=syncSettings.Port};
    }
    public async Task SignInCloud()
    {
        if(google==null||signing!=null)return;signing=new(TimeSpan.FromMinutes(5));window?.SyncChanged();
        try
        {
            string keep=await google.SignIn(url=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true})?.Dispose(),T("Готово. Вернитесь в Education.","Done. Return to Education."),signing.Token);
            string account="";try{account=await new GoogleStore(web,(fresh,stop)=>google.Token(keep,stop,fresh)).Address(signing.Token);}catch(CloudException ex){Log(ex);} // Only shown on the page.
            await DropCloud();signing.Token.ThrowIfCancellationRequested();
            // From here on nothing waits: either everything belongs to the new account or everything stays as it was.
            SafeFile.Write(PermissionFile,ProtectedData.Protect(Encoding.UTF8.GetBytes(DataJson.Write(new GooglePermission(keep,account,Guid.NewGuid()))),null,DataProtectionScope.CurrentUser));NewCloud();syncSettings.Cloud=true;syncSettings.Account=account;SaveSync();cloudNext=0;
        }
        catch(OperationCanceledException){return;} // Cancelled here, or five minutes without an answer.
        finally{signing.Dispose();signing=null;window?.SyncChanged();if(!Exiting)window?.Activate();}
        await CloudTurn();
    }
    public void CancelSignIn()=>signing?.Cancel();
    // The words stay here and on the phones; phones that came through the account are known again after the next sign-in.
    public async Task SignOutCloud()
    {
        CancelSignIn();syncSettings.Cloud=false;await DropCloud();syncSettings.Account="";syncSettings.DropCloud();
        SaveSync();File.Delete(PermissionFile);if(google!=null)NewCloud();
    }
    public void RemovePhone(Guid id)
    {
        syncSettings.Disconnect(id);
        Sync!.Remove(id);Engine.ForgetSync(id);Cloud?.Forget(id);cloudNext=0;
    }
    public Task CloudTurn(bool takeOver=false,bool hurry=true)=>!syncSettings.Cloud||Cloud==null||cloudBusy?Task.CompletedTask:cloudTurn=OneTurn(Cloud,takeOver,hurry);
    private async Task OneTurn(CloudHost cloud,bool takeOver,bool hurry)
    {
        cloudBusy=true;using var stop=CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token,cloudStop.Token);
        try{await cloud.Turn(takeOver,hurry,stop.Token);}
        finally
        {
            cloudBusy=false;cloudLast=Environment.TickCount64;cloudNext=cloudLast+(cloud.State switch{CloudState.Done=>cloud.Telling?0:30_000,CloudState.SignIn or CloudState.Other or CloudState.Full=>300_000,_=>60_000});
        }
    }
    // Looks into the account twice a minute. While the learner is answering here, it waits for a pause.
    private async void CloudTick()
    {
        long now=Environment.TickCount64;if(Engine.Changes!=cloudChanges){cloudChanges=Engine.Changes;cloudFresh=now;}
        if(Exiting||now<cloudNext||now-cloudFresh<15_000&&now-cloudLast<120_000&&cloudLast>0)return;
        try{await CloudTurn(hurry:false);}catch(Exception ex){Log(ex);}
    }
    // The phone may need the last answers while this computer is off.
    private async Task LeaveCloud(){if(syncSettings.Cloud&&Cloud is {State:CloudState.Done,Behind:true})try{await Task.WhenAny(CloudTurn(),Task.Delay(8000));}catch(Exception ex){Log(ex);}}
}
