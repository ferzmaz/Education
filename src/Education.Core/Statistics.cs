using System.Text.Json.Serialization;

namespace Education.Core;

public enum Mastery { Learning, Learned, Refresh }
public enum StatisticsEventKind { FolderCreated, CardsAdded, CardEdited, CardsDeleted, FolderDeleted, Submission, Baseline }
public sealed class StatisticsCardResult
{
    public Guid CardId { get; set; }
    public int Version { get; set; }
    public bool? Success { get; set; }
    public string Reason { get; set; } = "";
}
public sealed class StatisticsEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long Sequence { get; set; }
    public long At { get; set; }
    public string LocalDay { get; set; } = "";
    public int OffsetMinutes { get; set; }
    public string TimeZone { get; set; } = "";
    public StatisticsEventKind Kind { get; set; }
    public Guid FolderId { get; set; }
    public Guid? SessionId { get; set; }
    public Guid? RoundId { get; set; }
    public Mode? Mode { get; set; }
    public int Revision { get; set; }
    public string Source { get; set; } = "Exact";
    public List<StatisticsCardResult> Cards { get; set; } = [];
    public List<StatisticsCardResult> Composition { get; set; } = [];
    public bool? FolderSuccess { get; set; }
    public double? Rate { get; set; }
    public string Reason { get; set; } = "";
    public bool CounterKnown { get; set; } = true;
    public bool Empty { get; set; }
}
public sealed class MasteryProgress
{
    public Guid Id { get; set; }
    public Guid FolderId { get; set; }
    public int Version { get; set; }
    public Mastery Status { get; set; }
    public int Streak { get; set; }
    public bool AchievedInCycle { get; set; }
    public long? FirstAt { get; set; }
    public string? FirstDay { get; set; }
    public int FirstOffsetMinutes { get; set; }
    public string FirstTimeZone { get; set; } = "";
    public int Additions { get; set; }
    public bool CounterKnown { get; set; } = true;
    public long LastSequence { get; set; }
    public void Reset() { Status=Mastery.Learning; Streak=0; AchievedInCycle=false; }
    public void Evaluate(bool success,StatisticsEvent e)
    {
        if(AchievedInCycle) Status=success?Mastery.Learned:Mastery.Refresh;
        else
        {
            Streak=success?Math.Min(2,Streak+1):0;
            if(Streak==2) { AchievedInCycle=true; Status=Mastery.Learned; }
        }
        if(Status==Mastery.Learned&&FirstAt==null)
        { FirstAt=e.At; FirstDay=e.LocalDay; FirstOffsetMinutes=e.OffsetMinutes; FirstTimeZone=e.TimeZone; }
    }
}
public sealed class StatisticsState
{
    public List<StatisticsEvent> Events { get; set; } = [];
    public Dictionary<Guid,MasteryProgress> Cards { get; set; } = [];
    public Dictionary<Guid,MasteryProgress> Folders { get; set; } = [];
    public List<string> MigrationIssues { get; set; } = [];
    public int RecoveredFull { get; set; }
    public int RecoveredPartial { get; set; }
    public int RecoveredSkipped { get; set; }
    public string LegacyTimeZone { get; set; } = "";
    public long MigratedAt { get; set; }
    [JsonIgnore] public long LastSequence => Events.Count==0?0:Events[^1].Sequence;
}

public static class StatisticsLedger
{
    public static StatisticsEvent Event(StatisticsEventKind kind,Guid folderId,long at)
    {
        var local=TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(at),TimeZoneInfo.Local);
        return new(){Kind=kind,FolderId=folderId,At=at,LocalDay=local.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),OffsetMinutes=(int)local.Offset.TotalMinutes,TimeZone=TimeZoneInfo.Local.Id};
    }
    public static void Append(StatisticsState state,StatisticsEvent e)
    { e.Sequence=state.LastSequence+1;state.Events.Add(e);Apply(state,e); }
    public static void Rebuild(StatisticsState state)
    { state.Cards.Clear();state.Folders.Clear();foreach(var e in state.Events.OrderBy(e=>e.Sequence))Apply(state,e); }
    private static MasteryProgress Folder(StatisticsState s,Guid id)
    { if(!s.Folders.TryGetValue(id,out var p))s.Folders[id]=p=new(){Id=id,FolderId=id};return p; }
    private static MasteryProgress Card(StatisticsState s,Guid folder,StatisticsCardResult c)
    {
        if(!s.Cards.TryGetValue(c.CardId,out var p))s.Cards[c.CardId]=p=new(){Id=c.CardId,FolderId=folder,Version=c.Version};
        if(p.Version!=c.Version){p.Reset();p.Version=c.Version;}return p;
    }
    private static void Apply(StatisticsState s,StatisticsEvent e)
    {
        var f=Folder(s,e.FolderId);f.LastSequence=e.Sequence;
        switch(e.Kind)
        {
            case StatisticsEventKind.CardsAdded:
                f.Additions+=e.Cards.Count;if(f.Additions>=4)f.Reset();
                foreach(var c in e.Cards){var p=Card(s,e.FolderId,c);p.Reset();p.LastSequence=e.Sequence;}break;
            case StatisticsEventKind.CardEdited:
                foreach(var c in e.Cards){var p=Card(s,e.FolderId,c);p.Reset();p.LastSequence=e.Sequence;}break;
            case StatisticsEventKind.FolderDeleted: f.Reset();break;
            case StatisticsEventKind.CardsDeleted: if(e.Empty)f.Reset();break;
            case StatisticsEventKind.Submission:
                foreach(var c in e.Cards)
                {
                    if(!c.Success.HasValue&&e.Source!="Legacy")continue;
                    var p=Card(s,e.FolderId,c);p.LastSequence=e.Sequence;
                    if(c.Success.HasValue)p.Evaluate(c.Success.Value,e);
                    else if(e.Source=="Legacy")p.Reset();
                }
                if(e.FolderSuccess.HasValue)
                {
                    // Legacy revision gaps have no mutation log: never join unproven series.
                    if(e.Source=="Legacy"&&f.Version!=0&&f.Version!=e.Revision)f.Reset();
                    f.Version=e.Revision;f.Evaluate(e.FolderSuccess.Value,e);
                    if(e.FolderSuccess.Value){f.Additions=0;f.CounterKnown=true;}
                }
                else if(e.Source=="Legacy")f.Reset();
                break;
            case StatisticsEventKind.Baseline:
                foreach(var c in e.Cards){var p=Card(s,e.FolderId,c);p.LastSequence=e.Sequence;}
                f.CounterKnown=e.CounterKnown;if(!e.CounterKnown){f.Additions=0;f.Reset();}
                if(e.Empty)f.Reset();break;
        }
    }
    public static StatisticsEvent Submission(AppState state,Session session,long at,bool legacy=false)
    {
        var e=Event(StatisticsEventKind.Submission,session.FolderId,at);e.SessionId=session.Id;e.Mode=session.Mode;e.Source=legacy?"Legacy":"Exact";
        var folder=state.Folders.Single(f=>f.Id==session.FolderId);
        var current=state.Cards.Where(c=>c.FolderId==folder.Id&&!c.Deleted).ToDictionary(c=>c.Id);
        if(!legacy)e.Composition=current.Values.Select(c=>new StatisticsCardResult{CardId=c.Id,Version=c.Version}).ToList();
        var r=state.Rounds.Where(r=>r.SessionId==session.Id&&r.State==Life.Completed).OrderBy(r=>r.Number).ThenBy(r=>r.Id).FirstOrDefault();
        if(r==null){e.Reason="No complete round";return e;}e.RoundId=r.Id;e.Revision=r.ContentRevision;
        var attempts=state.Attempts.Select((a,i)=>(a,i)).Where(x=>x.a.RoundId==r.Id).GroupBy(x=>x.a.CardId).ToDictionary(g=>g.Key,g=>(legacy?g.OrderBy(x=>x.a.At).ThenBy(x=>x.i).ThenBy(x=>x.a.Id):g.OrderBy(x=>x.i)).Select(x=>x.a).ToList());
        foreach(var rc in r.Cards)
        {
            var item=new StatisticsCardResult{CardId=rc.CardId,Version=rc.Version};e.Cards.Add(item);
            if(!attempts.TryGetValue(rc.CardId,out var aa)||aa.Count!=rc.Attempts||aa.Count==0||aa.Count(a=>a.Outcome!=Outcome.Correct)!=rc.Errors)
            {item.Reason="Incomplete or inconsistent attempts";continue;}
            if(aa.Where(a=>a.At==aa[0].At).Select(a=>a.Outcome).Distinct().Count()>1&&legacy)
            {item.Reason="Ambiguous first attempt order";continue;}
            bool valid=current.TryGetValue(rc.CardId,out var c)&&c.Version==rc.Version;
            if(legacy)
            {
                var next=state.Rounds.Where(x=>state.Sessions.Single(s=>s.Id==x.SessionId).FolderId==folder.Id&&x.StartedAt>at&&x.Cards.Any(y=>y.CardId==rc.CardId)).OrderBy(x=>x.StartedAt).ThenBy(x=>x.Number).FirstOrDefault();
                valid=valid||next?.Cards.Any(x=>x.CardId==rc.CardId&&x.Version==rc.Version)==true;
            }
            if(!valid){item.Reason="Version or presence at finish cannot be confirmed";continue;}
            item.Success=aa[0].Outcome==Outcome.Correct;
        }
        bool revision=folder.Revision==r.ContentRevision&&!folder.Deleted;
        if(legacy)
        {
            var next=state.Rounds.Where(x=>state.Sessions.Single(s=>s.Id==x.SessionId).FolderId==folder.Id&&x.StartedAt>at).OrderBy(x=>x.StartedAt).ThenBy(x=>x.Number).FirstOrDefault();
            revision=revision||next?.ContentRevision==r.ContentRevision;
        }
        bool same=legacy?revision:revision&&r.Cards.Count==current.Count&&r.Cards.All(x=>current.TryGetValue(x.CardId,out var c)&&c.Version==x.Version);
        if(legacy&&same)e.Composition=r.Cards.Select(c=>new StatisticsCardResult{CardId=c.CardId,Version=c.Version}).ToList();
        if(same&&e.Cards.All(c=>c.Success.HasValue))
        {e.FolderSuccess=e.Cards.All(c=>c.Success==true);e.Rate=100d*e.Cards.Count(c=>c.Success==true)/e.Cards.Count;}
        else e.Reason="Current full composition cannot be confirmed";
        return e;
    }
    public static void RecoverLegacy(AppState state,long at)
    {
        var stats=state.Statistics=new(){MigratedAt=at,LegacyTimeZone=state.Folders.Count>0?TimeZoneInfo.Local.Id:""};
        foreach(var pair in state.Sessions.Select((s,i)=>(s,i)).Where(x=>x.s.State==Life.Completed).OrderBy(x=>x.s.FinishedAt).ThenBy(x=>x.i).ThenBy(x=>x.s.Id))
        {
            var session=pair.s;if(session.FinishedAt==null){stats.RecoveredSkipped++;stats.MigrationIssues.Add($"{session.Id}: Missing finish time");continue;}
            var e=Submission(state,session,session.FinishedAt.Value,true);Append(stats,e);
            if(e.FolderSuccess.HasValue)stats.RecoveredFull++;
            else if(e.Cards.Any(c=>c.Success.HasValue))stats.RecoveredPartial++;else stats.RecoveredSkipped++;
            if(e.Reason.Length>0)stats.MigrationIssues.Add($"{session.Id}: {e.Reason}");
            foreach(var c in e.Cards.Where(c=>c.Reason.Length>0))stats.MigrationIssues.Add($"{session.Id}/{c.CardId}: {c.Reason}");
        }
        foreach(var f in state.Folders)
        {
            var success=stats.Events.LastOrDefault(e=>e.FolderId==f.Id&&e.FolderSuccess==true);
            var known=success?.Revision==f.Revision&&!f.Deleted;
            var e=Event(StatisticsEventKind.Baseline,f.Id,at);e.Source="Legacy";e.CounterKnown=known;e.Empty=!state.Cards.Any(c=>c.FolderId==f.Id&&!c.Deleted);
            e.Cards=state.Cards.Where(c=>c.FolderId==f.Id).Select(c=>new StatisticsCardResult{CardId=c.Id,Version=c.Version}).ToList();Append(stats,e);
            if(!known&&!f.Deleted)stats.MigrationIssues.Add($"{f.Id}: Additions before migration are unknown; exact counting starts at migration");
        }
    }
}

public sealed record StatisticsSummary(int LearnedFolders,int TotalFolders,int LearnedCards,int TotalCards,int RefreshCards);
public sealed record AchievementDay(DateOnly Date,int? Folders,int? Cards);
public sealed class StatisticsReader(AppState state,Guid? workspace=null)
{
    private readonly HashSet<Guid>? members=workspace.HasValue?state.WorkspaceNodes.Where(n=>n.WorkspaceId==workspace).Select(n=>n.Id).ToHashSet():null;
    private bool Includes(Guid folder)=>members==null||members.Contains(folder);
    public MasteryProgress Card(Guid id)=>state.Statistics.Cards.TryGetValue(id,out var p)&&Includes(p.FolderId)?p:new(){Id=id};
    public MasteryProgress Folder(Guid id)=>Includes(id)?state.Statistics.Folders.GetValueOrDefault(id)??new(){Id=id}:new(){Id=id};
    public StatisticsSummary Summary(Guid? folder=null)
    {
        var fs=state.Folders.Where(f=>Includes(f.Id)&&!f.Deleted&&(!folder.HasValue||f.Id==folder)).ToList();var ids=fs.Select(f=>f.Id).ToHashSet();
        var cs=state.Cards.Where(c=>!c.Deleted&&ids.Contains(c.FolderId)).ToList();var nonempty=fs.Where(f=>cs.Any(c=>c.FolderId==f.Id)).ToList();
        return new(nonempty.Count(f=>Folder(f.Id).Status==Mastery.Learned),nonempty.Count,cs.Count(c=>Card(c.Id).Status==Mastery.Learned),cs.Count,cs.Count(c=>Card(c.Id).Status==Mastery.Refresh));
    }
    public static (DateOnly Start,DateOnly End) Period(DateOnly date,bool month)
    {var start=month?new DateOnly(date.Year,date.Month,1):date.AddDays(-((int)date.DayOfWeek+6)%7);return(start,month?start.AddMonths(1).AddDays(-1):start.AddDays(6));}
    public List<AchievementDay> Days(DateOnly start,DateOnly end,DateOnly today,Guid? folder=null)
    {
        var folders=state.Statistics.Folders.Values.Where(p=>Includes(p.Id)&&(!folder.HasValue||p.Id==folder)).Where(p=>p.FirstDay!=null).GroupBy(p=>p.FirstDay!).ToDictionary(g=>g.Key,g=>g.Count());
        var cards=state.Statistics.Cards.Values.Where(p=>Includes(p.FolderId)&&(!folder.HasValue||p.FolderId==folder)).Where(p=>p.FirstDay!=null).GroupBy(p=>p.FirstDay!).ToDictionary(g=>g.Key,g=>g.Count());
        var result=new List<AchievementDay>();for(var d=start;d<=end;d=d.AddDays(1)){var key=d.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);result.Add(new(d,d>today?null:folders.GetValueOrDefault(key),d>today?null:cards.GetValueOrDefault(key)));}return result;
    }
    public (double? Rate,double? Delta,string Reason) LastRate(Guid id)
    {
        if(!Includes(id))return(null,null,"No submissions");
        var last=state.Statistics.Events.Where(e=>e.FolderId==id&&e.Kind==StatisticsEventKind.Submission).OrderByDescending(e=>e.Sequence).Take(2).ToList();
        if(last.Count==0)return(null,null,"No submissions");return(last[0].Rate,last.Count==2&&last[0].Rate.HasValue&&last[1].Rate.HasValue?last[0].Rate-last[1].Rate:null,last[0].Reason);
    }
}
