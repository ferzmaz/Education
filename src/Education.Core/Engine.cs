namespace Education.Core;

public sealed partial class Engine
{
    private readonly Database db;
    private readonly Func<long> now;
    private readonly Random random;
    public AppState State { get; private set; }
    public static readonly TimeSpan[] Intervals = [TimeSpan.FromMinutes(15),TimeSpan.FromHours(1),TimeSpan.FromHours(8),TimeSpan.FromDays(1),TimeSpan.FromDays(3),TimeSpan.FromDays(7),TimeSpan.FromDays(30)];
    public Engine(Database database, Func<long>? clock=null, Random? rng=null) {db=database;now=clock??(()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());random=rng??Random.Shared;State=db.Load();if(!State.Workspaces.Any(w=>w.Id==CurrentWorkspaceId))CurrentWorkspaceId=State.Workspaces[0].Id;}
    public long Now => now();
    public StatisticsReader Statistics => new(State,CurrentWorkspaceId);
    private void Record(StatisticsEventKind kind,Guid folder,IEnumerable<Card>? cards=null,bool empty=false)
    {
        var e=StatisticsLedger.Event(kind,folder,Now);e.Empty=empty;
        e.Cards=cards?.Select(c=>new StatisticsCardResult{CardId=c.Id,Version=c.Version}).ToList()??[];
        StatisticsLedger.Append(State.Statistics,e);
    }
    public TimeSpan NextInterval(Guid folderId)=>Intervals[(int)Math.Min(Folder(folderId).CompletedSessions,6)];
    public void Reload() {State=db.Load();Changes++;if(!State.Workspaces.Any(w=>w.Id==CurrentWorkspaceId))CurrentWorkspaceId=State.Workspaces[0].Id;}
    public Folder Folder(Guid id) => State.Folders.Single(x=>x.Id==id&&!x.Deleted&&InWorkspace(id));
    public List<Card> Cards(Guid folderId) {Folder(folderId);return State.Cards.Where(x=>x.FolderId==folderId&&!x.Deleted).ToList();}
    public Session Session(Guid id) {var session=State.Sessions.Single(x=>x.Id==id);if(!InWorkspace(session.FolderId))throw new RuleException("InvalidState");return session;}
    public Round? CurrentRound(Session s) => State.Rounds.FirstOrDefault(r=>r.Id==s.RoundId);
    public bool CanFinish(Session s) => InWorkspace(s.FolderId)&&s.State==Life.Active && State.Rounds.Any(r=>r.SessionId==s.Id&&r.State==Life.Completed);
    public Session? Active(Guid folderId,bool free) {Folder(folderId);return State.Sessions.FirstOrDefault(s=>s.FolderId==folderId&&s.State==Life.Active&&(s.Mode==Mode.Free)==free);}
    public bool HasActiveRounds(Guid folderId) {Folder(folderId);return State.Sessions.Where(s=>s.FolderId==folderId&&s.State==Life.Active).Any(s=>CurrentRound(s)?.State==Life.Active);}
    private T Change<T>(Func<T> action,bool backup=false,bool quiet=false)
    {
        var before=Undo(State);
        try {if(backup)db.AutoBackup();var result=action();Validator.Validate(State);db.Save(State);if(!quiet)Changes++;return result;}
        catch {State=before;throw;}
    }
    // The state to return to when a change fails. Answers, journal entries and finished rounds are never edited, so both share them.
    private static AppState Undo(AppState state)
    {
        var (attempts,events,rounds)=(state.Attempts,state.Statistics.Events,state.Rounds);
        try{state.Attempts=[];state.Statistics.Events=[];state.Rounds=[];var copy=DataJson.Clone(state);copy.Attempts=[..attempts];copy.Statistics.Events=[..events];copy.Rounds=rounds.Select(r=>r.State==Life.Active?DataJson.Clone(r):r).ToList();return copy;}
        finally{state.Attempts=attempts;state.Statistics.Events=events;state.Rounds=rounds;}
    }
    private void Change(Action action,bool backup=false,bool quiet=false)=>Change(()=>{action();return true;},backup,quiet);
    public Guid CreateFolder(string name,Guid? parent=null) => Change(()=> {CheckName(name);CheckParent(parent);var f=new Folder{Name=name.Trim()};State.Folders.Add(f);State.Library.Add(new(){Id=f.Id,Kind=LibraryKind.Folder,ParentId=parent,Position=NextPosition(parent)});AssignWorkspace(f.Id);Record(StatisticsEventKind.FolderCreated,f.Id);return f.Id;});
    private void CheckName(string name,Guid? except=null) {if(string.IsNullOrWhiteSpace(name))throw new RuleException("NameRequired");}
    public void Rename(Guid id,string name)=>Change(()=>{CheckName(name,id);Folder(id).Name=name.Trim();},true);
    public void DeleteFolder(Guid id)=>Change(()=>DeleteFolderCore(id),true);
    private void DeleteFolderCore(Guid id){var f=Folder(id);f.Deleted=true;Reset(f);foreach(var c in State.Cards.Where(c=>c.FolderId==id))c.Deleted=true;State.Library.Single(n=>n.Id==id).Deleted=true;Record(StatisticsEventKind.FolderDeleted,id,State.Cards.Where(c=>c.FolderId==id),true);}
    public int AddCards(Guid folderId,IEnumerable<CardText> texts,bool keepDuplicates=false)
    {
        Folder(folderId);
        var keys=Cards(folderId).Select(c=>CardFormat.DuplicateKey(c.Text)).ToHashSet();
        var pending=new List<CardText>();
        foreach(var t in texts)if(keepDuplicates||keys.Add(CardFormat.DuplicateKey(t)))pending.Add(DataJson.Clone(t));
        if(pending.Count==0)return 0;
        return Change(()=>{var f=Folder(folderId);var added=pending.Select(t=>new Card{FolderId=folderId,Text=t}).ToList();State.Cards.AddRange(added);f.Revision++;Reset(f);Record(StatisticsEventKind.CardsAdded,folderId,added);return pending.Count;},true);
    }
    public void EditCard(Guid id,CardText text)=>Change(()=>{var c=State.Cards.Single(c=>c.Id==id&&!c.Deleted);Folder(c.FolderId);c.Text=DataJson.Clone(text);c.Version++;Edited(Folder(c.FolderId));Record(StatisticsEventKind.CardEdited,c.FolderId,[c]);},true);
    public void DeleteCards(Guid folderId,IEnumerable<Guid> ids)
    {
        var set=ids.ToHashSet();if(set.Count==0)return;
        Change(()=>{var deleted=Cards(folderId).Where(c=>set.Contains(c.Id)).ToList();foreach(var c in deleted)c.Deleted=true;var f=Folder(folderId);Edited(f);if(Cards(folderId).Count==0)Reset(f);Record(StatisticsEventKind.CardsDeleted,folderId,deleted,Cards(folderId).Count==0);},true);
    }
    private void CancelRound(Session s)
    {
        var r=CurrentRound(s);if(r?.State==Life.Active){r.State=Life.Cancelled;r.FinishedAt=now();}
        s.RoundId=null;s.CurrentCardId=null;s.LastAttemptId=null;s.Draft="";s.Phase=Phase.Ready;
    }
    private void Edited(Folder f) {f.Revision++;foreach(var s in State.Sessions.Where(s=>s.FolderId==f.Id&&s.State==Life.Active))CancelRound(s);}
    private void Reset(Folder f)
    {
        f.Generation++;f.CompletedSessions=0;f.DueAt=null;f.DueId=null;
        foreach(var s in State.Sessions.Where(s=>s.FolderId==f.Id&&s.State==Life.Active)){CancelRound(s);s.State=Life.Cancelled;s.FinishedAt=now();}
    }
    public Guid Start(Guid folderId,bool free)=>Change(()=>
    {
        var f=Folder(folderId);if(Cards(folderId).Count==0)throw new RuleException("EmptyFolder");
        var existing=Active(folderId,free);if(existing!=null)return existing.Id;
        if(!free&&f.DueAt.HasValue&&f.DueAt>now())throw new RuleException("NotDue");
        var s=new Session{FolderId=folderId,Mode=free?Mode.Free:f.DueAt==null?Mode.Initial:Mode.Scheduled,Generation=f.Generation,DueId=free?null:f.DueId,StartedAt=now()};
        State.Sessions.Add(s);NewRound(s);return s.Id;
    });
    private void NewRound(Session s)
    {
        if(s.State!=Life.Active||CurrentRound(s)?.State==Life.Active)throw new RuleException("InvalidState");
        var cards=Cards(s.FolderId);if(cards.Count==0)throw new RuleException("EmptyFolder");
        var r=new Round{SessionId=s.Id,Number=State.Rounds.Count(r=>r.SessionId==s.Id)+1,ContentRevision=Folder(s.FolderId).Revision,StartedAt=now(),Cards=cards.Select(c=>new RoundCard{CardId=c.Id,Version=c.Version,Text=DataJson.Clone(c.Text)}).ToList(),Queue=cards.Select(c=>c.Id).ToList()};
        for(int i=r.Queue.Count-1;i>0;i--){int j=random.Next(i+1);(r.Queue[i],r.Queue[j])=(r.Queue[j],r.Queue[i]);}
        State.Rounds.Add(r);s.RoundId=r.Id;SelectQuestion(s,r);
    }
    public void AnotherRound(Guid sessionId)=>Change(()=>NewRound(Session(sessionId)));
    private static void SelectQuestion(Session s,Round r)
    {
        s.CurrentCardId=r.Queue[0];r.Queue.RemoveAt(0);s.QuestionToken=Guid.NewGuid();s.Phase=Phase.Question;s.LastAttemptId=null;s.Draft="";
    }
    public Guid Answer(Guid sessionId,Guid token,string answer,bool dontRemember=false)=>Change(()=>
    {
        var s=Session(sessionId);var duplicate=State.Attempts.FirstOrDefault(a=>a.Token==token&&State.Rounds.Any(r=>r.Id==a.RoundId&&r.SessionId==s.Id));if(duplicate!=null)return duplicate.Id;
        if(s.State!=Life.Active||s.Phase!=Phase.Question||s.QuestionToken!=token)throw new RuleException("InvalidState");
        if(!dontRemember&&string.IsNullOrWhiteSpace(answer))throw new RuleException("AnswerRequired");
        var r=CurrentRound(s)!;var c=r.Cards.Single(c=>c.CardId==s.CurrentCardId);
        bool correct=!dontRemember&&CardFormat.Matches(c.Text,answer);c.Attempts++;
        if(!correct){c.Errors++;c.Streak=0;c.Color=c.Errors==1?CardColor.Yellow:CardColor.Red;}
        else {c.Streak++;c.Color=c.Errors<2||c.Streak>=2?CardColor.Green:CardColor.Red;}
        if(c.Color!=CardColor.Green){int m=r.Queue.Count;int k=m<3?m:random.Next(3,Math.Min(7,m)+1);r.Queue.Insert(k,c.CardId);}
        var a=new Attempt{RoundId=r.Id,CardId=c.CardId,Token=token,At=now(),Answer=answer,Outcome=dontRemember?Outcome.DontRemember:correct?Outcome.Correct:Outcome.Incorrect};
        State.Attempts.Add(a);s.LastAttemptId=a.Id;s.Phase=Phase.Feedback;s.Draft="";
        if(r.Cards.All(c=>c.Color==CardColor.Green)){r.State=Life.Completed;r.FinishedAt=now();}
        return a.Id;
    });
    public void Next(Guid sessionId)=>Change(()=>{var s=Session(sessionId);if(s.State!=Life.Active||s.Phase!=Phase.Feedback)throw new RuleException("InvalidState");var r=CurrentRound(s)!;if(r.State==Life.Completed){s.Phase=Phase.Results;s.CurrentCardId=null;}else SelectQuestion(s,r);});
    public void SaveDraft(Guid sessionId,string draft)=>Change(()=>{var s=Session(sessionId);if(s.State==Life.Active&&s.Phase==Phase.Question)s.Draft=draft;},quiet:true);
    public void Finish(Guid sessionId)=>Change(()=>
    {
        var s=Session(sessionId);if(s.State==Life.Completed)return;if(!CanFinish(s))throw new RuleException("CompleteRoundFirst");
        var f=Folder(s.FolderId);if(f.Generation!=s.Generation)throw new RuleException("InvalidState");
        if(s.Mode!=Mode.Free)
        {
            if(s.Mode==Mode.Scheduled&&f.DueId!=s.DueId)throw new RuleException("InvalidState");
            long t=now();f.DueAt=t+(long)NextInterval(f.Id).TotalMilliseconds;f.CompletedSessions++;f.DueId=Guid.NewGuid();
        }
        if(CurrentRound(s)?.State==Life.Active)CancelRound(s);s.State=Life.Completed;s.FinishedAt=now();
        StatisticsLedger.Append(State.Statistics,StatisticsLedger.Submission(State,s,s.FinishedAt.Value));
    });
    public void Pause(Guid id,bool paused)=>Change(()=>Folder(id).Paused=paused);
    public void UpdateSettings(Action<Settings> update)=>Change(()=>update(State.Settings),quiet:true);
    public List<Notice> ClaimDue(int limit=int.MaxValue)
    {
        bool Eligible(Folder f)=>!f.Deleted&&!f.Paused&&f.DueAt<=now()&&f.DueId!=null;
        bool Ready(Folder f)=>!State.Notices.Any(n=>n.Id==f.DueId)||State.Notices.Any(n=>n.Id==f.DueId&&n.State=="Failed"&&n.RetryAt<=now());
        if(!State.Folders.Any(f=>Eligible(f)&&Ready(f)))return [];
        return Change(()=>
        {
        var claimed=new List<Notice>();
        foreach(var f in State.Folders.Where(f=>Eligible(f)&&Ready(f)).Take(limit))
        {
            var n=State.Notices.FirstOrDefault(n=>n.Id==f.DueId);
            if(n==null){n=new Notice{Id=f.DueId!.Value,FolderId=f.Id,At=now()};State.Notices.Add(n);}
            n.State="Claimed";n.Attempts++;claimed.Add(n);
        }
        return claimed;
        },quiet:true);
    }
    public void NoticeResult(Guid id,bool success,string error="",uint platformId=0)=>Change(()=>
    {
        var n=State.Notices.Single(n=>n.Id==id);n.State=success?"Submitted":"Failed";n.LastError=success?"":error;n.PlatformId=platformId;
        n.RetryAt=success?0:now()+(long)TimeSpan.FromMinutes(Math.Min(60,Math.Pow(2,Math.Min(n.Attempts-1,6)))).TotalMilliseconds;
    },quiet:true);
}
