using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private void CardEditorSmoke(Action<string,FrameworkElement?> snapshot)
    {
        static IEnumerable<DependencyObject> Walk(DependencyObject p){for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);yield return c;foreach(var n in Walk(c))yield return n;}}
        void Check(bool ok,string message){if(!ok)throw new InvalidOperationException("Card editor: "+message);}
        Window Modal()=>Application.Current.Windows.OfType<Window>().Single(w=>w.Owner==this);
        List<TextBox> Boxes(string tag)=>Walk(Modal()).OfType<TextBox>().Where(b=>Equals(b.Tag,tag)).ToList();
        void Press(string tag,int index=0){Walk(Modal()).OfType<Button>().Where(b=>Equals(b.Tag,tag)&&b.IsVisible).ElementAt(index).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Modal().UpdateLayout();}
        void Click(string ru,string en){Walk(Modal()).OfType<Button>().Single(b=>Equals(b.Content,T(ru,en))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        string Problem()=>Walk(Modal()).OfType<TextBlock>().Single(t=>Equals(t.Tag,"card-problem")).Text;
        void Enter(TextBox box,bool repeat=false)
        {
            var source=PresentationSource.FromVisual(box)!;
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent});
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.PreviewKeyUpEvent});
        }
        CardText? Open(CardText? card,Action act)
        {
            Exception? failure=null;
            // A failed check must not leave the test hanging behind an open window.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>{try{act();}catch(Exception ex){failure=ex;foreach(var w in Application.Current.Windows.OfType<Window>().Where(w=>w.Owner==this).ToList())w.Close();}});
            var result=CardEditor.Show(this,app,card);if(failure!=null)throw new InvalidOperationException(failure.Message,failure);return result;
        }
        EnterWorkspace(Workspace.LegacyId);
        foreach(string language in new[]{"ru","en"})
        {
            E.UpdateSettings(s=>s.Language=language);Render();
            var made=Open(null,()=>
            {
                Check(Boxes("card-question").Count==1&&Boxes("card-answer").Count==1&&Boxes("card-note").Count==0&&!Walk(Modal()).OfType<DataGrid>().Any(),"a new card must start with two plain fields");
                snapshot("editor-empty-"+language,Modal());
                Click("Сохранить","Save");Check(Problem()==T("Напишите вопрос.","Type the question."),"empty question must be explained");
                Boxes("card-question")[0].Text="начинать; приступать";Click("Сохранить","Save");Check(Problem()==T("Напишите правильный ответ.","Type the correct answer."),"empty answer must be explained");
                snapshot("editor-problem-"+language,Modal());
                Boxes("card-answer")[0].Text="start / begin";Modal().UpdateLayout();Check(!Walk(Modal()).OfType<TextBlock>().Single(t=>Equals(t.Tag,"card-problem")).IsVisible,"typing must clear the message");Press("split-answer");
                Check(Boxes("card-answer").Select(b=>b.Text).SequenceEqual(new[]{"start","begin"}),"split must make two answers");
                Press("add-answer");Boxes("card-answer")[2].Text="wrong one";Press("remove-answer",2);Check(Boxes("card-answer").Count==2,"remove must take out one answer");
                Press("add-note",1);Boxes("card-note")[0].Text="formal";Press("add-answer");Modal().UpdateLayout();snapshot("editor-several-"+language,Modal());
                Click("Сохранить","Save");
            });
            Check(made!=null&&made.Variants.Select(v=>v.Answer+v.Notes).SequenceEqual(new[]{"start","begin(formal)"})&&made.Russian=="начинать; приступать","saved card differs from the typed one");
            Check(CardFormat.Matches(made!,"begin")&&CardFormat.Matches(made!,"start")&&!CardFormat.Matches(made!,"start / begin"),"each answer must be accepted alone");
        }
        // Opening and saving without a change keeps every card as it was, whatever it contains.
        foreach(string source in new[]{"start / begin (formal) — начинать; приступать","a\\/b (x (y)) — вопрос (пояснение)","I'm (one) (two) — я","well\\-known (\"q\") — известный"})
        {
            var card=CardFormat.Parse(source);if(source.StartsWith("I'm"))card.Languages=new(){Question="uk",Answer="sk"};var same=Open(card,()=>{snapshot("editor-existing",Modal());Click("Сохранить","Save");});
            Check(same!=null&&DataJson.Write(same)==DataJson.Write(card),"unchanged card was rewritten: "+source+" -> "+(same==null?"not saved":DataJson.Write(same)));
        }
        // Enter: question, answer, save.
        var typed=Open(null,()=>
        {
            var question=Boxes("card-question")[0];question.Text="слово";Enter(question);Check(Modal().IsVisible,"Enter in the question must not save an unfinished card");
            var answer=Boxes("card-answer")[0];answer.Text="word";Enter(answer);
        });
        Check(typed?.Variants.Single().Answer=="word","Enter in the answer must save");
        Check(Open(typed,()=>{var question=Boxes("card-question")[0];question.Text="другое";Enter(question);Check(Modal().IsVisible&&Boxes("card-answer")[0].IsKeyboardFocused,"Enter in the question must lead to a filled answer too");Modal().Close();})==null,"closing must not save");
        // A note is plain text, whatever it contains, and never adds an accepted answer.
        foreach(var (note,stored) in new[]{("(US) / UK (rare)",@"(\(US\) / UK \(rare\))"),("a) \"b\" \\ c",@"(a\) \""b\"" \\ c)"),("(formal)","(formal)"),("well-known; often","(well-known; often)")})
        {
            var noted=Open(null,()=>{Boxes("card-question")[0].Text="слово";Boxes("card-answer")[0].Text="word";Press("add-note");Boxes("card-note")[0].Text=note;Click("Сохранить","Save");});
            Check(noted?.Variants.Count==1&&noted.Variants[0].Answer=="word"&&noted.Variants[0].Notes==stored,"note became card syntax: "+note+" -> "+DataJson.Write(noted));
            Check(!CardFormat.Matches(noted!,"UK")&&DataJson.Write(CardFormat.Parse(CardFormat.Export(noted!)))==DataJson.Write(new CardText{Variants=noted!.Variants,English=noted.English,Russian=noted.Russian}),"note does not survive export: "+note);
        }
        // Editing a stored note works on the text the learner sees and escapes it once.
        foreach(var (source,shown,stored) in new[]{(@"word (a\)) — слово","a)",@"(a\)!)"),("word (x (y)) — слово","x (y)",@"(x \(y\)!)"),("word (one) (two) — слово","one; two","(one; two!)"),("word (\"q\" z) — слово","q z","(q z!)"),("word (formal) \"in letters\" — слово","formal; in letters","(formal; in letters!)")})
        {
            var noted=Open(CardFormat.Parse(source),()=>{var box=Boxes("card-note")[0];Check(box.Text==shown,"stored note is shown as "+box.Text);box.Text+="!";Click("Сохранить","Save");});
            Check(noted?.Variants.Single().Notes==stored,"edited note was damaged: "+source+" -> "+noted?.Variants[0].Notes);
        }
        Check(Open(CardFormat.Parse(@"word (\(UK\)) — слово"),()=>{Boxes("card-note")[0].Text="(US)";Click("Сохранить","Save");})?.Variants.Single().Notes==@"(\(US\))","literal brackets of a stored note were stripped");
        // A saved answer cannot vanish by being cleared, only through its remove button.
        var pair=CardFormat.Parse("start / begin — начинать");
        Check(Open(pair,()=>{Boxes("card-answer")[0].Text="";Click("Сохранить","Save");Check(Modal().IsVisible&&Problem()==T("Напишите правильный ответ.","Type the correct answer."),"a cleared answer must be explained");Press("remove-answer",0);Check(!Walk(Modal()).OfType<TextBlock>().Single(t=>Equals(t.Tag,"card-problem")).IsVisible,"the message must go with its answer");Modal().Close();})==null,"a cleared answer was dropped");
        Check(Open(pair,()=>{Press("remove-answer",0);Click("Сохранить","Save");})?.Variants.Single().Answer=="begin","remove must take out the chosen answer");
        // The real path from the card list to the database: cancel writes nothing, saving without a change keeps the text and the schedule.
        var place=E.WorkspaceFolders.First(f=>!f.Deleted&&E.Cards(f.Id).Count>0);ShowFolder(place.Id);var kept=E.Cards(place.Id)[0];string text=DataJson.Write(kept.Text),before=DataJson.Write(E.State);var due=(place.DueAt,place.CompletedSessions,E.Cards(place.Id).Count);int version=kept.Version;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>Modal().Close());EditCard(place.Id,kept);E.Reload();Check(DataJson.Write(E.State)==before,"cancel changed the database");
        kept=E.Cards(place.Id).Single(c=>c.Id==kept.Id);
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>{Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>Click("Продолжить","Continue"));Click("Сохранить","Save");});EditCard(place.Id,kept);E.Reload();
        var after=E.Cards(place.Id).Single(c=>c.Id==kept.Id);place=E.Folder(place.Id);Check(DataJson.Write(after.Text)==text&&after.Version==version+1&&due==(place.DueAt,place.CompletedSessions,E.Cards(place.Id).Count),"saving through the list changed more than the version");
        E.UpdateSettings(s=>s.Language="ru");ShowHome();
    }
}
