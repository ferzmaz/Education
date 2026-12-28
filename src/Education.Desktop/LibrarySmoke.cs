using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private void LibrarySmokeCheck(Action<string,FrameworkElement?> snapshot)
    {
        var first=E.CreateTopic("Words B1–B2",TopicSize.Large);var second=E.CreateTopic("Елизавета",TopicSize.Small);
        var week=E.CreateTopic("Работа, карьера и дедлайны",TopicSize.Small,first);var nested=E.CreateTopic("Дополнительная крупная тема",TopicSize.Large,week);
        var day=E.CreateFolder("День 1",week);E.AddCards(day,[CardFormat.Parse("career — карьера"),CardFormat.Parse("deadline — срок")]);var duplicate=E.CreateFolder("День 1",week);
        foreach(var theme in new[]{"dark","light"})foreach(var language in new[]{"ru","en"})
        {
            E.UpdateSettings(s=>{s.Theme=theme;s.Language=language;});Theme.Apply(theme);ShowHome();UpdateLayout();snapshot($"library-{theme}-{language}-root",null);
            ShowTopic(week);UpdateLayout();snapshot($"library-{theme}-{language}-topic",null);
            static IEnumerable<DependencyObject> Descendants(DependencyObject p){for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);yield return c;foreach(var n in Descendants(c))yield return n;}}
            var visible=Descendants(page).OfType<Border>().Where(b=>b.DataContext is LibraryNode&&b.Tag is bool).ToList();if(visible.Count!=3)throw new InvalidOperationException("Topic should display immediate children only");
            var big=visible.Single(b=>((LibraryNode)b.DataContext).Id==nested);var folder=visible.Single(b=>((LibraryNode)b.DataContext).Id==day);if(big.ActualWidth<folder.ActualWidth||big.ActualHeight<=folder.ActualHeight)throw new InvalidOperationException("Topic sizes are not distinct");
            ShowFolder(day);snapshot($"library-{theme}-{language}-folder",null);
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>{var w=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);snapshot($"library-{theme}-{language}-create",w);w.Close();});CreateLibraryItem();
        }
        E.UpdateSettings(s=>{s.Theme="dark";s.Language="ru";});Theme.Apply("dark");ShowHome();
        SidebarPathSmoke(first,week,nested,day,second);
        File.WriteAllText(System.IO.Path.Combine(app.Database.DataDirectory,"library-fixture.json"),DataJson.Write(new{first,second,week,nested,day,duplicate}));
    }

    private void SidebarPathSmoke(Guid root,Guid child,Guid nested,Guid folder,Guid other)
    {
        SidebarRow? Entry(Guid id)=>sidebar.Children.OfType<SidebarRow>().SingleOrDefault(r=>r.Id==id&&!r.Leaving);
        DockPanel? RowFor(Guid id)=>(Entry(id)?.Child as Border)?.Child as DockPanel;
        Button Arrow(Guid id)=>(Button)RowFor(id)!.Children[0];
        void Expect(Guid id,bool open)
        {
            if(Entry(id)?.Expanded!=open)
                throw new InvalidOperationException("Unexpected sidebar expansion: "+E.NodePath(id));
        }
        void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void PathButton(string label)
        {
            var path=(StackPanel)page.Children.OfType<ScrollViewer>().First().Content;
            Click(path.Children.OfType<Button>().Single(b=>Equals(b.Content,label)));
        }
        void Back()=>PathButton(T("← Назад","← Back"));
        void Automatic(Guid id)
        {
            var name=(Button)RowFor(id)!.Children[1];
            var item=name.ContextMenu.Items.OfType<MenuItem>().Single(i=>
                Equals(i.Header,T("Вернуть автоматическое раскрытие","Restore automatic expansion")));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        static void Wait(int ms)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};
            timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
            timer.Start();Dispatcher.PushFrame(frame);
        }
        void Settled()
        {
            Wait(370);
            if(sidebar.Children.OfType<SidebarRow>().Any(r=>r.Leaving || r.Reveal!=1 || r.Chevron.Angle!=(r.Expanded?90:0)))
                throw new InvalidOperationException("Sidebar transition left stale rows or transforms");
        }

        var before=DataJson.Write(E.State.Library);
        Settled();
        ShowTopic(root);UpdateLayout();Wait(75);
        if(SystemParameters.ClientAreaAnimation)
        {
            var opening=Entry(child)!;
            if(opening.Reveal is <=0 or >=1 || Entry(root)!.Chevron.Angle is <=0 or >=90 ||
                opening.ActualHeight>=opening.Child.DesiredSize.Height)
                throw new InvalidOperationException("Opening should reveal the row and turn its arrow progressively");
        }
        Settled();
        Back();UpdateLayout();Wait(65);
        if(SystemParameters.ClientAreaAnimation && !sidebar.Children.OfType<SidebarRow>()
            .Any(r=>r.Id==child && r.Leaving && !r.IsHitTestVisible && !r.IsEnabled && r.Reveal is >0 and <1))
            throw new InvalidOperationException("Collapse should keep an inert, partially visible row");
        ShowTopic(root);Settled();Expect(root,true);Expect(child,false);
        ShowHome();Settled();
        Expect(root,false);OpenLibraryNode(root);Expect(root,true);Expect(child,false);
        OpenLibraryNode(child);OpenLibraryNode(nested);Expect(nested,true);
        Back();Expect(nested,false);Expect(child,true);
        Back();Expect(child,false);Expect(root,true);
        Back();Expect(root,false);
        ShowFolder(folder);Expect(root,true);Expect(child,true);
        Back();Expect(child,true);
        PathButton(E.NodeName(E.Node(root)));Expect(child,false);
        ShowTopic(other);Expect(root,false);Expect(other,true);
        ShowHome();Expect(other,false);
        if(before!=DataJson.Write(E.State.Library))throw new InvalidOperationException("Navigation persisted expansion");

        Click(Arrow(root));Wait(75);Click(Arrow(root));Wait(50);Click(Arrow(root));
        Settled();Expect(root,true);Expect(child,false);
        ShowTopic(root);Back();Expect(root,true);
        // A branch opened with the arrows survives leaving it step by step.
        Click(Arrow(child));ShowFolder(folder);Back();Back();Back();Expect(root,true);Expect(child,true);
        // Closed with the arrows, it follows the right side again. The marks are those of earlier versions.
        Click(Arrow(child));Click(Arrow(root));Expect(root,false);
        foreach(var id in new[]{root,child}){E.Node(id).ExpansionIsManual=true;E.Node(id).Expanded=false;}
        OpenLibraryNode(root);Expect(root,true);Expect(child,false);
        OpenLibraryNode(child);Expect(child,true);
        OpenLibraryNode(folder);Expect(root,true);Expect(child,true);
        if(RowFor(folder)==null)throw new InvalidOperationException("The opened folder is missing from the tree");
        Back();Expect(child,true);Back();Expect(root,true);Expect(child,false);Back();Expect(root,false);
        // Closing a part of the current path works at once and lasts until the right side moves.
        ShowFolder(folder);var previousPage=page;
        Click(Arrow(child));Expect(child,false);
        if(RowFor(folder)!=null)throw new InvalidOperationException("Manual collapse exposed descendants");
        if(page!=previousPage)throw new InvalidOperationException("Arrow rebuilt the folder page");
        Render();Navigate("folder",folder);Expect(root,true);Expect(child,false);
        OpenSession(folder,true);Expect(child,false);ShowFolder(folder);Expect(child,false);
        // A drop reveals its target, but not a topic that has just been closed.
        revealedDropTargets.UnionWith([child,other]);Render();Expect(child,false);Expect(other,true);
        Back();Expect(child,true);Expect(other,false);
        // The branch stays open during a session.
        OpenSession(folder,true);Expect(root,true);Expect(child,true);
        if(RowFor(folder)==null)throw new InvalidOperationException("The tree closed during a session");
        // A topic closed outside the current path does not hide what is moved into it later.
        ShowFolder(folder);Click(Arrow(other));Click(Arrow(other));Expect(other,false);
        int position=E.Children(null).FindIndex(n=>n.Id==root);E.MoveNode(root,other,0);
        ShowFolder(folder);Expect(other,true);Expect(root,true);Expect(child,true);
        E.MoveNode(root,null,position);ShowTopic(child);Expect(other,false);Expect(child,true);
        Click(Arrow(root));Expect(root,false);ShowTopic(nested);Expect(root,true);Expect(child,true);Expect(nested,true);
        // The menu command ends a manual choice without closing the current path.
        Click(Arrow(root));Click(Arrow(root));Automatic(root);Expect(root,true);Expect(nested,true);
        PathButton(T("Главная","Home"));Expect(root,false);Settled();
    }
}
