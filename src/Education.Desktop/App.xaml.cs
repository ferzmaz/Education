using System.IO.Pipes;
using System.Windows;
using System.Windows.Threading;
using Education.Core;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Microsoft.Win32;

namespace Education.Desktop;

public partial class App : Application
{
    public Database Database {get;private set;}=null!;
    public Engine Engine {get;private set;}=null!;
    public bool Exiting {get;private set;}
    public string NotificationStatus {get;private set;}="";
    private Mutex? mutex;
    private System.Windows.Forms.NotifyIcon? tray;
    private MainWindow? window;
    private DispatcherTimer? timer;
    private bool notificationsReady;
    private ReminderDelivery? reminders;
    private DateTimeOffset registrationRetry;
    private string trayDueSignature="";
    private readonly CancellationTokenSource shutdown=new();
    private string pipeName="";
    private string? dataDirectory;
    private bool installed;
    public bool Trial {get;private set;}
    internal bool SyncSample {get;set;} // The interface check shows the page without opening the network.
    public string T(string ru,string en)=>Engine?.State.Settings.Language=="en"?en:ru;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args is ["--self-check"]){bool good=false;try{good=SelfCheck();}catch(Exception ex){Console.Error.WriteLine(ex);}Shutdown(good?0:1);return;}
        try
        {
            var location=DataLocation.Resolve(AppContext.BaseDirectory,e.Args.Contains("--data")?Argument(e.Args,"--data")??"":null,e.Args.Contains("--smoke")||e.Args.Contains("--notification-probe"));
            string data=location.DataDirectory;dataDirectory=data;installed=location.Installed;Trial=!installed&&e.Args.Contains("--trial");pipeName=location.InstanceName;
            // The shortcut starts the program in its own folder. Windows does not move that folder while it is the working folder of this
            // process or of one started from here (the installer, a browser), so an update would fail.
            Environment.CurrentDirectory=Environment.SystemDirectory;
            mutex=new Mutex(true,@"Local\"+pipeName,out bool created);
            bool clicked=e.Args.Any(x=>x.Contains("AppNotificationActivated",StringComparison.OrdinalIgnoreCase));
            // Registration must precede activation handling, including in a secondary launch.
            try
            {
                if(!Trial&&(created||clicked))
                {
                AppNotificationManager.Default.NotificationInvoked+=(_,a)=>
                {
                    string command=Target(a);
                    if(created)Dispatcher.BeginInvoke(()=>OpenCommand(command));else Send(command);
                };
                AppNotificationManager.Default.Register();notificationsReady=true;
                }
            }
            catch(Exception ex){NotificationStatus=ex.Message;}
            if(!created)
            {
                if(clicked)
                {
                    // The first process may still be starting, slowly after sign-in, and not listen yet.
                    Send(FirstClick(),60000);_=Task.Delay(2500).ContinueWith(_=>Dispatcher.BeginInvoke(()=>Shutdown()));
                }
                else {Send(e.Args.Contains("--statistics")?"statistics":Argument(e.Args,"--folder")??"open");Shutdown();}
                return;
            }
            bool first=!File.Exists(Path.Combine(data,"education.sqlite"));Database=new Database(data);Engine=new Engine(Database);if(first)FirstStart.ChooseLanguage(Engine,System.Globalization.CultureInfo.CurrentUICulture);
            reminders=new ReminderDelivery(Engine,new WindowsReminderSink(this));
            Theme.Apply(Engine.State.Settings.Theme);
            window=new MainWindow(this);MainWindow=window;
            PrepareSync();
            if(!Trial&&!e.Args.Contains("--smoke")&&!e.Args.Contains("--notification-probe"))PrepareUpdates();
            BuildTray();
            _=Listen();
            timer=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromSeconds(5)};timer.Tick+=(_,_)=>{Tick();CloudTick();};timer.Start();
            SystemEvents.PowerModeChanged+=PowerChanged;
            SystemEvents.TimeChanged+=TimeChanged;
            DispatcherUnhandledException+=(_,args)=>{Log(args.Exception);Dialogs.Info(window!,T("Ошибка","Error"),ErrorText(args.Exception));args.Handled=true;};
            if(!e.Args.Contains("--background")&&!clicked)window.Show();
            if(clicked)OpenCommand(FirstClick());
            if(Argument(e.Args,"--folder") is string requestedFolder)OpenCommand(requestedFolder);
            if(e.Args.Contains("--statistics"))window.ShowStatistics();
            Tick();
            if(e.Args.Contains("--notification-probe"))
            {
                var deadline=DateTimeOffset.UtcNow.AddSeconds(40);var probe=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
                probe.Tick+=async(_,_)=>
                {
                    var sent=Engine.State.Notices.FirstOrDefault(n=>n.State=="Submitted");if(sent==null&&DateTimeOffset.UtcNow<deadline)return;probe.Stop();
                    try{var visible=notificationsReady?await AppNotificationManager.Default.GetAllAsync():null;File.WriteAllText(Path.Combine(data,"notification-probe.json"),DataJson.Write(new{Accepted=sent!=null,PresentInWindowsHistory=visible?.Any(n=>n.Id==sent?.PlatformId)??false,Setting=NotificationSetting(),Error=NotificationStatus,Notices=Engine.State.Notices}));}catch(Exception ex){File.WriteAllText(Path.Combine(data,"notification-probe.json"),ex.ToString());}Quit();
                };probe.Start();
            }
            if(e.Args.Contains("--smoke"))
            {
                window.Show();var smoke=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
                smoke.Tick+=(_,_)=>{smoke.Stop();try{window.SmokeCheck();File.WriteAllText(Path.Combine(data,"ui-smoke.txt"),"PASS: WPF screens rendered, theme and localization switched.\nNotification registration: "+(notificationsReady?"ready":"FAILED "+NotificationStatus));}catch(Exception ex){File.WriteAllText(Path.Combine(data,"ui-smoke.txt"),ex.ToString());}Quit();};smoke.Start();
            }
        }
        catch(Exception ex)
        {
            Log(ex);Console.Error.WriteLine(ex);
            if(!e.Args.Contains("--smoke"))System.Windows.MessageBox.Show(ex is RuleException?Errors.Get(ex.Message,"ru"):ex.ToString(),"Education");Shutdown(1);
        }
    }
    private static string Target(AppNotificationActivatedEventArgs a)=>a.Arguments.TryGetValue("folder",out string? id)?id:"open";
    // A click can start this process. Windows hands over that first click here, not through NotificationInvoked.
    private string FirstClick()
    {
        try{return AppInstance.GetCurrent().GetActivatedEventArgs().Data is AppNotificationActivatedEventArgs a?Target(a):"open";}
        catch(Exception ex){Log(ex);return "open";}
    }
    private static string? Argument(string[] args,string name){int i=Array.IndexOf(args,name);return i>=0&&i+1<args.Length?args[i+1]:null;}
    private async Task Listen()
    {
        while(!shutdown.IsCancellationRequested)
        {
            try{using var pipe=new NamedPipeServerStream(pipeName,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);await pipe.WaitForConnectionAsync(shutdown.Token);using var reader=new StreamReader(pipe);string? text=await reader.ReadLineAsync(shutdown.Token);await Dispatcher.InvokeAsync(()=>OpenCommand(text??"open"));}
            catch(OperationCanceledException){break;}catch(Exception ex){Log(ex);await Task.Delay(500);}
        }
    }
    private void Send(string command,int wait=4000)
    {try{using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.Out);pipe.Connect(wait);using var w=new StreamWriter(pipe){AutoFlush=true};w.WriteLine(command);}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}}
    private string? pendingOpenCommand;
    private bool openCommandDeferred;
    internal void OpenCommand(string command)
    {
        if(window==null){Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>OpenCommand(command));return;}
        var modal=Windows.OfType<Window>().FirstOrDefault(w=>w.Owner!=null&&w.IsVisible);
        if(modal!=null)
        {
            if(pendingOpenCommand==null||command!="open")pendingOpenCommand=command;
            if(!openCommandDeferred)
            {
                openCommandDeferred=true;modal.Closed+=(_,_)=>Dispatcher.BeginInvoke(()=>
                {openCommandDeferred=false;var pending=pendingOpenCommand;pendingOpenCommand=null;if(!Exiting&&pending!=null)OpenCommand(pending);});
            }
            return;
        }
        window.Show();if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Activate();
        if(command=="open"){window.ShowSpaces();return;}
        if(command=="statistics"){window.ShowStatistics();return;}
        if(command=="update"||command.StartsWith("install ",StringComparison.Ordinal)){_=UpdateFromMessage(command=="update"?null:command["install ".Length..]);return;}
        if(Guid.TryParse(command,out var id)){if(Engine.State.Folders.Any(f=>f.Id==id&&!f.Deleted))window.ShowFolder(id);else window.ShowSpaces();}
    }
    public void BuildTray()
    {
        if(tray==null){tray=new System.Windows.Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Application,Text=Trial?T("Education · пробная копия","Education · trial copy"):"Education",Visible=true};tray.DoubleClick+=(_,_)=>OpenCommand("open");}
        var menu=new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(T("Открыть","Open"),null,(_,_)=>OpenCommand("open"));
        var due=new System.Windows.Forms.ToolStripMenuItem(T("Пора повторить","Due for review"));
        foreach(var f in Engine.State.Folders.Where(f=>!f.Deleted&&f.DueAt<=Engine.Now)){var id=f.Id;due.DropDownItems.Add(ReminderLabel(f),null,(_,_)=>OpenCommand(id.ToString()));}
        menu.Items.Add(due);menu.Items.Add(T("Выйти из приложения","Exit application"),null,(_,_)=>Quit());var old=tray.ContextMenuStrip;tray.ContextMenuStrip=menu;old?.Dispose();
    }
    public void Tick()
    {
        try
        {
            if(!Trial)reminders?.Poll();
            string signature=string.Join('|',Engine.State.Folders.Where(f=>!f.Deleted&&f.DueAt<=Engine.Now).Select(f=>f.Id+":"+ReminderLabel(f)));
            if(signature!=trayDueSignature){trayDueSignature=signature;BuildTray();}if(!syncStale)window?.RefreshStatuses();
        }
        catch(Exception ex){Log(ex);window?.ShowStorageError(ErrorText(ex));}
    }
    private sealed class WindowsReminderSink(App app):IReminderSink
    {
        public bool Available
        {
            get
            {
                try
                {
                    if(app.Trial)return false;
                    if(!app.notificationsReady&&DateTimeOffset.UtcNow>=app.registrationRetry)
                    {app.registrationRetry=DateTimeOffset.UtcNow.AddMinutes(1);AppNotificationManager.Default.Register();app.notificationsReady=true;}
                    if(!app.notificationsReady)return false;
                    var setting=AppNotificationManager.Default.Setting;
                    if(setting!=AppNotificationSetting.Enabled){app.NotificationStatus=app.T("Отправка ожидает разрешения уведомлений Windows: ","Waiting for Windows notification permission: ")+setting;return false;}
                    app.NotificationStatus="";return true;
                }
                catch(Exception ex){app.NotificationStatus=ex.Message;app.Log(ex);return false;}
            }
        }
        public DeliveryResult Send(Folder folder,Notice notice)
        {
            try
            {
                var toast=new AppNotificationBuilder()
                    .AddArgument("folder",folder.Id.ToString()).AddArgument("due",notice.Id.ToString())
                    .AddText(app.T("Пора повторить слова","Time to review your words")).AddText(app.ReminderLabel(folder))
                    .SetScenario(AppNotificationScenario.Reminder)
                    .SetAudioEvent(AppNotificationSoundEvent.Reminder,AppNotificationAudioLooping.None)
                    .AddButton(new AppNotificationButton(app.T("Открыть папку","Open folder"))
                        .AddArgument("folder",folder.Id.ToString()).AddArgument("due",notice.Id.ToString()))
                    .BuildNotification();
                toast.Group=folder.Id.ToString();toast.Tag=notice.Id.ToString();AppNotificationManager.Default.Show(toast);
                var result=toast.Id!=0?new DeliveryResult(true,PlatformId:toast.Id):new DeliveryResult(false,"Windows did not assign a notification ID");
                app.LogNotice(notice,folder,result);return result;
            }
            catch(Exception ex){app.NotificationStatus=ex.Message;app.Log(ex);var result=new DeliveryResult(false,ex.Message);app.LogNotice(notice,folder,result);return result;}
        }
    }
    private string ReminderLabel(Folder folder)
    {
        var member=Engine.State.WorkspaceNodes.FirstOrDefault(n=>n.Id==folder.Id);
        var workspace=Engine.State.Workspaces.FirstOrDefault(w=>w.Id==member?.WorkspaceId);
        return workspace==null?folder.Name:workspace.Name+" · "+folder.Name;
    }
    private void LogNotice(Notice notice,Folder folder,DeliveryResult result)
    {
        try{var dir=Path.Combine(Database.DataDirectory,"logs");Directory.CreateDirectory(dir);var file=Path.Combine(dir,"notifications.log");if(File.Exists(file)&&new FileInfo(file).Length>1024*1024)File.Move(file,file+".previous",true);File.AppendAllText(file,$"{DateTimeOffset.UtcNow:O} due={folder.DueAt} notice={notice.Id} attempt={notice.Attempts} accepted={result.Accepted} windowsId={result.PlatformId} error={result.Error}\n");}catch(Exception ex){Log(ex);}
    }
    public async void RemoveNotifications(Guid folderId)
    {try{if(notificationsReady)await AppNotificationManager.Default.RemoveByGroupAsync(folderId.ToString());}catch(Exception ex){Log(ex);}}
    public string NotificationSetting()
    {
        try{return notificationsReady?AppNotificationManager.Default.Setting.ToString() switch
        {
            "Enabled"=>T("Разрешены","Enabled"),
            "DisabledForApplication"=>T("Отключены для приложения","Disabled for this app"),
            "DisabledForUser"=>T("Отключены пользователем","Disabled for this user"),
            "DisabledByGroupPolicy"=>T("Отключены политикой Windows","Disabled by Windows policy"),
            "DisabledByManifest"=>T("Отключены конфигурацией приложения","Disabled by app configuration"),
            _=>T("Недоступны","Unavailable")
        }:NotificationStatus;}
        catch(Exception ex){return ex.Message;}
    }
    public string CheckNotification()
    {
        var sink=new WindowsReminderSink(this);if(!sink.Available)return NotificationStatus;
        var result=sink.Send(new Folder{Name=T("Проверка уведомлений Education","Education notification test")},new Notice{Id=Guid.NewGuid(),Attempts=1});
        return result.Accepted?T("Отправлено системное напоминание со звуком и кнопкой открытия папки. Если баннера или звука нет, проверьте настройки уведомлений Education в Windows и режим «Не беспокоить».","A Windows reminder with sound and an Open folder button was sent. If the banner or sound is missing, check Education notification settings in Windows and Do not disturb."):result.Error;
    }
    private void PowerChanged(object sender,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Resume){cloudNext=0;Dispatcher.BeginInvoke(Tick);}}
    private void TimeChanged(object? sender,EventArgs e)=>Dispatcher.BeginInvoke(Tick);
    public bool IsAutoStartRegistered()
    {using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");return string.Equals(key?.GetValue("EducationVocabulary") as string,AutoStartCommand(),StringComparison.OrdinalIgnoreCase);}
    private static string AutoStartCommand()=>"\""+Environment.ProcessPath+"\" --background";
    public void SetAutoStart(bool enabled)
    {
        // Windows keeps one startup entry per user and it belongs to the installed copy.
        // A test build must neither register itself nor remove the real entry.
        if(!installed)return;
        using var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if(enabled)key.SetValue("EducationVocabulary",AutoStartCommand());else key.DeleteValue("EducationVocabulary",false);
    }
    public async void Quit()
    {if(Exiting)return;try{window?.FlushDraft();}catch(Exception ex){Dialogs.Info(window!,T("Ошибка сохранения","Save error"),ErrorText(ex));return;}Exiting=true;Sync?.Stop();CancelSignIn();if(syncSettings.Cloud){window?.Hide();await LeaveCloud();}Shutdown();}
    protected override void OnExit(ExitEventArgs e)
    {
        Sync?.Dispose();shutdown.Cancel();timer?.Stop();updateTimer?.Stop();tray?.Dispose();SystemEvents.PowerModeChanged-=PowerChanged;SystemEvents.TimeChanged-=TimeChanged;
        if(notificationsReady)try{AppNotificationManager.Default.Unregister();}catch(Exception ex){Log(ex);}
        mutex?.Dispose();base.OnExit(e);
    }
    public string ErrorText(Exception ex)=>ex is RuleException?Errors.Get(ex.Message,Engine.State.Settings.Language):ex is CloudException cloud?Errors.Get("Cloud"+cloud.Kind,Engine.State.Settings.Language):ex is UpdateException update?Errors.Get("Update"+update.Kind,Engine.State.Settings.Language):T("Не удалось завершить действие. Подробности: ","The operation could not be completed. Details: ")+ex.Message;
    public void Log(Exception ex)
    {
        if(dataDirectory==null)return; // Refused before a data directory was chosen: leave no files behind.
        try{string dir=Path.Combine(dataDirectory,"logs");Directory.CreateDirectory(dir);string file=Path.Combine(dir,"errors.log");if(File.Exists(file)&&new FileInfo(file).Length>1024*1024)File.Move(file,file+".previous",true);File.AppendAllText(file,DateTimeOffset.UtcNow+" "+ex+Environment.NewLine);}catch{/* Do not mask the original storage error. */}
    }
}
