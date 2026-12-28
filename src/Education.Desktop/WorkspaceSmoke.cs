using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private void WorkspaceSmoke(Action<string,FrameworkElement?> snapshot)
    {
        static IEnumerable<DependencyObject> Walk(DependencyObject p){for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);yield return c;foreach(var n in Walk(c))yield return n;}}
        void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        void Idle(Action action)=>Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,action);
        void Click(DependencyObject root,string ru,string en)=>Walk(root).OfType<Button>().Single(b=>Equals(b.Content,T(ru,en))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Window Modal()=>Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);
        Guid original=E.CurrentWorkspaceId;var english=E.Statistics.Summary();
        ShowSpaces();snapshot("spaces-first-screen",null);Check(!workspaceOpen&&screen=="spaces","Startup workspace chooser missing");
        Idle(()=>
        {
            var modal=Modal();Walk(modal).OfType<TextBox>().Single().Text="Slovenčina • Українська";
            var choices=Walk(modal).OfType<ComboBox>().ToList();Check(choices.Count==2,"Creation language pickers missing");choices[0].SelectedValue="uk";choices[1].SelectedValue="sk";
            snapshot("spaces-create",modal);Click(modal,"Создать","Create");
        });CreateWorkspaceDialog();
        Guid slovak=E.CurrentWorkspaceId;Check(slovak!=original&&E.Children(null).Count==0&&E.Statistics.Summary().TotalCards==0,"New workspace leaked English data");
        var folder=E.CreateFolder("День 1 / Deň 1");var topic=E.CreateTopic("Тема / Téma",TopicSize.Small);E.MoveNode(folder,topic,0);
        Idle(()=>
        {
            var modal=Modal();TextBox Box(string tag)=>Walk(modal).OfType<TextBox>().First(b=>Equals(b.Tag,tag));Box("card-question").Text="працювати";
            Check(Walk(modal).OfType<TextBlock>().Any(t=>t.Text=="Украинский"),"Prompt language did not follow workspace");
            Box("card-answer").Text="pracovať";modal.UpdateLayout();
            snapshot("spaces-slovak-editor",modal);Click(modal,"Сохранить","Save");
        });
        var card=CardEditor.Show(this,app,null);Check(card?.QuestionLanguage=="uk"&&card.AnswerLanguage=="sk","New card language metadata missing");E.AddCards(folder,[card!]);
        string saved=DataJson.Write(E.Cards(folder));
        Navigate("settings");UpdateLayout();var settingsPickers=Walk(page).OfType<ComboBox>().ToList();Check(settingsPickers.Count==2,"Settings language pickers missing");settingsPickers[0].SelectedValue="ru";settingsPickers[1].SelectedValue="sk";Click(page,"Сохранить языки ввода","Save input languages");
        settingsPickers[0].IsDropDownOpen=true;Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Check(settingsPickers[0].ItemContainerGenerator.ContainerFromIndex(0)!=null,"Language menu did not render");settingsPickers[0].IsDropDownOpen=false;
        Check(!Walk(page).OfType<TextBlock>().Any(t=>t.Text.Contains("LanguageOption")),"Language picker exposed model name");
        Check(saved==DataJson.Write(E.Cards(folder)),"Input language settings rewrote saved card");
        Idle(()=>
        {
            var modal=Modal();Check(Walk(modal).OfType<TextBlock>().Any(t=>t.Text=="Украинский"),"Existing editor lost its own language");modal.Close();
        });CardEditor.Show(this,app,E.Cards(folder).Single().Text);
        Idle(()=>
        {
            var modal=Modal();Walk(modal).OfType<TextBox>().Single(t=>t.AcceptsReturn).Text="oddychovať — отдыхать";Click(modal,"Распознать текст ↓","Parse text ↓");snapshot("spaces-slovak-import",modal);Click(modal,"Сохранить список","Save list");
        });var imported=ImportDialog.Show(this,app,E.Cards(folder).Select(c=>c.Text).ToList());
        Check(imported?.Count==1&&imported[0].QuestionLanguage=="ru"&&imported[0].AnswerLanguage=="sk","Import ignored new input defaults");E.AddCards(folder,imported!);
        var session=E.Start(folder,true);E.SaveDraft(session,"prac");
        EnterWorkspace(original);Check(E.Statistics.Summary()==english,"Other workspace changed English summary");
        var englishFolder=E.WorkspaceFolders.First(f=>!f.Deleted).Id;
        EnterWorkspace(slovak);Check(E.Session(session).Draft=="prac","Workspace switch lost draft");ShowFolder(folder);
        Idle(()=>
        {
            var modal=Modal();app.OpenCommand(englishFolder.ToString());Check(E.CurrentWorkspaceId==slovak,"Notification switched workspace under editor");modal.Close();
        });CardEditor.Show(this,app,null);Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        Check(E.CurrentWorkspaceId==original&&folderId==englishFolder,"Deferred notification did not open correct workspace");
        foreach(var theme in new[]{"dark","light"})foreach(var language in new[]{"ru","en"})
        {
            E.UpdateSettings(s=>{s.Theme=theme;s.Language=language;});Theme.Apply(theme);ShowSpaces();snapshot($"spaces-{theme}-{language}-chooser",null);
            EnterWorkspace(slovak);Navigate("settings");snapshot($"spaces-{theme}-{language}-settings",null);
            ShowStatistics();statisticsRegistry=true;Render();snapshot($"spaces-{theme}-{language}-registry",null);
            var grid=Walk(page).OfType<DataGrid>().Single();Check(grid.Items.Count==2,"Registry leaked cards from another workspace");
        }
        E.UpdateSettings(s=>{s.Theme="dark";s.Language="ru";});Theme.Apply("dark");EnterWorkspace(slovak);ShowFolder(folder);E.Reload();
        Check(E.Session(session).Draft=="prac"&&E.Cards(folder).First().Text.QuestionLanguage=="uk","Restart lost languages or draft");
        app.OpenCommand("open");Check(!workspaceOpen,"Shortcut activation must return to workspace chooser");
    }
}
