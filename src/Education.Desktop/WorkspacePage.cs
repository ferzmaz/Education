using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private string WorkspaceTitle(Workspace workspace)=>workspace.Id==Workspace.LegacyId&&workspace.Name=="Английский"?T("Английский","English"):workspace.Name;
    private void ResetWorkspaceView()
    {
        folderId=null;sessionId=null;topicId=null;folderTab="cards";libraryScroll=null;
        revealedDropTargets.Clear();
        statisticsFolder=null;statisticsRegistry=false;statisticsSearch="";statisticsStatus=null;
        statisticsAnchor=DateOnly.FromDateTime(DateTime.Now);
    }
    public void ShowSpaces()
    {FlushDraft();workspaceOpen=false;ResetWorkspaceView();screen="spaces";Render();}
    private void EnterWorkspace(Guid id)
    {FlushDraft();E.SelectWorkspace(id);ResetWorkspaceView();workspaceOpen=true;screen="home";Render();}
    private static ComboBox LanguagePicker(string selected,string ui)
    {
        var picker=new ComboBox{ItemsSource=StudyLanguages.Codes.Select(code=>new LanguageOption(code,StudyLanguages.Name(code,ui))).ToList(),DisplayMemberPath="Title",SelectedValuePath="Code",SelectedValue=selected,MinWidth=160,MinHeight=42,FontSize=Theme.Size(14),Margin=new Thickness(0,0,12,12)};
        picker.Foreground=Theme.Text;picker.Background=Theme.Surface;picker.BorderBrush=Theme.Line;
        picker.Resources["PickerSurface"]=Theme.Surface;picker.Resources["PickerLine"]=Theme.Line;picker.Resources["PickerAccent"]=Theme.Accent;picker.Resources["PickerWash"]=Theme.Wash;
        picker.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ComboBox">
              <Grid><ToggleButton x:Name="PickerToggle" Focusable="False" ClickMode="Press" IsChecked="{Binding IsDropDownOpen,Mode=TwoWay,RelativeSource={RelativeSource TemplatedParent}}" Background="{TemplateBinding Background}" Foreground="{TemplateBinding Foreground}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1">
                <ToggleButton.Template><ControlTemplate TargetType="ToggleButton"><Border x:Name="Face" CornerRadius="10" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1"><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Face" Property="BorderBrush" Value="{DynamicResource PickerAccent}"/></Trigger><Trigger Property="IsChecked" Value="True"><Setter TargetName="Face" Property="BorderBrush" Value="{DynamicResource PickerAccent}"/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
                <Grid Margin="12,8"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="24"/></Grid.ColumnDefinitions><ContentPresenter Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}" VerticalAlignment="Center"/><TextBlock Grid.Column="1" Text="⌄" Margin="10,0,0,0" VerticalAlignment="Center"/></Grid>
              </ToggleButton>
              <Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" AllowsTransparency="True" Focusable="False" PopupAnimation="Fade"><Border MinWidth="{Binding ActualWidth,ElementName=PickerToggle}" MaxHeight="240" Padding="5" CornerRadius="12" BorderThickness="1" BorderBrush="{DynamicResource PickerLine}" Background="{DynamicResource PickerSurface}"><ScrollViewer CanContentScroll="True" VerticalScrollBarVisibility="Auto"><ItemsPresenter/></ScrollViewer></Border></Popup>
              </Grid><ControlTemplate.Triggers><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="PickerToggle" Property="BorderBrush" Value="{DynamicResource PickerAccent}"/></Trigger></ControlTemplate.Triggers>
            </ControlTemplate>
            """);
        var item=new Style(typeof(ComboBoxItem));item.Setters.Add(new Setter(Control.ForegroundProperty,Theme.Text));item.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(10,8,10,8)));
        item.Setters.Add(new Setter(Control.TemplateProperty,(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ComboBoxItem"><Border x:Name="Row" Background="Transparent" CornerRadius="8" Padding="{TemplateBinding Padding}"><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Row" Property="Background" Value="{DynamicResource PickerWash}"/></Trigger><Trigger Property="IsSelected" Value="True"><Setter TargetName="Row" Property="Background" Value="{DynamicResource PickerWash}"/></Trigger></ControlTemplate.Triggers></ControlTemplate>
            """)));picker.ItemContainerStyle=item;
        return picker;
    }
    private sealed record LanguageOption(string Code,string Title){public override string ToString()=>Title;}
    private Border InputLanguagesPanel()
    {
        var pair=E.CurrentWorkspace.InputLanguages;var panel=new StackPanel();
        panel.Children.Add(Text(T("Языки ввода карточек","Card input languages"),20));
        panel.Children.Add(Text(WorkspaceTitle(E.CurrentWorkspace),13,Theme.Accent));
        panel.Children.Add(Text(T("Выбор применяется к новым карточкам и вставляемым спискам. У сохранённых карточек остаются собственные языки, направление и прогресс.","Used for new cards and pasted lists. Existing cards keep their own languages, direction and progress."),14,Theme.Muted));
        var question=LanguagePicker(pair.Question,E.State.Settings.Language);var answer=LanguagePicker(pair.Answer,E.State.Settings.Language);
        var row=new WrapPanel();var q=new StackPanel();q.Children.Add(Text(T("Язык вопроса","Prompt language"),13));q.Children.Add(question);row.Children.Add(q);var a=new StackPanel();a.Children.Add(Text(T("Язык ответа","Answer language"),13));a.Children.Add(answer);row.Children.Add(a);panel.Children.Add(row);
        var feedback=Text("",13,Theme.Accent);
        var save=Btn("Сохранить языки ввода","Save input languages",()=>
        {
            E.UpdateInputLanguages(new(){Question=(string)question.SelectedValue,Answer=(string)answer.SelectedValue});
            feedback.Text=T("Сохранено. Следующие карточки будут использовать выбранную пару.","Saved. New cards will use this language pair.");
        });save.HorizontalAlignment=HorizontalAlignment.Left;panel.Children.Add(save);panel.Children.Add(feedback);return Theme.Panel(panel);
    }
    private void RenderWorkspaceLobby()
    {
        layout=new Grid();layout.RowDefinitions.Add(new(){Height=new GridLength(86)});layout.RowDefinitions.Add(new());Content=layout;ApplyScale();
        var top=new DockPanel{Margin=new Thickness(28,12,28,12)};var logo=BigText("education",29);logo.FontWeight=FontWeights.ExtraBold;top.Children.Add(logo);
        var controls=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};if(app.Trial)controls.Children.Add(TrialMark());
        controls.Children.Add(Caps(Btn("Пространства","Workspaces",ShowSpaces)));controls.Children.Add(Caps(Btn("Синхронизация","Sync",OpenSync)));controls.Children.Add(Caps(Btn("Настройки","Settings",()=>{settingsOffset=0;screen="settings";Render();})));DockPanel.SetDock(controls,Dock.Right);top.Children.Insert(0,controls);
        layout.Children.Add(new Border{Background=Theme.Surface,BorderBrush=Theme.Line,BorderThickness=new Thickness(0,0,0,1),Child=top});
        backdrop=new Grid{Background=Theme.Background,IsHitTestVisible=false,ClipToBounds=true};Theme.AddPattern(backdrop);Grid.SetRow(backdrop,1);layout.Children.Add(backdrop);
        page=new DockPanel{Margin=new Thickness(40,30,40,24)};Grid.SetRow(page,1);layout.Children.Add(page);
        storage=Text("",13,Brushes.Orange);storage.Visibility=Visibility.Collapsed;Top(storage);
        if(screen=="settings"){SettingsPage();return;}
        if(screen=="sync"){SyncPage();return;}
        var update=UpdatePlace();update.MaxWidth=320;update.HorizontalAlignment=HorizontalAlignment.Left;DockPanel.SetDock(update,Dock.Bottom);page.Children.Add(update);
        Header(T("Ваши пространства","Your workspaces"),T("Выберите, что будете изучать сегодня.","Choose what you would like to study today."));
        Top(Text(T("У каждого пространства свои материалы, занятия и статистика.","Each workspace has its own materials, sessions and statistics."),14,Theme.Muted));
        var tiles=new WrapPanel{Margin=new Thickness(0,12,0,0)};
        foreach(var workspace in E.State.Workspaces)
        {
            var body=new StackPanel{Margin=new Thickness(26)};
            body.Children.Add(new TextBlock{Text="\uE8F1",FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=32,Foreground=Theme.Accent,Margin=new Thickness(0,0,0,20)});
            var name=BigText(WorkspaceTitle(workspace),26);body.Children.Add(name);
            body.Children.Add(Text(T("Открыть пространство →","Open workspace →"),14,Theme.Muted));
            var tile=Btn("","",()=>EnterWorkspace(workspace.Id));tile.Tag="workspace-tile";tile.Content=FrostedSurface.Create(body,backdrop);tile.Padding=new Thickness(0);tile.MinHeight=225;tile.HorizontalContentAlignment=HorizontalAlignment.Stretch;tile.VerticalContentAlignment=VerticalAlignment.Stretch;tile.Background=Brushes.Transparent;
            var menu=new ContextMenu();var rename=new MenuItem{Header=T("Переименовать","Rename")};rename.Click+=(_,_)=>Run(()=>{var text=Dialogs.Prompt(this,T("Название пространства","Workspace name"),workspace.Name);if(text!=null){E.RenameWorkspace(workspace.Id,text);Render();}});menu.Items.Add(rename);tile.ContextMenu=menu;
            tiles.Children.Add(new Border{Child=tile,Margin=new Thickness(0,0,20,20),Padding=new Thickness(3)});
        }
        var add=Btn("+ Создать пространство","+ Create workspace",CreateWorkspaceDialog);add.MinHeight=225;add.Background=Brushes.Transparent;tiles.Children.Add(new Border{Child=add,Margin=new Thickness(0,0,20,20),Padding=new Thickness(3)});
        var scroll=new ScrollViewer{Content=tiles,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        scroll.SizeChanged+=(_,_)=>{double available=Math.Max(240,scroll.ActualWidth-24);int columns=Math.Max(1,(int)(available/340));foreach(Border tile in tiles.Children)tile.Width=available/columns-8;};page.Children.Add(scroll);
    }
    private void CreateWorkspaceDialog()
    {
        var window=Dialogs.Shell(this,T("Новое пространство","New workspace"),620,540);var content=new StackPanel{Margin=new Thickness(26,20,26,20)};window.Content=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        content.Children.Add(Dialogs.Heading(T("Новое пространство","New workspace"),T("Та же привычная среда. Отдельные материалы и результаты.","The same familiar interface. Separate materials and results.")));
        content.Children.Add(Text(T("Название","Name"),13));var name=new TextBox();content.Children.Add(name);
        content.Children.Add(Text(T("Языки ввода можно изменить позже в настройках.","You can change input languages later in settings."),13,Theme.Muted));
        var question=LanguagePicker("uk",E.State.Settings.Language);var answer=LanguagePicker("sk",E.State.Settings.Language);
        content.Children.Add(Text(T("Язык вопроса","Prompt language"),13));content.Children.Add(question);content.Children.Add(Text(T("Язык ответа","Answer language"),13));content.Children.Add(answer);
        var create=Primary(Btn("Создать","Create",()=>
        {
            if(string.IsNullOrWhiteSpace(name.Text)){name.Focus();return;}
            var id=E.CreateWorkspace(name.Text,new(){Question=(string)question.SelectedValue,Answer=(string)answer.SelectedValue});window.DialogResult=true;EnterWorkspace(id);
        }));content.Children.Add(Row(create,new Button{Content=T("Отмена","Cancel"),IsCancel=true}));window.Loaded+=(_,_)=>name.Focus();window.ShowDialog();
    }
}
