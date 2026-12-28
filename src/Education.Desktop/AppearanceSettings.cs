using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private double settingsOffset;
    private FrameworkElement Label(string value)
    {
        var text=new TrackedText{Text=value,FontSize=Theme.Size(12),FontWeight=FontWeights.Medium,Foreground=Theme.Muted,Margin=new Thickness(0,0,0,8),HorizontalAlignment=HorizontalAlignment.Left};
        AutomationProperties.SetName(text,value);return text;
    }
    private static Button Caps(Button button,double size=13){button.ContentTemplate=Theme.CapsTemplate;button.FontSize=Theme.Size(size);return button;}
    private Border Segments(params (Button Button,bool Active)[] items)
    {
        var row=new WrapPanel();
        foreach(var (button,active) in items)
        {
            Caps(button);button.Margin=new Thickness(0);button.Padding=new Thickness(16,8,16,8);button.BorderThickness=new Thickness(0);
            button.Background=active?Theme.Raised:Brushes.Transparent;button.Foreground=active?Theme.Text:Theme.Muted;button.FontWeight=active?FontWeights.SemiBold:FontWeights.Medium;
            if(active)AutomationProperties.SetItemStatus(button,T("Выбрано","Selected"));
            row.Children.Add(button);
        }
        return new Border{Child=row,BorderBrush=Theme.Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(Theme.Corner("button")+2),Padding=new Thickness(3),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,0,14)};
    }
    private Look LookNow=>E.State.Settings.Look??new Look();
    private void ChangeLook(Action<Settings,Look> change)
    {
        E.UpdateSettings(s=>{var look=DataJson.Clone(s.Look??new Look());change(s,look);s.Look=look;});
        Theme.Apply(E.State.Settings.Theme);Render();
    }
    private UIElement Options(IEnumerable<LookOption> options,string selected,Action<Look,string> set)=>
        Segments(options.Select(o=>(Btn(o.Ru,o.En,()=>ChangeLook((_,look)=>set(look,o.Key))),o.Key==selected)).ToArray());
    private Button Choice(string ru,string en,bool selected,FrameworkElement sample,Action action)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(sample);
        row.Children.Add(new TextBlock{Text=T(ru,en),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0)});
        var button=Btn("","",action);button.Content=row;button.Padding=new Thickness(10,7,14,7);button.BorderThickness=new Thickness(selected?2:1);button.BorderBrush=selected?Theme.Accent:Theme.Line;button.Background=selected?Theme.Wash:Brushes.Transparent;
        AutomationProperties.SetName(button,T(ru,en));if(selected)AutomationProperties.SetItemStatus(button,T("Выбрано","Selected"));return button;
    }
    private Border AppearancePanel()
    {
        var look=LookNow;string mode=E.State.Settings.Theme;bool dark=mode=="dark";var panel=new StackPanel();
        void Section(string ru,string en,UIElement content){panel.Children.Add(Label(T(ru,en)));panel.Children.Add(content);}
        var title=Text(T("Оформление","Appearance"),20);title.FontWeight=FontWeights.SemiBold;panel.Children.Add(title);
        panel.Children.Add(Text(T("Меняется только вид. Слова, занятия и расписание остаются прежними.","Only the look changes. Words, sessions and the schedule stay the same."),13,Theme.Muted));

        // The text size is a comfort setting and survives a change of style.
        string Signature(string m,Look l){var copy=DataJson.Clone(l);copy.Scale=100;if(m=="dark")copy.LightBoard="";else copy.DarkBoard="";return m+DataJson.Write(copy);}
        var presets=new WrapPanel{Margin=new Thickness(0,0,0,8)};
        foreach(var preset in Theme.Presets)
        {
            bool presetDark=preset.Mode=="dark";var board=presetDark?Theme.Pick(Theme.DarkBoards,preset.Look.DarkBoard):Theme.Pick(Theme.LightBoards,preset.Look.LightBoard);var chalk=Theme.Pick(Theme.Chalks,preset.Look.Accent);
            bool selected=Signature(mode,look)==Signature(preset.Mode,preset.Look);
            SolidColorBrush Paint(string hex)=>new(Theme.Hex(hex));
            var sample=new StackPanel{Margin=new Thickness(14,10,14,12)};
            sample.Children.Add(new TextBlock{Text="Aa Яя",FontSize=preset.Look.Headings=="hand"?30:22,FontWeight=FontWeights.Bold,Foreground=Paint(board.Text),FontFamily=Theme.Family(preset.Look.Headings=="hand"?"hand":preset.Look.Font)});
            sample.Children.Add(new Border{Height=3,Width=42,CornerRadius=new CornerRadius(1.5),Background=Paint(presetDark?chalk.Dark:chalk.Light),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,6,0,0)});
            var card=new Border{Width=138,Height=74,Background=Paint(board.Background),BorderBrush=Paint(board.Line),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(Theme.Corner("button")-1),Child=sample};
            var body=new StackPanel();body.Children.Add(card);body.Children.Add(new TextBlock{Text=T(preset.Ru,preset.En),Margin=new Thickness(2,8,0,2),FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal});
            var button=Btn("","",()=>{E.UpdateSettings(s=>{var next=DataJson.Clone(preset.Look);next.Scale=look.Scale;if(presetDark)next.LightBoard=look.LightBoard;else next.DarkBoard=look.DarkBoard;s.Theme=preset.Mode;s.Look=next;});Theme.Apply(E.State.Settings.Theme);Render();});
            button.Content=body;button.Padding=new Thickness(6);button.Margin=new Thickness(0,0,10,10);button.Background=selected?Theme.Wash:Brushes.Transparent;button.BorderBrush=selected?Theme.Accent:Brushes.Transparent;button.BorderThickness=new Thickness(2);button.Tag="appearance-preset";
            AutomationProperties.SetName(button,T(preset.Ru,preset.En));if(selected)AutomationProperties.SetItemStatus(button,T("Выбрано","Selected"));presets.Children.Add(button);
        }
        Section("Готовые стили","Ready-made styles",presets);

        Section("Режим","Mode",Segments((Btn("Тёмная","Dark",()=>ChangeLook((s,_)=>s.Theme="dark")),dark),(Btn("Светлая","Light",()=>ChangeLook((s,_)=>s.Theme="light")),!dark)));

        var boards=new WrapPanel{Margin=new Thickness(0,0,0,6)};
        foreach(var board in dark?Theme.DarkBoards:Theme.LightBoards)
            boards.Children.Add(Choice(board.Ru,board.En,board==(dark?Theme.Pick(Theme.DarkBoards,look.DarkBoard):Theme.Pick(Theme.LightBoards,look.LightBoard)),
                new Border{Width=26,Height=20,CornerRadius=new CornerRadius(4),Background=new SolidColorBrush(Theme.Hex(board.Background)),BorderBrush=Theme.Muted,BorderThickness=new Thickness(1)},
                ()=>ChangeLook((_,l)=>{if(dark)l.DarkBoard=board.Key;else l.LightBoard=board.Key;})));
        Section("Цвет доски","Board colour",boards);

        var chalks=new WrapPanel{Margin=new Thickness(0,0,0,6)};
        foreach(var chalk in Theme.Chalks)
            chalks.Children.Add(Choice(chalk.Ru,chalk.En,chalk==Theme.Pick(Theme.Chalks,look.Accent),new Ellipse{Width=18,Height=18,Fill=new SolidColorBrush(Theme.Hex(dark?chalk.Dark:chalk.Light))},()=>ChangeLook((_,l)=>l.Accent=chalk.Key)));
        Section("Цвет мела (акцент)","Chalk colour (accent)",chalks);

        Section("Шрифт","Font",Options(Theme.Fonts,Theme.Pick(Theme.Fonts,look.Font).Key,(l,v)=>l.Font=v));
        Section("Заголовки и слова на карточке","Headings and card words",Options(Theme.HeadingFonts,Theme.Pick(Theme.HeadingFonts,look.Headings).Key,(l,v)=>l.Headings=v));
        Section("Надписи меню","Menu labels",Segments((Btn("ЗАГЛАВНЫЕ","CAPITALS",()=>ChangeLook((_,l)=>l.Caps=true)),look.Caps),(Btn("Обычные","Regular",()=>ChangeLook((_,l)=>l.Caps=false)),!look.Caps)));
        Section("Размер интерфейса","Interface size",Segments(Theme.Scales.Select(value=>(Btn(value+"%",value+"%",()=>ChangeLook((_,l)=>l.Scale=value)),value==look.Scale)).ToArray()));
        Section("Фон","Background",Options(Theme.Patterns,Theme.Pick(Theme.Patterns,look.Pattern).Key,(l,v)=>l.Pattern=v));
        Section("Плитки","Tiles",Options(Theme.TileStyles,Theme.Pick(Theme.TileStyles,look.Tiles).Key,(l,v)=>l.Tiles=v));
        Section("Углы","Corners",Options(Theme.CornerStyles,Theme.Pick(Theme.CornerStyles,look.Corners).Key,(l,v)=>l.Corners=v));

        string language=E.State.Settings.Language;
        Section("Язык интерфейса","Interface language",Segments((Btn("Русский","Русский",()=>Language("ru")),language!="en"),(Btn("English","English",()=>Language("en")),language=="en")));
        return Theme.Panel(panel);
    }
}
