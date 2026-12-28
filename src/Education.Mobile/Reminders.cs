using Android.App;
using Android.App.Job;
using Android.Content;
using Android.OS;
using Education.Core;

namespace Education.Mobile;

// Shows folders that are due and sets the alarm for the next one. Rules and claims are shared with the computer's program.
public sealed class Reminders(Engine engine) : IReminderSink
{
    private const string Channel = "reviews", Group = "due"; public const string Wake = "app.education.vocabulary.DUE"; private long alerted; private ReminderDelivery? delivery;
    private static Context Context => Android.App.Application.Context; private static NotificationManager Manager => (NotificationManager)Context.GetSystemService(Context.NotificationService)!;
    private string T(string ru, string en) => engine.State.Settings.Language == "en" ? en : ru;
    public bool Available { get { Prepare(); return Manager.AreNotificationsEnabled() && Manager.GetNotificationChannel(Channel)?.Importance != NotificationImportance.None; } }
    private void Prepare() => Manager.CreateNotificationChannel(new NotificationChannel(Channel, T("Пора повторить", "Due for review"), NotificationImportance.High) { Description = T("Напоминания о повторении слов", "Reminders to review words") });

    public void Update()
    {
        (delivery ??= new(engine, this)).Poll(); var due = engine.State.Folders.Where(f => !f.Deleted && f.DueAt <= engine.Now).Select(f => f.Id.ToString()).ToHashSet();
        // Reviewed here or on the computer: the reminder has done its work.
        var shown = Manager.GetActiveNotifications() ?? []; foreach (var n in shown) if (n.Tag is { } tag && Guid.TryParse(tag, out _) && !due.Contains(tag)) Manager.Cancel(tag, 1); if (!shown.Any(n => n.Tag is { } tag && due.Contains(tag))) Manager.Cancel(Group, 2);
        long next = engine.State.Folders.Where(f => !f.Deleted && !f.Paused && f.DueAt > engine.Now).Select(f => f.DueAt!.Value).DefaultIfEmpty(0).Min(); var alarm = (AlarmManager)Context.GetSystemService(Context.AlarmService)!;
        var intent = PendingIntent.GetBroadcast(Context, 1, new Intent(Context, typeof(WakeReceiver)).SetAction(Wake), PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!; if (next == 0) { alarm.Cancel(intent); return; }
        if (Build.VERSION.SdkInt < BuildVersionCodes.S || alarm.CanScheduleExactAlarms()) alarm.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, next + 500, intent); else alarm.SetAndAllowWhileIdle(AlarmType.RtcWakeup, next + 500, intent);
    }
    public DeliveryResult Send(Folder folder, Notice notice)
    {
        var member = engine.State.WorkspaceNodes.FirstOrDefault(n => n.Id == folder.Id); var space = engine.State.Workspaces.FirstOrDefault(w => w.Id == member?.WorkspaceId);
        // Several folders at once ring once.
        bool quiet = SystemClock.ElapsedRealtime() - alerted < 20000 && alerted > 0; alerted = SystemClock.ElapsedRealtime();
        Manager.Notify(folder.Id.ToString(), 1, Build_(T("Пора повторить слова", "Time to review your words"), space == null ? folder.Name : space.Name + " · " + folder.Name, folder.Id).SetGroup(Group)!.SetGroupAlertBehavior(quiet ? NotificationGroupAlertBehavior.Summary : NotificationGroupAlertBehavior.Children)!.Build());
        Manager.Notify(Group, 2, Build_("Education", T("Пора повторить слова", "Time to review your words"), null).SetGroup(Group)!.SetGroupSummary(true)!.SetGroupAlertBehavior(NotificationGroupAlertBehavior.Children)!.Build()); return new(true, PlatformId: 1);
    }
    public void Test(string title, string text) { if (!Available) throw new RuleException("NoticesDenied"); Manager.Notify("test", 3, Build_(title, text, null).Build()); }
    private static Notification.Builder Build_(string title, string text, Guid? folder)
    {
        var open = new Intent(Context, typeof(MainActivity)).SetFlags(ActivityFlags.SingleTop | ActivityFlags.NewTask); if (folder != null) open.PutExtra("folder", folder.ToString());
        return new Notification.Builder(Context, Channel).SetSmallIcon(Resource.Drawable.ic_reminder)!.SetColor(Android.Graphics.Color.ParseColor("#F5873A"))!.SetContentTitle(title)!.SetContentText(text)!.SetStyle(new Notification.BigTextStyle().BigText(text))!.SetCategory(Notification.CategoryReminder)!.SetAutoCancel(true)!.SetShowWhen(true)!
            .SetContentIntent(PendingIntent.GetActivity(Context, folder?.GetHashCode() ?? 0, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable))!;
    }
}

[BroadcastReceiver(Enabled = true, Exported = false)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, Intent.ActionTimeChanged, Intent.ActionTimezoneChanged])]
public sealed class WakeReceiver : BroadcastReceiver
{
    public override async void OnReceive(Context? context, Intent? intent) { var hold = GoAsync(); try { SyncJob.Schedule(); UpdateJob.Schedule(); await Program.Background(TimeSpan.FromSeconds(6)); } catch (Exception ex) { Program.Log(ex); } finally { hold?.Finish(); } }
}

// Every quarter of an hour, also while the program is closed. Without an account only Wi-Fi can lead to the computer.
[Service(Permission = "android.permission.BIND_JOB_SERVICE", Exported = false)]
public sealed class SyncJob : JobService
{
    public static void Schedule()
    {
        var context = Android.App.Application.Context; var jobs = (JobScheduler)context.GetSystemService(Context.JobSchedulerService)!; bool wanted = Program.Ui.Sync.Paired; if (!wanted) { jobs.Cancel(7); return; } var network = Program.Ui.Sync.Settings.Cloud ? NetworkType.Any : NetworkType.Unmetered; if (jobs.GetPendingJob(7) is { } known && known.NetworkType == network) return;
        jobs.Schedule(new JobInfo.Builder(7, new ComponentName(context, Java.Lang.Class.FromType(typeof(SyncJob)))).SetPeriodic(15 * 60 * 1000)!.SetPersisted(true)!.SetRequiredNetworkType(network)!.Build()!);
    }
    public override bool OnStartJob(JobParameters? p) { _ = Work(p); return true; }
    private async Task Work(JobParameters? p) { await Program.Background(TimeSpan.FromSeconds(45)); JobFinished(p, false); }
    public override bool OnStopJob(JobParameters? p) => false;
}
