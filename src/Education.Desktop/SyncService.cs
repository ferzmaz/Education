using System.Diagnostics;
using System.Net.Sockets;
using System.Windows;
using Education.Core;

namespace Education.Desktop;

// The computer's side of the exchange with the phone. Switched off until the learner turns it on.
public partial class App
{
    private const string FirewallRule="Education Sync";
    private SyncHostSettings syncSettings=new();
    private bool syncStale,syncWaiting; // Stale: the page still shows objects from before an exchange.
    public SyncHost? Sync {get;private set;}
    public SyncHostSettings SyncSettings=>syncSettings;
    public string SyncError {get;private set;}="";
    // null: not checked yet.
    public bool? SyncAllowed {get;private set;}
    private string SyncFile=>Path.Combine(Database.DataDirectory,"sync.json");
    private void SaveSync(){lock(syncSettings)SafeFile.WriteJson(SyncFile,syncSettings);}
    private void PrepareSync()
    {
        try{syncSettings=SafeFile.ReadJson<SyncHostSettings>(SyncFile,Log)??syncSettings;}
        catch(Exception ex){Log(ex);SyncError=ErrorText(ex);} // The phone has to be connected again; the words are not affected.
        Sync=new SyncHost(syncSettings,SaveSync,(device,request)=>Dispatcher.InvokeAsync(()=>Sync!.Allows(device)?Exchange(device,request):throw new OperationCanceledException()).Task,()=>Engine.SyncTag,()=>Engine.Now){Log=Log};
        Sync.Changed+=()=>Dispatcher.BeginInvoke(()=>window?.SyncChanged());
        if(!Trial)PrepareCloud();if(syncSettings.Enabled&&!Trial)StartSync();
    }
    internal SyncReply Exchange(Guid device,SyncRequest request)
    {
        window?.FlushDraft();long before=Engine.Changes;var reply=Engine.Exchange(device,request);
        if(Engine.Changes!=before)
        {
            foreach(var f in Engine.State.Folders.Where(f=>f.Deleted||f.DueAt==null||f.DueAt>Engine.Now))RemoveNotifications(f.Id);
            syncStale=true;Dispatcher.BeginInvoke(RefreshAfterSync);
        }
        return reply;
    }
    // A form that is open keeps its text; the page under it is drawn again after it closes.
    private void RefreshAfterSync()
    {
        var modal=Windows.OfType<Window>().FirstOrDefault(w=>w.Owner!=null&&w.IsVisible);if(modal==null){syncStale=false;window?.ShowSynced();Tick();return;}
        if(syncWaiting)return;syncWaiting=true;modal.Closed+=(_,_)=>Dispatcher.BeginInvoke(()=>{syncWaiting=false;if(!Exiting)RefreshAfterSync();});
    }
    private void StartSync()
    {
        try{Sync!.Start();SyncError="";}
        catch(SocketException ex){Log(ex);SyncError=T("Не удалось открыть порт ","Could not open port ")+syncSettings.Port+": "+ex.Message;}
        _=CheckFirewall();
    }
    public async Task EnableSync(bool on)
    {
        if(!on){Sync!.Stop();syncSettings.Enabled=false;SaveSync();return;}
        // The rule comes first: otherwise Windows asks by itself, and a refusal there blocks the program.
        if(await CheckFirewall()!=true)await AllowSync();
        syncSettings.Enabled=true;SaveSync();StartSync();
    }
    // Asks Windows for administrator rights once. Only this program, only devices of the same local network.
    public async Task AllowSync()
    {
        string exe=Environment.ProcessPath!,rule=$"netsh advfirewall firewall add rule name=\"{FirewallRule}\" dir=in action=allow program=\"{exe}\" remoteip=localsubnet profile=any localport={syncSettings.Port} protocol=";
        try
        {
            var start=new ProcessStartInfo("cmd.exe",$"/d /s /c \"netsh advfirewall firewall delete rule name=all dir=in program=\"{exe}\" & {rule}TCP & {rule}UDP\""){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
            using var process=Process.Start(start);if(process!=null)await process.WaitForExitAsync();
        }
        catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223){} // Refused: the page keeps showing that access is closed.
        await CheckFirewall();
    }
    public async Task<bool?> CheckFirewall()
    {
        string exe=Environment.ProcessPath!;int port=syncSettings.Port;
        try{SyncAllowed=await Task.Run(()=>FirewallOpen(exe,port));}catch(Exception ex){Log(ex);SyncAllowed=null;}
        window?.SyncChanged();return SyncAllowed;
    }
    private static bool FirewallOpen(string exe,int port)
    {
        const int inbound=1,allow=1,tcp=6;bool open=false;dynamic policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2",true)!)!;
        bool active=false;foreach(int profile in new[]{1,2,4})if(((int)policy.CurrentProfileTypes&profile)!=0&&(bool)policy.FirewallEnabled[profile])active=true;if(!active)return true;
        foreach(dynamic rule in policy.Rules)
        {
            if((int)rule.Direction!=inbound||!(bool)rule.Enabled||!string.Equals(rule.ApplicationName as string,exe,StringComparison.OrdinalIgnoreCase))continue;
            if((int)rule.Action!=allow)return false;string ports=rule.LocalPorts as string??"*";if(((int)rule.Protocol==tcp||(int)rule.Protocol==256)&&(ports=="*"||ports.Split(',').Contains(port.ToString())))open=true;
        }
        return open;
    }
}
