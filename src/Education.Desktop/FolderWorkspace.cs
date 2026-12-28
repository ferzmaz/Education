using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private Button NavButton(string label,string glyph,Action action,bool active=false,bool caps=false)
    {
        var row=new Grid();row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});row.ColumnDefinitions.Add(new ColumnDefinition());
        if(glyph.Length>0)row.Children.Add(new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=18,Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center});
        FrameworkElement text=caps?new TrackedText{Text=label,FontSize=Theme.Size(13.5),FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center}:new TextBlock{Text=label,Tag="nav-label",TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(text,1);row.Children.Add(text);
        var b=new Button{Content=row,HorizontalContentAlignment=HorizontalAlignment.Stretch,Background=active?Theme.Wash:Brushes.Transparent,BorderBrush=active?Theme.Accent:Brushes.Transparent,BorderThickness=new Thickness(active?3:0,0,0,0),Padding=new Thickness(10),Margin=new Thickness(0,0,8,10)};System.Windows.Automation.AutomationProperties.SetName(b,label);b.Click+=(_,_)=>Run(action);return b;
    }
    private void NewFolder()=>CreateLibraryItem();
    private Button Primary(Button b){b.Background=Theme.Text;b.Foreground=Theme.Background;return b;}
    private void HomePage()
    {
        LibraryPage(null);
    }
    private void FolderPage()
    {
        var f=E.Folder(folderId!.Value);
        LibraryBreadcrumb(f.Id);
        var heading=new DockPanel();var menu=Btn("•••","•••",()=>{});menu.ToolTip=T("Управление папкой","Manage folder");DockPanel.SetDock(menu,Dock.Right);heading.Children.Add(menu);var title=BigText(f.Name);heading.Children.Add(title);Top(heading);
        var context=new ContextMenu{Background=Theme.Surface,Foreground=Theme.Text};
        void Item(string ru,string en,Action action){var item=new MenuItem{Header=T(ru,en)};item.Click+=(_,_)=>Run(action);context.Items.Add(item);}
        Item("Переименовать","Rename",()=>{var name=Dialogs.Prompt(this,T("Название папки","Folder name"),f.Name);if(name!=null){E.Rename(f.Id,name);Render();}});
        Item(f.Paused?"Включить напоминания":"Пауза напоминаний",f.Paused?"Resume reminders":"Pause reminders",()=>{E.Pause(f.Id,!f.Paused);app.Tick();Render();});
        Item("Удалить папку","Delete folder",()=>{if(Dialogs.Ask(this,T("Удалить папку?","Delete folder?"),T($"«{f.Name}»: карточек {E.Cards(f.Id).Count}. Перед удалением сохранится резервная копия.",$"“{f.Name}”: {E.Cards(f.Id).Count} cards. A backup will be saved before deletion."))){E.DeleteFolder(f.Id);app.RemoveNotifications(f.Id);ShowHome();}});
        menu.Name="FolderMenuButton";menu.ContextMenu=context;menu.Click+=(_,_)=>{context.PlacementTarget=menu;context.IsOpen=true;};
        Top(Text(T($"Карточек: {E.Cards(f.Id).Count}",$"Cards: {E.Cards(f.Id).Count}"),13,Theme.Muted));
        var sessionPanel=new StackPanel();var status=Text(Status(f),14,Theme.Muted);sessionPanel.Children.Add(status);liveTexts.Add((status,()=>Status(E.Folder(f.Id))));
        bool Available()=>E.Cards(f.Id).Count>0&&(E.Active(f.Id,false)!=null||E.Folder(f.Id).DueAt==null||E.Folder(f.Id).DueAt<=E.Now);
        var actions=new WrapPanel();if(E.Active(f.Id,false) is Session unfinished&&E.CanFinish(unfinished))actions.Children.Add(Primary(Btn($"Закончить · повторить через {IntervalLabel(f.Id)}",$"Finish · review in {IntervalLabel(f.Id)}",()=>FinishStudy(unfinished))));var planned=Btn(E.Active(f.Id,false)!=null?"Продолжить занятие":"Начать занятие",E.Active(f.Id,false)!=null?"Resume session":"Start session",()=>OpenSession(f.Id,false),Available());if(!actions.Children.OfType<Button>().Any())Primary(planned);actions.Children.Add(planned);liveButtons.Add((planned,Available));actions.Children.Add(Btn(E.Active(f.Id,true)!=null?"Продолжить свободную":"Свободная тренировка",E.Active(f.Id,true)!=null?"Resume free practice":"Free practice",()=>OpenSession(f.Id,true),E.Cards(f.Id).Count>0));sessionPanel.Children.Add(actions);Top(Theme.Panel(sessionPanel));
        var tabs=new List<(Button,bool)>();foreach(var tab in new[]{("cards","Карточки","Cards"),("hard","Трудные слова","Difficult words"),("history","История","History")})
        {var b=Btn(tab.Item2,tab.Item3,()=>{folderTab=tab.Item1;Render();});tabs.Add((b,folderTab==tab.Item1));}Top(Segments(tabs.ToArray()));
        if(folderTab=="history"){HistoryPage();return;}
        var rows=E.Cards(f.Id).Select(c=>new CardRow(c)).ToList();
        if(folderTab=="hard")rows=rows.Where(r=>E.State.Attempts.Any(a=>a.CardId==r.Card.Id&&a.Outcome!=Outcome.Correct)).OrderByDescending(r=>E.State.Attempts.Count(a=>a.CardId==r.Card.Id&&a.Outcome!=Outcome.Correct)).ToList();
        var grid=CardGrid();grid.ItemsSource=rows;Theme.StyleCardList(grid);SmoothWheelScroll.Enable(grid);
        var checkFactory=new FrameworkElementFactory(typeof(CheckBox));checkFactory.SetBinding(ToggleButton.IsCheckedProperty,new Binding("IsSelected"){RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(DataGridRow),1),Mode=BindingMode.TwoWay});checkFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);checkFactory.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);checkFactory.SetValue(System.Windows.Automation.AutomationProperties.NameProperty,T("Выбрать карточку","Select card"));
        checkFactory.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new MouseButtonEventHandler((sender,args)=>{args.Handled=true;var check=(CheckBox)sender;check.SetCurrentValue(ToggleButton.IsCheckedProperty,check.IsChecked!=true);}));
        grid.Columns.Insert(0,new DataGridTemplateColumn{Header="",Width=52,CellTemplate=new DataTemplate{VisualTree=checkFactory}});
        if(folderTab=="hard"){var errorColumn=new DataGridTextColumn{Header=T("Ошибки","Errors"),Width=80,Binding=new Binding("Card.Id"){Converter=new ErrorCountConverter(E)}};grid.Columns.Add(errorColumn);}
        var editFactory=new FrameworkElementFactory(typeof(Button));
        editFactory.SetValue(ContentControl.ContentProperty,"\uE70F");
        editFactory.SetValue(Control.FontFamilyProperty,new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"));
        editFactory.SetValue(Control.FontSizeProperty,15d);
        editFactory.SetValue(FrameworkElement.WidthProperty,34d);
        editFactory.SetValue(FrameworkElement.HeightProperty,34d);
        editFactory.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,12,0));
        editFactory.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        editFactory.SetValue(Control.PaddingProperty,new Thickness(0));
        editFactory.SetValue(Control.BackgroundProperty,Brushes.Transparent);
        editFactory.SetValue(Control.BorderBrushProperty,Brushes.Transparent);
        editFactory.SetValue(Control.ForegroundProperty,Theme.Muted);
        editFactory.SetValue(FrameworkElement.ToolTipProperty,T("Изменить карточку","Edit card"));
        editFactory.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,_)=>Run(()=>{if(((FrameworkElement)s).DataContext is CardRow r)EditCard(f.Id,r.Card);})));
        grid.Columns.Add(new DataGridTemplateColumn{Width=58,CellTemplate=new DataTemplate{VisualTree=editFactory}});
        var tools=new WrapPanel{Margin=new Thickness(0,10,0,4)};tools.Children.Add(Primary(Btn("+ Карточка","+ Card",()=>EditCard(f.Id,null))));tools.Children.Add(Btn("Вставить список","Paste list",()=>Import(f.Id)));tools.Children.Add(Btn("Список в буфер","Copy text",()=>{var selected=grid.SelectedItems.Cast<CardRow>().Select(r=>r.Card).ToList();System.Windows.Clipboard.SetText(string.Join(Environment.NewLine,(selected.Count>0?selected:E.Cards(f.Id)).Select(c=>CardFormat.Export(c.Text))));}));Top(tools);
        var search=new TextBox{Height=44,Padding=new Thickness(10,4,10,4),Margin=new Thickness(0,0,0,12),ToolTip=T("Найти карточку","Find card")};Top(Label(T("Найти карточку","Find card")));Top(search);search.TextChanged+=(_,_)=>grid.ItemsSource=rows.Where(r=>r.English.Contains(search.Text,StringComparison.OrdinalIgnoreCase)||r.Russian.Contains(search.Text,StringComparison.OrdinalIgnoreCase)).ToList();
        var bulk=new WrapPanel{Background=Theme.Wash,Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,12)};var count=Text("",13);count.Margin=new Thickness(12);bulk.Children.Add(count);bulk.Children.Add(Btn("Копировать в папку","Copy to folder",()=>CopyDialog(f.Id,grid.SelectedItems.Cast<CardRow>().Select(r=>r.Card).ToList())));bulk.Children.Add(Btn("Удалить выбранные","Delete selected",()=>{var ids=grid.SelectedItems.Cast<CardRow>().Select(r=>r.Card.Id).ToList();if(ids.Count>0&&ConfirmChange(f.Id,T($"Удалить карточек: {ids.Count}?",$"Delete {ids.Count} cards?"))){E.DeleteCards(f.Id,ids);if(E.Folder(f.Id).DueAt==null)app.RemoveNotifications(f.Id);Render();}}));bulk.Children.Add(Btn("Снять выделение","Clear selection",()=>grid.UnselectAll()));Top(bulk);
        grid.SelectionChanged+=(_,_)=>{bulk.Visibility=grid.SelectedItems.Count>0?Visibility.Visible:Visibility.Collapsed;count.Text=T($"Выбрано: {grid.SelectedItems.Count}",$"Selected: {grid.SelectedItems.Count}");};grid.MouseDoubleClick+=(_,_)=>Run(()=>{if(grid.SelectedItem is CardRow r)EditCard(f.Id,r.Card);});
        if(rows.Count==0){Top(Text(folderTab=="hard"?T("Пока нет слов с ошибками.","No difficult words yet."):T("Добавьте первую карточку или вставьте список.","Add your first card or paste a list."),16,Theme.Muted));}
        page.Children.Add(grid);
    }
    private sealed class ErrorCountConverter(Engine engine):IValueConverter
    {public object Convert(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)=>engine.State.Attempts.Count(a=>a.CardId==(Guid)value&&a.Outcome!=Outcome.Correct);public object ConvertBack(object value,Type targetType,object parameter,System.Globalization.CultureInfo culture)=>throw new NotSupportedException();}
}
