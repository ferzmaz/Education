using Android.App;
using Android.App.Job;
using Android.Content;
using Android.OS;
using Education.Core;

namespace Education.Mobile;

// The message about a new version. It comes by itself, also while the program is closed, once for every version.
public sealed class UpdateNotice(Engine engine)
{
    private const string Channel = "updates", Tag = "update"; private const int Id = 4;
    public UpdateNews News { get; } = new(Path.Combine(Program.Folder, "update-news.json"), Program.Log);
    private static Context Context => Android.App.Application.Context; private static NotificationManager Manager => (NotificationManager)Context.GetSystemService(Context.NotificationService)!;
    private string T(string ru, string en) => engine.State.Settings.Language == "en" ? en : ru;
    public bool Allowed
    {
        get
        {
            Manager.CreateNotificationChannel(new NotificationChannel(Channel, T("Новые версии", "New versions"), NotificationImportance.High) { Description = T("Сообщение о выходе новой версии Education", "A message when a new version of Education is out") });
            return Manager.AreNotificationsEnabled() && Manager.GetNotificationChannel(Channel)?.Importance != NotificationImportance.None;
        }
    }
    public void Show(UpdateInfo info)
    {
        string text = T(info.Ru, info.En); var button = new Notification.Action.Builder(null as Android.Graphics.Drawables.Icon, T("Обновить", "Update"), Press(info.Version, 2)).Build();
        Manager.Notify(Tag, Id, new Notification.Builder(Context, Channel).SetSmallIcon(Resource.Drawable.ic_reminder)!.SetColor(Android.Graphics.Color.ParseColor("#F5873A"))!.SetContentTitle(T("Вышла Education " + info.Version, "Education " + info.Version + " is out"))!.SetContentText(text)!
            .SetStyle(new Notification.BigTextStyle().BigText(text))!.SetAutoCancel(true)!.SetContentIntent(Press("", 1))!.AddAction(button)!.Build());
    }
    public void Clear() => Manager.Cancel(Tag, Id);
    // The text opens the question, the button is the consent to this version. Android asks once more before it installs.
    private static PendingIntent Press(string version, int code) => PendingIntent.GetActivity(Context, code, new Intent(Context, typeof(MainActivity)).SetAction("app.education.vocabulary.UPDATE").SetData(Android.Net.Uri.Parse("education-update:" + version)).SetFlags(ActivityFlags.SingleTop | ActivityFlags.NewTask).PutExtra("update", version), PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
}

// Four times a day, for everybody, also without a connected computer.
[Service(Permission = "android.permission.BIND_JOB_SERVICE", Exported = false)]
public sealed class UpdateJob : JobService
{
    public static void Schedule()
    {
        var context = Android.App.Application.Context; var jobs = (JobScheduler)context.GetSystemService(Context.JobSchedulerService)!; if (jobs.GetPendingJob(8) != null) return;
        jobs.Schedule(new JobInfo.Builder(8, new ComponentName(context, Java.Lang.Class.FromType(typeof(UpdateJob)))).SetPeriodic(6 * 3600 * 1000)!.SetPersisted(true)!.SetRequiredNetworkType(NetworkType.Any)!.Build()!);
    }
    public override bool OnStartJob(JobParameters? p) { _ = Work(p); return true; }
    private async Task Work(JobParameters? p) { try { await Program.Phone.LookBehind(); } catch (Exception ex) { Program.Log(ex); } finally { JobFinished(p, false); } }
    public override bool OnStopJob(JobParameters? p) => false;
}
