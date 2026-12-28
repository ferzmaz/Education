using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Education.Core;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Education.Desktop;

// A new version on GitHub: a Windows notification that comes by itself, a button at the bottom, and the installer only after a press.
public partial class App
{
    private DispatcherTimer? updateTimer;private UpdateNews? news;
    public Updater? Updates {get;private set;}
    public bool Updating {get;private set;}
    private string UpdateFolder=>Path.Combine(Database.DataDirectory,"updates");
    private string UpdateMark=>Path.Combine(Database.DataDirectory,"update.pending");
    // The folder that holds app and data. Only the installed official program replaces itself.
    private string? UpdateRoot=>AppVersion.Official&&installed?Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)):null;
    private void PrepareUpdates()
    {
        // Tests may name a server on this computer. What it offers has to be signed like every update.
        string? releases=Environment.GetEnvironmentVariable("EDUCATION_RELEASES");if(releases?.StartsWith("http://127.0.0.1:",StringComparison.Ordinal)!=true)releases=null;
        Updates=new Updater(web,UpdateFolder,i=>i.Windows,AppVersion.Current,releases);Updates.Changed+=()=>window?.UpdateChanged();
        news=new UpdateNews(Path.Combine(Database.DataDirectory,"update-news.json"),Log);
        string? tried=null;try{if(File.Exists(UpdateMark)){tried=File.ReadAllText(UpdateMark);File.Delete(UpdateMark);}}catch(Exception ex){Log(ex);}
        if(tried!=null)
        {
            Updates.Clean();
            if(AppVersion.Newer(tried,AppVersion.Current))Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>Dialogs.Info(window!,T("Обновление не установилось","The update was not installed"),T("Осталась прежняя версия, слова и статистика на месте. Попробуйте ещё раз.","The previous version is still here, and so are your words and statistics. Please try again.")));
        }
        updateTimer=new(){Interval=TimeSpan.FromSeconds(10)};updateTimer.Tick+=async(_,_)=>{updateTimer.Stop();await LookForUpdate();if(Exiting)return;updateTimer.Interval=Updates.Pause;updateTimer.Start();};updateTimer.Start();
    }
    // The installer asks the new program whether it can run at all before it lets go of the previous one.
    // No window, no data: only the parts that would be missing after a damaged installation.
    private static bool SelfCheck()
    {
        using var memory=new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");memory.Open();using var ask=memory.CreateCommand();ask.CommandText="SELECT 1";
        _=Microsoft.Windows.AppNotifications.AppNotificationManager.IsSupported();return Convert.ToInt32(ask.ExecuteScalar())==1&&Theme.Fonts.Length>0;
    }
    public async Task LookForUpdate()
    {
        if(Updates==null||Updating)return;
        try{await Updates.Check(shutdown.Token);}catch(Exception ex){Log(ex);}
        try{if(!Exiting)Announce();}catch(Exception ex){Log(ex);}
    }
    // Once for every version. When Windows does not allow messages, it is tried again after the next check.
    private void Announce()
    {
        if(Updates==null||news==null)return;
        if(Updates.Available is not { } info){if(Updates.State==UpdateState.Current)RemoveNews();return;}
        if(!news.Fresh(info)||!new WindowsReminderSink(this).Available)return;
        var toast=new AppNotificationBuilder().AddArgument("folder","update")
            .AddText(T("Вышла Education ","Education ")+info.Version+T(""," is out")).AddText(T(info.Ru,info.En))
            .AddButton(new AppNotificationButton(T("Обновить","Update")).AddArgument("folder","install "+info.Version)).BuildNotification();
        toast.Group="update";toast.Tag="update";AppNotificationManager.Default.Show(toast);if(toast.Id!=0)news.Told(info);
    }
    private async void RemoveNews(){try{if(notificationsReady)await AppNotificationManager.Default.RemoveByGroupAsync("update");}catch(Exception ex){Log(ex);}}
    // A press on the message. It may have started this process, then the version is looked up first.
    // The button in the message is the consent to exactly that version; a press on the text shows the question.
    private async Task UpdateFromMessage(string? agreed)
    {
        try
        {
            if(Updates==null||Updating)return;
            if(Updates.Available==null)await LookForUpdate();
            if(Exiting)return;
            if(Updates.Available!=null)await Update(agreed);
            else if(Updates.State is UpdateState.Offline or UpdateState.Failed)Dialogs.Info(window!,T("Не удалось обновить","The update failed"),ErrorText(new UpdateException("Network")));
        }
        catch(Exception ex){Log(ex);if(!Exiting)Dialogs.Info(window!,T("Не удалось обновить","The update failed"),ErrorText(ex));}
    }
    public static void OpenReleases()=>Process.Start(new ProcessStartInfo(UpdateFeed.Page){UseShellExecute=true})?.Dispose();
    public async Task Update(string? agreed=null)
    {
        if(Updating||Updates?.Available is not { } info)return;
        if(UpdateRoot is not { } root){OpenReleases();return;}
        if(agreed!=info.Version&&!Dialogs.Ask(window!,T("Обновить Education до ","Update Education to ")+info.Version+"?",T(info.Ru,info.En)+"\n\n"+T("Education закроется и откроется снова. Слова, статистика и расписание сохранятся, перед обновлением будет сделана копия.","Education will close and open again. Your words, statistics and schedule stay; a backup is made first.")))return;
        if(Updating)return;Updating=true;
        try
        {
            string setup=await Updates.Download(info,shutdown.Token);
            window!.FlushDraft();Database.AutoBackup();File.WriteAllText(UpdateMark,info.Version);
            // The installer waits until this process is gone, replaces the program and starts it again.
            var start=new ProcessStartInfo(setup){UseShellExecute=true,WorkingDirectory=Environment.SystemDirectory};foreach(string option in new[]{"/SILENT","/SUPPRESSMSGBOXES","/NORESTART","/UPDATE=1","/DIR="+root,"/LOG="+Path.Combine(Path.GetTempPath(),"Education-update.log")})start.ArgumentList.Add(option);
            Process.Start(start)?.Dispose();Quit();
        }
        catch(Exception ex)when(ex is OperationCanceledException&&shutdown.IsCancellationRequested){}
        catch(Exception ex)
        {
            Log(ex);try{File.Delete(UpdateMark);}catch(IOException){}
            Dialogs.Info(window!,T("Не удалось обновить","The update failed"),ErrorText(ex));
        }
        finally{if(!Exiting){Updating=false;window?.UpdateChanged();}}
    }
}

public sealed partial class MainWindow
{
    private readonly List<StackPanel> updatePlaces=[];private TextBlock? versionText;
    // At the bottom of the menu and of the first page. Empty while there is nothing new.
    private StackPanel UpdatePlace(){var place=new StackPanel{Tag="update-place"};updatePlaces.Add(place);FillUpdate(place);return place;}
    private void FillUpdate(StackPanel place)
    {
        place.Children.Clear();if(app.Updates?.Available is not { } info)return;
        string text=app.Updates.State==UpdateState.Loading?T("Загрузка ","Loading ")+app.Updates.Percent+"%":app.Updating?T("Устанавливаю…","Installing…"):T("Обновить до ","Update to ")+info.Version;
        var button=new Button{Content=text,IsEnabled=!app.Updating,Tag="update-button",Background=Theme.Accent,BorderBrush=Theme.Accent,Foreground=Theme.OnAccent,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,10),HorizontalAlignment=HorizontalAlignment.Stretch,ToolTip=T("Вышла новая версия Education","A new version of Education is out")};
        button.Click+=async(_,_)=>{try{await app.Update();}catch(Exception ex){app.Log(ex);Dialogs.Info(this,T("Не удалось обновить","The update failed"),app.ErrorText(ex));}};place.Children.Add(button);
    }
    public void UpdateChanged()
    {
        foreach(var place in updatePlaces)FillUpdate(place);
        if(versionText!=null)versionText.Text=VersionLine();
    }
    private string VersionLine()=>"Education "+AppVersion.Current+(app.Updates==null?"":app.Updates.Available is { } info?" · "+T("вышла версия ","new version ")+info.Version:app.Updates.State switch
    {
        UpdateState.Checking=>" · "+T("проверяю…","checking…"),UpdateState.Current=>" · "+T("это последняя версия","this is the latest version"),
        UpdateState.Offline=>" · "+T("не удалось проверить, нет связи","could not check, no connection"),UpdateState.Failed=>" · "+T("не удалось проверить обновления","could not check for updates"),_=>""
    });
    private StackPanel VersionPanel()
    {
        var panel=new StackPanel();panel.Children.Add(Text(T("Версия программы","Program version"),20));panel.Children.Add(versionText=Text(VersionLine(),14,Theme.Muted));
        Button check=null!;check=new Button{Content=T("Проверить обновления","Check for updates"),HorizontalAlignment=HorizontalAlignment.Left,IsEnabled=app.Updates!=null};check.Click+=async(_,_)=>{check.IsEnabled=false;await app.LookForUpdate();check.IsEnabled=true;};
        var update=UpdatePlace();update.HorizontalAlignment=HorizontalAlignment.Left;panel.Children.Add(update);
        panel.Children.Add(Row(check,Btn("Страница Education","Education page",App.OpenReleases)));return panel;
    }
}
