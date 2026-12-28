using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    // The page and the effect of an exchange on open screens. Nothing listens on the network here.
    private void SyncSmoke(Action<string,FrameworkElement> snapshot)
    {
        static IEnumerable<DependencyObject> All(DependencyObject p){for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);yield return c;foreach(var d in All(c))yield return d;}}
        void Need(bool ok,string what){if(!ok)throw new InvalidOperationException("Sync: "+what);}
        ShowSpaces();OpenSync();UpdateLayout();Need(All(this).OfType<Button>().Any(b=>Equals(b.Tag,"sync-enable")),"no switch in the lobby");Need(app.Sync is {Running:false},"listening without permission");snapshot("sync-off",this);
        app.SyncSample=true;app.SyncSettings.Devices.Add(new(){Id=Guid.NewGuid(),Name="Pixel 7",Key=Convert.ToBase64String(new byte[32]),PairedAt=E.Now,LastAt=E.Now});app.Sync!.OpenCode();
        EnterWorkspace(E.CurrentWorkspaceId);OpenSync();UpdateLayout();Need(All(this).OfType<System.Windows.Shapes.Path>().Any(p=>p.Data is GeometryGroup{Children.Count:>100}),"no code picture");snapshot("sync-code",this);
        double width=Width;Width=MinWidth;UpdateLayout();snapshot("sync-narrow",this);Width=width;app.Sync.CloseCode();app.SyncSettings.Devices.Clear();app.SyncSample=false;

        // A phone that knows nothing takes the data, answers the open question and sends it back.
        var folder=E.CreateFolder("Sync smoke");E.AddCards(folder,[CardFormat.Parse("one — один"),CardFormat.Parse("two — два")]);string dir=Path.Combine(app.Database.DataDirectory,"sync-smoke");Directory.CreateDirectory(dir);
        var phone=new Engine(new Database(dir));var device=Guid.NewGuid();
        void Exchange(){long changes=phone.Changes;Need(phone.Accept(app.Exchange(device,phone.PrepareSync()),changes),"the phone refused the answer");Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);UpdateLayout();}
        Exchange();OpenSession(folder,false);UpdateLayout();var session=E.Session(sessionId!.Value);Exchange();
        answerBox!.Text="half";answerBox.CaretIndex=2;phone.AddCards(phone.CreateFolder("From the phone"),[CardFormat.Parse("three — три")]);Exchange();
        Need(E.State.Folders.Any(f=>f.Name=="From the phone"),"the phone's folder did not arrive");Need(screen=="study"&&answerBox?.Text=="half"&&answerBox.CaretIndex==2,"the typed answer was lost");
        var there=phone.Session(session.Id);while(phone.Session(session.Id).Phase!=Phase.Results){there=phone.Session(session.Id);if(there.Phase==Phase.Feedback)phone.Next(there.Id);else phone.Answer(there.Id,there.QuestionToken,phone.CurrentRound(there)!.Cards.Single(c=>c.CardId==there.CurrentCardId).Text.Variants[0].Answer);}
        phone.Finish(session.Id);Exchange();Need(E.Session(session.Id).State==Life.Completed&&E.Folder(folder).DueAt==phone.Folder(folder).DueAt&&E.Folder(folder).DueAt!=null,"the finished session was not counted");snapshot("sync-finished-elsewhere",this);
        ShowFolder(folder);phone.DeleteFolder(folder);Exchange();Need(screen=="home"&&!E.State.Folders.Any(f=>f.Id==folder&&!f.Deleted),"a deleted folder stayed open");ShowHome();
    }
}
