using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Education.Core;

namespace Education.Desktop;

public sealed class AchievementChart : FrameworkElement
{
    private readonly IReadOnlyList<AchievementDay> days;
    private readonly bool folders;
    private readonly CultureInfo culture;
    private readonly string folderLabel,cardLabel,futureLabel;
    private int selected=-1;
    public event Action<AchievementDay>? DaySelected;
    public AchievementChart(IReadOnlyList<AchievementDay> days,bool folders,CultureInfo culture,string folderLabel,string cardLabel,string futureLabel)
    {
        this.days=days;this.folders=folders;this.culture=culture;this.folderLabel=folderLabel;this.cardLabel=cardLabel;this.futureLabel=futureLabel;
        Height=180;Focusable=true;Cursor=Cursors.Hand;AutomationProperties.SetName(this,folders?folderLabel:cardLabel);
        KeyboardNavigation.SetIsTabStop(this,true);
        MouseMove+=(_,e)=>Select(Index(e.GetPosition(this).X));MouseLeftButtonDown+=(_,e)=>{e.Handled=true;Keyboard.Focus(this);Select(Index(e.GetPosition(this).X));};
        KeyDown+=(_,e)=>{if(e.Key is Key.Left or Key.Right or Key.Home or Key.End){e.Handled=true;Select(e.Key==Key.Home?0:e.Key==Key.End?days.Count-1:Math.Clamp(selected+(e.Key==Key.Right?1:-1),0,days.Count-1));}};
        GotKeyboardFocus+=(_,_)=>{Select(Math.Max(0,selected));InvalidateVisual();};LostKeyboardFocus+=(_,_)=>InvalidateVisual();
    }
    protected override AutomationPeer OnCreateAutomationPeer()=>new FrameworkElementAutomationPeer(this);
    public string Description(AchievementDay day)=>day.Date.ToString("dd MMMM yyyy",culture)+" · "+(day.Folders.HasValue?$"{folderLabel}: {day.Folders} · {cardLabel}: {day.Cards}":futureLabel);
    private int Index(double x)=>Math.Clamp((int)((x-34)/Math.Max(1,ActualWidth-40)*days.Count),0,days.Count-1);
    private void Select(int index){if(selected==index)return;selected=index;ToolTip=Description(days[index]);AutomationProperties.SetName(this,Description(days[index]));DaySelected?.Invoke(days[index]);InvalidateVisual();}
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,ActualWidth,ActualHeight));
        double width=Math.Max(1,ActualWidth-40),height=130,step=width/days.Count;int max=Math.Max(1,days.Max(d=>(folders?d.Folders:d.Cards)??0));double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string text,double x,double y)=>dc.DrawText(new FormattedText(text,culture,FlowDirection.LeftToRight,new Typeface(Theme.Font,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),11,Theme.Muted,dpi),new Point(x,y));
        for(int i=0;i<3;i++){double y=8+height-i*height/2;dc.DrawLine(new Pen(Theme.Line,1),new Point(34,y),new Point(34+width,y));Label((max*i/2d).ToString("0.#",culture),0,y-7);}
        for(int i=0;i<days.Count;i++)
        {
            var value=folders?days[i].Folders:days[i].Cards;double x=34+i*step;
            if(i==selected)dc.DrawRoundedRectangle(Theme.Wash,IsKeyboardFocused?new Pen(Theme.Accent,1):null,new Rect(x,3,step,157),4,4);
            if(value.HasValue){double h=value.Value*height/max;dc.DrawRoundedRectangle(Theme.Accent,null,new Rect(x+step*.2,138-Math.Max(2,h),step*.6,Math.Max(2,h)),2,2);}
            if(days.Count<=7||i%5==0||i==days.Count-1)Label(days[i].Date.Day.ToString(),x+step*.2,145);
        }
    }
}
