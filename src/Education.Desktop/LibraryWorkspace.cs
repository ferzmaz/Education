using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private Guid? topicId;
    private bool libraryDragging;
    private ScrollViewer? libraryScroll;
    private const string LibraryDragFormat="Education.LibraryNode";
    private Guid? LibraryParent=>screen=="topic"?topicId:folderId.HasValue&&screen is "folder" or "study"?E.Node(folderId.Value).ParentId:null;
    private void ShowTopic(Guid id){FlushDraft();topicId=id;Navigate("topic");}
    private void OpenLibraryNode(Guid id)
    {
        if(libraryDragging)return;
        var n=E.Node(id);if(n.Kind==LibraryKind.Topic)ShowTopic(id);else{folderTab="cards";ShowFolder(id);}
    }
    private string FolderLabel(Guid id)
    {
        string path=E.NodePath(id);var same=E.WorkspaceFolders.Where(f=>E.NodePath(f.Id)==path).ToList();
        return same.Count>1?path+" · "+(same.FindIndex(f=>f.Id==id)+1):path;
    }
    private void LibraryBreadcrumb(Guid id)
    {
        var path=new StackPanel{Orientation=Orientation.Horizontal};var parent=E.Node(id).ParentId;
        var back=Btn("← Назад","← Back",()=>{if(parent.HasValue)ShowTopic(parent.Value);else ShowHome();});path.Children.Add(back);
        path.Children.Add(Btn("Главная","Home",ShowHome));
        foreach(var n in E.Ancestors(id)){var ancestor=n.Id;path.Children.Add(Text("›",14,Theme.Muted));path.Children.Add(Btn(E.NodeName(n),E.NodeName(n),()=>ShowTopic(ancestor)));}
        path.Children.Add(Text("› "+E.NodeName(E.Node(id)),14,Theme.Muted));Top(new ScrollViewer{Content=path,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=70});
    }
    private readonly HashSet<Guid> revealedDropTargets=[];
    // Topics closed with the arrow while they are part of the current path. They stay closed
    // until the right side opens another place, then the tree follows it again.
    private readonly HashSet<Guid> closedOnPath=[];
    private Guid? treePlace;
    // The topics that lead to what the right side shows, an open topic included.
    private HashSet<Guid> CurrentPath()=>LibraryParent is Guid current?[current,..E.Ancestors(current).Select(a=>a.Id)]:[];
    private void BuildLibrarySidebar(StackPanel navigation,StackPanel bottom)
    {
        var home=NavButton(T("Главная","Home"),"\uE80F",ShowHome,screen=="home",true);var root=new Border{Child=home,ToolTip=T("Перетащите сюда, чтобы вынести на главную","Drop here to move to Home")};AttachLibraryDrop(root,null,true);navigation.Children.Add(root);
        navigation.Children.Add(NavButton(T("Статистика","Statistics"),"\uE9D9",ShowStatistics,screen=="statistics",true));
        navigation.Children.Add(NavButton(T("Создать","Create"),"\uE8F4",CreateLibraryItem,caps:true));var mine=Label(T("Мои материалы","My library"));mine.Margin=new Thickness(0,8,0,10);navigation.Children.Add(mine);
        var rootEnd=new Border{Child=Text(T("На главную ↓","Move to Home ↓"),12,Theme.Muted),MinHeight=34,Padding=new Thickness(8),ToolTip=T("Перетащите сюда, чтобы вынести из темы","Drop here to move out of a topic")};AttachLibraryDrop(rootEnd,null,true);bottom.Children.Insert(0,rootEnd);
        BuildLibraryTree();
    }
    private void SetTreeExpansion(Guid id,bool? expanded)
    {
        E.ExpandTopics([id],expanded==true);
        revealedDropTargets.Remove(id);
        if(expanded==false && CurrentPath().Contains(id))closedOnPath.Add(id);else closedOnPath.Remove(id);
        BuildLibraryTree();
    }
    private void BuildLibraryTree()
    {
        // Navigation replaces the sidebar, while an arrow click only rebuilds its rows.
        var previous=libraryScroll?.Content as StackPanel;
        SidebarRow[] oldRows=previous!=null && SystemParameters.ClientAreaAnimation && !libraryDragging
            ?previous.Children.Cast<SidebarRow>().ToArray():[];
        previous?.Children.Clear();
        Guid? place=screen=="topic"?topicId:folderId;
        if(treePlace!=place){treePlace=place;closedOnPath.Clear();}
        // Derive the open branch on each render, including direct links and moves.
        var autoOpen=CurrentPath();
        autoOpen.UnionWith(revealedDropTargets);
        autoOpen.ExceptWith(closedOnPath);
        var pending=new Stack<(LibraryNode Node,int Depth)>();foreach(var n in E.Children(null).AsEnumerable().Reverse())pending.Push((n,0));
        var children=E.WorkspaceLibrary.Where(n=>!n.Deleted&&n.ParentId.HasValue).ToLookup(n=>n.ParentId!.Value);
        while(pending.TryPop(out var next))
        {
            var n=next.Node;bool topic=n.Kind==LibraryKind.Topic;bool active=place==n.Id;
            var row=new DockPanel{Margin=new Thickness(Math.Min(next.Depth*12,36),0,0,4)};
            bool expanded=n.KeptOpen||autoOpen.Contains(n.Id);
            var target=new Border{Child=row,DataContext=n,Tag="library-tree-node",CornerRadius=new CornerRadius(8),BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(2)};
            var item=new SidebarRow(n,expanded,target);
            if(topic)
            {
                var arrow=Btn("","",()=>SetTreeExpansion(n.Id,!expanded));
                System.Windows.Automation.AutomationProperties.SetName(arrow,
                    (expanded?T("Свернуть ","Collapse "):T("Раскрыть ","Expand "))+E.NodeName(n));
                arrow.Content=new System.Windows.Shapes.Path
                {
                    Data=Geometry.Parse("M 1,1 L 5,5 1,9"),StrokeThickness=1.7,
                    StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                    StrokeLineJoin=PenLineJoin.Round,Stroke=expanded?Theme.Accent:Theme.Muted,
                    RenderTransform=item.Chevron,RenderTransformOrigin=new Point(.5,.5)
                };
                arrow.HorizontalContentAlignment=HorizontalAlignment.Center;
                arrow.VerticalContentAlignment=VerticalAlignment.Center;
                arrow.Width=24;arrow.Height=28;arrow.VerticalAlignment=VerticalAlignment.Center;arrow.Padding=new Thickness(2);arrow.Margin=new Thickness(0);arrow.Background=Brushes.Transparent;arrow.BorderBrush=Brushes.Transparent;
                arrow.ToolTip=n.KeptOpen
                    ?T("Выбрано вручную. Правый клик по названию — вернуть автоматический режим.","Manual. Right-click the topic name to restore automatic mode.")
                    :T("Раскрыть или свернуть вручную","Expand or collapse manually");
                DockPanel.SetDock(arrow,Dock.Left);row.Children.Add(arrow);
            }
            else{var spacer=new Border{Width=24};DockPanel.SetDock(spacer,Dock.Left);row.Children.Add(spacer);}
            var button=NavButton(E.NodeName(n),topic?"\uE8F1":"\uE8B7",()=>OpenLibraryNode(n.Id),active);button.Margin=new Thickness(0);button.Padding=new Thickness(8);button.ToolTip=E.NodePath(n.Id);
            if(button.Content is Grid body)foreach(var label in body.Children.OfType<TextBlock>().Where(t=>Equals(t.Tag,"nav-label")))label.FontSize=Theme.Size(topic?(n.Size==TopicSize.Large?18:16):14);
            button.ContextMenu=LibraryMenu(n,tree:true);AttachLibraryDrag(button,n.Id);row.Children.Add(button);
            AttachLibraryDrop(target,n.Id,true);sidebar.Children.Add(item);
            if(topic&&expanded)foreach(var child in children[n.Id].OrderByDescending(c=>c.Position))pending.Push((child,next.Depth+1));
        }
        SidebarRow.Transition(sidebar,oldRows);
    }
    private void LibraryPage(Guid? parent)
    {
        if(parent.HasValue)
        {
            var n=E.Node(parent.Value);LibraryBreadcrumb(n.Id);var title=new DockPanel();var menu=Btn("•••","•••",()=>{});menu.ContextMenu=LibraryMenu(n);menu.Click+=(_,_)=>{menu.ContextMenu.PlacementTarget=menu;menu.ContextMenu.IsOpen=true;};DockPanel.SetDock(menu,Dock.Right);title.Children.Add(menu);title.Children.Add(BigText(n.Name,n.Size==TopicSize.Large?36:28));Top(title);
        }
        else Header(T("Ваши темы и папки","Your topics and folders"),T("Слова, которые хочется запомнить.","Words you want to remember."));
        Top(Text(T("Перетаскивайте плитки для порядка. Между темами переносите в левой панели.","Drag tiles to reorder. Use the sidebar to move between topics."),12,Theme.Muted));
        var tiles=new WrapPanel{Margin=new Thickness(8,12,8,12)};
        foreach(var n in E.Children(parent))
        {
            bool isTopic=n.Kind==LibraryKind.Topic;bool large=isTopic&&n.Size==TopicSize.Large;
            var body=new StackPanel{Margin=new Thickness(24)};
            var icon=Text(isTopic?"\uE8F1":"\uE8B7",large?36:25,Theme.Muted);icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");body.Children.Add(icon);
            var name=BigText(E.NodeName(n),large?28:isTopic?24:21);body.Children.Add(name);
            if(isTopic)body.Children.Add(Text(large?T("Крупная тема","Large topic"):T("Тема","Topic"),12,Theme.Muted));
            else
            {
                var f=E.Folder(n.Id);body.Children.Add(Text(T($"Карточек: {E.Cards(f.Id).Count}",$"Cards: {E.Cards(f.Id).Count}"),13,Theme.Muted));var status=Text(Status(f),13,Theme.Muted);status.Margin=new Thickness(0,16,0,0);body.Children.Add(status);liveTexts.Add((status,()=>Status(E.Folder(n.Id))));
            }
            var tile=new Button{Content=FrostedSurface.Create(body,backdrop),MinHeight=large?265:isTopic?225:205,Padding=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,Background=Brushes.Transparent,BorderBrush=Theme.Line,BorderThickness=new Thickness(1),ContextMenu=LibraryMenu(n)};
            tile.Tag=isTopic?"topic-tile":"folder-tile";tile.RenderTransformOrigin=new Point(.5,.5);var scale=new ScaleTransform(1,1);tile.RenderTransform=scale;
            void Animate(double value){if(!SystemParameters.ClientAreaAnimation||libraryDragging)return;scale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(value,TimeSpan.FromMilliseconds(170)));scale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(value,TimeSpan.FromMilliseconds(170)));}
            tile.MouseEnter+=(_,_)=>Animate(1.018);tile.MouseLeave+=(_,_)=>Animate(1);tile.Click+=(_,_)=>Run(()=>OpenLibraryNode(n.Id));AttachLibraryDrag(tile,n.Id);
            var target=new Border{Child=tile,DataContext=n,Tag=large,Margin=new Thickness(8,8,12,16),BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(20)};AttachLibraryDrop(target,n.Id,false);tiles.Children.Add(target);
        }
        var add=Btn("+ Создать","+ Create",CreateLibraryItem);add.MinHeight=100;add.Background=Brushes.Transparent;var addTarget=new Border{Child=add,Tag=false,Margin=new Thickness(8,8,12,16),BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(2)};AttachLibraryDrop(addTarget,null,false);tiles.Children.Add(addTarget);
        var scroll=new ScrollViewer{Content=tiles,ClipToBounds=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};EnableDragScroll(scroll);
        scroll.SizeChanged+=(_,_)=>
        {
            double available=Math.Max(200,scroll.ActualWidth-44);int columns=Math.Max(1,(int)(available/300));double unit=available/columns;
            foreach(Border tile in tiles.Children)tile.Width=(Equals(tile.Tag,true)?available:unit)-24;
        };
        page.Children.Add(scroll);
    }
    private void CreateLibraryItem()
    {
        FlushDraft();var parent=LibraryParent;var w=Dialogs.Shell(this,T("Создать","Create"),570,400);var body=new StackPanel{Margin=new Thickness(24)};w.Content=body;
        body.Children.Add(Text(T("Что создать?","What would you like to create?"),23));
        var topic=new RadioButton{Content=T("Тему","Topic"),IsChecked=true,Margin=new Thickness(0,4,20,12)};var folder=new RadioButton{Content=T("Папку со словами","Word folder"),Margin=new Thickness(0,4,0,12)};body.Children.Add(Row(topic,folder));
        body.Children.Add(Text(T("Название","Name"),13,Theme.Muted));var name=new TextBox();body.Children.Add(name);
        var large=new RadioButton{Content=T("Крупная","Large"),IsChecked=true,Margin=new Thickness(0,12,20,12)};var small=new RadioButton{Content=T("Небольшая","Small"),Margin=new Thickness(0,12,0,12)};var sizes=Row(large,small);body.Children.Add(sizes);
        topic.Checked+=(_,_)=>sizes.Visibility=Visibility.Visible;folder.Checked+=(_,_)=>sizes.Visibility=Visibility.Collapsed;
        body.Children.Add(Text(T("Место: ","Location: ")+(parent.HasValue?E.NodePath(parent.Value):T("Главная","Home")),12,Theme.Muted));
        var save=Primary(Btn("Создать","Create",()=>
        {
            if(string.IsNullOrWhiteSpace(name.Text)){name.Focus();return;}
            Guid id=topic.IsChecked==true?E.CreateTopic(name.Text,large.IsChecked==true?TopicSize.Large:TopicSize.Small,parent):E.CreateFolder(name.Text,parent);
            w.DialogResult=true;OpenLibraryNode(id);
        }));save.IsDefault=true;body.Children.Add(Row(save,new Button{Content=T("Отмена","Cancel"),IsCancel=true}));w.Loaded+=(_,_)=>name.Focus();w.ShowDialog();
    }
    private ContextMenu LibraryMenu(LibraryNode n,bool tree=false)
    {
        var menu=new ContextMenu();void Item(string ru,string en,Action action){var item=new MenuItem{Header=T(ru,en)};item.Click+=(_,_)=>Run(action);menu.Items.Add(item);}
        if(tree && n.Kind==LibraryKind.Topic && n.KeptOpen)
            Item("Вернуть автоматическое раскрытие","Restore automatic expansion",()=>SetTreeExpansion(n.Id,null));
        Item("Переименовать","Rename",()=>{var name=Dialogs.Prompt(this,T("Название","Name"),E.NodeName(n));if(name!=null){if(n.Kind==LibraryKind.Topic)E.RenameTopic(n.Id,name);else E.Rename(n.Id,name);Render();}});
        if(n.Kind==LibraryKind.Topic)Item(n.Size==TopicSize.Large?"Сделать небольшой":"Сделать крупной",n.Size==TopicSize.Large?"Make small":"Make large",()=>{E.ResizeTopic(n.Id,n.Size==TopicSize.Large?TopicSize.Small:TopicSize.Large);Render();});
        else{var f=E.Folder(n.Id);Item(f.Paused?"Включить напоминания":"Пауза напоминаний",f.Paused?"Resume reminders":"Pause reminders",()=>{E.Pause(f.Id,!f.Paused);app.Tick();Render();});}
        Item(n.Kind==LibraryKind.Topic?"Удалить тему":"Удалить папку",n.Kind==LibraryKind.Topic?"Delete topic":"Delete folder",()=>DeleteLibraryItem(n.Id));return menu;
    }
    private void DeleteLibraryItem(Guid id)
    {
        FlushDraft();var n=E.Node(id);var parent=n.ParentId;
        if(n.Kind==LibraryKind.Folder)
        {
            if(!Dialogs.Ask(this,T("Удалить папку?","Delete folder?"),T($"«{E.NodeName(n)}»: карточек {E.Cards(id).Count}. Сохранится резервная копия.",$"“{E.NodeName(n)}”: {E.Cards(id).Count} cards. A backup will be saved.")))return;
            E.DeleteFolder(id);app.RemoveNotifications(id);
        }
        else
        {
            var descendants=E.Descendants(id);var folders=descendants.Where(x=>x.Kind==LibraryKind.Folder).Select(x=>x.Id).ToList();int cards=folders.Sum(f=>E.Cards(f).Count);
            var w=Dialogs.Shell(this,T("Удалить тему","Delete topic"),620,350);var body=new StackPanel{Margin=new Thickness(24)};w.Content=body;body.Children.Add(Text(E.NodeName(n),24));body.Children.Add(Text(T($"Тем: {descendants.Count(x=>x.Kind==LibraryKind.Topic)+1} · папок: {folders.Count} · карточек: {cards}",$"Topics: {descendants.Count(x=>x.Kind==LibraryKind.Topic)+1} · folders: {folders.Count} · cards: {cards}"),14,Theme.Muted));
            bool? all=null;body.Children.Add(Btn("Только тему — содержимое поднять выше","Only the topic — keep contents one level up",()=>{all=false;w.DialogResult=true;}));body.Children.Add(Btn("Тему и всё содержимое…","Topic and all contents…",()=>{all=true;w.DialogResult=true;}));body.Children.Add(new Button{Content=T("Отмена","Cancel"),IsCancel=true});if(w.ShowDialog()!=true||all==null)return;
            if(all==true&&!Dialogs.Ask(this,T("Удалить всё содержимое?","Delete all contents?"),T($"Будут удалены темы: {descendants.Count(x=>x.Kind==LibraryKind.Topic)+1}, папки: {folders.Count}, карточки: {cards}. История достижений сохранится. Перед удалением создаётся копия.",$"Delete {descendants.Count(x=>x.Kind==LibraryKind.Topic)+1} topics, {folders.Count} folders and {cards} cards? Historical achievements are retained. A backup is saved first.")))return;
            E.DeleteTopic(id,all.Value);if(all==true)foreach(var f in folders)app.RemoveNotifications(f);
        }
        if(parent.HasValue)ShowTopic(parent.Value);else ShowHome();
    }
    private void AttachLibraryDrag(FrameworkElement source,Guid id)
    {
        Point start=default;bool armed=false;
        source.PreviewMouseLeftButtonDown+=(_,e)=>{start=e.GetPosition(source);armed=true;};source.PreviewMouseLeftButtonUp+=(_,_)=>armed=false;
        source.PreviewMouseMove+=(_,e)=>
        {
            if(!armed||libraryDragging||e.LeftButton!=MouseButtonState.Pressed)return;var p=e.GetPosition(source);
            if(Math.Abs(p.X-start.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(p.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            armed=false;FlushDraft();libraryDragging=true;source.Opacity=.55;var data=new DataObject();data.SetData(LibraryDragFormat,id.ToString());
            var dragLayout=layout;var layer=AdornerLayer.GetAdornerLayer(dragLayout);var ghost=new LibraryDragGhost(dragLayout,E.NodeName(E.Node(id))){IsHitTestVisible=false};layer?.Add(ghost);
            DragEventHandler track=(_,args)=>{ghost.Position=args.GetPosition(dragLayout);ghost.InvalidateVisual();};dragLayout.PreviewDragOver+=track;
            try{DragDrop.DoDragDrop(source,data,DragDropEffects.Move);}
            finally{dragLayout.PreviewDragOver-=track;layer?.Remove(ghost);source.Opacity=1;Dispatcher.BeginInvoke(()=>libraryDragging=false);}
        };
    }
    private void AttachLibraryDrop(Border target,Guid? targetId,bool tree)
    {
        target.AllowDrop=true;
        (Guid Id,Guid? Parent,int Index,bool Inside,bool After)? Destination(DragEventArgs e)
        {
            if(!e.Data.GetDataPresent(LibraryDragFormat)||!Guid.TryParse(e.Data.GetData(LibraryDragFormat) as string,out var id)||!E.State.Library.Any(n=>n.Id==id&&!n.Deleted))return null;
            var moving=E.Node(id);LibraryNode? other=targetId.HasValue?E.Node(targetId.Value):null;if(other?.Id==id)return null;
            var p=e.GetPosition(target);double ratio=tree?p.Y/Math.Max(1,target.ActualHeight):p.X/Math.Max(1,target.ActualWidth);
            bool inside=tree&&(other==null||other.Kind==LibraryKind.Topic&&ratio>.28&&ratio<.72);bool after=ratio>=.5;
            Guid? parent=inside?other?.Id:other?.ParentId??(tree?null:LibraryParent);
            if(!tree&&moving.ParentId!=parent||!E.CanMoveNode(id,parent))return null;
            var siblings=E.Children(parent).Where(n=>n.Id!=id).ToList();int index=inside||other==null?siblings.Count:siblings.FindIndex(n=>n.Id==other.Id)+(after?1:0);if(index<0)return null;
            return(id,parent,index,inside,after);
        }
        void Clear(){target.BorderBrush=Brushes.Transparent;target.Background=Brushes.Transparent;target.BorderThickness=new Thickness(2);}
        target.DragOver+=(_,e)=>
        {
            e.Handled=true;var dest=Destination(e);e.Effects=dest.HasValue?DragDropEffects.Move:DragDropEffects.None;Clear();if(dest==null)return;
            target.BorderBrush=Theme.Accent;target.Background=dest.Value.Inside?Theme.Wash:Brushes.Transparent;
            target.BorderThickness=dest.Value.Inside?new Thickness(2):tree?(dest.Value.After?new Thickness(0,0,0,3):new Thickness(0,3,0,0)):(dest.Value.After?new Thickness(0,0,3,0):new Thickness(3,0,0,0));
        };
        target.DragLeave+=(_,_)=>Clear();target.Drop+=(_,e)=>
        {
            e.Handled=true;var dest=Destination(e);Clear();if(dest==null)return;
            Run(()=>
            {
                var d=dest.Value;E.MoveNode(d.Id,d.Parent,d.Index);
                if(tree && d.Inside && d.Parent is Guid parent)revealedDropTargets.Add(parent);
                Dispatcher.BeginInvoke(()=>Render());
            });
        };
    }
    private static void EnableDragScroll(ScrollViewer scroll)
    {
        long last=0;scroll.PreviewDragOver+=(_,e)=>{long now=Environment.TickCount64;if(now-last<65)return;last=now;double y=e.GetPosition(scroll).Y;if(y<30)scroll.ScrollToVerticalOffset(scroll.VerticalOffset-22);else if(y>scroll.ActualHeight-30)scroll.ScrollToVerticalOffset(scroll.VerticalOffset+22);};
    }
    private sealed class LibraryDragGhost(UIElement owner,string title):Adorner(owner)
    {
        public Point Position { get; set; }
        protected override void OnRender(DrawingContext dc)
        {
            IsHitTestVisible=false;var label=new FormattedText(title,System.Globalization.CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface(Theme.Font,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),15,Theme.Text,VisualTreeHelper.GetDpi(this).PixelsPerDip){MaxTextWidth=260,MaxTextHeight=70};
            var p=new Point(Position.X+16,Position.Y+16);dc.DrawRoundedRectangle(Theme.Surface,new Pen(Theme.Accent,1),new Rect(p,new Size(label.Width+28,label.Height+20)),12,12);dc.DrawText(label,new Point(p.X+14,p.Y+10));
        }
    }
}
