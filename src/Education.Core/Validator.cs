namespace Education.Core;

public static class Validator
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,bool> parsedTexts=new();
    public static void Validate(AppState s)
    {
        void Need(bool ok){if(!ok)throw new RuleException("InvalidBackup");}
        Need(s.Settings.Language is "ru" or "en" && s.Settings.Theme is "dark" or "light");
        Need(s.Folders.Select(x=>x.Id).Distinct().Count()==s.Folders.Count);
        Need(s.Cards.Select(x=>x.Id).Distinct().Count()==s.Cards.Count);
        Need(s.Sessions.Select(x=>x.Id).Distinct().Count()==s.Sessions.Count);
        Need(s.Rounds.Select(x=>x.Id).Distinct().Count()==s.Rounds.Count);
        Need(s.Attempts.Select(x=>x.Id).Distinct().Count()==s.Attempts.Count&&s.Attempts.Select(x=>x.Token).Distinct().Count()==s.Attempts.Count);
        Need(s.Notices.Select(x=>x.Id).Distinct().Count()==s.Notices.Count);
        if(s.SchemaVersion>=4)
        {
            Need(s.Workspaces.Count>0&&s.Workspaces.Select(w=>w.Id).Distinct().Count()==s.Workspaces.Count);
            Need(s.Workspaces.All(w=>w.Id!=Guid.Empty&&!string.IsNullOrWhiteSpace(w.Name)&&StudyLanguages.Valid(w.InputLanguages)));
            Need(s.WorkspaceNodes.Count==s.Library.Count&&s.WorkspaceNodes.Select(n=>n.Id).Distinct().Count()==s.WorkspaceNodes.Count);
            var members=s.WorkspaceNodes.ToDictionary(n=>n.Id,n=>n.WorkspaceId);
            Need(s.Library.All(n=>members.ContainsKey(n.Id))&&members.Values.All(id=>s.Workspaces.Any(w=>w.Id==id)));
            foreach(var n in s.Library.Where(n=>n.ParentId.HasValue))Need(members.TryGetValue(n.ParentId!.Value,out var parent)&&parent==members[n.Id]);
        }
        if(s.SchemaVersion>=3)
        {
            Need(s.Library.Select(n=>n.Id).Distinct().Count()==s.Library.Count);
            var nodes=s.Library.ToDictionary(n=>n.Id);
            foreach(var n in s.Library)
            {
                Need(Enum.IsDefined(n.Kind)&&Enum.IsDefined(n.Size)&&n.Position>=0);
                if(n.Kind==LibraryKind.Topic)Need(!string.IsNullOrWhiteSpace(n.Name)&&s.Folders.All(f=>f.Id!=n.Id));
                else Need(s.Folders.Any(f=>f.Id==n.Id&&f.Deleted==n.Deleted));
                if(n.ParentId.HasValue)Need(nodes.TryGetValue(n.ParentId.Value,out var parent)&&parent.Kind==LibraryKind.Topic&&(n.Deleted||!parent.Deleted));
            }
            Need(s.Folders.All(f=>nodes.TryGetValue(f.Id,out var n)&&n.Kind==LibraryKind.Folder));
            var membership=s.WorkspaceNodes.ToDictionary(n=>n.Id,n=>n.WorkspaceId);
            foreach(var siblings in s.Library.Where(n=>!n.Deleted).GroupBy(n=>(Workspace:s.SchemaVersion>=4?membership[n.Id]:Guid.Empty,n.ParentId)))Need(siblings.Select(n=>n.Position).Distinct().Count()==siblings.Count());
            var complete=new HashSet<Guid>();
            foreach(var node in s.Library)
            {
                var chain=new HashSet<Guid>();Guid? current=node.Id;
                while(current.HasValue&&!complete.Contains(current.Value)){Need(chain.Add(current.Value));current=nodes[current.Value].ParentId;}
                complete.UnionWith(chain);
            }
        }
        Need(s.Statistics.Events.Select(x=>x.Id).Distinct().Count()==s.Statistics.Events.Count);
        Need(s.Statistics.Events.Select(x=>x.Sequence).SequenceEqual(Enumerable.Range(1,s.Statistics.Events.Count).Select(x=>(long)x)));
        var submissions=s.Statistics.Events.Where(e=>e.Kind==StatisticsEventKind.Submission).ToList();
        Need(submissions.All(e=>e.SessionId.HasValue)&&submissions.Select(e=>e.SessionId).Distinct().Count()==submissions.Count);
        // Ids are unique by now, so every lookup below finds the same record a scan would.
        var folders=s.Folders.ToDictionary(f=>f.Id);var cards=s.Cards.ToDictionary(c=>c.Id);var sessions=s.Sessions.ToDictionary(x=>x.Id);var rounds=s.Rounds.ToDictionary(r=>r.Id);
        var filled=s.Cards.Where(c=>!c.Deleted).Select(c=>c.FolderId).ToHashSet();var active=s.Sessions.Where(x=>x.State==Life.Active).ToLookup(x=>x.FolderId);
        foreach(var e in s.Statistics.Events)
        {
            Need(Enum.IsDefined(e.Kind)&&folders.ContainsKey(e.FolderId)&&DateOnly.TryParseExact(e.LocalDay,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _));
            Need(e.Cards.Select(c=>c.CardId).Distinct().Count()==e.Cards.Count&&e.Cards.All(c=>cards.TryGetValue(c.CardId,out var x)&&x.FolderId==e.FolderId&&c.Version>0));
            if(e.Kind==StatisticsEventKind.Submission)Need(sessions.TryGetValue(e.SessionId!.Value,out var finished)&&finished.State==Life.Completed&&(!e.Rate.HasValue||e.Rate>=0&&e.Rate<=100));
        }
        foreach(var f in s.Folders)
        {
            Need(!string.IsNullOrWhiteSpace(f.Name)&&f.Generation>=0&&f.CompletedSessions>=0);
            Need(f.DueAt.HasValue==f.DueId.HasValue);
            Need(f.DueAt==null||f.CompletedSessions>0);
            if(f.Deleted||!filled.Contains(f.Id))Need(f.DueAt==null);
            Need(active[f.Id].Count(x=>x.Mode==Mode.Free)<=1);
            Need(active[f.Id].Count(x=>x.Mode!=Mode.Free)<=1);
        }
        void Text(CardText text)
        {
            Need(text.Languages==null||StudyLanguages.Valid(text.Languages));
            Need(text.Variants.Count>0&&text.Variants.All(v=>!string.IsNullOrWhiteSpace(v.Answer))&&!string.IsNullOrWhiteSpace(text.Russian));
            // The same wording is stored in the card and in every round, and is compared letter by letter with what was parsed before.
            static string Part(string? value)=>value==null?"-":value.Length+":"+value;string key=Part(text.Russian)+Part(text.English)+string.Concat(text.Variants.Select(v=>Part(v.Answer)+Part(v.Notes)));if(parsedTexts.ContainsKey(key))return;
            var parsed=CardFormat.ParseParts(text.English,text.Russian);
            Need(DataJson.Write(parsed.Variants)==DataJson.Write(text.Variants));if(parsedTexts.Count>50000)parsedTexts.Clear();parsedTexts[key]=true;
        }
        foreach(var c in s.Cards){Need(folders.ContainsKey(c.FolderId));Text(c.Text);}
        foreach(var session in s.Sessions)
        {
            var f=folders.GetValueOrDefault(session.FolderId);Need(f!=null);
            Need(Enum.IsDefined(session.Mode)&&Enum.IsDefined(session.State)&&Enum.IsDefined(session.Phase));
            if(session.State==Life.Active)
            {
                Need(!f!.Deleted&&session.Generation==f.Generation);
                if(session.Mode==Mode.Scheduled)Need(session.DueId==f.DueId);
                if(session.Phase is Phase.Question or Phase.Feedback or Phase.Results)
                {
                    var r=s.Rounds.SingleOrDefault(r=>r.Id==session.RoundId&&r.SessionId==session.Id);Need(r!=null);
                    if(session.Phase==Phase.Question)Need(r!.State==Life.Active&&r.Cards.Any(c=>c.CardId==session.CurrentCardId&&c.Color!=CardColor.Green));
                    if(session.Phase==Phase.Feedback)Need(s.Attempts.Any(a=>a.Id==session.LastAttemptId&&a.RoundId==r!.Id&&a.CardId==session.CurrentCardId));
                    if(session.Phase==Phase.Results)Need(r!.State==Life.Completed);
                }
            }
        }
        foreach(var r in s.Rounds)
        {
            var session=sessions.GetValueOrDefault(r.SessionId);Need(session!=null&&r.Cards.Count>0&&Enum.IsDefined(r.State));
            Need(r.Cards.Select(c=>c.CardId).Distinct().Count()==r.Cards.Count);
            foreach(var c in r.Cards)
            {Need(cards.TryGetValue(c.CardId,out var x)&&x.FolderId==session!.FolderId);Text(c.Text);Need(c.Errors>=0&&c.Streak>=0&&c.Attempts>=c.Errors&&Enum.IsDefined(c.Color));}
            Need(r.Queue.Distinct().Count()==r.Queue.Count&&r.Queue.All(id=>r.Cards.Any(c=>c.CardId==id&&c.Color!=CardColor.Green)));
            if(r.State==Life.Completed)Need(r.Cards.All(c=>c.Color==CardColor.Green)&&r.Queue.Count==0);
            if(r.State==Life.Active)
            {
                Need(session!.State==Life.Active&&session.RoundId==r.Id);
                var remaining=r.Cards.Where(c=>c.Color!=CardColor.Green).Select(c=>c.CardId).ToHashSet();
                var queued=r.Queue.ToHashSet();if(session.Phase==Phase.Question){Need(!queued.Contains(session.CurrentCardId!.Value));queued.Add(session.CurrentCardId.Value);}
                Need(remaining.SetEquals(queued));
            }
        }
        var asked=rounds.ToDictionary(r=>r.Key,r=>r.Value.Cards.Select(c=>c.CardId).ToHashSet());
        foreach(var a in s.Attempts)Need(Enum.IsDefined(a.Outcome)&&asked.TryGetValue(a.RoundId,out var questions)&&questions.Contains(a.CardId));
    }
}
