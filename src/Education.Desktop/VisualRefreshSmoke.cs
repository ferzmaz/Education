using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private void VisualRefreshSmoke(Action<string,FrameworkElement?> snapshot)
    {
        static IEnumerable<DependencyObject> Walk(DependencyObject p){for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);yield return c;foreach(var n in Walk(c))yield return n;}}
        void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        var cases=new[]{new Rect(0,0,1920,1040),new Rect(-1600,0,1600,860),new Rect(1920,-900,1600,900)};
        foreach(var work in cases)foreach(double dpi in new[]{1d,1.25,1.5,2d})
        {
            var result=WindowPlacement.Fit(work,new Rect(work.Left-8,work.Top-8,work.Width+16,work.Height+16),new Size(1180*dpi,880*dpi));Check(work.Contains(result),"Dialog crosses monitor boundary");
        }
        string before=DataJson.Write(new{E.State.Folders,E.State.Cards,E.State.Sessions,E.State.Rounds,E.State.Attempts,E.State.Statistics,E.State.Library});
        var originalBounds=WindowPlacement.Bounds(this);var originalState=WindowState;
        foreach(var monitor in System.Windows.Forms.Screen.AllScreens)
        {
            WindowState=WindowState.Normal;var a=monitor.WorkingArea;WindowPlacement.MoveForSmoke(this,new Rect(a.X+20,a.Y+20,Math.Min(1100,a.Width-40),Math.Min(780,a.Height-40)));WindowState=WindowState.Maximized;UpdateLayout();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
            {
                var editor=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);editor.UpdateLayout();
                Check(WindowPlacement.WorkArea(this).Contains(WindowPlacement.Bounds(editor)),"Editor escaped the owner's monitor");snapshot("editor-monitor-"+Array.IndexOf(System.Windows.Forms.Screen.AllScreens,monitor),editor);editor.Close();
            });
            Check(CardEditor.Show(this,app,null)==null,"Closing blank editor should cancel");
        }
        WindowState=WindowState.Normal;WindowPlacement.MoveForSmoke(this,originalBounds);WindowState=originalState;
        foreach(var theme in new[]{"dark","light"})foreach(var language in new[]{"ru","en"})
        {
            E.UpdateSettings(s=>{s.Theme=theme;s.Language=language;});Theme.Apply(theme);ShowHome();UpdateLayout();
            Check(libraryScroll!.HorizontalScrollBarVisibility==ScrollBarVisibility.Disabled&&libraryScroll.ScrollableWidth==0,"Sidebar should never scroll horizontally");
            var tooltip=new ToolTip{Content="Long folder path / Длинный путь к папке",PlacementTarget=this,IsOpen=true};tooltip.UpdateLayout();Check(tooltip.ActualWidth>0,"Tooltip failed to render");tooltip.IsOpen=false;
            var root=E.State.Library.First(n=>n.Kind==LibraryKind.Topic&&!n.Deleted);ShowTopic(root.Id);UpdateLayout();snapshot($"refresh-{theme}-{language}-sidebar",null);
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
            {
                var editor=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);snapshot($"refresh-{theme}-{language}-editor",editor);editor.Close();
            });CardEditor.Show(this,app,null);
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
            {
                var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);dialog.UpdateLayout();
                TextBox Box(string tag)=>Walk(dialog).OfType<TextBox>().First(b=>Equals(b.Tag,tag));
                Box("card-question").Text="проверка ввода";Box("card-answer").Text="input check";dialog.UpdateLayout();
                snapshot($"refresh-{theme}-{language}-filled",dialog);
                Walk(dialog).OfType<Button>().Single(b=>Equals(b.Content,T("Сохранить и добавить ещё","Save and add another"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            var entered=CardEditor.Show(this,app,null,out bool another);Check(entered?.Russian=="проверка ввода"&&entered.Variants.Single().Answer=="input check"&&another,"Editor input or Add another changed");
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
            {
                var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);dialog.UpdateLayout();
                var input=Walk(dialog).OfType<TextBox>().Single(t=>t.AcceptsReturn);input.Text="start / begin — начинать; приступать\ncompare — сравнивать\ninvalid input";
                Walk(dialog).OfType<Button>().Single(b=>Equals(b.Content,T("Распознать текст ↓","Parse text ↓"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));snapshot($"refresh-{theme}-{language}-import",dialog);
                var grid=Walk(dialog).OfType<DataGrid>().Single();
                Check(grid.Items.Count==3,"Import preview rows changed");
                var save=Walk(dialog).OfType<Button>().Single(b=>Equals(b.Content,T("Сохранить список","Save list")));
                Check(!save.IsEnabled,"Invalid import should not save");
                grid.CurrentCell=new DataGridCellInfo(grid.Items[2],grid.Columns[2]);
                Check(grid.BeginEdit(),"Import source cell cannot enter edit mode");
                dialog.UpdateLayout();
                Walk(grid).OfType<TextBox>().Single().Text="fixed — исправлено";
                grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);
                var validate=Walk(dialog).OfType<Button>().Single(b=>Equals(b.Content,T("Проверить таблицу","Validate table")));
                validate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(save.IsEnabled,"Corrected import should be ready to save");
                var row=(DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
                var include=Walk(row).OfType<CheckBox>().First();
                include.SetCurrentValue(ToggleButton.IsCheckedProperty,false);
                Check(!save.IsEnabled,"Changing inclusion should invalidate preview");
                validate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(save.IsEnabled,"Excluding one row should retain the other valid cards");
                snapshot($"refresh-{theme}-{language}-import-corrected",dialog);
                dialog.Close();
            });Check(ImportDialog.Show(this,app,[])==null,"Cancel import should not save");
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>
            {
                var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);dialog.UpdateLayout();
                foreach(var button in Walk(dialog).OfType<Button>())
                {
                    var bounds=button.TransformToAncestor(dialog).TransformBounds(new Rect(button.RenderSize));
                    Check(bounds.Bottom<=dialog.ActualHeight&&bounds.Top>=0,"Prompt button clipped");
                }
                snapshot($"refresh-{theme}-{language}-prompt",dialog);dialog.Close();
            });Check(Dialogs.Prompt(this,T("Название","Name"),"Example")==null,"Cancel prompt should not save");
        }
        string after=DataJson.Write(new{E.State.Folders,E.State.Cards,E.State.Sessions,E.State.Rounds,E.State.Attempts,E.State.Statistics,E.State.Library});Check(before==after,"Visual dialogs changed learning data");
        E.UpdateSettings(s=>{s.Theme="dark";s.Language="ru";});Theme.Apply("dark");ShowHome();
    }
}
