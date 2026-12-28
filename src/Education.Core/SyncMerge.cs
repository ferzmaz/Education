using System.Security.Cryptography;
using System.Text;

namespace Education.Core;

// Joins what was done on two devices since they last agreed on a common state.
// The computer is the hub: it merges, the phone takes over the result.
//  - Answers, rounds and sessions are never dropped. If one session was continued on both devices,
//    the second branch stays in the history as a session of its own.
//  - One review done on both devices moves the schedule one step, counted from the later finish.
//  - New cards restart the folder's schedule even if the other device finished a session without them.
//  - A deletion wins over an edit, but never takes cards the deleting device had not seen. Of two edits of one card the later one stays.
//  - Settings and reminder records belong to each device and are not merged.
//  - Without a common state (an old copy was restored, or the phone was used before it was connected) see Union.
public static class SyncMerge
{
    private sealed class Bundle(Session session, List<Round> rounds, List<Attempt> attempts)
    {
        public readonly Session Session = session; public readonly List<Round> Rounds = rounds; public readonly List<Attempt> Attempts = attempts;
        private string? key;
        // A half-typed answer is not a change worth a conflict.
        public string Key { get { if (key == null) { var s = DataJson.Clone(Session); s.Draft = ""; key = DataJson.Write(s) + DataJson.Write(Rounds) + DataJson.Write(Attempts); } return key; } }
        public long Activity => Attempts.Select(a => a.At).Append(Session.StartedAt).Append(Session.FinishedAt ?? 0).Max();
    }

    public static AppState Merge(AppState? common, AppState hubState, AppState phoneState, long now, bool phoneOld = false)
    {
        var b = common ?? new AppState(); var h = DataJson.Clone(hubState); var p = DataJson.Clone(phoneState);
        var result = new AppState { SchemaVersion = h.SchemaVersion, Settings = h.Settings, Notices = h.Notices, Statistics = h.Statistics };
        // How the oldest history was recovered is known on the device that did it.
        if (result.Statistics.LegacyTimeZone.Length == 0 && p.Statistics.LegacyTimeZone.Length > 0) { var from = p.Statistics; var to = result.Statistics; (to.MigrationIssues, to.RecoveredFull, to.RecoveredPartial, to.RecoveredSkipped, to.LegacyTimeZone, to.MigratedAt) = (from.MigrationIssues, from.RecoveredFull, from.RecoveredPartial, from.RecoveredSkipped, from.LegacyTimeZone, from.MigratedAt); }
        if (common == null) { Union(result, h, p, now, phoneOld); return result; }
        result.Workspaces = Join(b.Workspaces, h.Workspaces, p.Workspaces, w => w.Id, (o, x, y) => new Workspace
        { Id = x.Id, Name = Field(o, x, y, w => w.Name), InputLanguages = Field(o, x, y, w => w.InputLanguages) });
        result.WorkspaceNodes = Join(b.WorkspaceNodes, h.WorkspaceNodes, p.WorkspaceNodes, n => n.Id, (_, x, _) => x);

        var hubEvents = h.Statistics.Events; var phoneEvents = p.Statistics.Events;
        MergeSessions(result, b, h, p, hubEvents, phoneEvents, now);

        var shared = hubEvents.Select(e => e.Id).Intersect(phoneEvents.Select(e => e.Id)).ToHashSet();
        var hubNew = hubEvents.Where(e => !shared.Contains(e.Id)).ToList(); var phoneNew = phoneEvents.Where(e => !shared.Contains(e.Id)).ToList();

        result.Cards = Join(b.Cards, h.Cards, p.Cards, c => c.Id, (o, x, y) => MergeCard(o, x, y, hubNew, phoneNew));
        result.Folders = Join(b.Folders, h.Folders, p.Folders, f => f.Id, MergeFolder);
        // Joined without a common state: a date, or a review that is still open, is kept only if its device had every card of the joined folder.
        foreach (var f in result.Folders.Where(f => !f.Deleted && b.Folders.All(x => x.Id != f.Id)))
        {
            var sides = new[] { h, p }.Where(s => s.Folders.Any(x => x.Id == f.Id)).ToList(); if (sides.Count < 2) continue; var needed = result.Cards.Where(c => c.FolderId == f.Id && !c.Deleted).Select(c => c.Id).ToList();
            bool Covers(AppState s) => needed.All(s.Cards.Where(c => !c.Deleted).Select(c => c.Id).ToHashSet().Contains); Folder On(AppState s) => s.Folders.Single(x => x.Id == f.Id);
            if (f.DueId != null ? sides.Any(s => On(s).DueId == f.DueId && Covers(s)) : sides.Where(s => On(s).Generation == f.Generation).All(Covers)) continue;
            f.Generation = sides.Max(s => On(s).Generation) + 1; f.Revision++; f.CompletedSessions = 0; f.DueAt = null; f.DueId = null;
        }
        // The other way round: both devices started the folder anew, and one of them has already reviewed everything that is in it now.
        foreach (var f in result.Folders.Where(f => !f.Deleted && f.DueId == null))
        {
            var was = b.Folders.FirstOrDefault(x => x.Id == f.Id); if (was == null || new[] { h, p }.Any(s => s.Folders.All(x => x.Id != f.Id || x.Generation == was.Generation))) continue;
            var needed = result.Cards.Where(c => c.FolderId == f.Id && !c.Deleted).Select(c => c.Id).ToList(); if (needed.Count == 0) continue;
            var full = new[] { h, p }.Select(s => (Folder: s.Folders.FirstOrDefault(x => x.Id == f.Id && !x.Deleted && x.DueId != null), s.Cards)).Where(s => s.Folder != null && needed.All(s.Cards.Where(c => !c.Deleted).Select(c => c.Id).ToHashSet().Contains)).OrderByDescending(s => s.Folder!.CompletedSessions).ThenByDescending(s => s.Folder!.DueAt).Select(s => s.Folder).FirstOrDefault();
            if (full != null) { f.CompletedSessions = full.CompletedSessions; f.DueAt = full.DueAt; f.DueId = full.DueId; }
        }
        Settle(result, h, p);
        MergeLibrary(result, b, h, p);
        SettleActive(result, now);
        MergeStatistics(result.Statistics, hubEvents, hubNew, phoneNew, shared, true);
        Validator.Validate(result);
        return result;
    }

    // What a deletion means for the folders, whichever side it came from.
    private static void Settle(AppState result, AppState h, AppState p)
    {
        // Deleting a folder takes away the cards that were seen there. Cards the other device had just added stay, and the folder with them.
        var places = new[] { (Deleter: h, Other: p), (Deleter: p, Other: h) }.Select(x => (Gone: x.Deleter.Folders.Where(f => f.Deleted).Select(f => f.Id).ToHashSet(), Kept: x.Other.Folders.Where(f => !f.Deleted).Select(f => f.Id).ToHashSet(), Seen: x.Deleter.Cards.Select(c => c.Id).ToHashSet(), x.Other.Cards)).ToList();
        foreach (var f in result.Folders.Where(f => f.Deleted && places.Any(x => x.Gone.Contains(f.Id) && x.Kept.Contains(f.Id) && x.Cards.Any(c => c.FolderId == f.Id && !c.Deleted && !x.Seen.Contains(c.Id))))) f.Deleted = false;
        var live = result.Cards.Where(c => !c.Deleted).Select(c => c.FolderId).ToHashSet();
        var removed = result.Folders.Where(f => f.Deleted).Select(f => f.Id).ToHashSet();
        foreach (var c in result.Cards.Where(c => removed.Contains(c.FolderId))) c.Deleted = true;
        foreach (var f in result.Folders.Where(f => f.Deleted || !live.Contains(f.Id)))
            if (f.DueAt != null || f.CompletedSessions != 0) { f.Generation++; f.CompletedSessions = 0; f.DueAt = null; f.DueId = null; }
    }

    private static bool Same<T>(T x, T y) => DataJson.Write(x) == DataJson.Write(y);
    // The side that changed the value wins. If both did, the hub: names and places carry no time.
    private static V Field<T, V>(T? o, T hub, T phone, Func<T, V> value) where T : class
        => o != null && Same(value(hub), value(o)) ? value(phone) : value(hub);
    private static List<T> Join<T>(List<T> common, List<T> hub, List<T> phone, Func<T, Guid> id, Func<T?, T, T, T> both) where T : class
    {
        var o = common.ToDictionary(id); var y = phone.ToDictionary(id); var known = hub.Select(id).ToHashSet();
        var list = hub.Select(x => y.TryGetValue(id(x), out var other) ? // Two equal rows can still hide two different changes, for example cards added to one folder on both devices.
            Same(x, other) && (!o.TryGetValue(id(x), out var was) || Same(x, was)) ? x : both(o.GetValueOrDefault(id(x)), x, other) : x).ToList();
        list.AddRange(phone.Where(x => !known.Contains(id(x)))); return list;
    }

    private static Card MergeCard(Card? o, Card hub, Card phone, List<StatisticsEvent> hubNew, List<StatisticsEvent> phoneNew)
    {
        bool Changed(Card c) => o == null || c.Version != o.Version || !Same(c.Text, o.Text);
        long EditedAt(List<StatisticsEvent> events) => events.Where(e => e.Kind == StatisticsEventKind.CardEdited && e.Cards.Any(c => c.CardId == hub.Id)).Select(e => e.At).DefaultIfEmpty(0).Max();
        bool both = Changed(hub) && Changed(phone) && !(hub.Version == phone.Version && Same(hub.Text, phone.Text));
        var text = !both ? (Changed(phone) ? phone : hub) : EditedAt(phoneNew) > EditedAt(hubNew) || EditedAt(phoneNew) == EditedAt(hubNew) && phone.Version > hub.Version ? phone : hub;
        return new Card { Id = hub.Id, FolderId = hub.FolderId, Deleted = hub.Deleted || phone.Deleted, Text = text.Text, Version = both ? Math.Max(hub.Version, phone.Version) + 1 : text.Version };
    }

    private static Folder MergeFolder(Folder? o, Folder hub, Folder phone)
    {
        var f = new Folder { Id = hub.Id, Name = Field(o, hub, phone, x => x.Name), Paused = Field(o, hub, phone, x => x.Paused), Deleted = hub.Deleted || phone.Deleted };
        void Take(Folder x) { f.Generation = x.Generation; f.CompletedSessions = x.CompletedSessions; f.DueAt = x.DueAt; f.DueId = x.DueId; }
        bool hubSet = o == null || hub.Revision != o.Revision, phoneSet = o == null || phone.Revision != o.Revision;
        f.Revision = hubSet && phoneSet ? hub.Revision == phone.Revision && o == null ? hub.Revision : Math.Max(hub.Revision, phone.Revision) + 1 : phoneSet ? phone.Revision : hub.Revision;
        Folder Further(Folder x, Folder y) => (y.CompletedSessions, y.DueAt ?? 0).CompareTo((x.CompletedSessions, x.DueAt ?? 0)) > 0 ? y : x;
        if (o == null) { Take(hub.Generation != phone.Generation ? hub.Generation > phone.Generation ? hub : phone : Further(hub, phone)); return f; }
        bool hubReset = hub.Generation != o.Generation, phoneReset = phone.Generation != o.Generation;
        // Both added cards: no session has covered the joined set yet.
        if (hubReset && phoneReset) { f.Generation = Math.Max(hub.Generation, phone.Generation) + 1; return f; }
        if (hubReset || phoneReset) { Take(hubReset ? hub : phone); return f; }
        bool hubMoved = hub.DueId != o.DueId, phoneMoved = phone.DueId != o.DueId;
        Take(hubMoved && phoneMoved ? Further(hub, phone) : phoneMoved ? phone : hub); return f;
    }

    // ---- sessions ----

    private static Dictionary<Guid, Bundle> Bundles(AppState s)
    {
        var attempts = s.Attempts.ToLookup(a => a.RoundId); var rounds = s.Rounds.ToLookup(r => r.SessionId);
        return s.Sessions.ToDictionary(x => x.Id, x => { var own = rounds[x.Id].ToList(); return new Bundle(x, own, own.SelectMany(r => attempts[r.Id]).ToList()); });
    }

    private static void MergeSessions(AppState result, AppState b, AppState h, AppState p, List<StatisticsEvent> hubEvents, List<StatisticsEvent> phoneEvents, long now)
    {
        var o = Bundles(b); var hub = Bundles(h); var phone = Bundles(p); var chosen = new List<Bundle>(); var forks = new List<(Bundle Winner, Bundle Other, Bundle Phone, List<StatisticsEvent> Events, bool Counted)>();
        // One set of answers gives one result, even if Finish was pressed on both devices or once more after a restore.
        static List<Guid> Answers(Bundle? z, Guid? round) => z == null || round == null ? [] : z.Attempts.Where(a => a.RoundId == round).Select(a => a.Id).ToList();
        var counted = hubEvents.Where(e => e.Kind == StatisticsEventKind.Submission && e.SessionId != null).SelectMany(e => Answers(hub.GetValueOrDefault(e.SessionId!.Value), e.RoundId)).ToHashSet(); var recorded = hubEvents.Select(e => e.Id).ToHashSet();
        var repeated = phoneEvents.Where(e => e.Kind == StatisticsEventKind.Submission && e.SessionId != null && !recorded.Contains(e.Id) && Answers(phone.GetValueOrDefault(e.SessionId.Value), e.RoundId) is { Count: > 0 } own && own.All(counted.Contains)).ToList(); // The answers may be divided between branches by now.
        phoneEvents.RemoveAll(repeated.Contains); var twice = repeated.Select(e => e.SessionId!.Value).ToHashSet();
        var finished = hub.Values.Where(x => x.Session.State == Life.Completed && !o.ContainsKey(x.Session.Id) && !phone.ContainsKey(x.Session.Id)).SelectMany(x => x.Attempts).Select(a => a.Id).ToHashSet();
        foreach (var session in h.Sessions)
        {
            var x = hub[session.Id];
            if (!phone.TryGetValue(session.Id, out var y) || x.Key == y.Key) { chosen.Add(x); continue; }
            var before = o.GetValueOrDefault(session.Id)?.Key;
            if (x.Key == before) { if (x.Session.QuestionToken == y.Session.QuestionToken && x.Session.Phase == y.Session.Phase) y.Session.Draft = x.Session.Draft; chosen.Add(y); continue; }
            if (y.Key == before) { chosen.Add(x); continue; }
            static int Rank(Bundle z) => z.Session.State switch { Life.Completed => 2, Life.Active => 1, _ => 0 };
            bool phoneWins = (Rank(y), y.Activity).CompareTo((Rank(x), x.Activity)) > 0;
            // Answers kept in a finished branch stay there, so a session that brings them again cannot take the first place.
            var here = x.Attempts.Select(a => a.Id).ToHashSet(); if (y.Attempts.Any(a => !here.Contains(a.Id) && finished.Contains(a.Id))) phoneWins = false;
            var winner = phoneWins ? y : x; var other = phoneWins ? x : y;
            chosen.Add(winner); forks.Add((winner, other, y, phoneWins ? hubEvents : phoneEvents, !twice.Contains(session.Id)));
        }
        chosen.AddRange(p.Sessions.Where(s => !hub.ContainsKey(s.Id)).Select(s => phone[s.Id]));
        // The answer to an earlier exchange never arrived and the phone went on: the hub already keeps the beginning of the same branch.
        // The new one contains all of it, so the old one goes; otherwise one answer would stand in two rounds.
        var again = forks.SelectMany(x => x.Phone.Attempts).Select(a => a.Id).ToHashSet();
        chosen.RemoveAll(x => !phone.ContainsKey(x.Session.Id) && !o.ContainsKey(x.Session.Id) && x.Session.State != Life.Completed && x.Attempts.Count > 0 && x.Attempts.All(a => again.Contains(a.Id)));
        // A branch kept here can share its beginning with a session that won now: those answers are in the open session.
        var main = forks.SelectMany(x => x.Winner.Attempts).Select(a => a.Id).ToHashSet();
        foreach (var x in chosen.Where(x => !phone.ContainsKey(x.Session.Id) && !o.ContainsKey(x.Session.Id) && x.Session.State != Life.Completed)) x.Attempts.RemoveAll(a => main.Contains(a.Id));
        // After a restore the hub can also keep a longer branch than the phone brings: what is there already is not added again.
        var kept = chosen.SelectMany(x => x.Attempts).Select(a => a.Id).ToHashSet(); var places = chosen.Select(x => x.Session.Id).ToHashSet();
        var branches = forks.Where(x => !places.Contains(BranchId(x.Other.Session.Id, x.Other))).Select(x => Branch(x.Other, kept, x.Events, x.Counted, now)).OfType<Bundle>().ToList(); // The same branch may be here since an earlier exchange, complete.
        chosen.AddRange(branches);
        Collect(result, chosen, forks.Select(x => x.Winner).ToHashSet(), h, p);
    }

    private static void Collect(AppState result, List<Bundle> chosen, HashSet<Bundle> own, AppState h, AppState p)
    {
        // One question can have been answered in several branches. Its mark stays with the session itself, so that an open question can still be answered.
        var marks = chosen.Where(x => x.Session.State == Life.Active && x.Session.Phase == Phase.Question).Select(x => x.Session.QuestionToken).ToHashSet();
        foreach (var x in chosen.OrderByDescending(own.Contains)) foreach (var a in x.Attempts) if (!marks.Add(a.Token)) a.Token = new(SHA256.HashData(Encoding.UTF8.GetBytes(a.Id + "mark")).AsSpan(0, 16));
        result.Sessions = chosen.Select(x => x.Session).ToList();
        result.Rounds = InOrder(chosen.SelectMany(x => x.Rounds), h.Rounds, p.Rounds, r => r.Id);
        // The order of attempts decides which answer was the first one.
        result.Attempts = InOrder(chosen.SelectMany(x => x.Attempts), h.Attempts, p.Attempts, a => a.Id);
    }

    // Nothing tells which of two different values is the newer one. So a folder that both sides know is taken whole from one of them:
    // the side whose history contains the other's, otherwise the hub. The other side only adds what is not there yet:
    // new words, folders, answers and finished reviews. It moves no agreed date and counts no answer again. Deleted stays deleted.
    private static void Union(AppState result, AppState h, AppState p, long now, bool phoneOld)
    {
        var hubEvents = h.Statistics.Events; var phoneEvents = p.Statistics.Events; var hub = Bundles(h); var phone = Bundles(p);
        static Dictionary<Guid, HashSet<Guid>> History(AppState s, Dictionary<Guid, Bundle> bundles)
        {
            var all = s.Folders.ToDictionary(f => f.Id, _ => new HashSet<Guid>()); foreach (var e in s.Statistics.Events) all[e.FolderId].Add(e.Id); foreach (var c in s.Cards) all[c.FolderId].Add(c.Id);
            foreach (var x in bundles.Values) foreach (var a in x.Attempts) all[x.Session.FolderId].Add(a.Id); return all;
        }
        var hubKnows = History(h, hub); var phoneKnows = History(p, phone); var shared = hubKnows.Keys.Where(phoneKnows.ContainsKey).ToHashSet();
        var ahead = shared.Where(f => hubKnows[f].IsProperSubsetOf(phoneKnows[f])).ToHashSet(); // Folders where the phone is simply further.
        bool lead = !phoneOld && shared.All(f => hubKnows[f].IsSubsetOf(phoneKnows[f])); // Names and places carry no history. If the computer went back, the phone has the later ones.
        var named = shared.Where(f => ahead.Contains(f) || !phoneOld && hubKnows[f].IsSubsetOf(phoneKnows[f])).ToHashSet();
        static List<T> Pick<T>(List<T> hub, List<T> phone, Func<T, Guid> id, Func<T, T, T> both) { var y = phone.ToDictionary(id); var known = hub.Select(id).ToHashSet(); return [.. hub.Select(x => y.TryGetValue(id(x), out var other) ? both(x, other) : x), .. phone.Where(x => !known.Contains(id(x)))]; }

        result.Workspaces = Pick(h.Workspaces, p.Workspaces, w => w.Id, (x, y) => lead ? y : x); result.WorkspaceNodes = Pick(h.WorkspaceNodes, p.WorkspaceNodes, n => n.Id, (x, _) => x);
        result.Cards = Pick(h.Cards, p.Cards, c => c.Id, (x, y) => { var from = ahead.Contains(x.FolderId) ? y : x; return new Card { Id = x.Id, FolderId = x.FolderId, Text = from.Text, Version = from.Version, Deleted = x.Deleted || y.Deleted }; });
        var hubCards = h.Cards.ToDictionary(c => c.Id); var phoneCards = p.Cards.ToDictionary(c => c.Id);
        result.Folders = Pick(h.Folders, p.Folders, f => f.Id, (x, y) =>
        {
            var from = ahead.Contains(x.Id) ? y : x; var cards = ahead.Contains(x.Id) ? phoneCards : hubCards;
            var f = new Folder { Id = x.Id, Name = named.Contains(x.Id) ? y.Name : x.Name, Paused = from.Paused, Deleted = x.Deleted || y.Deleted, Generation = from.Generation, Revision = from.Revision, CompletedSessions = from.CompletedSessions, DueAt = from.DueAt, DueId = from.DueId };
            var now = result.Cards.Where(c => c.FolderId == f.Id && !c.Deleted).Select(c => c.Id).ToHashSet(); var was = cards.Values.Where(c => c.FolderId == f.Id && !c.Deleted).Select(c => c.Id).ToHashSet();
            if (!now.SetEquals(was)) f.Revision = Math.Max(x.Revision, y.Revision) + 1;
            if (!now.IsSubsetOf(was)) { f.Generation = Math.Max(x.Generation, y.Generation) + 1; f.CompletedSessions = 0; f.DueAt = null; f.DueId = null; } // Added words, as always.
            return f;
        });

        var chosen = new List<Bundle>(); var own = new HashSet<Bundle>(); var whole = new HashSet<Guid>();
        foreach (var s in h.Sessions.Where(s => !ahead.Contains(s.FolderId))) own.Add(hub[s.Id]);
        foreach (var s in p.Sessions.Where(s => !shared.Contains(s.FolderId) || ahead.Contains(s.FolderId))) own.Add(phone[s.Id]);
        chosen.AddRange(own); var known = own.SelectMany(x => x.Attempts).Select(a => a.Id).ToHashSet();
        foreach (var s in p.Sessions.Where(s => shared.Contains(s.FolderId) && !ahead.Contains(s.FolderId))) // Where the phone is ahead, the hub has nothing to add.
        {
            var x = phone[s.Id]; if (x.Attempts.All(a => known.Contains(a.Id))) continue;
            if (hub.ContainsKey(s.Id) || x.Attempts.Any(a => known.Contains(a.Id))) 
            {
                // Only a review with answers nobody has seen is a result of its own; otherwise it was counted before.
                var submission = phoneEvents.FirstOrDefault(e => e.Kind == StatisticsEventKind.Submission && e.SessionId == s.Id && !hubEvents.Any(k => k.Id == e.Id)); bool counts = submission != null && x.Attempts.Any(a => a.RoundId == submission.RoundId && !known.Contains(a.Id));
                if (Branch(x, known, phoneEvents, counts, now) is { } rest) { chosen.Add(rest); if (counts) whole.Add(rest.Session.Id); }
                continue;
            }
            if (s.State == Life.Completed) whole.Add(s.Id);
            else
            {
                foreach (var r in x.Rounds.Where(r => r.State == Life.Active)) { r.State = Life.Cancelled; r.FinishedAt = now; }
                s.State = Life.Cancelled; s.FinishedAt ??= now; s.RoundId = null; s.CurrentCardId = null; s.LastAttemptId = null; s.Draft = ""; s.Phase = Phase.Ready;
            }
            chosen.Add(x);
        }
        Collect(result, chosen, own, h, p);

        // The same entry can point to another session on the phone: where its sessions were taken, its entries are too, in the recorded place.
        var theirs = phoneEvents.Where(e => ahead.Contains(e.FolderId)).ToDictionary(e => e.Id); hubEvents = hubEvents.Select(e => theirs.GetValueOrDefault(e.Id, e)).ToList();
        var recorded = hubEvents.Select(e => e.Id).ToHashSet(); var both = phoneEvents.Select(e => e.Id).Where(recorded.Contains).ToHashSet();
        var settled = new HashSet<Guid>();
        var phoneNew = phoneEvents.Where(e => !recorded.Contains(e.Id) && (!shared.Contains(e.FolderId) || ahead.Contains(e.FolderId) || e.Kind is StatisticsEventKind.CardsDeleted or StatisticsEventKind.FolderDeleted || (e.Kind == StatisticsEventKind.Submission ? whole.Contains(e.SessionId!.Value) : e.Cards.Count > 0 && e.Cards.All(c => !hubCards.ContainsKey(c.CardId))))).ToList();
        foreach (var e in phoneNew.Where(e => e.Kind == StatisticsEventKind.Submission && whole.Contains(e.SessionId!.Value)))
        {
            foreach (var c in e.Cards.Where(c => c.Success != null && hubCards.TryGetValue(c.CardId, out var x) && (x.Version != phoneCards[c.CardId].Version || !Same(x.Text, phoneCards[c.CardId].Text)))) { c.Success = null; c.Reason = "Version or presence at finish cannot be confirmed"; }
            // The result of the folder stands if it was the same set of the same cards.
            var set = h.Cards.Where(c => c.FolderId == e.FolderId && !c.Deleted).Select(c => (c.Id, c.Version)).ToHashSet();
            if (!set.SetEquals(e.Composition.Select(c => (c.CardId, c.Version))) || e.Cards.Any(c => c.Success == null)) { e.FolderSuccess = null; e.Rate = null; e.Reason = "Current full composition cannot be confirmed"; }
            else settled.Add(e.Id);
        }
        Settle(result, h, p); MergeLibrary(result, new() { Library = h.Library.Where(n => lead || named.Contains(n.Id)).ToList() }, h, p); SettleActive(result, now);
        MergeStatistics(result.Statistics, hubEvents, hubEvents.Where(e => !both.Contains(e.Id)).ToList(), phoneNew, both, false, settled);
        // A folder taken from the phone keeps the phone's order of results and edits: it decides what is learned.
        var events = result.Statistics.Events; var order = new Queue<StatisticsEvent>(phoneEvents.Where(e => ahead.Contains(e.FolderId)).Select(e => events.Single(x => x.Id == e.Id)));
        if (order.Count > 0) { for (int i = 0; i < events.Count; i++) { if (ahead.Contains(events[i].FolderId)) events[i] = order.Dequeue(); events[i].Sequence = i + 1; } StatisticsLedger.Rebuild(result.Statistics); }
        Validator.Validate(result);
    }

    private static List<T> InOrder<T>(IEnumerable<T> items, List<T> hub, List<T> phone, Func<T, Guid> id)
    {
        var place = new Dictionary<Guid, int>(); foreach (var x in hub.Concat(phone)) place.TryAdd(id(x), place.Count);
        return items.OrderBy(x => place.GetValueOrDefault(id(x), int.MaxValue)).ToList();
    }

    private static Guid BranchId(Guid id, Bundle other) => new(SHA256.HashData(Encoding.UTF8.GetBytes(id + other.Key)).AsSpan(0, 16));
    // Keeps the answers of the second branch as a separate session. Not counted: its result is already in the journal, only additional answers are kept.
    private static Bundle? Branch(Bundle other, HashSet<Guid> known, List<StatisticsEvent> events, bool counted, long now)
    {
        var fresh = other.Attempts.Where(a => !known.Contains(a.Id)).ToList(); bool completed = counted && other.Session.State == Life.Completed;
        if (fresh.Count == 0 && !completed) return null;
        Guid Derive(Guid id) => BranchId(id, other);
        var submission = events.FirstOrDefault(e => e.Kind == StatisticsEventKind.Submission && e.SessionId == other.Session.Id);
        var session = DataJson.Clone(other.Session); session.Id = Derive(session.Id); session.Draft = "";
        var rounds = new List<Round>(); var ids = new Dictionary<Guid, Guid>();
        foreach (var r in other.Rounds.Where(r => fresh.Any(a => a.RoundId == r.Id) || completed && r.Id == submission?.RoundId))
        {
            var copy = DataJson.Clone(r); ids[r.Id] = copy.Id = Derive(r.Id); copy.SessionId = session.Id;
            if (copy.State == Life.Active) { copy.State = Life.Cancelled; copy.FinishedAt = now; }
            rounds.Add(copy);
        }
        foreach (var a in fresh) a.RoundId = ids[a.RoundId];
        session.CurrentCardId = null; session.LastAttemptId = null; session.Phase = Phase.Ready;
        session.RoundId = session.RoundId is Guid current && ids.TryGetValue(current, out var mapped) && completed ? mapped : null;
        if (!completed) { session.State = Life.Cancelled; session.FinishedAt ??= now; }
        if (submission != null && completed) { submission.SessionId = session.Id; if (submission.RoundId is Guid r && ids.TryGetValue(r, out var id)) submission.RoundId = id; }
        return new Bundle(session, rounds, fresh);
    }

    // Applies the usual rules to sessions that are still open after the folders were joined.
    private static void SettleActive(AppState s, long now)
    {
        var folders = s.Folders.ToDictionary(f => f.Id); var rounds = s.Rounds.ToDictionary(r => r.Id);
        var last = s.Attempts.Join(s.Rounds, a => a.RoundId, r => r.Id, (a, r) => (r.SessionId, a.At)).GroupBy(x => x.SessionId).ToDictionary(g => g.Key, g => g.Max(x => x.At));
        void CancelRound(Session x)
        {
            if (x.RoundId is Guid id && rounds.TryGetValue(id, out var r) && r.State == Life.Active) { r.State = Life.Cancelled; r.FinishedAt = now; }
            x.RoundId = null; x.CurrentCardId = null; x.LastAttemptId = null; x.Draft = ""; x.Phase = Phase.Ready;
        }
        void Cancel(Session x) { CancelRound(x); x.State = Life.Cancelled; x.FinishedAt = now; }
        foreach (var x in s.Sessions.Where(x => x.State == Life.Active))
        {
            var f = folders[x.FolderId];
            // The review this session was opened for has been finished on the other device, or the set was replaced.
            if (f.Deleted || x.Generation != f.Generation || x.Mode == Mode.Scheduled && x.DueId != f.DueId || x.Mode == Mode.Initial && f.DueAt != null) Cancel(x);
        }
        foreach (var group in s.Sessions.Where(x => x.State == Life.Active).GroupBy(x => (x.FolderId, x.Mode == Mode.Free)))
            foreach (var x in group.OrderByDescending(x => Math.Max(x.StartedAt, last.GetValueOrDefault(x.Id))).Skip(1)) Cancel(x);
        foreach (var x in s.Sessions.Where(x => x.State == Life.Active && x.RoundId != null))
            if (rounds[x.RoundId!.Value].ContentRevision != folders[x.FolderId].Revision) CancelRound(x);
    }

    // ---- topics and folders ----

    private static void MergeLibrary(AppState s, AppState b, AppState h, AppState p)
    {
        s.Library = Join(b.Library, h.Library, p.Library, n => n.Id, (o, x, y) => new LibraryNode
        {
            Id = x.Id, Kind = x.Kind, Name = Field(o, x, y, n => n.Name), Size = Field(o, x, y, n => n.Size), ParentId = Field(o, x, y, n => n.ParentId),
            Position = Field(o, x, y, n => n.Position), Expanded = Field(o, x, y, n => n.Expanded), ExpansionIsManual = Field(o, x, y, n => n.ExpansionIsManual), Deleted = x.Deleted || y.Deleted
        });
        var nodes = s.Library.ToDictionary(n => n.Id); var hub = h.Library.ToDictionary(n => n.Id); var order = s.Library.Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i);
        foreach (var f in s.Folders) nodes[f.Id].Deleted = f.Deleted;
        // Two moves that are fine on their own can form a loop together: the computer's move stays.
        foreach (var start in s.Library)
        {
            var chain = new HashSet<Guid>(); var n = start;
            while (n.ParentId is Guid up)
            {
                if (!chain.Add(n.Id))
                {
                    foreach (var id in Loop(nodes, n.Id)) { var x = nodes[id]; if (hub.TryGetValue(id, out var old) && old.ParentId != x.ParentId) x.ParentId = old.ParentId; }
                    if (Loop(nodes, n.Id).Count > 0) n.ParentId = null;
                    chain.Clear(); n = start; continue;
                }
                n = nodes[up];
            }
        }
        // The topic was deleted on one device and got something new on the other: the new thing moves up.
        foreach (var n in s.Library.Where(n => !n.Deleted)) while (n.ParentId is Guid up && nodes[up].Deleted) n.ParentId = nodes[up].ParentId;
        var members = s.WorkspaceNodes.ToDictionary(n => n.Id, n => n.WorkspaceId);
        foreach (var siblings in s.Library.Where(n => !n.Deleted).GroupBy(n => (members[n.Id], n.ParentId)))
        {
            if (siblings.Select(n => n.Position).Distinct().Count() == siblings.Count()) continue;
            int i = 0; foreach (var n in siblings.OrderBy(n => n.Position).ThenBy(n => order[n.Id]).ToList()) n.Position = i++;
        }
    }

    private static List<Guid> Loop(Dictionary<Guid, LibraryNode> nodes, Guid start)
    {
        var seen = new List<Guid>(); Guid? at = start;
        while (at is Guid id) { if (id == start && seen.Count > 0) return seen; if (seen.Contains(id)) return []; seen.Add(id); at = nodes[id].ParentId; }
        return [];
    }

    // ---- statistics ----

    private static void MergeStatistics(StatisticsState s, List<StatisticsEvent> hub, List<StatisticsEvent> hubNew, List<StatisticsEvent> phoneNew, HashSet<Guid> shared, bool both, HashSet<Guid>? settled = null)
    {
        // The journal reads as if everything had happened on one device: a result for a set or a card
        // that had already been changed on the other device cannot be confirmed.
        void Confirm(List<StatisticsEvent> submissions, List<StatisticsEvent> others)
        {
            foreach (var e in submissions.Where(e => e.Kind == StatisticsEventKind.Submission && settled?.Contains(e.Id) != true))
            {
                var changes = others.Where(x => x.FolderId == e.FolderId && x.At <= e.At && x.Kind is StatisticsEventKind.CardsAdded or StatisticsEventKind.CardEdited or StatisticsEventKind.CardsDeleted && x.FolderId == e.FolderId && x.At <= e.At).ToList();
                var reviewed = e.Cards.Concat(e.Composition).Select(c => c.CardId).ToHashSet(); changes.RemoveAll(x => x.Kind == StatisticsEventKind.CardsDeleted && !x.Cards.Any(c => reviewed.Contains(c.CardId))); // Gone on both devices.
                if (changes.Count == 0) continue;
                var touched = changes.Where(x => x.Kind != StatisticsEventKind.CardsAdded).SelectMany(x => x.Cards).Select(c => c.CardId).ToHashSet();
                foreach (var c in e.Cards.Where(c => c.Success != null && touched.Contains(c.CardId))) { c.Success = null; c.Reason = "Version or presence at finish cannot be confirmed"; }
                e.FolderSuccess = null; e.Rate = null; e.Reason = "Current full composition cannot be confirmed";
            }
        }
        if (both) Confirm(hubNew, phoneNew); Confirm(phoneNew, hubNew);
        // The hub's recorded order stays, also when an upload is repeated. New entries of the phone come after everything both know.
        int start = hub.FindLastIndex(e => shared.Contains(e.Id)) + 1; var events = hub.Take(start).ToList(); int i = start, j = 0;
        while (i < hub.Count || j < phoneNew.Count)
            events.Add(j >= phoneNew.Count || i < hub.Count && hub[i].At <= phoneNew[j].At ? hub[i++] : phoneNew[j++]);
        for (int k = 0; k < events.Count; k++) events[k].Sequence = k + 1;
        s.Events = events; StatisticsLedger.Rebuild(s);
    }
}
