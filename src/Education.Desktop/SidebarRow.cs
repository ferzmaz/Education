using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Education.Core;

namespace Education.Desktop;

// Clip the full-size row instead of scaling its text. The stack measures only
// the exposed part so that following rows and the scroll extent move together.
internal sealed class SidebarRow : Decorator
{
    private static readonly DependencyProperty RevealProperty=DependencyProperty.Register(
        nameof(Reveal),typeof(double),typeof(SidebarRow),
        new FrameworkPropertyMetadata(1d,FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double Reveal=>(double)GetValue(RevealProperty);
    public Guid Id { get; }
    public bool Expanded { get; }
    public RotateTransform Chevron { get; }
    public bool Leaving { get; private set; }

    public SidebarRow(LibraryNode node,bool expanded,Border content)
    {
        Id=node.Id;
        Expanded=expanded;
        Chevron=new RotateTransform(expanded?90:0);
        ClipToBounds=true;
        Child=content;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var size=base.MeasureOverride(constraint);
        return new Size(size.Width,size.Height*Reveal);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double amount=Reveal;
        Child.Opacity=amount;
        Child.Arrange(new Rect(0,-8*(1-amount),size.Width,Child.DesiredSize.Height));
        return size;
    }

    private static DoubleAnimation Motion(double from,double to,double milliseconds)=>
        new(from,to,TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}
        };

    private void Appear(SidebarRow? previous,int index)
    {
        double start=previous?.Reveal??0;
        if(start<1)
        {
            // A short cascade, bounded even for very large branches.
            var animation=Motion(start,1,210+Math.Min(index,5)*12);
            SetValue(RevealProperty,start);
            animation.Completed+=(_,_)=>
            {
                if(Leaving)return;
                ClearValue(RevealProperty);
                BeginAnimation(RevealProperty,null);
            };
            BeginAnimation(RevealProperty,animation);
        }
        if(previous!=null && previous.Chevron.Angle!=Chevron.Angle)
        {
            var turn=Motion(previous.Chevron.Angle,Chevron.Angle,205);
            Chevron.Angle=previous.Chevron.Angle;
            turn.Completed+=(_,_)=>
            {
                Chevron.Angle=Expanded?90:0;
                Chevron.BeginAnimation(RotateTransform.AngleProperty,null);
            };
            Chevron.BeginAnimation(RotateTransform.AngleProperty,turn);
        }
    }

    private void Disappear(StackPanel owner)
    {
        // A closing branch is visual only. Never let it intercept clicks, Tab or drops.
        Leaving=true;
        IsHitTestVisible=false;
        IsEnabled=false;
        var animation=Motion(Reveal,0,185);
        animation.EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseInOut};
        animation.Completed+=(_,_)=>owner.Children.Remove(this);
        SetValue(RevealProperty,Reveal);
        BeginAnimation(RevealProperty,animation);
    }

    public static void Transition(StackPanel panel,SidebarRow[] oldRows)
    {
        if(oldRows.Length==0)return;
        var oldById=oldRows.ToDictionary(r=>r.Id);
        var current=panel.Children.Cast<SidebarRow>().ToDictionary(r=>r.Id);
        int index=0;
        foreach(var row in current.Values)
        {
            oldById.TryGetValue(row.Id,out var previous);
            if(previous!=null)index=0;
            row.Appear(previous,index++);
        }
        // Keep disappearing rows directly below their original parent, even
        // if another branch opens in the same navigation action.
        int insert=-1;
        SidebarRow? anchor=null;
        foreach(var old in oldRows)
        {
            if(current.TryGetValue(old.Id,out var kept)){anchor=kept;continue;}
            if(old.Reveal<=0)continue;
            if(anchor!=null){insert=panel.Children.IndexOf(anchor)+1;anchor=null;}
            if(insert<0)continue;
            panel.Children.Insert(insert++,old);
            old.Disappear(panel);
        }
    }
}
