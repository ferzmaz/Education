using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private void AlternativesFeedbackSmoke(Action<string,FrameworkElement?> snapshot)
    {
        static IEnumerable<DependencyObject> Walk(DependencyObject p){for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);yield return c;foreach(var n in Walk(c))yield return n;}}
        EnterWorkspace(E.CurrentWorkspaceId);
        var folder=E.CreateFolder("Alternatives feedback check");var text=CardFormat.Parse("on / ona má — Він / вона має");text.Languages=new(){Question="uk",Answer="sk"};E.AddCards(folder,[text]);var session=E.Start(folder,true);
        Navigate("study",folder,session);UpdateLayout();
        if(!Walk(page).OfType<TextBlock>().Any(t=>Equals(t.Tag,"answer-choice-hint")))throw new InvalidOperationException("Alternatives question hint missing");
        E.Answer(session,E.Session(session).QuestionToken,"on / ona má");
        string Learning()=>DataJson.Write(new{E.State.Folders,E.State.Cards,E.State.Sessions,E.State.Rounds,E.State.Attempts,E.State.Statistics});
        string before=Learning();
        foreach(string theme in new[]{"dark","light"})foreach(string language in new[]{"ru","en"})
        {
            E.UpdateSettings(s=>{s.Theme=theme;s.Language=language;});Theme.Apply(theme);Render();UpdateLayout();
            var answers=Walk(page).OfType<TextBlock>().Where(t=>Equals(t.Tag,"accepted-answer")).Select(t=>t.Text).ToArray();
            if(!answers.SequenceEqual(new[]{"on","ona má"}))throw new InvalidOperationException("Feedback does not distinguish alternatives");
            if(Walk(page).OfType<TextBlock>().Any(t=>t.Text==CardFormat.DisplayPair(text)))throw new InvalidOperationException("Ambiguous combined answer still displayed");
            snapshot($"alternatives-{theme}-{language}",null);
        }
        if(before!=Learning()||E.Session(session).Phase!=Phase.Feedback)throw new InvalidOperationException("Feedback render changed history or advanced session");
        E.UpdateSettings(s=>{s.Theme="dark";s.Language="ru";});Theme.Apply("dark");ShowSpaces();
    }
}
