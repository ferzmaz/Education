using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Education.Core;

namespace Education.Desktop;

public static class CardEditor
{
    internal static string Example(string language)=>language switch{"sk"=>"pracovať","uk"=>"працювати","ru"=>"работать",_=>"work"};
    public static CardText? Show(Window owner,App app,CardText? initial)
        =>Show(owner,app,initial,out _);
    public static CardText? Show(Window owner,App app,CardText? initial,out bool addAnother)
    {
        bool another=false;addAnother=false;CardText? result=null;
        string T(string r,string e)=>app.T(r,e);
        var languages=initial==null?DataJson.Clone(app.Engine.CurrentWorkspace.InputLanguages):new CardLanguages{Question=initial.QuestionLanguage,Answer=initial.AnswerLanguage};
        string LanguageName(string code)=>StudyLanguages.Name(code,app.Engine.State.Settings.Language);
        var window=Dialogs.Shell(owner,initial==null?T("Новая карточка","New card"):T("Редактировать карточку","Edit card"),700,560);
        var root=new DockPanel{LastChildFill=true};window.Content=root;var body=new StackPanel{Margin=new Thickness(28,22,28,14)};

        UIElement Caption(string text,string language)
        {
            var line=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(2,0,0,8)};
            line.Children.Add(new TrackedText{Text=text,FontSize=Theme.Size(13),FontWeight=FontWeights.SemiBold,Foreground=Theme.Accent,VerticalAlignment=VerticalAlignment.Center});
            var name=Dialogs.Label(language,13,Theme.Muted);name.Margin=new Thickness(12,0,0,0);name.VerticalAlignment=VerticalAlignment.Center;line.Children.Add(name);return line;
        }
        Grid Field(TextBox box,string placeholder,string accessibleName)
        {
            System.Windows.Automation.AutomationProperties.SetName(box,accessibleName);
            var hint=new TextBlock{Text=placeholder,Foreground=Theme.Muted,FontSize=box.FontSize,IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(27,0,14,0)};
            void Refresh()=>hint.Visibility=box.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            box.TextChanged+=(_,_)=>Refresh();Refresh();
            var field=new Grid();field.Children.Add(box);field.Children.Add(hint);return field;
        }
        TextBox Box(string tag,string text,double size,double height)=>new(){Tag=tag,Text=text,FontSize=Theme.Size(size),MinHeight=height,TextWrapping=TextWrapping.Wrap};
        string For(string language)=>T("например, ","for example, ")+Example(language);

        body.Children.Add(Caption(T("Вопрос","Question"),LanguageName(languages.Question)));
        var question=Box("card-question",initial?.Russian??"",21,56);body.Children.Add(Field(question,For(languages.Question),T("Вопрос","Question")));
        var meanings=Dialogs.Label(T("Несколько переводов разделяйте точкой с запятой","Separate several meanings with a semicolon")+"  ;",12,Theme.Muted);meanings.Margin=new Thickness(2,8,0,24);body.Children.Add(meanings);

        body.Children.Add(Caption(T("Ответ","Answer"),LanguageName(languages.Answer)));
        var answers=new StackPanel();body.Children.Add(answers);var rows=new List<AnswerRow>();
        var any=Dialogs.Label(T("Засчитается любой из этих ответов.","Any one of these answers counts as correct."),12,Theme.Muted);any.Margin=new Thickness(2,12,0,0);any.Tag="any-answer-hint";
        var add=new Button{Content=T("+ Ещё один правильный ответ","+ Another correct answer"),Tag="add-answer",Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,12,0,0)};
        var problem=Dialogs.Label("",14,Theme.Bad);problem.Tag="card-problem";problem.Visibility=Visibility.Collapsed;

        AnswerRow Create(string answer="",string note="")
        {
            var row=new AnswerRow(Box("card-answer",answer,21,56),Box("card-note",note,14,42));
            row.AnswerField=Field(row.Answer,For(languages.Answer),T("Правильный ответ","Correct answer"));
            row.NoteField=Field(row.Note,T("Пояснение. Видно после ответа, вводить его не нужно","Note. Shown after you answer, never typed"),T("Пояснение","Note"));row.NoteField.Margin=new Thickness(0,6,0,0);
            row.NoteVisible=note.Length>0;
            // A pasted "a / b" would otherwise be one long answer that nobody types.
            row.Split.Content=T("Это разные ответы? Разделить","Separate answers? Split them");row.Split.FontSize=Theme.Size(12.5);row.Split.Margin=new Thickness(0,6,0,0);row.Split.HorizontalAlignment=HorizontalAlignment.Left;row.Split.Background=Theme.Wash;row.Split.Tag="split-answer";
            string[] Parts()=>System.Text.RegularExpressions.Regex.Split(row.Answer.Text,@"\s+/\s+").Select(p=>p.Trim()).Where(p=>p.Length>0).ToArray();
            void Offer()=>row.Split.Visibility=Parts().Length>1?Visibility.Visible:Visibility.Collapsed;
            row.Answer.TextChanged+=(_,_)=>Offer();Offer();
            row.Split.Click+=(_,_)=>{var parts=Parts();if(parts.Length<2)return;int at=rows.IndexOf(row);row.Answer.Text=parts[0];rows.InsertRange(at+1,parts.Skip(1).Select(p=>Create(p)));Build();rows[at+parts.Length-1].Answer.Focus();};
            row.AddNote.Content=T("+ пояснение","+ note");row.AddNote.FontSize=Theme.Size(13);row.AddNote.Tag="add-note";row.AddNote.ToolTip=T("Например: разговорное. Пояснение видно после ответа, вводить его не нужно.","For example: informal. The note is shown after you answer, never typed.");
            row.AddNote.Click+=(_,_)=>{row.NoteVisible=true;Build();row.Note.Focus();};
            row.Remove.Content="×";row.Remove.FontSize=20;row.Remove.Width=44;row.Remove.Padding=new Thickness(0);row.Remove.Tag="remove-answer";row.Remove.ToolTip=T("Убрать этот ответ","Remove this answer");System.Windows.Automation.AutomationProperties.SetName(row.Remove,T("Убрать этот ответ","Remove this answer"));
            row.Remove.Click+=(_,_)=>{int at=rows.IndexOf(row);if(at<0||rows.Count<2)return;rows.RemoveAt(at);Build();rows[Math.Min(at,rows.Count-1)].Answer.Focus();};
            foreach(var side in new[]{row.AddNote,row.Remove}){side.Background=Brushes.Transparent;side.BorderBrush=Brushes.Transparent;side.Foreground=Theme.Muted;side.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(side,Dock.Right);}
            return row;
        }
        void Build()
        {
            answers.Children.Clear();problem.Visibility=Visibility.Collapsed;
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];row.Line.Children.Clear();
                if(i>0){var or=Dialogs.Label(T("или","or"),13,Theme.Muted);or.Margin=new Thickness(27,8,0,8);answers.Children.Add(or);}
                if(rows.Count>1)row.Line.Children.Add(row.Remove);
                if(!row.NoteVisible)row.Line.Children.Add(row.AddNote);
                row.Line.Children.Add(row.AnswerField);answers.Children.Add(row.Line);
                answers.Children.Add(row.Split);if(row.NoteVisible)answers.Children.Add(row.NoteField);
            }
            any.Visibility=rows.Count>1?Visibility.Visible:Visibility.Collapsed;
        }
        foreach(var variant in initial?.Variants??[]){var row=Create(variant.Answer,CardNotes.Shown(variant.Notes));row.StoredNote=variant.Notes.Trim();row.Stored=true;rows.Add(row);}
        if(rows.Count==0)rows.Add(Create());
        Build();body.Children.Add(any);body.Children.Add(add);add.Click+=(_,_)=>{rows.Add(Create());Build();rows[^1].Answer.Focus();};

        var bottom=new StackPanel{Margin=new Thickness(28,14,28,10)};var footer=new Border{Child=bottom,BorderBrush=Theme.Line,BorderThickness=new Thickness(0,1,0,0)};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        bottom.Children.Add(problem);window.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>problem.Visibility=Visibility.Collapsed));
        bool Fail(string message,TextBox? box=null){problem.Text=message;problem.Visibility=Visibility.Visible;box?.Focus();return false;}
        bool Read()
        {
            if(string.IsNullOrWhiteSpace(question.Text))return Fail(T("Напишите вопрос.","Type the question."),question);
            // An extra answer that was left empty is simply not used. A saved one disappears only through its own button.
            var used=rows.Where(r=>r.Stored||!string.IsNullOrWhiteSpace(r.Answer.Text)||!string.IsNullOrWhiteSpace(r.Note.Text)).ToList();
            var empty=used.Count==0?rows[0]:used.FirstOrDefault(r=>string.IsNullOrWhiteSpace(r.Answer.Text));
            if(empty!=null)return Fail(T("Напишите правильный ответ.","Type the correct answer."),empty.Answer);
            try
            {
                var text=CardFormat.ParseParts(string.Join(" / ",used.Select(r=>CardFormat.Literal(r.Answer.Text.Trim())+CardNotes.Write(r.Note.Text,r.StoredNote))),question.Text);
                text.Languages=initial!=null&&initial.Languages==null?null:DataJson.Clone(languages);result=text;return true;
            }
            catch(RuleException ex){return Fail(app.ErrorText(ex));}
        }
        void Accept(bool more){if(!Read())return;another=more;window.DialogResult=true;}
        var buttons=new WrapPanel();bottom.Children.Add(buttons);
        var save=new Button{Content=T("Сохранить","Save"),Background=Theme.Accent,Foreground=Theme.OnAccent,FontWeight=FontWeights.SemiBold};save.Click+=(_,_)=>Accept(false);buttons.Children.Add(save);
        if(initial==null){var more=new Button{Content=T("Сохранить и добавить ещё","Save and add another")};more.Click+=(_,_)=>Accept(true);buttons.Children.Add(more);}
        buttons.Children.Add(new Button{Content=T("Отмена","Cancel"),IsCancel=true});
        var effect=Dialogs.Label(initial==null?T("Новая карточка начнёт расписание папки заново.","A new card restarts this folder's schedule."):T("Незавершённый круг отменится, история сохранится.","Unfinished rounds are cancelled, history is kept."),12,Theme.Muted);effect.Margin=new Thickness(2,4,0,4);bottom.Children.Add(effect);

        // Enter leads through the form: question, answer, save. It acts on release, so a held key cannot also confirm the next window.
        bool armed=false;
        window.PreviewKeyDown+=(_,e)=>{if(e.Key!=System.Windows.Input.Key.Enter||e.OriginalSource is not TextBox)return;e.Handled=true;if(!e.IsRepeat)armed=true;};
        window.PreviewKeyUp+=(_,e)=>
        {
            if(e.Key!=System.Windows.Input.Key.Enter||!armed)return;armed=false;e.Handled=true;
            if(e.OriginalSource==question&&!string.IsNullOrWhiteSpace(question.Text)){rows[0].Answer.Focus();rows[0].Answer.CaretIndex=rows[0].Answer.Text.Length;}else Accept(false);
        };
        root.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});window.Loaded+=(_,_)=>question.Focus();
        bool accepted=window.ShowDialog()==true;addAnother=accepted&&another;return accepted?result:null;
    }
    private sealed class AnswerRow(TextBox answer,TextBox note)
    {
        public TextBox Answer=>answer;public TextBox Note=>note;public Grid AnswerField=null!,NoteField=null!;public bool NoteVisible,Stored;public string StoredNote="";
        public readonly DockPanel Line=new();public readonly Button AddNote=new(),Remove=new(),Split=new();
    }
}
public static class ImportDialog
{
    public static List<CardText>? Show(Window owner,App app,List<CardText> existing)
    {
        string T(string r,string e)=>app.T(r,e);
        var languages=DataJson.Clone(app.Engine.CurrentWorkspace.InputLanguages);
        string LanguageName(string code)=>StudyLanguages.Name(code,app.Engine.State.Settings.Language);
        CardText Parse(string source){var text=CardFormat.Parse(source);text.Languages=DataJson.Clone(languages);return text;}
        string sample=CardEditor.Example(languages.Answer)+" — "+CardEditor.Example(languages.Question);
        var w=Dialogs.Shell(owner,T("Массовая вставка","Paste cards"),1180,880);var root=new DockPanel{Margin=new Thickness(26,20,26,18)};w.Content=root;
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        top.Children.Add(Dialogs.Heading(T("Добавить список карточек","Add a list of cards"),T("Вставьте текст, проверьте результат и сохраните готовые строки.","Paste your text, review the result and save the ready rows.")));
        top.Children.Add(Dialogs.Label(T("Порядок строки: ","Line order: ")+LanguageName(languages.Answer)+T(" (ответ) — "," (answer) — ")+LanguageName(languages.Question)+T(" (вопрос)"," (prompt)"),13,Theme.Accent));
        top.Children.Add(Dialogs.Label(T("Одна строка — карточка. / разделяет ответы; ; разделяет переводы. Скобки — пояснения.","One line per card. / separates answers; ; separates translations. Parentheses contain notes."),13,Theme.Muted));
        var input=new TextBox{AcceptsReturn=true,Height=132,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap,Text="",ToolTip=sample};top.Children.Add(input);
        top.Children.Add(new TextBlock{Text=sample,Foreground=Theme.Muted,FontSize=12,Margin=new Thickness(4,8,0,4)});
        var rows=new ObservableCollection<ImportRow>();var grid=new DataGrid{ItemsSource=rows,MinRowHeight=46};
        grid.Columns.Add(new DataGridCheckBoxColumn{Header=T("Включить","Include"),Binding=new Binding("Include"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},Width=75});
        MainWindow.Column(grid,"№","Number",true,.3);MainWindow.Column(grid,T("Исходная строка","Source line"),"Source",false,2.3);MainWindow.Column(grid,LanguageName(languages.Answer),"English",true,1.2);MainWindow.Column(grid,LanguageName(languages.Question),"Russian",true,1.2);MainWindow.Column(grid,T("Статус","Status"),"Status",true,1.5);
        grid.Columns.Add(new DataGridCheckBoxColumn{Header=T("Дубликат отдельно","Keep duplicate"),Binding=new Binding("KeepDuplicate"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},Width=130});
        Theme.StyleCardList(grid);
        VirtualizingPanel.SetScrollUnit(grid,ScrollUnit.Pixel);
        var checks=new Style(typeof(CheckBox),(Style)grid.Resources[typeof(CheckBox)]);
        checks.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center));
        checks.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center));
        foreach(var column in grid.Columns.OfType<DataGridCheckBoxColumn>())
        {
            column.ElementStyle=checks;
            column.EditingElementStyle=checks;
        }
        var statusColumn=grid.Columns.OfType<DataGridTextColumn>().Single(c=>c.Binding is Binding{Path.Path:"Status"});
        int statusIndex=grid.Columns.IndexOf(statusColumn);
        var statusBorder=new FrameworkElementFactory(typeof(Border));
        statusBorder.SetValue(Border.CornerRadiusProperty,new CornerRadius(9));
        statusBorder.SetValue(Border.PaddingProperty,new Thickness(10,6,10,6));
        statusBorder.SetValue(FrameworkElement.MarginProperty,new Thickness(8));
        statusBorder.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        var statusStyle=new Style(typeof(Border));
        statusStyle.Setters.Add(new Setter(Border.BackgroundProperty,Theme.Wash));
        var invalid=new DataTrigger{Binding=new Binding("State"),Value="error"};
        invalid.Setters.Add(new Setter(Border.BackgroundProperty,new SolidColorBrush(Color.FromArgb(36,239,105,112))));
        statusStyle.Triggers.Add(invalid);
        var excluded=new DataTrigger{Binding=new Binding("State"),Value="excluded"};
        excluded.Setters.Add(new Setter(UIElement.OpacityProperty,.55));
        statusStyle.Triggers.Add(excluded);
        statusBorder.SetValue(FrameworkElement.StyleProperty,statusStyle);
        var statusText=new FrameworkElementFactory(typeof(TextBlock));
        statusText.SetBinding(TextBlock.TextProperty,new Binding("Status"));
        statusText.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);
        statusText.SetValue(TextBlock.FontSizeProperty,12d);
        statusText.SetValue(TextBlock.ForegroundProperty,Theme.Text);
        statusBorder.AppendChild(statusText);
        grid.Columns.Remove(statusColumn);
        grid.Columns.Insert(statusIndex,new DataGridTemplateColumn{Header=T("Статус","Status"),Width=new DataGridLength(1.5,DataGridLengthUnitType.Star),MinWidth=120,IsReadOnly=true,CellTemplate=new DataTemplate{VisualTree=statusBorder}});
        var bottom=new StackPanel{Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        var summary=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Theme.Accent,Margin=new Thickness(0,0,0,8)};bottom.Children.Add(summary);
        var actions=new WrapPanel();bottom.Children.Add(actions);
        List<CardText> candidates=[];int blanks=0;bool validated=false;List<CardText>? result=null;
        var save=new Button{Content=T("Сохранить список","Save list"),Background=Theme.Accent,Foreground=Theme.OnAccent,FontWeight=FontWeights.SemiBold,IsEnabled=false};
        void Invalidate(){validated=false;save.IsEnabled=false;summary.Text=T("Данные изменены — нажмите «Проверить таблицу».","Data changed — click Validate table.");}
        void Validate()
        {
            grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);
            var keys=existing.Select(CardFormat.DuplicateKey).ToHashSet();candidates=[];int errors=0,skipped=0,excluded=0;
            foreach(var row in rows)
            {
                row.English="";row.Russian="";
                if(!row.Include){row.Status=T("Исключена вами","Excluded by you");row.State="excluded";row.Refresh();excluded++;continue;}
                try
                {
                    var parsed=Parse(row.Source);row.English=CardFormat.Display(parsed.English);row.Russian=CardFormat.Display(parsed.Russian);
                    if(!keys.Add(CardFormat.DuplicateKey(parsed))&&!row.KeepDuplicate){row.Status=T("Дубликат: будет пропущен","Duplicate: will skip");row.State="excluded";skipped++;}
                    else{row.Status=T("Готово","Ready");row.State="ready";candidates.Add(parsed);}
                }
                catch(Exception ex){row.Status=app.ErrorText(ex);row.State="error";errors++;}
                row.Refresh();
            }
            summary.Text=T($"Добавить: {candidates.Count} · Дубликаты: {skipped} · Исключены: {excluded} · Пустые строки: {blanks} · Ошибки: {errors}",$"Add: {candidates.Count} · Duplicates: {skipped} · Excluded: {excluded} · Blank lines: {blanks} · Errors: {errors}");validated=true;save.IsEnabled=errors==0&&candidates.Count>0;
        }
        var parse=new Button{Content=T("Распознать текст ↓","Parse text ↓"),Margin=new Thickness(0,8,0,10)};parse.Click+=(_,_)=>
        {
            if(rows.Count>0&&!Dialogs.Ask(w,T("Обновить таблицу?","Replace preview?"),T("Изменения в таблице будут заменены новым разбором исходного текста.","Table edits will be replaced by parsing the source text again.")))return;
            rows.Clear();blanks=0;int number=0;foreach(string line in input.Text.Replace("\r\n","\n").Split('\n')){number++;if(string.IsNullOrWhiteSpace(line)){blanks++;continue;}var row=new ImportRow{Number=number,Source=line};row.Changed=Invalidate;rows.Add(row);}Validate();
        };top.Children.Add(parse);
        var check=new Button{Content=T("Проверить таблицу","Validate table")};check.Click+=(_,_)=>Validate();actions.Children.Add(check);
        var edit=new Button{Content=T("Редактор выбранной строки","Edit selected card")};edit.Click+=(_,_)=>
        {
            if(grid.SelectedItem is not ImportRow row)return;CardText? parsed=null;try{parsed=Parse(row.Source);}catch(RuleException){}var changed=CardEditor.Show(w,app,parsed);if(changed!=null){row.Source=CardFormat.Export(changed);row.Refresh();Validate();}
        };actions.Children.Add(edit);
        save.Click+=(_,_)=>{if(!validated)return;Validate();if(save.IsEnabled){result=candidates;w.DialogResult=true;}};actions.Children.Add(save);actions.Children.Add(new Button{Content=T("Отмена","Cancel"),IsCancel=true});root.Children.Add(grid);
        w.Loaded+=(_,_)=>input.Focus();return w.ShowDialog()==true?result:null;
    }
    private sealed class ImportRow:INotifyPropertyChanged
    {
        public Action? Changed;private string source="";private bool include=true,keep;
        public int Number{get;set;}
        public string Source{get=>source;set{source=value;Changed?.Invoke();}}
        public bool Include{get=>include;set{include=value;Changed?.Invoke();}}
        public bool KeepDuplicate{get=>keep;set{keep=value;Changed?.Invoke();}}
        public string English{get;set;}="";public string Russian{get;set;}="";public string Status{get;set;}="";
        public string State{get;set;}="";
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh()=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
    }
}
