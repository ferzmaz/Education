using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly App app;
    private readonly TitleBar titleBar;
    private Engine E=>app.Engine;
    private Grid layout=null!;
    private Grid backdrop=null!;
    private DockPanel page=null!;
    private StackPanel sidebar=null!;
    private TextBlock storage=null!;
    private Guid? folderId,sessionId;
    private string screen="spaces",folderTab="cards";
    private bool workspaceOpen;
    private TextBox? answerBox;
    private TextBlock? studyStatus;
    private readonly List<(TextBlock Text,Func<string> Value)> liveTexts=[];
    private readonly List<(Button Button,Func<bool> Value)> liveButtons=[];
    private Button? enterAction;
    private bool enterHeld,rendering;
    private string? pendingDraft;
    private Guid? pendingSession;
    private readonly DispatcherTimer draftTimer=new(){Interval=TimeSpan.FromMilliseconds(300)};
    public MainWindow(App app)
    {
        this.app=app;Title=app.Trial?"Education · Trial / Пробная копия":"Education · Vocabulary";Width=1220;Height=820;MinWidth=900;MinHeight=620;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        titleBar=new TitleBar(this);
        draftTimer.Tick+=(_,_)=>Run(FlushDraft);
        Closing+=OnClosing;
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key!=Key.Enter||screen!="study"||enterAction==null)return;
            if(Keyboard.FocusedElement is Button focused&&focused!=enterAction)return;
            e.Handled=true;if(e.IsRepeat||enterHeld)return;enterHeld=true;
            if(enterAction.IsEnabled)enterAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        PreviewKeyUp+=(_,e)=>{if(e.Key==Key.Enter)enterHeld=false;};
        Deactivated+=(_,_)=>enterHeld=false;
        Render();
    }
    private string T(string ru,string en)=>app.T(ru,en);
    private void Run(Action action)
    {try{action();}catch(Exception ex){app.Log(ex);Dialogs.Info(this,T("Не удалось выполнить действие","Action failed"),app.ErrorText(ex));}}
    private Button Btn(string ru,string en,Action action,bool enabled=true)
    {var b=new Button{Content=T(ru,en),IsEnabled=enabled};b.Click+=(_,_)=>Run(action);return b;}
    private TextBlock Text(string value,double size=15,Brush? color=null)=>new(){Text=value,FontSize=Theme.Size(size),Foreground=color??Theme.Text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
    private StackPanel Row(params UIElement[] children){var p=new StackPanel{Orientation=Orientation.Horizontal};foreach(var c in children)p.Children.Add(c);return p;}
    private new void Top(UIElement element){DockPanel.SetDock(element,Dock.Top);page.Children.Add(element);}
    private TextBlock BigText(string value,double size=32){var text=Text(value,size);text.FontWeight=FontWeights.Bold;text.FontFamily=Theme.Display;if(Theme.Display!=Theme.Font)text.FontSize=Math.Round(size*1.25);return text;}
    private void Header(string title,string subtitle){var heading=BigText(title);Top(heading);Top(Text(subtitle,14,Theme.Muted));}
    public void ShowHome(){if(!workspaceOpen){EnterWorkspace(E.CurrentWorkspaceId);return;}Navigate("home");}
    public void ShowStatistics(){if(!workspaceOpen)EnterWorkspace(E.CurrentWorkspaceId);Navigate("statistics");}
    public void ShowFolder(Guid id){var workspace=E.WorkspaceForNode(id);if(!workspaceOpen||E.CurrentWorkspaceId!=workspace)EnterWorkspace(workspace);Navigate("folder",id);}
    private void Navigate(string target,Guid? folder=null,Guid? session=null)
    {
        FlushDraft();if(screen!=target)settingsOffset=0;screen=target;folderId=folder;sessionId=session;
        if(target!="topic")topicId=null;
        revealedDropTargets.Clear();
        Render();
    }
    private void Render()
    {
        double treeOffset=libraryScroll?.VerticalOffset??0;
        rendering=true;answerBox=null;enterAction=null;studyStatus=null;liveTexts.Clear();liveButtons.Clear();updatePlaces.Clear();versionText=null;
        Background=Theme.Background;Foreground=Theme.Text;FontFamily=Theme.Font;FontSize=Theme.Size(14);titleBar.Dress();
        if(!workspaceOpen){RenderWorkspaceLobby();rendering=false;return;}
        layout=new Grid();layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(86)});layout.RowDefinitions.Add(new RowDefinition());layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Theme.Pick(Theme.Fonts,Theme.Current.Font).Key=="mono"?258:230)});layout.ColumnDefinitions.Add(new ColumnDefinition());Content=layout;ApplyScale();
        var topbar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(28,12,20,12)};
        var logo=BigText("education",29);logo.FontWeight=FontWeights.ExtraBold;logo.Margin=new Thickness(0,4,48,0);topbar.Children.Add(logo);
        foreach(var nav in new[]{(T("Мои слова","My words"),(Action)ShowHome,screen is not ("settings" or "sync")),(T("Синхронизация","Sync"),(Action)OpenSync,screen=="sync"),(T("Настройки","Settings"),(Action)(()=>Navigate("settings")),screen=="settings")}){var button=Btn(nav.Item1,nav.Item1,nav.Item2);button.Background=Brushes.Transparent;button.BorderThickness=new Thickness(0);button.FontSize=Theme.Size(14.5);button.ContentTemplate=nav.Item3?Theme.ActiveTabTemplate:Theme.TabTemplate;button.FontWeight=FontWeights.SemiBold;button.Margin=new Thickness(0,0,10,0);button.VerticalAlignment=VerticalAlignment.Center;button.Foreground=nav.Item3?Theme.Text:Theme.Muted;topbar.Children.Add(button);}
        var spaces=Btn("‹ "+WorkspaceTitle(E.CurrentWorkspace),"‹ "+WorkspaceTitle(E.CurrentWorkspace),ShowSpaces);spaces.MaxWidth=240;spaces.VerticalAlignment=VerticalAlignment.Center;spaces.Margin=new Thickness(12,0,8,0);spaces.ToolTip=T("Выбрать пространство","Choose workspace");topbar.Children.Add(spaces);if(app.Trial)topbar.Children.Add(TrialMark());
        var topBorder=new Border{Background=Theme.Surface,BorderBrush=Theme.Line,BorderThickness=new Thickness(0,0,0,1),Child=topbar};Grid.SetColumnSpan(topBorder,2);layout.Children.Add(topBorder);
        var rail=new DockPanel{Margin=new Thickness(12,30,12,0)};Grid.SetRow(rail,1);layout.Children.Add(rail);
        var bottom=new StackPanel{Margin=new Thickness(16)};bottom.Children.Add(UpdatePlace());bottom.Children.Add(Text(T("На вашем компьютере","On your computer"),12,Theme.Muted));DockPanel.SetDock(bottom,Dock.Bottom);rail.Children.Add(bottom);
        sidebar=new StackPanel{Margin=new Thickness(4,0,2,0)};
        var fixedNavigation=new StackPanel{Margin=new Thickness(12,0,0,0)};
        BuildLibrarySidebar(fixedNavigation,bottom);
        DockPanel.SetDock(fixedNavigation,Dock.Top);rail.Children.Add(fixedNavigation);
        // Reserve the gutter so a scrollbar appearing mid-animation cannot rewrap topic names.
        var treeScroll=new ScrollViewer{Content=sidebar,VerticalScrollBarVisibility=ScrollBarVisibility.Visible,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,ClipToBounds=true,Margin=new Thickness(0,0,-10,0)};
        var barType=typeof(System.Windows.Controls.Primitives.ScrollBar);
        var barStyle=new Style(barType,(Style)FindResource(barType));
        var empty=new Trigger{Property=System.Windows.Controls.Primitives.RangeBase.MaximumProperty,Value=0d};
        empty.Setters.Add(new Setter(OpacityProperty,0d));
        barStyle.Triggers.Add(empty);
        treeScroll.Resources[barType]=barStyle;
        libraryScroll=treeScroll;treeScroll.Loaded+=(_,_)=>treeScroll.ScrollToVerticalOffset(treeOffset);EnableDragScroll(treeScroll);rail.Children.Add(treeScroll);
        backdrop=new Grid{Background=Theme.Background,IsHitTestVisible=false,ClipToBounds=true};Theme.AddPattern(backdrop);Grid.SetColumn(backdrop,1);Grid.SetRow(backdrop,1);layout.Children.Add(backdrop);
        page=new DockPanel{Margin=new Thickness(10,30,32,24)};Grid.SetColumn(page,1);Grid.SetRow(page,1);layout.Children.Add(page);
        storage=Text("",13,Brushes.Orange);storage.Visibility=Visibility.Collapsed;Top(storage);
        switch(screen){case "topic":LibraryPage(topicId);break;case "statistics":StatisticsPage();break;case "folder":FolderPage();break;case "study":StudyPage();break;case "settings":SettingsPage();break;case "sync":SyncPage();break;case "history":HistoryPage();break;default:HomePage();break;}
        rendering=false;
    }
    private FrameworkElement TrialMark()
    {
        var text=Label(T("Пробная копия","Trial copy"));text.Margin=new Thickness(0);((TrackedText)text).Foreground=Theme.Background;
        return new Border{Child=text,Background=Theme.Text,CornerRadius=new CornerRadius(Theme.Corner("item")),Padding=new Thickness(9,5,9,5),Margin=new Thickness(12,0,12,0),VerticalAlignment=VerticalAlignment.Center,ToolTip=T("Ответы здесь не попадают в основную программу.","Answers given here do not reach the main program.")};
    }
    private void ApplyScale(){layout.LayoutTransform=Theme.Scale==1?Transform.Identity:new ScaleTransform(Theme.Scale,Theme.Scale);}
    private string ShortStatus(Folder f)
    {
        int count=E.Cards(f.Id).Count;
        return count==0?T("Пустая папка","Empty folder"):f.DueAt==null?T("Нужно первичное занятие","Initial session needed"):f.DueAt<=E.Now?T("Пора повторить","Due for review"):T("Следующее: ","Next: ")+LocalTime(f.DueAt.Value);
    }
    private static string LocalTime(long time)=>DateTimeOffset.FromUnixTimeMilliseconds(time).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    private string Status(Folder f)
    {
        var parts=new List<string>{ShortStatus(f)};
        if(f.Paused)parts.Add(T("Напоминания приостановлены","Reminders paused"));
        if(E.Active(f.Id,false)!=null)parts.Add(T("Сохранено плановое занятие","Scheduled session saved"));
        if(E.Active(f.Id,false) is Session active&&E.CanFinish(active))parts.Add(T("Круг пройден. Завершите занятие, чтобы запустить следующий интервал.","Round complete. Finish the session to start the next interval."));
        if(E.Active(f.Id,true)!=null)parts.Add(T("Сохранена свободная тренировка","Free practice saved"));
        return string.Join("  ·  ",parts);
    }
    public void RefreshStatuses(){foreach(var item in liveTexts)item.Text.Text=item.Value();foreach(var item in liveButtons)item.Button.IsEnabled=item.Value();if(studyStatus!=null&&folderId!=null)studyStatus.Text=Status(E.Folder(folderId.Value));}
    public void ShowStorageError(string message){storage.Text=message;storage.Visibility=Visibility.Visible;}
    private DataGrid CardGrid()
    {
        var grid=new DataGrid{IsReadOnly=true,SelectionMode=DataGridSelectionMode.Extended,SelectionUnit=DataGridSelectionUnit.FullRow};
        Column(grid,T("Вопрос","Prompt"),"Russian");Column(grid,T("Ответы","Answers"),"English");return grid;
    }
    internal static void Column(DataGrid grid,string title,string path,bool readOnly=true,double width=1)
    {
        var element=new Style(typeof(TextBlock));element.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));element.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(8,6,8,6)));element.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center));
        var editing=new Style(typeof(TextBox),(Style)Application.Current.FindResource(typeof(TextBox)));editing.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,6,8,6)));editing.Setters.Add(new Setter(TextBox.TextWrappingProperty,TextWrapping.Wrap));
        grid.Columns.Add(new DataGridTextColumn{Header=title,Binding=new Binding(path){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},ElementStyle=element,EditingElementStyle=editing,MinWidth=width<1?40:120,Width=new DataGridLength(width,DataGridLengthUnitType.Star),IsReadOnly=readOnly});
    }
    private bool ConfirmChange(Guid folder,string lead="")
    {
        string message=lead;
        if(E.HasActiveRounds(folder))message+="\n\n"+T("В этой папке есть незавершённый круг. Изменение отменит незавершённые круги обоих режимов; ответы останутся в истории. Добавление слов также сбросит расписание и занятия.","This folder has an unfinished round. Changes cancel unfinished rounds in both modes; answers remain in history. Adding words also resets the schedule and sessions.");
        else if(E.Folder(folder).DueAt!=null)message+="\n\n"+T("Добавление новых карточек сбросит расписание. Исправления и удаление части набора сохраняют его.","Adding new cards resets the schedule. Corrections and partial deletion preserve it.");
        return string.IsNullOrWhiteSpace(message)||Dialogs.Ask(this,T("Изменить набор?","Change cards?"),message);
    }
    private void EditCard(Guid folder,Card? card)
    {
        int version=card?.Version??0;var edited=CardEditor.Show(this,app,card?.Text,out bool another);if(edited==null)return;
        if(!E.State.Folders.Any(f=>f.Id==folder&&!f.Deleted)){Dialogs.Info(this,T("Папка удалена","The folder was deleted"),T("Её удалили на телефоне, пока форма была открыта.","It was deleted on the phone while the form was open."));return;}
        if(E.Cards(folder).Any(c=>c.Id!=card?.Id&&CardFormat.DuplicateKey(c.Text)==CardFormat.DuplicateKey(edited)))
            if(!Dialogs.Ask(this,T("Совпадение","Duplicate"),T("Такая карточка уже есть. Сохранить отдельно?","This card already exists. Save it separately?")))return;
        if(!ConfirmChange(folder,T("Сохранить изменение карточек?","Save card changes?")))return;
        // The phone may have changed the card while the form or a question was open. Asked last and again until nothing moved.
        while(card!=null&&E.State.Cards.FirstOrDefault(c=>c.Id==card.Id) is var now&&(now==null||now.Deleted||now.Version!=version))
        {
            if(now==null||now.Deleted){Dialogs.Info(this,T("Карточка удалена","The card was deleted"),T("Её удалили на телефоне, пока форма была открыта.","It was deleted on the phone while the form was open."));return;}
            version=now.Version;if(!Dialogs.Ask(this,T("Карточка изменилась","The card has changed"),T("На телефоне её уже исправили: ","It was already corrected on the phone: ")+CardFormat.DisplayPair(now.Text)+"\n\n"+T("Заменить вашей версией?","Replace it with your version?")))return;
        }
        if(card==null){E.AddCards(folder,[edited],true);app.RemoveNotifications(folder);}else E.EditCard(card.Id,edited);Render();
        if(another)Dispatcher.BeginInvoke(()=>EditCard(folder,null));
    }
    private void Import(Guid folder)
    {
        var result=ImportDialog.Show(this,app,E.Cards(folder).Select(c=>c.Text).ToList());if(result==null||result.Count==0)return;
        if(!ConfirmChange(folder,T($"Добавить карточек: {result.Count}? Расписание начнётся заново после первичного занятия.",$"Add {result.Count} cards? The schedule restarts after a new initial session.")))return;
        int count=E.AddCards(folder,result,true);app.RemoveNotifications(folder);Render();Dialogs.Info(this,T("Список сохранён","List saved"),T($"Добавлено карточек: {count}.",$"Added {count} cards."));
    }
    private void CopyDialog(Guid source,List<Card> selected)
    {
        var w=Dialogs.Shell(this,T("Собрать карточки в папке","Collect cards in a folder"),800,660);var p=new DockPanel{Margin=new Thickness(20)};w.Content=p;
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);p.Children.Add(top);
        top.Children.Add(Text(T("Выберите источники. Выделенные карточки текущей папки уже отмечены.","Choose sources. Selected cards from the current folder are already checked.")));
        var targets=E.WorkspaceFolders.Where(f=>!f.Deleted&&f.Id!=source).Select(f=>new FolderOption(f.Id,FolderLabel(f.Id))).ToList();
        var target=new ComboBox{ItemsSource=targets,DisplayMemberPath="Title",SelectedIndex=targets.Count>0?0:-1};top.Children.Add(Text(T("Папка назначения (или создайте новую ниже)","Destination folder (or enter a new name below)"),13));top.Children.Add(target);
        var newName=new TextBox{Margin=new Thickness(0,0,0,10),ToolTip=T("Название новой папки","New folder name")};top.Children.Add(newName);
        var keep=new CheckBox{Content=T("Сохранять точные дубликаты отдельными карточками","Keep exact duplicates as separate cards")};top.Children.Add(keep);
        var choices=new List<CopyRow>();
        foreach(var f in E.WorkspaceFolders.Where(f=>!f.Deleted))foreach(var c in E.Cards(f.Id))choices.Add(new CopyRow{Card=c,Folder=FolderLabel(f.Id),Include=f.Id==source&&(selected.Count==0||selected.Any(x=>x.Id==c.Id))});
        var grid=new DataGrid{ItemsSource=choices};grid.Columns.Add(new DataGridCheckBoxColumn{Header="✓",Binding=new Binding("Include"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},Width=40});Column(grid,T("Папка","Folder"),"Folder");Column(grid,T("Карточка","Card"),"Pair",true,3);
        var footer=new StackPanel();DockPanel.SetDock(footer,Dock.Bottom);p.Children.Add(footer);
        var summary=Text("",13,Theme.Muted);footer.Children.Add(summary);
        footer.Children.Add(Btn("Предпросмотр и копирование","Preview and copy",()=>
        {
            grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit();var input=choices.Where(x=>x.Include).Select(x=>x.Card.Text).ToList();if(input.Count==0)return;
            bool create=!string.IsNullOrWhiteSpace(newName.Text);var dest=target.SelectedItem as FolderOption;if(!create&&dest==null)return;
            var keys=create?new HashSet<string>():E.Cards(dest!.Id).Select(c=>CardFormat.DuplicateKey(c.Text)).ToHashSet();var actual=input.Where(t=>keep.IsChecked==true||keys.Add(CardFormat.DuplicateKey(t))).ToList();int skipped=input.Count-actual.Count;
            summary.Text=T($"Будет добавлено: {actual.Count}; пропущено дубликатов: {skipped}.",$"Will add: {actual.Count}; duplicates skipped: {skipped}.");
            if(actual.Count==0)return;
            if(!Dialogs.Ask(w,T("Копировать?","Copy cards?"),summary.Text+"\n"+T("У копий будет пустая история. Добавление сбросит расписание папки назначения.","Copies start with empty history. Adding them resets the destination schedule.")))return;
            if(!create&&!ConfirmChange(dest!.Id))return;
            Guid id=create?E.CreateFolder(newName.Text,E.Node(source).ParentId):dest!.Id;E.AddCards(id,actual,true);app.RemoveNotifications(id);w.DialogResult=true;ShowFolder(id);
        }));
        p.Children.Add(grid);w.ShowDialog();
    }
    private void OpenSession(Guid folder,bool free){Guid id=E.Start(folder,free);Navigate("study",folder,id);}
    private string IntervalLabel(Guid folder)
    {
        var interval=E.NextInterval(folder);
        return interval.TotalDays>=1?T($"{interval.TotalDays:0} дн.",$"{interval.TotalDays:0} days"):interval.TotalHours>=1?T($"{interval.TotalHours:0} ч.",$"{interval.TotalHours:0} hours"):T($"{interval.TotalMinutes:0} мин.",$"{interval.TotalMinutes:0} minutes");
    }
    private void FinishStudy(Session session){FlushDraft();E.Finish(session.Id);if(session.Mode!=Mode.Free)app.RemoveNotifications(session.FolderId);app.Tick();ShowFolder(session.FolderId);}
    private void StudyPage()
    {
        var s=E.Session(sessionId!.Value);var f=E.Folder(s.FolderId);if(s.State!=Life.Active){screen="folder";FolderPage();return;}
        Header(f.Name,ModeText(s.Mode));studyStatus=Text(Status(f),13,Theme.Muted);Top(studyStatus);
        Top(Row(Btn("← К папке · прогресс сохраняется","← Folder · progress is saved",()=>ShowFolder(f.Id)),Btn("Закончить занятие","Finish session",()=>FinishStudy(s),E.CanFinish(s))));
        if(!E.CanFinish(s))Top(Text(T("Для завершения занятия пройдите хотя бы один полный круг.","Complete at least one full round to finish this session."),13,Theme.Muted));
        if(s.Mode==Mode.Free)Top(Text(T("Свободная тренировка не меняет расписание.","Free practice does not change the schedule."),13,Theme.Accent));
        var r=E.CurrentRound(s);
        if(s.Phase==Phase.Ready||r==null)
        {Top(Text(T("Набор изменён. Начните новый круг с актуальными карточками.","Cards changed. Start a fresh round with the updated set."),22));Top(Btn("Начать новый круг","Start new round",()=>{E.AnotherRound(s.Id);Render();}));return;}
        Top(Text(T($"Круг {r.Number}   ·   Зелёных {r.Cards.Count(c=>c.Color==CardColor.Green)} из {r.Cards.Count}   ·   Ошибок {r.Cards.Sum(c=>c.Errors)}",$"Round {r.Number}   ·   Green {r.Cards.Count(c=>c.Color==CardColor.Green)} of {r.Cards.Count}   ·   Errors {r.Cards.Sum(c=>c.Errors)}"),16,Theme.Accent));
        var body=new StackPanel{Margin=new Thickness(0,20,0,0)};page.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        if(s.Phase==Phase.Results)
        {
            body.Children.Add(Text(T("Круг завершён","Round complete"),32));
            body.Children.Add(Text(s.Mode==Mode.Free?T("Можно закончить тренировку или пройти ещё круг.","Finish practice or do another round."):T($"Нажмите «Закончить занятие» — повторение будет назначено через {IntervalLabel(f.Id)}. Пока занятие не закончено, новый таймер не запущен.",$"Choose Finish session to schedule review in {IntervalLabel(f.Id)}. The next timer has not started yet."),16,Theme.Muted));
            body.Children.Add(Primary(Btn(s.Mode==Mode.Free?"Закончить тренировку":$"Закончить занятие · повторить через {IntervalLabel(f.Id)}",s.Mode==Mode.Free?"Finish practice":$"Finish session · review in {IntervalLabel(f.Id)}",()=>FinishStudy(s))));
            body.Children.Add(Text(T($"С первой попытки: {r.Cards.Count(c=>c.Errors==0)} / {r.Cards.Count}. Попыток: {r.Cards.Sum(c=>c.Attempts)}. Ошибок: {r.Cards.Sum(c=>c.Errors)}.",$"First try: {r.Cards.Count(c=>c.Errors==0)} / {r.Cards.Count}. Attempts: {r.Cards.Sum(c=>c.Attempts)}. Errors: {r.Cards.Sum(c=>c.Errors)}.")));
            int forgotten=E.State.Attempts.Count(a=>a.RoundId==r.Id&&a.Outcome==Outcome.DontRemember);body.Children.Add(Text(T($"Из ошибок «Не помню»: {forgotten}",$"Of these errors, I don't remember: {forgotten}"),14,Theme.Muted));
            body.Children.Add(Btn("Ещё круг","Another round",()=>{E.AnotherRound(s.Id);Render();}));
            foreach(var c in r.Cards.Where(c=>c.Errors>0).OrderByDescending(c=>c.Errors))body.Children.Add(Text(CardFormat.DisplayPair(c.Text)+T($" — ошибок: {c.Errors}",$" — errors: {c.Errors}"),16));
            return;
        }
        var current=r.Cards.Single(c=>c.CardId==s.CurrentCardId);
        body.Children.Add(Text(current.Text.AnswerLanguage=="en"?T("НАПИШИТЕ ПО-АНГЛИЙСКИ","TYPE THE ENGLISH ANSWER"):T("ВВЕДИТЕ ОТВЕТ · ","TYPE THE ANSWER · ")+StudyLanguages.Name(current.Text.AnswerLanguage,E.State.Settings.Language).ToUpperInvariant(),12,Theme.Muted));
        body.Children.Add(BigText(CardFormat.Display(current.Text.Russian),36));
        body.Children.Add(Text(StudyLanguages.Name(current.Text.QuestionLanguage,E.State.Settings.Language)+" → "+StudyLanguages.Name(current.Text.AnswerLanguage,E.State.Settings.Language),12,Theme.Muted));
        if(s.Phase==Phase.Question)
        {
            if(current.Text.Variants.Count>1){var hint=Text(T("У карточки несколько допустимых ответов. Введите один вариант, а не весь список.","This card accepts several alternatives. Enter one answer, not the whole list."),13,Theme.Muted);hint.Tag="answer-choice-hint";body.Children.Add(hint);}
            answerBox=new TextBox{Text=s.Draft,FontSize=24,Margin=new Thickness(0,14,0,18),MinHeight=58,FontFamily=Theme.Display};if(Theme.Display!=Theme.Font)answerBox.FontSize=32;body.Children.Add(answerBox);
            answerBox.TextChanged+=(_,_)=>{if(rendering)return;pendingDraft=answerBox.Text;pendingSession=s.Id;draftTimer.Stop();draftTimer.Start();};
            void Submit(bool forgotten){string answer=answerBox!.Text;draftTimer.Stop();E.Answer(s.Id,s.QuestionToken,answer,forgotten);pendingDraft=null;pendingSession=null;Render();}
            enterAction=Primary(Btn("Проверить  ↵","Check  ↵",()=>Submit(false)));body.Children.Add(Row(enterAction,Btn("Не помню","I don't remember",()=>Submit(true))));
            body.Children.Add(Text(current.Text.AnswerLanguage=="en"?T("Регистр и лишние пробелы не учитываются. Сокращения вроде I'm и I am равнозначны.","Case and extra spaces are ignored. Contractions such as I'm and I am are equivalent."):T("Регистр и лишние пробелы не учитываются. Буквы и диакритические знаки должны совпадать.","Case and extra spaces are ignored. Letters and diacritics must match."),13,Theme.Muted));
            Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>answerBox?.Focus());
        }
        else
        {
            var attempt=E.State.Attempts.Single(a=>a.Id==s.LastAttemptId);bool correct=attempt.Outcome==Outcome.Correct;
            var panel=new StackPanel{Margin=new Thickness(24)};
            panel.Children.Add(Text(correct?T("✓ Правильно","✓ Correct"):T("× Неправильно","× Incorrect"),28,correct?Theme.Good:Theme.Bad));
            if(correct&&current.Color!=CardColor.Green)panel.Children.Add(Text(T("Осталось закрепить ещё один раз.","One more correct answer needed."),18));
            if(current.Text.Variants.Count>1)
            {
                panel.Children.Add(Text(T("Допустимые ответы — достаточно одного:","Accepted answers — enter any one:"),15,Theme.Muted));
                foreach(var variant in current.Text.Variants)
                {
                    var accepted=BigText(variant.Answer,24);accepted.Tag="accepted-answer";panel.Children.Add(accepted);
                    if(!string.IsNullOrWhiteSpace(variant.Notes))panel.Children.Add(Text(CardFormat.Display(variant.Notes),14,Theme.Muted));
                }
            }
            else panel.Children.Add(BigText(CardFormat.DisplayPair(current.Text),24));
            panel.Children.Add(Text(T("Ваш ответ: ","Your answer: ")+(attempt.Outcome==Outcome.DontRemember?T("Не помню","I don't remember"):attempt.Answer),15,Theme.Muted));
            panel.Children.Add(Text(current.Color==CardColor.Red?T($"Красная · серия успехов {current.Streak} из 2",$"Red · correct streak {current.Streak} of 2"):ColorText(current.Color),14));
            body.Children.Add(new Border{Background=Theme.Surface,BorderBrush=correct?Theme.Good:Theme.Bad,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(Theme.Corner("panel")),Child=panel,Margin=new Thickness(0,8,0,18)});
            enterAction=Primary(Btn("Дальше  ↵","Next  ↵",()=>{E.Next(s.Id);Render();}));enterAction.HorizontalAlignment=HorizontalAlignment.Left;body.Children.Add(enterAction);Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>enterAction?.Focus());
        }
    }
    public void FlushDraft()
    {draftTimer.Stop();if(pendingSession is Guid id&&pendingDraft!=null){E.SaveDraft(id,pendingDraft);pendingDraft=null;pendingSession=null;}}
    private string ModeText(Mode mode)=>mode switch{Mode.Free=>T("Свободная тренировка","Free practice"),Mode.Initial=>T("Первичное занятие","Initial session"),_=>T("Повторение по расписанию","Scheduled review")};
    private string ColorText(CardColor color)=>color switch{CardColor.Green=>T("Зелёная · пройдена в этом круге","Green · complete in this round"),CardColor.Yellow=>T("Жёлтая · нужен один правильный ответ","Yellow · one correct answer needed"),CardColor.Red=>T("Красная · нужны два успеха подряд на эту карточку","Red · two consecutive successes on this card"),_=>T("Ещё не отвечали","Not answered yet")};
    private string LifeText(Life life)=>life switch{Life.Completed=>T("Завершён","Completed"),Life.Cancelled=>T("Отменён · ответы сохранены","Cancelled · answers retained"),_=>T("Не завершён","Unfinished")};
    private void HistoryPage()
    {
        var f=E.Folder(folderId!.Value);
        var body=new StackPanel();page.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var rows=E.Cards(f.Id).Select(c=>{var a=E.State.Attempts.Where(a=>a.CardId==c.Id).OrderByDescending(a=>a.At).ToList();return new{Card=c,All=a,Recent=a.Take(20).ToList()};}).OrderByDescending(x=>x.Recent.Count(a=>a.Outcome!=Outcome.Correct)).ToList();
        body.Children.Add(Text(T("Занятия и круги","Sessions and rounds"),22));
        foreach(var s in E.State.Sessions.Where(s=>s.FolderId==f.Id).OrderByDescending(s=>s.StartedAt))
        {
            body.Children.Add(Text(LocalTime(s.StartedAt)+" · "+ModeText(s.Mode)+" · "+LifeText(s.State),16));
            foreach(var r in E.State.Rounds.Where(r=>r.SessionId==s.Id))
            {
                var attempts=E.State.Attempts.Where(a=>a.RoundId==r.Id).ToList();
                var detail=new StackPanel();foreach(var a in attempts){var c=r.Cards.Single(c=>c.CardId==a.CardId);detail.Children.Add(Text(LocalTime(a.At)+" · "+CardFormat.DisplayPair(c.Text)+" · "+a.Answer+" · "+(a.Outcome==Outcome.Correct?T("Верно","Correct"):a.Outcome==Outcome.DontRemember?T("Не помню","I don't remember"):T("Ошибка","Incorrect")),13));}
                body.Children.Add(new Expander{Header=T($"Круг {r.Number}: {LifeText(r.State)} · попыток {attempts.Count}, ошибок {attempts.Count(a=>a.Outcome!=Outcome.Correct)}",$"Round {r.Number}: {LifeText(r.State)} · {attempts.Count} attempts, {attempts.Count(a=>a.Outcome!=Outcome.Correct)} errors"),Content=detail,Foreground=Theme.Text,Margin=new Thickness(0,5,0,14)});
            }
        }
    }
    private void SettingsPage()
    {
        Header(T("Настройки","Settings"),T("Ваш выбор сохраняется между запусками.","Your preferences are saved between launches."));
        var body=new StackPanel();var scroll=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};page.Children.Add(scroll);
        // A changed look builds the page again: stay at the setting that was clicked.
        double offset=settingsOffset;scroll.Loaded+=(_,_)=>{scroll.ScrollToVerticalOffset(offset);scroll.ScrollChanged+=(_,_)=>settingsOffset=scroll.VerticalOffset;};
        if(workspaceOpen)body.Children.Add(InputLanguagesPanel());
        body.Children.Add(AppearancePanel());
        var start=new CheckBox{Content=T("Запускать вместе с Windows в системном трее","Start in the system tray with Windows"),IsChecked=E.State.Settings.AutoStart};
        start.Click+=(_,_)=>Run(()=>{bool desired=start.IsChecked==true;app.SetAutoStart(desired);E.UpdateSettings(s=>s.AutoStart=desired);Render();});body.Children.Add(start);
        body.Children.Add(Text(app.IsAutoStartRegistered()?T("Запись автозапуска зарегистрирована. Windows может отключить её в настройках запуска.","Startup entry registered. Windows can disable it in startup settings."):T("Запись автозапуска не зарегистрирована.","Startup entry is not registered."),13,Theme.Muted));
        body.Children.Add(Text(T("Закрытие окна оставляет приложение в трее. «Выйти из приложения» полностью останавливает его. Во сне и при выключенном компьютере уведомления не приходят.","Closing the window keeps the app in the tray. Exit application stops it completely. Notifications are not delivered while the computer is asleep or off."),14,Theme.Muted));
        var notificationState=Text("",13,Theme.Muted);string NoticeStatus()=>T("Статус уведомлений Windows: ","Windows notification status: ")+app.NotificationSetting()+(app.NotificationStatus.Length>0?" · "+app.NotificationStatus:"");notificationState.Text=NoticeStatus();body.Children.Add(notificationState);liveTexts.Add((notificationState,NoticeStatus));
        body.Children.Add(Btn("Проверить уведомление","Test notification",()=>Dialogs.Info(this,T("Проверка уведомлений","Notification test"),app.CheckNotification())));
        if(app.NotificationStatus.Length>0)body.Children.Add(Text(T("Системные уведомления недоступны: ","System notifications unavailable: ")+app.NotificationStatus,14,Brushes.Orange));
        body.Children.Add(Text(T("Резервные копии","Backups"),20));
        body.Children.Add(Text(app.Database.DataDirectory,13,Theme.Muted));
        body.Children.Add(Row(Btn("Экспорт всех данных","Export all data",ExportBackup),Btn("Восстановить из файла","Restore from file",RestoreBackup)));
        body.Children.Add(Text(T("Перед изменениями сохраняются 10 последних автоматических копий. Копия на том же диске не защищает от потери диска.","The last 10 automatic pre-change backups are kept. Backups on the same disk do not protect against disk loss."),14,Theme.Muted));
        string dir=Path.Combine(app.Database.DataDirectory,"backups","auto");if(Directory.Exists(dir))foreach(var file in new DirectoryInfo(dir).GetFiles("*.education-backup").OrderByDescending(f=>f.Name))body.Children.Add(Btn(T("Восстановить: ","Restore: ")+file.LastWriteTime.ToString("dd.MM.yyyy HH:mm:ss"),T("Восстановить: ","Restore: ")+file.LastWriteTime.ToString("dd.MM.yyyy HH:mm:ss"),()=>RestoreFile(file.FullName)));
        body.Children.Add(Text(T("Проверка ответов","Answer matching"),20));body.Children.Add(Text(T("Регистр, лишние пробелы и вид апострофа не влияют на проверку. Для английских ответов обычные сокращения и полные формы равнозначны: I'm = I am, don't = do not, can't = cannot. Слова должны совпадать с сохранённым вариантом; опечатки, пропуски слов и пояснения в скобках не принимаются как альтернативы.","Case, extra spaces and apostrophe style do not affect matching. For English answers, common contractions and full forms are equivalent: I'm = I am, don't = do not, can't = cannot. Words must match a saved alternative; typos, missing words and parenthetical notes are not accepted as alternatives."),14,Theme.Muted));
        body.Children.Add(VersionPanel());
        body.Children.Add(Btn("Выйти из приложения","Exit application",app.Quit));
    }
    private new void Language(string value){E.UpdateSettings(s=>s.Language=value);app.BuildTray();Render();}
    private void ExportBackup()
    {
        string dir=Path.Combine(app.Database.DataDirectory,"backups","manual");Directory.CreateDirectory(dir);
        var dialog=new Microsoft.Win32.SaveFileDialog{Title=T("Экспорт всех данных","Export all data"),Filter="Education backup|*.education-backup",InitialDirectory=dir,FileName=$"Education-{DateTime.Now:yyyy-MM-dd-HHmm}.education-backup"};if(dialog.ShowDialog(this)==true){FlushDraft();app.Database.Export(dialog.FileName);Dialogs.Info(this,T("Копия сохранена","Backup saved"),dialog.FileName);}
    }
    private void RestoreBackup(){var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Education backup|*.education-backup"};if(dialog.ShowDialog(this)==true)RestoreFile(dialog.FileName);}
    private void RestoreFile(string file)
    {
        var summary=app.Database.InspectBackup(file);
        if(!Dialogs.Ask(this,T("Заменить все данные?","Replace all data?"),T($"Снимок: {LocalTime(summary.CreatedAt)}. Папок: {summary.Folders}, карточек: {summary.Cards}.\n\nТекущие данные будут заменены. Сначала создаётся автоматическая копия. Уже просроченные сроки восстановятся без повторной рассылки уведомлений.",$"Snapshot: {LocalTime(summary.CreatedAt)}. Folders: {summary.Folders}, cards: {summary.Cards}.\n\nCurrent data will be replaced after an automatic backup. Restored overdue dates will not generate another notification.")))return;
        FlushDraft();foreach(var f in E.State.Folders)app.RemoveNotifications(f.Id);app.Database.Restore(file,E.Now);E.Reload();Theme.Apply(E.State.Settings.Theme);ShowSpaces();
        try{app.SetAutoStart(E.State.Settings.AutoStart);}catch(Exception ex){app.Log(ex);Dialogs.Info(this,T("Данные восстановлены","Data restored"),T("Данные восстановлены, но Windows не удалось обновить автозапуск. ","Data was restored, but the Windows startup entry could not be updated. ")+ex.Message);}
        app.Tick();
    }
    private void OnClosing(object? sender,CancelEventArgs e)
    {
        if(app.Exiting)return;e.Cancel=true;
        Run(()=>{FlushDraft();if(!E.State.Settings.TrayExplained){Dialogs.Info(this,T("Приложение остаётся в трее","The app stays in the tray"),T("Занятие сохранено. Напоминания продолжают работать. Для полного выхода используйте меню значка рядом с часами → «Выйти из приложения».","Your session is saved. Reminders keep running. To exit completely, use the tray icon menu → Exit application."));E.UpdateSettings(s=>s.TrayExplained=true);}Hide();});
    }
    public void SmokeCheck()
    {
        EnterWorkspace(E.CurrentWorkspaceId);
        var f=E.CreateFolder("Smoke / Проверка");E.AddCards(f,[CardFormat.Parse("start / begin — начинать; приступать"),CardFormat.Parse("instead of — вместо"),CardFormat.Parse("compare — сравнивать")]);
        void Snapshot(string name,FrameworkElement? target=null)
        {
            target??=this;Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);target.UpdateLayout();var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(target);
            var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(app.Database.DataDirectory,name+".png"));png.Save(file);
        }
        foreach(string theme in new[]{"dark","light"})foreach(string language in new[]{"ru","en"})
        {E.UpdateSettings(s=>{s.Theme=theme;s.Language=language;});Theme.Apply(theme);foreach(string target in new[]{"home","settings","folder","statistics","sync"}){Navigate(target,f);UpdateLayout();if(ActualWidth<1)throw new InvalidOperationException("Window layout failed");Snapshot(theme+"-"+language+"-"+target);}statisticsRegistry=true;Render();Snapshot(theme+"-"+language+"-registry");statisticsRegistry=false;foreach(string tab in new[]{"hard","history"}){folderTab=tab;Navigate("folder",f);Snapshot(theme+"-"+language+"-"+tab);}folderTab="cards";}
        E.UpdateSettings(s=>{s.Theme="dark";s.Language="ru";});Theme.Apply("dark");ShowHome();UpdateLayout();
        static IEnumerable<DependencyObject> Descendants(DependencyObject parent){for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var descendant in Descendants(child))yield return descendant;}}
        var originalWidth=Width;var originalHeight=Height;
        foreach(double scale in new[]{1d,1.25,1.5,2d})
        {
            Width=900;Height=620;ShowStatistics();page.LayoutTransform=new ScaleTransform(scale,scale);UpdateLayout();
            var grid=Descendants(page).OfType<DataGrid>().Single();if(grid.ActualHeight<100||!double.IsFinite(grid.ActualHeight))throw new InvalidOperationException("Statistics table has no bounded viewport");Snapshot("statistics-small-scale-"+scale.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        page.LayoutTransform=Transform.Identity;Width=originalWidth;Height=originalHeight;
        var synthetic=Enumerable.Range(0,10000).Select(i=>new Card{FolderId=f,Text=CardFormat.Parse($"long English expression number {i} with extra words — длинный русский перевод карточки номер {i}")}).ToList();
        E.State.Cards.AddRange(synthetic);
        try{statisticsRegistry=true;ShowStatistics();UpdateLayout();var grid=Descendants(page).OfType<DataGrid>().Single();if(grid.Items.Count!=10003||Descendants(grid).OfType<DataGridRow>().Count()>100)throw new InvalidOperationException("Registry row virtualization failed");Snapshot("registry-10000");}
        finally{E.State.Cards.RemoveAll(c=>synthetic.Contains(c));statisticsRegistry=false;}
        ShowHome();UpdateLayout();
        var firstTile=Descendants(this).OfType<Button>().First(b=>Equals(b.Tag,"folder-tile"));var tileScale=(ScaleTransform)firstTile.RenderTransform;tileScale.ScaleX=tileScale.ScaleY=1.018;UpdateLayout();var viewport=Descendants(page).OfType<ScrollViewer>().First();var tileBounds=firstTile.TransformToAncestor(viewport).TransformBounds(new Rect(firstTile.RenderSize));if(tileBounds.Left<0||tileBounds.Top<0||tileBounds.Right>viewport.ActualWidth)throw new InvalidOperationException("Enlarged tile escapes viewport");Snapshot("glass-enlarged");tileScale.ScaleX=tileScale.ScaleY=1;
        ShowFolder(f);UpdateLayout();var menuButton=Descendants(this).OfType<Button>().Single(b=>b.Name=="FolderMenuButton");menuButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Snapshot("folder-menu",menuButton.ContextMenu);menuButton.ContextMenu.IsOpen=false;
        ShowFolder(f);UpdateLayout();var cardGrid=Descendants(this).OfType<DataGrid>().First();var checks=Descendants(cardGrid).OfType<CheckBox>().Take(2).ToList();if(checks.Count!=2)throw new InvalidOperationException("Selection checkboxes missing");foreach(var check in checks)check.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,true);if(cardGrid.SelectedItems.Count!=2)throw new InvalidOperationException("Multiple checkbox selection failed");Snapshot("selected-cards");
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>{var editor=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);Snapshot("card-editor",editor);Descendants(editor).OfType<Button>().Single(b=>Equals(b.Content,T("Сохранить","Save"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));});
        var original=E.Cards(f)[0].Text;var savedCard=CardEditor.Show(this,app,original);if(savedCard==null||CardFormat.DuplicateKey(savedCard)!=CardFormat.DuplicateKey(original))throw new InvalidOperationException("Card editor round trip failed");
        var id=E.Start(f,false);Navigate("study",f,id);Snapshot("question");var session=E.Session(id);E.Answer(id,session.QuestionToken,"wrong");Render();Snapshot("feedback");
        for(int guard=0;guard<30&&E.Session(id).Phase!=Phase.Results;guard++)
        {session=E.Session(id);if(session.Phase==Phase.Feedback)E.Next(id);else{var c=E.CurrentRound(session)!.Cards.Single(c=>c.CardId==session.CurrentCardId);E.Answer(id,session.QuestionToken,c.Text.Variants[0].Answer);}}
        Render();Snapshot("results");E.Finish(id);ShowFolder(f);Snapshot("scheduled");
        LibrarySmokeCheck((name,target)=>Snapshot(name,target));
        VisualRefreshSmoke((name,target)=>Snapshot(name,target));
        WorkspaceSmoke((name,target)=>Snapshot(name,target));
        AlternativesFeedbackSmoke((name,target)=>Snapshot(name,target));
        SmoothScrollSmoke((name,target)=>Snapshot(name,target));
        AppearanceSmoke((name,target)=>Snapshot(name,target));
        CardEditorSmoke((name,target)=>Snapshot(name,target));
        SyncSmoke((name,target)=>Snapshot(name,target));
        UpdateSmoke((name,target)=>Snapshot(name,target));
        TitleBarSmoke((name,target)=>Snapshot(name,target));
    }
    private sealed class CardRow(Card card){public Card Card=>card;public string English=>CardFormat.Display(card.Text.English);public string Russian=>CardFormat.Display(card.Text.Russian);}
    private sealed class CopyRow{public Card Card{get;set;}=null!;public string Folder{get;set;}="";public bool Include{get;set;}public string Pair=>CardFormat.DisplayPair(Card.Text);}
    private sealed record FolderOption(Guid Id,string Title);
}
