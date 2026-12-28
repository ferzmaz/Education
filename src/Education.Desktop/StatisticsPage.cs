using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private Guid? statisticsFolder;
    private bool statisticsRegistry,statisticsMonth;
    private DateOnly statisticsAnchor=DateOnly.FromDateTime(DateTime.Now);
    private Mastery? statisticsStatus;
    private string statisticsSearch="";
    private string MasteryLabel(Mastery status,bool folder=false)=>status switch
    {Mastery.Learned=>folder?T("Выучена","Learned"):T("Выучено","Learned"),Mastery.Refresh=>T("Нужно освежить","Needs review"),_=>T("Изучается","Learning")};
    private string Series(MasteryProgress p)=>p.AchievedInCycle?"—":$"{p.Streak}/2";
    private CultureInfo StatisticsCulture=>CultureInfo.GetCultureInfo(E.State.Settings.Language=="en"?"en-GB":"ru-RU");
    private Button Choice(string text,IEnumerable<(string Label,Action Action)> choices)
    {
        var button=Btn(text,text,()=>{});var menu=new ContextMenu();foreach(var choice in choices){var item=new MenuItem{Header=choice.Label};item.Click+=(_,_)=>Run(choice.Action);menu.Items.Add(item);}button.Click+=(_,_)=>{menu.PlacementTarget=button;menu.IsOpen=true;};return button;
    }
    private void StatisticsPage()
    {
        var reader=E.Statistics;
        Header(T("Ваш прогресс","Your progress"),T("Первые достижения по дням. Текущее освоение — отдельно.","First achievements by day. Current mastery is shown separately."));
        var choices=new List<(string,Action)>{(T("Все папки","All folders"),()=>{statisticsFolder=null;Render();})};
        foreach(var f in E.WorkspaceFolders){var id=f.Id;choices.Add((FolderLabel(f.Id)+(f.Deleted?T(" (удалена)"," (deleted)"):""),()=>{statisticsFolder=id;Render();}));}
        var selected=E.WorkspaceFolders.FirstOrDefault(f=>f.Id==statisticsFolder);
        Top(Choice(selected==null?T("Все папки","All folders"):FolderLabel(selected.Id)+(selected.Deleted?T(" (удалена)"," (deleted)"):""),choices));
        var summary=reader.Summary(statisticsFolder);var metrics=new Grid();for(int i=0;i<3;i++)metrics.ColumnDefinitions.Add(new());
        void Metric(int column,string title,string number,string caption){var p=new StackPanel();p.Children.Add(Text(title,13,Theme.Muted));var value=BigText(number,27);p.Children.Add(value);p.Children.Add(Text(caption,12,Theme.Muted));var panel=Theme.Panel(p);panel.Padding=new Thickness(16);panel.Margin=new Thickness(0,0,12,12);Grid.SetColumn(panel,column);metrics.Children.Add(panel);}
        Metric(0,T("Выучено папок сейчас","Folders learned now"),$"{summary.LearnedFolders} / {summary.TotalFolders}",T("Непустые действующие папки","Active, nonempty folders"));
        Metric(1,T("Выучено карточек сейчас","Cards learned now"),$"{summary.LearnedCards} / {summary.TotalCards}",T("Слова и выражения","Words and expressions"));
        Metric(2,T("Нужно освежить","Needs review"),summary.RefreshCards.ToString(),T("Карточек","Cards"));Top(metrics);
        if(E.CurrentWorkspaceId==Workspace.LegacyId&&E.State.Statistics.LegacyTimeZone.Length>0)
        {
            var stats=E.State.Statistics;var message=stats.MigrationIssues.Count>0?T($"Старая история восстановлена частично: полностью {stats.RecoveredFull}, частично {stats.RecoveredPartial}, пропущено {stats.RecoveredSkipped}.",$"Legacy history: {stats.RecoveredFull} full, {stats.RecoveredPartial} partial, {stats.RecoveredSkipped} skipped submissions."):T($"Восстановлено занятий: {stats.RecoveredFull}.",$"Recovered submissions: {stats.RecoveredFull}.");
            var note=Btn(message,message,()=>Dialogs.Info(this,T("Восстановление истории","History recovery"),T("Для старых дат использован часовой пояс Windows: ","Legacy dates use the Windows time zone: ")+stats.LegacyTimeZone+"\n\n"+string.Join("\n",stats.MigrationIssues.Select(TranslateStatisticsIssue))));note.FontSize=12;Top(note);
        }
        var tabs=Segments((Btn("Обзор","Overview",()=>{statisticsRegistry=false;Render();}),!statisticsRegistry),(Btn("Реестр карточек","Card registry",()=>{statisticsRegistry=true;Render();}),statisticsRegistry));
        Top(tabs);
        if(statisticsRegistry){page.Children.Remove(tabs);StatisticsRegistry(reader,tabs);return;}
        var today=DateOnly.FromDateTime(DateTime.Now);var (start,end)=StatisticsReader.Period(statisticsAnchor,statisticsMonth);var current=StatisticsReader.Period(today,statisticsMonth).Start;
        var controls=new WrapPanel();
        var week=Btn("Неделя","Week",()=>{statisticsMonth=false;statisticsAnchor=today;Render();});var month=Btn("Месяц","Month",()=>{statisticsMonth=true;statisticsAnchor=today;Render();});var range=Segments((week,!statisticsMonth),(month,statisticsMonth));range.Margin=new Thickness(0,0,12,8);controls.Children.Add(range);
        controls.Children.Add(Btn("←","←",()=>{statisticsAnchor=statisticsMonth?start.AddMonths(-1):start.AddDays(-7);Render();}));
        var period=Text(statisticsMonth?start.ToString("MMMM yyyy",StatisticsCulture):$"{start.ToString("dd MMM",StatisticsCulture)} — {end.ToString("dd MMM yyyy",StatisticsCulture)}",14);period.Margin=new Thickness(6,9,14,0);controls.Children.Add(period);
        controls.Children.Add(Btn("→","→",()=>{statisticsAnchor=statisticsMonth?start.AddMonths(1):start.AddDays(7);Render();},start<current));controls.Children.Add(Btn("Текущий период","Current period",()=>{statisticsAnchor=today;Render();}));Top(controls);
        var days=reader.Days(start,end,today,statisticsFolder);var chartGrid=new Grid();chartGrid.ColumnDefinitions.Add(new());chartGrid.ColumnDefinitions.Add(new());chartGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});chartGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var details=Text(T("Выберите день: мышью или стрелками на графике.","Select a day with the mouse or arrow keys on a chart."),12,Theme.Muted);
        Border Chart(bool folders)
        {
            var body=new StackPanel();var heading=new DockPanel();var amount=Text("+"+days.Sum(d=>(folders?d.Folders:d.Cards)??0),19,Theme.Accent);DockPanel.SetDock(amount,Dock.Right);heading.Children.Add(amount);heading.Children.Add(Text(folders?T("Выучено папок","Folders learned"):T("Выучено карточек","Cards learned"),18));body.Children.Add(heading);body.Children.Add(Text(T("Впервые за каждый день","First achievements each day"),12,Theme.Muted));
            var chart=new AchievementChart(days,folders,StatisticsCulture,T("Выучено папок","Folders learned"),T("Выучено карточек","Cards learned"),T("Будущий день","Future day"));chart.DaySelected+=d=>details.Text=chart.Description(d);body.Children.Add(chart);var panel=Theme.Panel(body);panel.Margin=new Thickness(0,0,12,10);panel.Padding=new Thickness(14);return panel;
        }
        var left=Chart(true);var right=Chart(false);chartGrid.Children.Add(left);chartGrid.Children.Add(right);
        chartGrid.SizeChanged+=(_,_)=>{bool wide=chartGrid.ActualWidth>=760;Grid.SetColumn(right,wide?1:0);Grid.SetRow(right,wide?0:1);Grid.SetColumnSpan(left,wide?1:2);Grid.SetColumnSpan(right,wide?1:2);};
        Top(chartGrid);Top(details);
        Top(Text(T("Папки · состояние сейчас (Enter — фильтр)","Folders · current state (Enter to filter)"),16));
        var rows=E.WorkspaceFolders.Where(f=>!f.Deleted&&(!statisticsFolder.HasValue||f.Id==statisticsFolder)).Select(f=>
        {
            var p=reader.Folder(f.Id);var counts=reader.Summary(f.Id);var rate=reader.LastRate(f.Id);
            string interval=f.CompletedSessions==0?T("Первичное занятие","Initial session"):IntervalText(Engine.Intervals[(int)Math.Min(f.CompletedSessions-1,6)]);
            return new StatisticsFolderRow(f.Id,FolderLabel(f.Id),MasteryLabel(p.Status,true),Series(p),$"{counts.LearnedCards}/{counts.TotalCards} · {(counts.TotalCards==0?0:100d*counts.LearnedCards/counts.TotalCards):0.#}%",rate.Rate.HasValue?$"{rate.Rate:0.#}%":T("Нет данных","No data"),rate.Delta.HasValue?$"{rate.Delta:+0.#;-0.#;0} "+T("п.п.","pp"):"—",interval,f.Paused?T("Напоминания на паузе","Reminders paused"):ShortStatus(f),TranslateStatisticsIssue(rate.Reason));
        }).ToList();
        var table=StatisticsGrid();table.ItemsSource=rows;
        Column(table,T("Папка","Folder"),"Name",170);Column(table,T("Статус","Status"),"Status",135);Column(table,T("Серия","Streak"),"Series",65);Column(table,T("Карточки","Cards"),"Cards",115);Column(table,T("Последняя сдача","Last submission"),"Rate",155);Column(table,T("Изменение","Change"),"Delta",105);Column(table,T("Интервал","Interval"),"Interval",95);Column(table,T("Следующий срок","Next review"),"Due",185);
        var rowStyle=new Style(typeof(DataGridRow),table.RowStyle);rowStyle.Setters.Add(new Setter(ToolTipProperty,new Binding("Reason")));table.RowStyle=rowStyle;
        void Filter(){if(table.SelectedItem is StatisticsFolderRow r){statisticsFolder=r.Id;Render();}}
        table.MouseDoubleClick+=(_,_)=>Filter();table.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Filter();}};StatisticsLayout(table);
    }
    private string IntervalText(TimeSpan interval)=>interval.TotalDays>=1?T($"{interval.TotalDays:0} дн.",$"{interval.TotalDays:0} days"):interval.TotalHours>=1?T($"{interval.TotalHours:0} ч.",$"{interval.TotalHours:0} hours"):T($"{interval.TotalMinutes:0} мин.",$"{interval.TotalMinutes:0} min");
    private string TranslateStatisticsIssue(string issue)
    {
        int separator=issue.IndexOf(": ",StringComparison.Ordinal);if(separator>=0)issue=issue[(separator+2)..];
        if(E.State.Settings.Language=="en")return issue;
        return issue.Replace("No submissions","Нет завершённых сдач").Replace("No complete round","Нет полного круга").Replace("Missing finish time","Не сохранено время завершения").Replace("Incomplete or inconsistent attempts","Попытки неполны или противоречивы").Replace("Ambiguous first attempt order","Порядок первых попыток неоднозначен").Replace("Version or presence at finish cannot be confirmed","Версию или наличие карточки на завершение нельзя подтвердить").Replace("Current full composition cannot be confirmed","Полный актуальный состав на завершение нельзя подтвердить").Replace("Additions before migration are unknown; exact counting starts at migration","Прежнее количество добавлений неизвестно; точный отсчёт начат с миграции");
    }
    private DataGrid StatisticsGrid()=>new(){IsReadOnly=true,SelectionMode=DataGridSelectionMode.Single,SelectionUnit=DataGridSelectionUnit.FullRow,MinRowHeight=48,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private void StatisticsLayout(DataGrid table,UIElement? tools=null)
    {
        // Keep the grid bounded so row virtualization works even with many cards.
        var header=new StackPanel();var children=page.Children.Cast<UIElement>().ToArray();page.Children.Clear();
        foreach(var child in children)header.Children.Add(child);
        var layout=new Grid();layout.RowDefinitions.Add(new(){Height=new GridLength(statisticsRegistry?1:3,GridUnitType.Star)});
        if(tools!=null){layout.RowDefinitions.Add(new(){Height=GridLength.Auto});Grid.SetRow(tools,1);layout.Children.Add(tools);}
        layout.RowDefinitions.Add(new(){Height=new GridLength(statisticsRegistry?2:1,GridUnitType.Star),MinHeight=120});
        layout.Children.Add(new ScrollViewer{Content=header,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        Grid.SetRow(table,tools==null?1:2);layout.Children.Add(table);page.Children.Add(layout);
    }
    private static void Column(DataGrid grid,string label,string property,double width)=>grid.Columns.Add(new DataGridTextColumn{Header=label,Binding=new Binding(property),Width=width,ElementStyle=new Style(typeof(TextBlock)){Setters={new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap),new Setter(FrameworkElement.MarginProperty,new Thickness(8,5,8,5))}}});
    private void StatisticsRegistry(StatisticsReader reader,UIElement tabs)
    {
        var tools=new StackPanel();tools.Children.Add(tabs);
        var states=new List<(string,Action)>{(T("Все состояния","All states"),()=>{statisticsStatus=null;Render();})};foreach(var value in Enum.GetValues<Mastery>()){var v=value;states.Add((MasteryLabel(v),()=>{statisticsStatus=v;Render();}));}
        tools.Children.Add(Choice(statisticsStatus.HasValue?MasteryLabel(statisticsStatus.Value):T("Все состояния","All states"),states));
        tools.Children.Add(Label(T("Поиск по ответам и вопросам","Search answers and prompts")));var search=new TextBox{Text=statisticsSearch,Margin=new Thickness(0,0,0,10)};tools.Children.Add(search);
        var folderIds=E.WorkspaceFolders.Where(f=>!f.Deleted&&(!statisticsFolder.HasValue||f.Id==statisticsFolder)).Select(f=>f.Id).ToHashSet();
        var names=E.WorkspaceFolders.ToDictionary(f=>f.Id,f=>FolderLabel(f.Id));
        var rows=E.State.Cards.Where(c=>!c.Deleted&&folderIds.Contains(c.FolderId)).Select(c=>new StatisticsCardRow(c,string.Join(" / ",c.Text.Variants.Select(v=>v.Answer)),c.Text.Russian,names[c.FolderId],MasteryLabel(reader.Card(c.Id).Status))).ToList();
        var table=StatisticsGrid();Column(table,T("Ответы","Answers"),"English",230);Column(table,T("Вопрос","Prompt"),"Russian",230);Column(table,T("Папка","Folder"),"Folder",170);Column(table,T("Статус","Status"),"Status",150);
        var count=Text("",12,Theme.Muted);tools.Children.Add(count);
        void Filter(){var query=statisticsSearch.Trim();var filtered=rows.Where(r=>(!statisticsStatus.HasValue||reader.Card(r.Card.Id).Status==statisticsStatus.Value)&&(r.English.Contains(query,StringComparison.OrdinalIgnoreCase)||r.Russian.Contains(query,StringComparison.OrdinalIgnoreCase))).ToList();table.ItemsSource=filtered;count.Text=T($"Найдено карточек: {filtered.Count}. Enter — подробности.",$"{filtered.Count} cards found. Enter for details.");}
        var debounce=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};debounce.Tick+=(_,_)=>{debounce.Stop();Filter();};search.TextChanged+=(_,_)=>{statisticsSearch=search.Text;debounce.Stop();debounce.Start();};search.Unloaded+=(_,_)=>debounce.Stop();Filter();
        void Detail(){if(table.SelectedItem is not StatisticsCardRow r)return;var p=reader.Card(r.Card.Id);Dialogs.Info(this,r.English,$"{r.Russian}\n{r.Folder}\n{r.Status}\n"+T("Серия: ","Streak: ")+Series(p)+"\n"+T("Первое достижение: ","First achievement: ")+(p.FirstDay??T("Пока нет","Not yet")));}
        table.MouseDoubleClick+=(_,_)=>Detail();table.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Detail();}};StatisticsLayout(table,tools);
    }
    private sealed record StatisticsFolderRow(Guid Id,string Name,string Status,string Series,string Cards,string Rate,string Delta,string Interval,string Due,string Reason);
    private sealed record StatisticsCardRow(Card Card,string English,string Russian,string Folder,string Status);
}
