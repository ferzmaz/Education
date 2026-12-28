using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private void AppearanceSmoke(Action<string,FrameworkElement?> snapshot)
    {
        static IEnumerable<DependencyObject> Walk(DependencyObject p){for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);yield return c;foreach(var n in Walk(c))yield return n;}}
        void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        void Idle()=>Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        static double Contrast(Brush a,Brush b)
        {double x=Theme.Luminance(((SolidColorBrush)a).Color)+.05,y=Theme.Luminance(((SolidColorBrush)b).Color)+.05;return Math.Max(x,y)/Math.Min(x,y);}
        Button Named(string name)=>Walk(page).OfType<Button>().First(b=>AutomationProperties.GetName(b)==name||Equals(b.Content,name));
        string Learning()=>DataJson.Write(new{E.State.Folders,E.State.Cards,E.State.Sessions,E.State.Rounds,E.State.Attempts,E.State.Statistics,E.State.Library,E.State.Workspaces});

        EnterWorkspace(Workspace.LegacyId);
        const string letters="áäčďéíĺľňóôŕšťúýžÁČĎĹĽŇÔŔŠŤÝŽабвгдеёжзийклмнопрстуфхцчшщъыьэюяґєіїҐЄІЇ";
        foreach(string family in new[]{"mono","hand","sans"})
        {
            Check(new Typeface(Theme.Family(family),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal).TryGetGlyphTypeface(out var glyphs)&&glyphs.FontUri.ToString().Contains(family switch{"mono"=>"jetbrainsmono","hand"=>"caveat",_=>"nunitosans"},StringComparison.OrdinalIgnoreCase),"Font is not embedded: "+family);
            Check(letters.All(c=>glyphs.CharacterToGlyphMap.ContainsKey(c)),"Letters are missing in "+family);
        }
        var before=Learning();var folder=E.WorkspaceFolders.First(f=>!f.Deleted&&E.Cards(f.Id).Count>0).Id;
        void Readable(string name)
        {
            foreach(var under in new[]{Theme.Background,Theme.Surface})
            {
                Check(Contrast(Theme.Text,under)>=7,"Text is hard to read: "+name);Check(Contrast(Theme.Muted,under)>=4.5,"Secondary text is hard to read: "+name);
                Check(Contrast(Theme.Accent,under)>=4.5,"Accent is hard to read: "+name);Check(Contrast(Theme.Good,under)>=4.5&&Contrast(Theme.Bad,under)>=4.5,"Result is hard to read: "+name);
            }
            Check(Contrast(Theme.OnAccent,Theme.Accent)>=4.5,"Accent button is hard to read: "+name);Check(Contrast(Theme.Text,Theme.Wash)>=7,"Selection is hard to read: "+name);
        }
        foreach(var preset in Theme.Presets)
        {
            Navigate("settings");UpdateLayout();Idle();
            Named(T(preset.Ru,preset.En)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
            Check(E.State.Settings.Theme==preset.Mode&&AutomationProperties.GetItemStatus(Named(T(preset.Ru,preset.En))).Length>0,"Style was not applied: "+preset.En);
            // The chosen font must really reach the texts, not only the settings.
            foreach(var text in Walk(this).OfType<TextBlock>().Where(t=>t.Text.Length>1&&!Walk(Named(T(preset.Ru,preset.En))).Contains(t)&&t.FontFamily.Source!=Theme.Font.Source&&t.FontFamily.Source!=Theme.Display.Source))
                if(!Theme.Presets.Any(p=>text.FontFamily.Source==Theme.Family(p.Look.Headings=="hand"?"hand":p.Look.Font).Source&&text.Text=="Aa Яя"))throw new InvalidOperationException("Text without the chosen font: "+text.Text+" "+text.FontFamily.Source);
            Readable(preset.En);string name="look-"+preset.En.ToLowerInvariant();
            snapshot(name+"-settings",null);ShowSpaces();snapshot(name+"-spaces",null);EnterWorkspace(Workspace.LegacyId);snapshot(name+"-home",null);ShowFolder(folder);snapshot(name+"-folder",null);ShowStatistics();snapshot(name+"-statistics",null);
        }
        // Every single choice, in both modes.
        foreach(string mode in new[]{"dark","light"})
        {
            var look=new Look();E.UpdateSettings(s=>{s.Theme=mode;s.Look=look;});Theme.Apply(mode);
            foreach(var board in mode=="dark"?Theme.DarkBoards:Theme.LightBoards)foreach(var chalk in Theme.Chalks)
            {
                ChangeLook((_,l)=>{l.DarkBoard=l.LightBoard=board.Key;l.Accent=chalk.Key;});Readable(mode+" "+board.En+" "+chalk.En);
            }
            foreach(var (options,set) in new(LookOption[],Action<Look,string>)[]{(Theme.Fonts,(l,v)=>l.Font=v),(Theme.HeadingFonts,(l,v)=>l.Headings=v),(Theme.Patterns,(l,v)=>l.Pattern=v),(Theme.TileStyles,(l,v)=>l.Tiles=v),(Theme.CornerStyles,(l,v)=>l.Corners=v)})
                foreach(var option in options){ChangeLook((_,l)=>set(l,option.Key));ShowHome();UpdateLayout();ShowFolder(folder);UpdateLayout();}
        }
        // Scale: nothing may leave the window, dialogs grow with their content.
        E.UpdateSettings(s=>{s.Theme="dark";s.Look=null;});Theme.Apply("dark");
        double width=Width,height=Height;Width=1000;Height=700;
        foreach(int scale in Theme.Scales)
        {
            ChangeLook((_,l)=>l.Scale=scale);Navigate("settings");UpdateLayout();Idle();
            foreach(var button in Walk(page).OfType<Button>()){var bounds=button.TransformToAncestor(this).TransformBounds(new Rect(button.RenderSize));Check(bounds.Right<=ActualWidth&&bounds.Left>=0,$"A setting leaves the window at {scale}%");}
            snapshot("look-scale-"+scale,null);
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
            {
                var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);dialog.UpdateLayout();
                foreach(var button in Walk(dialog).OfType<Button>()){var bounds=button.TransformToAncestor(dialog).TransformBounds(new Rect(button.RenderSize));Check(bounds.Bottom<=dialog.ActualHeight&&bounds.Right<=dialog.ActualWidth,$"A dialog button is clipped at {scale}%");}
                snapshot("look-dialog-"+scale,dialog);dialog.Close();
            });Dialogs.Prompt(this,T("Название","Name"),"Example");
        }
        Width=width;Height=height;
        // Changing a setting must not throw the page back to the top.
        Navigate("settings");UpdateLayout();Idle();var viewer=Walk(page).OfType<ScrollViewer>().First();viewer.ScrollToVerticalOffset(400);UpdateLayout();Idle();
        ChangeLook((_,l)=>l.Corners="sharp");UpdateLayout();Idle();viewer=Walk(page).OfType<ScrollViewer>().First();Check(Math.Abs(viewer.VerticalOffset-400)<60,$"Settings page jumped to {viewer.VerticalOffset}");
        // Unknown names, for example from a newer version, open with the first choice.
        E.UpdateSettings(s=>s.Look=new Look{DarkBoard="?",Accent=null!,Font="",Pattern="?",Corners="?",Scale=100000});E.Reload();Theme.Apply("dark");ShowHome();UpdateLayout();Check(((SolidColorBrush)Theme.Background).Color==Theme.Hex("#141414")&&Theme.Scale<=1.5,"Unknown look did not fall back");
        Check(before==Learning(),"Appearance changed learning data");
        E.UpdateSettings(s=>{s.Look=null;s.Theme="dark";});Theme.Apply("dark");
        var session=E.Start(folder,true);Navigate("study",folder,session);snapshot("look-question",null);var current=E.Session(session);E.Answer(session,current.QuestionToken,"wrong");Render();snapshot("look-wrong",null);
        for(int guard=0;guard<40;guard++)
        {
            current=E.Session(session);if(current.Phase==Phase.Results)break;if(current.Phase==Phase.Feedback){E.Next(session);continue;}
            var card=E.CurrentRound(current)!.Cards.Single(c=>c.CardId==current.CurrentCardId);E.Answer(session,current.QuestionToken,card.Text.Variants[0].Answer);if(guard<3){Render();snapshot("look-right",null);}
        }
        ShowHome();
    }
}
