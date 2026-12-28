using Education.Core;

// Two real databases exchange states exactly as the computer and the phone do.
static class SyncTests
{
    private sealed class Pair
    {
        public long Time = 1_760_000_000_000; public readonly Guid Phone = Guid.NewGuid(); public readonly Engine Hub, Mobile; public readonly Database HubData, MobileData; public readonly string Root;
        public Pair(string root)
        {
            Root = Path.Combine(root, "sync-" + Guid.NewGuid().ToString("N")); HubData = new(Path.Combine(Root, "hub")); MobileData = new(Path.Combine(Root, "phone"));
            Hub = new(HubData, () => Time, new Random(1)); Mobile = new(MobileData, () => Time, new Random(2));
        }
        public void Pass(double minutes) => Time += (long)(minutes * 60000);
        public SyncReply Sync(bool lose = false, bool join = false)
        {
            long at = Mobile.Changes; var reply = Hub.Exchange(Phone, Mobile.PrepareSync(join)); if (lose || reply.Status == SyncStatus.Unknown) return reply;
            Check(Mobile.Accept(reply, at), "the phone refused the result"); Equal(); return reply;
        }
        public void Equal()
        {
            Check(Engine.Pack(Hub.State).AsSpan().SequenceEqual(Engine.Pack(Mobile.State)), "devices differ after the exchange");
            foreach (var (engine, data) in new[] { (Hub, HubData), (Mobile, MobileData) }) Check(DataJson.Write(data.Load()) == DataJson.Write(engine.State), "saved state differs from the one in memory");
        }
        public Folder F(Engine e, Guid id) => e.State.Folders.Single(f => f.Id == id);
    }
    private static void Check(bool ok, string why = "Assertion failed") { if (!ok) throw new Exception(why); }
    private static CardText[] Words(string prefix, int count) => Enumerable.Range(0, count).Select(i => CardFormat.Parse($"{prefix}{i} — слово {prefix}{i}")).ToArray();
    private static void Answer(Engine e, Guid id, bool right = true) { var s = e.Session(id); var c = e.CurrentRound(s)!.Cards.Single(c => c.CardId == s.CurrentCardId); e.Answer(id, s.QuestionToken, right ? c.Text.Variants[0].Answer : "wrong"); }
    private static void Round(Engine e, Guid id, int mistakes = 0)
    { for (int guard = 0; guard < 2000; guard++) { var s = e.Session(id); if (s.Phase == Phase.Results) return; if (s.Phase == Phase.Ready) e.AnotherRound(id); else if (s.Phase == Phase.Question) Answer(e, id, mistakes-- <= 0); else e.Next(id); } throw new Exception("round did not finish"); }
    private static Guid Study(Engine e, Guid folder, bool free = false, int mistakes = 0) { var id = e.Start(folder, free); Round(e, id, mistakes); e.Finish(id); return id; }
    private static int Events(Engine e, StatisticsEventKind kind) => e.State.Statistics.Events.Count(x => x.Kind == kind);

    private static HashSet<Guid> Changes(Engine e) => e.State.Statistics.Events.Where(x => x.Kind != StatisticsEventKind.Submission).Select(x => x.Id).ToHashSet();
    private static HashSet<Guid> Counted(Engine e) { var rounds = e.State.Statistics.Events.Where(x => x.Kind == StatisticsEventKind.Submission && x.RoundId != null).Select(x => x.RoundId!.Value).ToHashSet(); return e.State.Attempts.Where(a => rounds.Contains(a.RoundId)).Select(a => a.Id).ToHashSet(); }
    // One set of answers gives one result, and a review can be finished only if it covered every word of the folder.
    private static void Rules(Engine e)
    {
        var answers = e.State.Attempts.ToLookup(a => a.RoundId, a => a.Id); var counted = e.State.Statistics.Events.Where(x => x.Kind == StatisticsEventKind.Submission && x.RoundId != null).Select(x => string.Join(',', answers[x.RoundId!.Value].Order())).ToList();
        Check(counted.Distinct().Count() == counted.Count, "one set of answers was counted twice");
        foreach (var s in e.State.Sessions.Where(s => s.State == Life.Active && s.Mode != Mode.Free))
        {
            var done = e.State.Rounds.Where(r => r.SessionId == s.Id && r.State == Life.Completed).ToList(); if (done.Count == 0) continue;
            Check(done.Any(r => e.Cards(s.FolderId).All(c => r.Cards.Any(x => x.CardId == c.Id))), "a review without some of the words can be finished");
        }
    }

    public static void Run(string root, Action<string, Action> test)
    {
        (Pair p, Guid f) Start(int cards = 3) { var p = new Pair(root); var f = p.Hub.CreateFolder("Words"); if (cards > 0) p.Hub.AddCards(f, Words("a", cards)); p.Sync(); p.Pass(1); return (p, f); }

        test("sync: an empty phone takes everything and the look", () =>
        {
            var p = new Pair(root); var t = p.Hub.CreateTopic("Topic", TopicSize.Large); var f = p.Hub.CreateFolder("Words", t); p.Hub.AddCards(f, Words("a", 3)); Study(p.Hub, f); p.Hub.UpdateSettings(s => { s.Language = "en"; s.Look = new Look { Accent = "pink" }; s.AutoStart = true; });
            var reply = p.Hub.Exchange(p.Phone, p.Mobile.PrepareSync()); Check(p.Mobile.Accept(reply, p.Mobile.Changes, true)); p.Equal();
            Check(p.Mobile.State.Settings is { Language: "en", AutoStart: false } && p.Mobile.State.Settings.Look?.Accent == "pink"); Check(p.Mobile.Statistics.Summary().TotalCards == 3 && p.F(p.Mobile, f).DueAt == p.F(p.Hub, f).DueAt);
            Check(p.Sync().Status == SyncStatus.Same, "nothing changed, nothing to send");
        });
        test("sync: a review on the phone counts on the computer and moves the next date", () =>
        {
            var (p, f) = Start(); Study(p.Hub, f); p.Sync(); long[] steps = [15, 60, 8 * 60, 1440, 3 * 1440, 7 * 1440];
            for (int i = 1; i < steps.Length; i++)
            {
                p.Pass(steps[i - 1] + 5); var on = i % 2 == 1 ? p.Mobile : p.Hub; var other = i % 2 == 1 ? p.Hub : p.Mobile; Study(on, f); p.Sync();
                Check(p.F(other, f).DueAt == p.Time + steps[i] * 60000 && p.F(other, f).CompletedSessions == i + 1, "step " + i);
                try { other.Start(f, false); Check(false, "the finished review was offered again"); } catch (RuleException ex) { Check(ex.Message == "NotDue"); }
            }
            Check(Events(p.Hub, StatisticsEventKind.Submission) == steps.Length && p.Hub.Statistics.Summary().LearnedCards == 3);
        });
        test("sync: cards, topics and names travel both ways", () =>
        {
            var (p, f) = Start(); var topic = p.Mobile.CreateTopic("Phone topic", TopicSize.Small); var mine = p.Mobile.CreateFolder("Phone folder", topic); p.Mobile.AddCards(mine, Words("b", 2));
            var space = p.Hub.CreateWorkspace("Slovak", new() { Question = "uk", Answer = "sk" }); p.Hub.Rename(f, "Renamed"); p.Hub.EditCard(p.Hub.Cards(f)[0].Id, CardFormat.Parse("new — новое")); p.Sync();
            Check(p.Hub.Cards(mine).Count == 2 && p.Hub.Node(mine).ParentId == topic && p.F(p.Mobile, f).Name == "Renamed" && p.Mobile.Cards(f)[0].Text.English == "new" && p.Mobile.State.Workspaces.Any(w => w.Id == space));
        });
        test("sync: the same review done on both devices is one step with both results kept", () =>
        {
            var (p, f) = Start(); Study(p.Hub, f); p.Sync(); p.Pass(20); Study(p.Hub, f); p.Pass(30); Study(p.Mobile, f, mistakes: 1); long later = p.Time; p.Pass(5); p.Sync();
            Check(p.F(p.Hub, f).CompletedSessions == 2 && p.F(p.Hub, f).DueAt == later + 60 * 60000, "schedule"); Check(Events(p.Hub, StatisticsEventKind.Submission) == 3 && p.Hub.State.Sessions.Count(s => s.State == Life.Completed) == 3);
        });
        test("sync: one unfinished session continued on both devices keeps every answer", () =>
        {
            var (p, f) = Start(4); var id = p.Hub.Start(f, false); Answer(p.Hub, id); p.Sync(); Check(p.Mobile.Session(id).LastAttemptId != null);
            p.Pass(1); p.Hub.Next(id); Answer(p.Hub, id, false); p.Pass(1); p.Mobile.Next(id); Answer(p.Mobile, id); Round(p.Mobile, id); p.Mobile.Finish(id); int hub = p.Hub.State.Attempts.Count, phone = p.Mobile.State.Attempts.Count; p.Sync();
            Check(p.Hub.State.Attempts.Count == hub + phone - 1, "answers were lost"); Check(p.Hub.Session(id).State == Life.Completed && p.F(p.Hub, f).CompletedSessions == 1 && p.Hub.Active(f, false) == null); p.Hub.Start(f, true);
        });
        test("sync: a session finished on both devices from one start stays valid", () =>
        {
            var (p, f) = Start(); var id = p.Hub.Start(f, false); p.Sync(); Round(p.Hub, id, 1); p.Hub.Finish(id); p.Pass(3); Round(p.Mobile, id); p.Mobile.Finish(id); long later = p.Time; p.Sync();
            Check(p.F(p.Mobile, f).CompletedSessions == 1 && p.F(p.Mobile, f).DueAt == later + 15 * 60000 && Events(p.Hub, StatisticsEventKind.Submission) == 2);
        });
        test("sync: an open review is closed when the other device has finished it", () =>
        {
            var (p, f) = Start(); Study(p.Hub, f); p.Sync(); p.Pass(20); var open = p.Hub.Start(f, false); Answer(p.Hub, open, false); Study(p.Mobile, f); var free = p.Hub.Start(f, true); p.Sync();
            Check(p.Hub.Session(open).State == Life.Cancelled && p.Hub.State.Attempts.Any(a => a.Outcome == Outcome.Incorrect) && p.Hub.Session(free).State == Life.Active);
        });
        test("sync: new cards restart the schedule even if the other device finished without them", () =>
        {
            var (p, f) = Start(); Study(p.Hub, f); p.Sync(); p.Pass(20); p.Mobile.AddCards(f, Words("n", 1)); p.Pass(1); Study(p.Hub, f); p.Sync();
            Check(p.F(p.Hub, f).DueAt == null && p.F(p.Hub, f).CompletedSessions == 0 && p.Hub.Cards(f).Count == 4); var last = p.Hub.State.Statistics.Events.Last(e => e.Kind == StatisticsEventKind.Submission); Check(last.FolderSuccess == null && last.Cards.All(c => c.Success == true));
            Study(p.Mobile, f); p.Mobile.AddCards(f, Words("m", 1)); Study(p.Mobile, f); p.Hub.AddCards(f, Words("k", 1)); Study(p.Hub, f); p.Sync(); Check(p.F(p.Hub, f).DueAt == null && p.Hub.Cards(f).Count == 6, "both added cards");
        });
        test("sync: the later edit stays, a deletion wins, a deleted topic releases new folders", () =>
        {
            var (p, f) = Start(); var topic = p.Hub.CreateTopic("Old", TopicSize.Large); p.Sync(); var cards = p.Hub.Cards(f);
            p.Mobile.EditCard(cards[0].Id, CardFormat.Parse("phone — телефон")); p.Pass(1); p.Hub.EditCard(cards[0].Id, CardFormat.Parse("computer — компьютер")); p.Hub.DeleteCards(f, [cards[1].Id]); p.Pass(1); p.Mobile.EditCard(cards[1].Id, CardFormat.Parse("late — поздно"));
            p.Hub.DeleteTopic(topic, true); var saved = p.Mobile.CreateFolder("Saved", topic); p.Sync();
            Check(p.Hub.Cards(f).Count == 2 && p.Hub.Cards(f)[0].Text.English == "computer" && p.Hub.Cards(f)[0].Version == 3 && p.Hub.Node(saved).ParentId == null); p.Pass(1); Study(p.Mobile, f); p.Sync();
            p.Hub.DeleteFolder(f); p.Mobile.AddCards(f, Words("z", 1)); p.Sync(); Check(!p.F(p.Mobile, f).Deleted && p.Mobile.Cards(f).Single().Text.English == "z0" && p.F(p.Hub, f).DueAt == null, "words the deleting person never saw must stay"); p.Hub.DeleteFolder(f); p.Sync(); Check(p.F(p.Mobile, f).Deleted);
        });
        test("sync: words added to one folder on both devices belong to one new set", () =>
        {
            foreach (bool scheduled in new[] { false, true })
            {
                var (p, f) = Start(); if (scheduled) { Study(p.Hub, f); p.Sync(); } p.Hub.AddCards(f, Words("h", 1)); p.Mobile.AddCards(f, Words("m", 1)); var id = p.Mobile.Start(f, false); Answer(p.Mobile, id); int revision = p.F(p.Hub, f).Revision; p.Sync();
                Check(p.Mobile.Cards(f).Count == 5 && p.F(p.Hub, f).Revision > revision, "the joined set is not a new one"); Check(p.Mobile.Session(id).Phase == Phase.Ready || p.Mobile.Session(id).State == Life.Cancelled, "a round without the other device's words goes on"); Check(p.Mobile.State.Attempts.Count(a => p.Mobile.State.Rounds.Single(r => r.Id == a.RoundId).SessionId == id) == 1);
                var next = p.Mobile.Start(f, false); Round(p.Mobile, next); Check(p.Mobile.State.Rounds.Last(r => r.SessionId == next).Cards.Count == 5); p.Mobile.Finish(next); p.Sync(); Check(p.F(p.Hub, f).CompletedSessions == 1);
            }
            var (q, g) = Start(); var open = q.Hub.Start(g, true); q.Sync(); q.Hub.EditCard(q.Hub.Cards(g)[0].Id, Words("x", 1)[0]); q.Mobile.EditCard(q.Mobile.Cards(g)[1].Id, Words("y", 1)[0]); q.Mobile.AnotherRound(open); q.Sync(); Check(q.Mobile.Session(open).Phase == Phase.Ready, "a round with an old wording goes on");
        });
        test("sync: a lost reply to taking over the computer's data does not mix afterwards", () =>
        {
            var (p, f) = Start(); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Hub.Rename(f, "Computer"); p.Sync(); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); Check(p.Sync().Status == SyncStatus.Unknown);
            p.Mobile.CreateFolder("Only here"); var take = p.Mobile.PrepareSync(true); take.State = null; Check(p.Hub.Exchange(p.Phone, take).Status == SyncStatus.Ok); // Lost.
            Check(p.Sync().Status == SyncStatus.Unknown && p.F(p.Hub, f).Name == "Computer" && p.Hub.State.Folders.Count == 1, "mixed without a new question"); take = p.Mobile.PrepareSync(true); take.State = null; Check(p.Mobile.Accept(p.Hub.Exchange(p.Phone, take), p.Mobile.Changes)); p.Equal(); Check(p.Sync().Status == SyncStatus.Same);
        });
        test("sync: joining an older and shorter copy of a branch keeps the longer one", () =>
        {
            var (p, f) = Start(5); var id = p.Hub.Start(f, true); p.Sync(); Round(p.Hub, id); p.Hub.Finish(id); Answer(p.Mobile, id); p.Mobile.Next(id); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); Answer(p.Mobile, id); p.Sync(); int answers = p.Hub.State.Attempts.Count;
            p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); Check(p.Sync().Status == SyncStatus.Unknown); Check(p.Sync(join: true).Status == SyncStatus.Ok && p.Hub.State.Attempts.Count == answers, "answers"); Check(p.Sync().Status == SyncStatus.Same);
        });
        test("sync: a repeated upload does not reverse the journal", () =>
        {
            var (p, f) = Start(); Study(p.Hub, f, true); p.Pass(5); var card = p.Mobile.Cards(f)[0]; p.Mobile.EditCard(card.Id, CardFormat.Parse("new — новое")); p.Sync(lose: true); string Order() => string.Join(',', p.Hub.State.Statistics.Events.Select(e => e.Id)); string before = Order(); var mastery = DataJson.Write(p.Hub.Statistics.Card(card.Id)); p.Pass(1); p.Mobile.CreateFolder("More"); p.Sync();
            Check(Order().StartsWith(before) && DataJson.Write(p.Hub.Statistics.Card(card.Id)) == mastery && p.Hub.Statistics.Card(card.Id).Version == 2, "the recorded order changed");
        });
        test("sync: a reminder that failed is tried again under the common date", () =>
        {
            var (p, f) = Start(); Study(p.Mobile, f); p.Pass(1); Study(p.Hub, f); p.Pass(30); foreach (var n in p.Mobile.ClaimDue()) p.Mobile.NoticeResult(n.Id, false, "off"); p.Sync(); p.Pass(60); Check(p.Mobile.ClaimDue().Count == 1, "the reminder was given up");
        });
        test("sync: joining a copy made just before finishing keeps the finished session", () =>
        {
            var (p, f) = Start(); var id = p.Hub.Start(f, true); p.Sync(); Round(p.Mobile, id); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Mobile.Finish(id); p.Pass(1); Round(p.Hub, id); p.Hub.Finish(id); p.Sync(); Check(p.Hub.State.Sessions.Count(s => s.State == Life.Completed) == 2 && Events(p.Hub, StatisticsEventKind.Submission) == 2); int answers = p.Hub.State.Attempts.Count;
            p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); Check(p.Sync().Status == SyncStatus.Unknown); Check(p.Sync(join: true).Status == SyncStatus.Ok); Check(p.Hub.State.Sessions.Count(s => s.State == Life.Completed) == 2 && Events(p.Hub, StatisticsEventKind.Submission) == 2 && p.Hub.State.Attempts.Count == answers, "the finished session was lost"); Check(p.Sync().Status == SyncStatus.Same);
        });
        test("sync: joining without an agreement does not count a review of a smaller set", () =>
        {
            var (p, f) = Start(); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Hub.AddCards(f, Words("h", 1)); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); p.Mobile.AddCards(f, Words("p", 1)); Study(p.Mobile, f); Check(p.Sync(join: true).Status == SyncStatus.Ok);
            Check(p.Hub.Cards(f).Count == 5 && p.F(p.Hub, f).DueAt == null && p.F(p.Hub, f).CompletedSessions == 0, "nobody has reviewed the joined set"); p.Mobile.Start(f, false); p.Sync();
        });
        test("sync: joining again keeps every answer of a session finished on both devices", () =>
        {
            var (p, f) = Start(4); var id = p.Hub.Start(f, false); p.Sync(); Round(p.Mobile, id, 1); p.Mobile.Finish(id); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Pass(2); Round(p.Hub, id, 2); p.Hub.Finish(id); p.Sync();
            string Answers() => string.Join(',', p.Hub.State.Attempts.Select(a => a.Id).Order()); string before = Answers(); int sessions = p.Hub.State.Sessions.Count, events = p.Hub.State.Statistics.Events.Count;
            for (int i = 0; i < 2; i++) { p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); Check(p.Sync().Status == SyncStatus.Unknown); p.Sync(join: true); Check(Answers() == before && p.Hub.State.Sessions.Count == sessions && p.Hub.State.Statistics.Events.Count == events, "answers changed"); }
            Check(p.Hub.State.Statistics.Events.Where(e => e.Kind == StatisticsEventKind.Submission).All(e => p.Hub.State.Attempts.Any(a => a.RoundId == e.RoundId)), "a result without its answers");
        });
        test("sync: the same deletion on both devices spoils neither the result nor the schedule", () =>
        {
            var (p, f) = Start(2); var cards = p.Hub.Cards(f); p.Hub.DeleteCards(f, [cards[0].Id]); p.Pass(1); p.Mobile.DeleteCards(f, [cards[0].Id]); p.Pass(1); Study(p.Mobile, f); p.Sync(); var e = p.Hub.State.Statistics.Events.Single(x => x.Kind == StatisticsEventKind.Submission); Check(e.FolderSuccess == true && e.Rate == 100 && p.F(p.Hub, f).CompletedSessions == 1, "the result was not confirmed");
            var (q, g) = Start(1); var last = q.Hub.Cards(g)[0].Id; q.Hub.DeleteCards(g, [last]); q.Mobile.DeleteCards(g, [last]); q.Mobile.AddCards(g, Words("n", 2)); q.Pass(1); Study(q.Mobile, g); q.Sync(); Check(q.F(q.Hub, g).CompletedSessions == 1 && q.F(q.Hub, g).DueAt == q.Time + 15 * 60000, "the whole joined set was reviewed");
            // A deletion the review did not know about still leaves the result open.
            var (r, h) = Start(2); r.Hub.DeleteCards(h, [r.Hub.Cards(h)[0].Id]); r.Pass(1); Study(r.Mobile, h); r.Sync(); Check(r.Hub.State.Statistics.Events.Single(x => x.Kind == StatisticsEventKind.Submission).FolderSuccess == null);
        });
        test("sync: a restored session finished once more is not doubled", () =>
        {
            foreach (bool more in new[] { false, true })
            {
                var (p, f) = Start(3); var id = p.Hub.Start(f, true); p.Sync(); Round(p.Mobile, id, 1); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Mobile.Finish(id); p.Pass(2); Round(p.Hub, id); p.Hub.Finish(id); p.Sync();
                p.Pass(5); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); if (more) { p.Mobile.AnotherRound(id); Round(p.Mobile, id); } p.Mobile.Finish(id); int answers = p.Hub.State.Attempts.Select(a => a.Id).Union(p.Mobile.State.Attempts.Select(a => a.Id)).Count(); Check(p.Sync().Status == SyncStatus.Unknown); p.Sync(join: true);
                Check(p.Hub.State.Attempts.Count == answers, "answers"); int results = Events(p.Hub, StatisticsEventKind.Submission); Check(results == 2, "results: " + results); Rules(p.Hub); Check(p.Sync().Status == SyncStatus.Same);
            }
        });
        test("sync: a schedule started anew on one device stays so", () =>
        {
            var (p, f) = Start(); Study(p.Hub, f); p.Sync(); p.Mobile.AddCards(f, Words("x", 1)); p.Mobile.DeleteCards(f, [p.Mobile.Cards(f)[^1].Id]); Check(p.F(p.Mobile, f).DueAt == null); p.Sync(); Check(p.F(p.Hub, f).DueAt == null && p.F(p.Hub, f).CompletedSessions == 0, "the old date came back");
        });
        test("sync: random work, lost replies, old copies and joining", () =>
        {
            int seeds = int.TryParse(Environment.GetEnvironmentVariable("EDUCATION_SEEDS"), out int wanted) ? wanted : 30;
            int first = int.TryParse(Environment.GetEnvironmentVariable("EDUCATION_FIRST_SEED"), out int from) ? from : 0;
            for (int seed = first; seed < first + seeds; seed++)
            {
                var p = new Pair(root); var r = new Random(1000 + seed); var maker = r.Next(2) == 0 ? p.Hub : p.Mobile; var f = maker.CreateFolder("Start"); maker.AddCards(f, Words("s", 3)); if (r.Next(2) == 0) p.Sync(); string step = ""; var copies = new List<string>(); var old = new List<string>();
                try
                {
                    for (int turn = 0; turn < 22; turn++)
                    {
                        for (int act = r.Next(1, 4); act > 0; act--)
                        {
                            var e = r.Next(5) < 2 ? p.Hub : p.Mobile; p.Pass(r.Next(1, 30)); int kind = r.Next(10); step = $"{turn}/{act}/{kind}"; if (e.State.Folders.All(x => x.Id != f || x.Deleted)) continue;
                            try
                            {
                                if (kind == 0) e.AddCards(f, Words("w" + seed + "-" + turn + act, 1)); else if (kind == 1 && e.Cards(f).Count > 0) e.EditCard(e.Cards(f)[r.Next(e.Cards(f).Count)].Id, Words("e" + turn + act, 1)[0]); else if (kind == 2 && e.Cards(f).Count > 1) e.DeleteCards(f, [e.Cards(f)[^1].Id]); else if (kind == 3) Study(e, f, r.Next(2) == 0);
                                else { var id = e.Start(f, r.Next(3) > 0); for (int k = r.Next(2, 12); k > 0; k--) { var s = e.Session(id); if (s.Phase == Phase.Question) Answer(e, id, r.Next(4) > 0); else if (s.Phase == Phase.Feedback) e.Next(id); else if (s.Phase == Phase.Ready) e.AnotherRound(id); else { if (r.Next(3) > 0) e.Finish(id); else e.AnotherRound(id); break; } } }
                            }
                            catch (RuleException ex) when (ex.Message is "NotDue" or "EmptyFolder" or "InvalidState" or "CompleteRoundFirst") { }
                        }
                        if (r.Next(3) == 0 && p.Mobile.State.Folders.Count > 0) { step = "copy " + turn; string copy = Path.Combine(p.Root, $"copy{turn}.education-backup"); p.MobileData.Export(copy); copies.Add(copy); }
                        // The computer can go back in time as well. If it still has the last agreement, an ordinary exchange is right.
                        if (r.Next(6) == 0) { step = "hub copy " + turn; string copy = Path.Combine(p.Root, $"hub{turn}.education-backup"); p.HubData.Export(copy); old.Add(copy); }
                        bool hubBack = old.Count > 0 && r.Next(8) == 0; if (hubBack) { step = "hub restore " + turn; p.HubData.Restore(old[r.Next(old.Count)], p.Time); p.Hub.Reload(); }
                        bool back = copies.Count > 0 && r.Next(5) == 0; if (back) { step = "restore " + turn; p.MobileData.Restore(copies[r.Next(copies.Count)], p.Time, true); p.Mobile.Reload(); }
                        int answers = p.Hub.State.Attempts.Select(a => a.Id).Union(p.Mobile.State.Attempts.Select(a => a.Id)).Count(), words = p.Hub.State.Cards.Select(c => c.Id).Union(p.Mobile.State.Cards.Select(c => c.Id)).Count(); step = (back ? "join " : "exchange ") + turn + (hubBack ? " hub restored" : "");
                        bool lose = r.Next(3) == 0; if (back) Check(p.Sync().Status == SyncStatus.Unknown, "the old copy was not noticed"); bool ask = p.Sync(lose, back).Status == SyncStatus.Unknown; if (ask || back && lose) p.Sync(join: true); if (hubBack && ask) lose = false;
                        Check(p.Hub.State.Attempts.Count == answers, $"answers {p.Hub.State.Attempts.Count} of {answers}"); Check(p.Hub.State.Cards.Count == words, "cards were lost"); Rules(p.Hub); foreach (var (disk, shown) in new[] { (p.HubData, p.Hub), (p.MobileData, p.Mobile) }) Check(DataJson.Write(disk.Load()) == DataJson.Write(shown.State), "the file differs from the program"); if (!lose || back) Check(p.Sync().Status == SyncStatus.Same, "not settled");
                    }
                }
                catch (Exception ex) { throw new Exception($"seed {seed}, step {step}: {ex.Message}", ex); }
            }
        });
        test("sync: one set of answers gives one result", () =>
        {
            // The round was already complete at the exchange, then Finish was pressed on both.
            var (p, f) = Start(); var id = p.Hub.Start(f, false); Round(p.Hub, id); p.Sync(); p.Hub.Finish(id); p.Pass(1); p.Mobile.Finish(id); long due = p.F(p.Mobile, f).DueAt!.Value; p.Sync(); Check(Events(p.Hub, StatisticsEventKind.Submission) == 1 && p.Hub.State.Sessions.Count == 1); Check(p.F(p.Hub, f).CompletedSessions == 1 && p.F(p.Hub, f).DueAt == due); Rules(p.Hub);
            // The same with an extra round on one of them: its answers stay.
            foreach (bool onPhone in new[] { false, true })
            {
                var (q, g) = Start(); id = q.Hub.Start(g, false); Round(q.Hub, id); q.Sync(); var longer = onPhone ? q.Mobile : q.Hub; var other = onPhone ? q.Hub : q.Mobile; other.Finish(id); q.Pass(1); longer.AnotherRound(id); Round(longer, id); longer.Finish(id); q.Sync(); Check(q.Hub.State.Attempts.Count == 6 && Events(q.Hub, StatisticsEventKind.Submission) == 1, "extra round, phone " + onPhone); Rules(q.Hub);
            }
            // Finished, restored from a copy made before that, and finished again.
            var (r, h) = Start(); id = r.Hub.Start(h, false); r.Sync(); Round(r.Mobile, id); string copy = Path.Combine(r.Root, "phone.education-backup"); r.MobileData.Export(copy); r.Mobile.Finish(id); r.Sync(); r.MobileData.Restore(copy, r.Time, true); r.Mobile.Reload(); r.Pass(3); r.Mobile.Finish(id); Check(r.Sync().Status == SyncStatus.Unknown); r.Sync(join: true); Check(Events(r.Hub, StatisticsEventKind.Submission) == 1 && r.Hub.State.Sessions.Count == 1 && r.F(r.Hub, h).CompletedSessions == 1, "counted again"); Rules(r.Hub);
        });
        test("sync: a review waiting for Finish does not count for words it never asked", () =>
        {
            var (p, f) = Start(); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Hub.AddCards(f, Words("h", 1)); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); p.Mobile.AddCards(f, Words("p", 1)); var id = p.Mobile.Start(f, false); Round(p.Mobile, id); Check(p.Sync(join: true).Status == SyncStatus.Ok);
            Rules(p.Hub); Check(p.Mobile.Session(id).State == Life.Cancelled && p.Mobile.State.Attempts.Count == 4); Study(p.Mobile, f); p.Sync(); Check(p.F(p.Hub, f).CompletedSessions == 1);
        });
        test("sync: an old copy that went another way shares answers with a kept branch", () =>
        {
            foreach (bool phoneLast in new[] { false, true })
            {
                var (p, f) = Start(8); var id = p.Hub.Start(f, true); p.Sync(); Answer(p.Mobile, id); p.Mobile.Next(id); Answer(p.Mobile, id); p.Mobile.Next(id); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); Answer(p.Mobile, id); p.Pass(1); Answer(p.Hub, id); p.Hub.Next(id); p.Sync();
                p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); if (!phoneLast) { Answer(p.Mobile, id, false); p.Pass(1); Answer(p.Hub, id); } else { p.Pass(1); Answer(p.Mobile, id, false); }
                int answers = p.Hub.State.Attempts.Select(a => a.Id).Union(p.Mobile.State.Attempts.Select(a => a.Id)).Count(); Check(p.Sync().Status == SyncStatus.Unknown); p.Sync(join: true); Check(p.Hub.State.Attempts.Count == answers, $"answers, phone last {phoneLast}"); Rules(p.Hub);
                // The open question can still be answered: its mark belongs to no kept answer.
                var s = p.Hub.Session(id); if (s.Phase == Phase.Feedback) p.Hub.Next(id); int before = p.Hub.State.Attempts.Count; Answer(p.Hub, id); Check(p.Hub.State.Attempts.Count == before + 1, "the question cannot be answered"); Check(p.Sync().Status == SyncStatus.Ok);
            }
        });
        test("sync: joining an old copy moves no date that is already agreed", () =>
        {
            // Finished, exchanged, restored from a copy made just before, finished again later.
            var (p, f) = Start(); var id = p.Hub.Start(f, false); p.Sync(); Round(p.Mobile, id); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Mobile.Finish(id); p.Sync(); long? due = p.F(p.Hub, f).DueAt; p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); p.Pass(9); p.Mobile.Finish(id); p.Sync(join: true); Check(p.F(p.Hub, f).DueAt == due && p.F(p.Mobile, f).DueAt == due && p.F(p.Hub, f).CompletedSessions == 1, "the date moved");
            // The answers of one round were divided between two branches, then an extra answer came with the old copy.
            var (q, g) = Start(4); id = q.Hub.Start(g, true); Answer(q.Hub, id); q.Sync(); Round(q.Mobile, id); copy = Path.Combine(q.Root, "phone.education-backup"); q.MobileData.Export(copy); q.Mobile.Finish(id); q.Pass(2); Round(q.Hub, id); q.Hub.Finish(id); q.Sync(); int results = Events(q.Hub, StatisticsEventKind.Submission); Check(results == 2);
            q.MobileData.Restore(copy, q.Time, true); q.Mobile.Reload(); q.Pass(3); q.Mobile.AnotherRound(id); Answer(q.Mobile, id); q.Mobile.Finish(id); int answers = q.Hub.State.Attempts.Count + 1; q.Sync(join: true); Check(Events(q.Hub, StatisticsEventKind.Submission) == results && q.Hub.State.Attempts.Count == answers, "counted again"); Rules(q.Hub);
        });
        test("sync: a copy restored before the first answer of the computer arrived is noticed", () =>
        {
            var p = new Pair(root); var f = p.Mobile.CreateFolder("Old"); p.Mobile.AddCards(f, Words("a", 2)); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Mobile.Rename(f, "New"); p.Sync(lose: true); Check(p.F(p.Hub, f).Name == "New");
            p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); Check(p.Sync().Status == SyncStatus.Unknown && p.F(p.Hub, f).Name == "New", "the old name came back silently"); p.Sync(join: true); Check(p.F(p.Mobile, f).Name == "New");
        });
        test("sync: joining takes each folder from the side with the fuller history and adds the rest", () =>
        {
            // The computer went back in time: the phone knows everything it knows and more.
            var (p, f) = Start(); string copy = Path.Combine(p.Root, "hub.education-backup"); p.HubData.Export(copy); Study(p.Hub, f); p.Hub.EditCard(p.Hub.Cards(f)[0].Id, Words("better", 1)[0]); p.Hub.DeleteCards(f, [p.Hub.Cards(f)[2].Id]); p.Hub.Rename(f, "New"); p.Sync(); var due = p.F(p.Mobile, f).DueAt; Check(due != null);
            p.HubData.Restore(copy, p.Time); p.Hub.Reload(); Check(p.Sync().Status == SyncStatus.Unknown); p.Sync(join: true); Check(p.F(p.Hub, f).DueAt == due && p.F(p.Hub, f).Name == "New" && p.Hub.Cards(f).Count == 2 && p.Hub.Cards(f)[0].Text.English == "better0" && Events(p.Hub, StatisticsEventKind.Submission) == 1, "the computer did not catch up"); p.Equal();
            // An old phone copy with work of its own: the computer's folder stays, the new things are added, the review counts in the history only.
            var (q, g) = Start(); copy = Path.Combine(q.Root, "phone.education-backup"); q.MobileData.Export(copy); Study(q.Hub, g); q.Hub.EditCard(q.Hub.Cards(g)[0].Id, Words("better", 1)[0]); q.Hub.Rename(g, "New"); q.Sync(); due = q.F(q.Hub, g).DueAt; q.MobileData.Restore(copy, q.Time, true); q.Mobile.Reload();
            q.Pass(4); Study(q.Mobile, g); q.Mobile.EditCard(q.Mobile.Cards(g)[0].Id, Words("other", 1)[0]); var own = q.Mobile.CreateFolder("Own"); q.Mobile.AddCards(own, Words("o", 2)); Study(q.Mobile, own); var ownDue = q.F(q.Mobile, own).DueAt; q.Sync(join: true);
            Check(q.F(q.Hub, g).DueAt == due && q.F(q.Hub, g).Name == "New" && q.Hub.Cards(g)[0].Text.English == "better0" && q.F(q.Hub, own).DueAt == ownDue, "the wrong side won"); Check(q.Hub.State.Attempts.Count == 8 && Events(q.Hub, StatisticsEventKind.Submission) == 3, "history"); Rules(q.Hub); q.Equal();
            // New words in the old copy start the common folder anew.
            q.MobileData.Restore(copy, q.Time, true); q.Mobile.Reload(); q.Mobile.AddCards(g, Words("late", 1)); q.Sync(join: true); Check(q.Hub.Cards(g).Count == 4 && q.F(q.Hub, g).DueAt == null && q.F(q.Hub, own).DueAt == ownDue); Study(q.Mobile, g); q.Sync(); Check(q.F(q.Hub, g).CompletedSessions == 1);
        });
        test("sync: joining keeps another finished review of the same session and later names", () =>
        {
            // Both devices finished the same session on their own; the phone's copy with its result comes only after a restore.
            foreach (bool sharedStart in new[] { false, true })
            {
                var (p, f) = Start(); var id = p.Hub.Start(f, false); if (sharedStart) Answer(p.Hub, id); p.Sync(); string other = Path.Combine(p.Root, "before.education-backup"); p.MobileData.Export(other); Round(p.Mobile, id, 1); p.Mobile.Finish(id); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy);
                p.MobileData.Restore(other, p.Time, true); p.Mobile.Reload(); p.Pass(3); Round(p.Hub, id); p.Hub.Finish(id); long? due = p.F(p.Hub, f).DueAt; p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); int answers = p.Hub.State.Attempts.Select(a => a.Id).Union(p.Mobile.State.Attempts.Select(a => a.Id)).Count(); p.Sync(join: true);
                Check(Events(p.Hub, StatisticsEventKind.Submission) == 2 && p.Hub.State.Attempts.Count == answers && p.F(p.Hub, f).DueAt == due && p.F(p.Hub, f).CompletedSessions == 1, $"the second result, shared start {sharedStart}"); Rules(p.Hub); p.Equal();
                // The same copy once more, with an extra answer, adds only that answer.
                p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); p.Sync(join: true); Check(Events(p.Hub, StatisticsEventKind.Submission) == 2 && p.Hub.State.Attempts.Count == answers, "twice"); Rules(p.Hub);
            }
            // The computer went back in time and got a new topic before joining.
            var (q, g) = Start(); string old = Path.Combine(q.Root, "hub.education-backup"); q.HubData.Export(old); var topic = q.Hub.CreateTopic("Place", TopicSize.Small, null); q.Hub.MoveNode(g, topic, 0); q.Hub.Rename(g, "New"); Study(q.Hub, g); q.Sync(); q.HubData.Restore(old, q.Time); q.Hub.Reload(); q.Hub.CreateTopic("Another", TopicSize.Small, null); q.Sync(join: true);
            Check(q.F(q.Hub, g).Name == "New" && q.Hub.State.Library.Single(n => n.Id == g).ParentId == topic && q.Hub.State.Library.Count(n => n.Kind == LibraryKind.Topic) == 2, "the later name and place were lost"); q.Equal();
        });
        test("sync: a computer restored to its own finish of a review finished on both devices", () =>
        {
            var (p, f) = Start(); var id = p.Hub.Start(f, false); p.Sync(); Round(p.Hub, id, 1); p.Hub.Finish(id); string copy = Path.Combine(p.Root, "hub.education-backup"); p.HubData.Export(copy); p.Pass(3); Round(p.Mobile, id); p.Mobile.Finish(id); p.Sync(); Check(Events(p.Hub, StatisticsEventKind.Submission) == 2); string state = DataJson.Write(p.Mobile.State.Statistics.Events); int answers = p.Mobile.State.Attempts.Count;
            p.HubData.Restore(copy, p.Time); p.Hub.Reload(); if (p.Sync().Status == SyncStatus.Unknown) p.Sync(join: true); Check(p.Hub.State.Attempts.Count == answers && DataJson.Write(p.Hub.State.Statistics.Events) == state, "results point elsewhere"); Rules(p.Hub); p.Equal();
        });
        test("sync: a lost reply to joining an old copy brings nothing back", () =>
        {
            foreach (bool goOn in new[] { false, true })
            {
                // The computer has the round, but not its finish; the old copy finishes it and joins, and the reply is lost.
                var (p, f) = Start(); var id = p.Hub.Start(f, false); Round(p.Hub, id); p.Sync(); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); Study(p.Hub, f, true); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); p.Pass(1); p.Mobile.Finish(id);
                p.Sync(lose: true, join: true); string hub = DataJson.Write(p.Hub.State.Statistics.Events); if (goOn) Study(p.Mobile, f, true); int answers = p.Hub.State.Attempts.Select(a => a.Id).Union(p.Mobile.State.Attempts.Select(a => a.Id)).Count(); Check(p.Sync().Status == SyncStatus.Unknown, "a lost join has to be asked again"); p.Sync(join: true); Check(goOn || DataJson.Write(p.Hub.State.Statistics.Events) == hub, "dropped entries came back"); Check(p.Hub.State.Attempts.Count == answers); Rules(p.Hub);
                // A session the computer keeps only as a branch does not come back whole either.
                var (q, g) = Start(6); id = q.Hub.Start(g, true); q.Sync(); Answer(q.Mobile, id); q.Mobile.Next(id); copy = Path.Combine(q.Root, "phone.education-backup"); q.MobileData.Export(copy); Answer(q.Mobile, id); q.Pass(1); Answer(q.Hub, id); q.Sync(); q.MobileData.Restore(copy, q.Time, true); q.Mobile.Reload(); Answer(q.Mobile, id, false);
                q.Sync(lose: true, join: true); if (goOn) { q.Mobile.Next(id); Answer(q.Mobile, id); } answers = q.Hub.State.Attempts.Select(a => a.Id).Union(q.Mobile.State.Attempts.Select(a => a.Id)).Count(); Check(q.Sync().Status == SyncStatus.Unknown); q.Sync(join: true); Check(q.Hub.State.Attempts.Count == answers, "answers after a lost join"); Rules(q.Hub); Check(q.Sync().Status == SyncStatus.Same);
            }
        });
        test("sync: two phones and the computer finish one session", () =>
        {
            var (p, f) = Start(3); var second = Guid.NewGuid(); var b = new Engine(new Database(Path.Combine(p.Root, "second")), () => p.Time);
            void SyncB() { var reply = p.Hub.Exchange(second, b.PrepareSync()); Check(reply.Status != SyncStatus.Unknown && b.Accept(reply, b.Changes), "the second phone"); }
            var id = p.Hub.Start(f, true); Answer(p.Hub, id); p.Hub.Next(id); p.Sync(); Round(p.Hub, id); SyncB(); p.Hub.Finish(id); p.Pass(2); Round(p.Mobile, id); p.Mobile.Finish(id); p.Sync(); Check(Events(p.Hub, StatisticsEventKind.Submission) == 2); int answers = p.Hub.State.Attempts.Count;
            p.Pass(2); b.Finish(id); SyncB(); Check(p.Hub.State.Attempts.Count == answers && Events(p.Hub, StatisticsEventKind.Submission) == 2, "counted once more"); Rules(p.Hub); p.Sync(); Check(p.Sync().Status == SyncStatus.Same);
        });
        test("sync: a computer that went back keeps the phone's order of a result and an edit", () =>
        {
            var (p, f) = Start(); Study(p.Mobile, f, true); p.Pass(2); p.Hub.EditCard(p.Hub.Cards(f)[0].Id, Words("later", 1)[0]); string copy = Path.Combine(p.Root, "hub.education-backup"); p.HubData.Export(copy); p.Sync(); string Order(Engine e) => string.Join(',', e.State.Statistics.Events.Select(x => x.Kind)); string order = Order(p.Hub); Check(order.EndsWith("Submission,CardEdited"), order);
            p.Hub.CreateFolder("New"); p.Sync(); p.HubData.Restore(copy, p.Time); p.Hub.Reload(); if (p.Sync().Status == SyncStatus.Unknown) p.Sync(join: true); Check(string.Join(',', p.Hub.State.Statistics.Events.Where(x => x.FolderId == f).Select(x => x.Kind)).EndsWith("Submission,CardEdited"), Order(p.Hub)); p.Equal();
        });
        test("sync: names and places after a restore come from the device that did not go back", () =>
        {
            foreach (bool phoneBack in new[] { true, false })
            {
                var (p, a) = Start(); var b = p.Hub.CreateFolder("B"); p.Hub.AddCards(b, Words("b", 2)); var topic = p.Hub.CreateTopic("T", TopicSize.Small, null); p.Sync(); string copy = Path.Combine(p.Root, "copy.education-backup"); if (phoneBack) p.MobileData.Export(copy); else p.HubData.Export(copy);
                p.Hub.MoveNode(b, topic, 0); p.Hub.Rename(b, "B2"); p.Hub.RenameTopic(topic, "T2"); p.Sync(); if (phoneBack) { p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); } else { p.HubData.Restore(copy, p.Time); p.Hub.Reload(); }
                Study(p.Mobile, a, true); Check(p.Sync().Status == SyncStatus.Unknown); p.Sync(join: true); Check(p.F(p.Hub, b).Name == "B2" && p.Hub.State.Library.Single(n => n.Id == b).ParentId == topic && p.Hub.State.Library.Single(n => n.Id == topic).Name == "T2" && Events(p.Hub, StatisticsEventKind.Submission) == 1, "phone went back: " + phoneBack); p.Equal();
            }
        });
        test("sync: a computer that only lost names takes them back from the phone", () =>
        {
            foreach (bool more in new[] { false, true }) {
            var (p, f) = Start(); var topic = p.Hub.CreateTopic("T", TopicSize.Small, null); p.Hub.AddCards(p.Hub.CreateFolder("A"), Words("a", 2)); p.Sync(); string copy = Path.Combine(p.Root, "hub.education-backup"); p.HubData.Export(copy); p.Hub.MoveNode(f, topic, 0); p.Hub.Rename(f, "Later"); p.Sync(); p.HubData.Restore(copy, p.Time); p.Hub.Reload(); if (more) { var a = p.Hub.CreateFolder("Fresh"); p.Hub.AddCards(p.Hub.State.Folders.Single(x => x.Name == "A").Id, Words("x", 1)); } Check(p.Sync().Status == SyncStatus.Unknown); p.Sync(join: true);
            Check(p.F(p.Hub, f).Name == "Later" && p.Hub.State.Library.Single(n => n.Id == f).ParentId == topic, "more " + more); p.Equal(); }
        });
        test("sync: joining keeps the result of a review of an unchanged folder", () =>
        {
            foreach (bool changed in new[] { false, true })
            {
                var (p, f) = Start(); Study(p.Hub, f); p.Pass(1); Study(p.Mobile, f); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); if (changed) p.Hub.EditCard(p.Hub.Cards(f)[0].Id, Words("other", 1)[0]); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); p.Sync(join: true);
                var results = p.Hub.State.Statistics.Events.Where(e => e.Kind == StatisticsEventKind.Submission).ToList(); if (!changed) { var (q, g) = Start(); string first = Path.Combine(q.Root, "phone.education-backup"); q.MobileData.Export(first); q.Hub.AddCards(g, Words("t", 1)); q.Hub.DeleteCards(g, [q.Hub.Cards(g)[^1].Id]); q.MobileData.Restore(first, q.Time, true); q.Mobile.Reload(); q.Pass(1); Study(q.Mobile, g, true); q.Sync(join: true); Check(q.Hub.State.Statistics.Events.Single(e => e.Kind == StatisticsEventKind.Submission).FolderSuccess == true, "a passing card spoiled the result"); }
                Check(results.Count == 2 && results.Count(e => e.FolderSuccess == true && e.Rate == 100) == (changed ? 1 : 2), "changed " + changed); Rules(p.Hub);
            }
        });
        test("sync: an empty copy restored before the first answer of the computer is noticed", () =>
        {
            var p = new Pair(root); string copy = Path.Combine(p.Root, "empty.education-backup"); p.MobileData.Export(copy); p.Mobile.CreateFolder("Gone"); p.Sync(lose: true); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); p.Mobile.CreateFolder("Other"); Check(p.Sync().Status == SyncStatus.Unknown);
        });
        test("sync: an empty copy restored on the phone is noticed", () =>
        {
            var p = new Pair(root); string copy = Path.Combine(p.Root, "empty.education-backup"); p.MobileData.Export(copy); var f = p.Hub.CreateFolder("Words"); p.Sync(); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); Check(p.Mobile.State.Folders.Count == 0 && p.Sync().Status == SyncStatus.Unknown);
        });
        test("sync: joining after a restore does not repeat a session that was kept apart", () =>
        {
            var (p, f) = Start(); var id = p.Hub.Start(f, true); Round(p.Hub, id); p.Sync(); p.Hub.Finish(id); p.Pass(1); p.Mobile.Finish(id); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Sync(); int sessions = p.Hub.State.Sessions.Count, answers = p.Hub.State.Attempts.Count, events = p.Hub.State.Statistics.Events.Count;
            p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload(); Check(p.Sync().Status == SyncStatus.Unknown); Check(p.Sync(join: true).Status == SyncStatus.Ok); Check(p.Hub.State.Sessions.Count == sessions && p.Hub.State.Attempts.Count == answers && p.Hub.State.Statistics.Events.Count == events, "history was doubled"); Check(p.Sync().Status == SyncStatus.Same);
        });
        test("sync: moves that would form a loop and equal places are settled", () =>
        {
            var (p, f) = Start(0); var a = p.Hub.CreateTopic("A", TopicSize.Large); var b = p.Hub.CreateTopic("B", TopicSize.Large); p.Sync(); p.Hub.MoveNode(a, b, 0); p.Mobile.MoveNode(b, a, 0); p.Hub.CreateFolder("H"); p.Mobile.CreateFolder("P"); p.Sync();
            Check(p.Hub.Node(a).ParentId == b && p.Hub.Node(b).ParentId == null); Check(p.Hub.Children(null).Select(n => n.Position).Distinct().Count() == p.Hub.Children(null).Count);
        });
        test("sync: a lost answer, repeated requests and changes meanwhile do no harm", () =>
        {
            var (p, f) = Start(); Study(p.Mobile, f); p.Sync(lose: true); p.Sync(lose: true); Check(p.F(p.Hub, f).CompletedSessions == 1); p.Pass(20); Study(p.Hub, f); var extra = p.Mobile.CreateFolder("Later"); p.Sync();
            Check(p.F(p.Mobile, f).CompletedSessions == 2 && Events(p.Hub, StatisticsEventKind.Submission) == 2 && p.Hub.State.Folders.Count(x => x.Id == extra) == 1);
            long at = p.Mobile.Changes; var reply = p.Hub.Exchange(p.Phone, p.Mobile.PrepareSync()); p.Mobile.Rename(f, "Meanwhile"); Check(!p.Mobile.Accept(reply, at) && p.F(p.Mobile, f).Name == "Meanwhile"); p.Sync(); Check(p.F(p.Hub, f).Name == "Meanwhile");
            var empty = new Pair(root); var g = empty.Mobile.CreateFolder("First"); empty.Sync(lose: true); empty.Mobile.Rename(g, "Second"); empty.Sync(); Check(empty.F(empty.Hub, g).Name == "Second" && empty.Hub.State.Folders.Count == 1);
        });
        test("sync: a draft survives and does not cause an exchange", () =>
        {
            var (p, f) = Start(); var id = p.Mobile.Start(f, false); long before = p.Mobile.Changes; p.Mobile.SaveDraft(id, "half"); Check(p.Mobile.Changes == before); p.Hub.CreateFolder("Other"); var reply = p.Hub.Exchange(p.Phone, p.Mobile.PrepareSync()); p.Mobile.SaveDraft(id, "half typed"); Check(p.Mobile.Accept(reply, before) && p.Mobile.Session(id).Draft == "half typed");
        });
        test("sync: a restored copy on the computer is noticed and nothing is mixed silently", () =>
        {
            var (p, f) = Start(); string copy = Path.Combine(p.Root, "old.education-backup"); p.HubData.Export(copy); p.Mobile.AddCards(f, Words("n", 2)); p.Sync(); p.HubData.Restore(copy, p.Time); p.Hub.Reload(); Check(p.Hub.Cards(f).Count == 3);
            Check(p.Sync().Status == SyncStatus.Unknown && p.Hub.Cards(f).Count == 3); Check(p.Sync(join: true).Status != SyncStatus.Unknown && p.Hub.Cards(f).Count == 5);
            p.HubData.Restore(copy, p.Time); p.Hub.Reload(); var take = p.Mobile.PrepareSync(true); take.State = null; Check(p.Mobile.Accept(p.Hub.Exchange(p.Phone, take), p.Mobile.Changes)); p.Equal(); Check(p.Mobile.Cards(f).Count == 3);
        });
        test("sync: a phone used before pairing brings its own words", () =>
        {
            var p = new Pair(root); var a = p.Hub.CreateFolder("Same"); p.Hub.AddCards(a, Words("a", 2)); var b = p.Mobile.CreateFolder("Same"); p.Mobile.AddCards(b, Words("b", 2)); Study(p.Mobile, b); p.Sync(); Check(p.Hub.WorkspaceFolders.Count == 2 && p.F(p.Hub, b).CompletedSessions == 1);
        });
        test("sync: a lost reply while one session goes on in two places", () =>
        {
            foreach (bool finish in new[] { false, true }) foreach (int losses in new[] { 1, 3 }) foreach (bool hubGoesOn in new[] { false, true })
            {
                var (p, f) = Start(6); var id = p.Hub.Start(f, true); Answer(p.Hub, id); p.Sync(); p.Pass(1); p.Hub.Next(id); Answer(p.Hub, id, false); if (finish) { Round(p.Hub, id); p.Hub.Finish(id); }
                p.Mobile.Next(id); Answer(p.Mobile, id);
                for (int i = 0; i < losses; i++) { p.Pass(1); p.Sync(lose: true); p.Mobile.Next(id); Answer(p.Mobile, id, i % 2 == 0); if (hubGoesOn && p.Hub.Active(f, true) is { } open) { p.Pass(1); var s = p.Hub.Session(open.Id); if (s.Phase == Phase.Feedback) p.Hub.Next(s.Id); else if (s.Phase == Phase.Question) Answer(p.Hub, s.Id); } }
                int answers = p.Hub.State.Attempts.Select(a => a.Id).Union(p.Mobile.State.Attempts.Select(a => a.Id)).Count(); string kind = $"finished {finish}, losses {losses}, hub goes on {hubGoesOn}"; p.Sync(); Check(p.Hub.State.Attempts.Count == answers, "answers were lost or doubled: " + kind); Check(p.Sync().Status == SyncStatus.Same, "not settled: " + kind);
            }
        });
        test("sync: random work with lost replies in between", () =>
        {
            for (int seed = 0; seed < 40; seed++)
            {
                var p = new Pair(root); var r = new Random(seed); var f = p.Hub.CreateFolder("Start"); p.Hub.AddCards(f, Words("s", 4)); p.Sync(); string step = "";
                try
                {
                    for (int turn = 0; turn < 25; turn++)
                    {
                        for (int act = r.Next(1, 4); act > 0; act--)
                        {
                            var e = r.Next(2) == 0 ? p.Hub : p.Mobile; p.Pass(r.Next(1, 40)); int kind = r.Next(9); step = $"{turn}/{act}/{kind}";
                            try
                            {
                                if (kind == 0) e.AddCards(f, Words("w" + seed + "-" + turn + act, 1)); else if (kind == 1) e.EditCard(e.Cards(f)[r.Next(e.Cards(f).Count)].Id, Words("e" + turn + act, 1)[0]); else if (kind == 2) Study(e, f, r.Next(2) == 0);
                                else { var id = e.Start(f, r.Next(3) > 0); for (int k = r.Next(1, 7); k > 0; k--) { var s = e.Session(id); if (s.Phase == Phase.Question) Answer(e, id, r.Next(3) > 0); else if (s.Phase == Phase.Feedback) e.Next(id); else if (s.Phase == Phase.Ready) e.AnotherRound(id); else { if (r.Next(2) == 0) e.Finish(id); else e.AnotherRound(id); break; } } }
                            }
                            catch (RuleException ex) when (ex.Message is "NotDue" or "EmptyFolder" or "InvalidState") { }
                        }
                        int answers = p.Hub.State.Attempts.Select(a => a.Id).Union(p.Mobile.State.Attempts.Select(a => a.Id)).Count(), done = Changes(p.Hub).Union(Changes(p.Mobile)).Count(); var results = Counted(p.Hub).Union(Counted(p.Mobile)).ToList(); step = "exchange " + turn;
                        bool lose = r.Next(3) > 0; p.Sync(lose); Check(p.Hub.State.Attempts.Count == answers, "answers were lost or doubled"); Check(Changes(p.Hub).Count == done, "journal entries were lost or doubled"); Check(results.All(Counted(p.Hub).Contains), "a counted answer is not counted any more"); Rules(p.Hub); if (!lose) Check(p.Sync().Status == SyncStatus.Same, "not settled");
                    }
                    p.Sync();
                }
                catch (Exception ex) { throw new Exception($"seed {seed}, step {step}: {ex.Message}", ex); }
            }
        });
        test("sync: a restored copy on the phone is noticed", () =>
        {
            var (p, f) = Start(); string copy = Path.Combine(p.Root, "phone.education-backup"); p.MobileData.Export(copy); p.Mobile.Rename(f, "Newer"); p.Sync(); Check(p.F(p.Hub, f).Name == "Newer"); p.MobileData.Restore(copy, p.Time, true); p.Mobile.Reload();
            Check(p.F(p.Mobile, f).Name == "Words" && p.Sync().Status == SyncStatus.Unknown && p.F(p.Hub, f).Name == "Newer", "the old name came back silently");
            // The same for a copy made on the computer.
            var (q, g) = Start(); string other = Path.Combine(q.Root, "hub.education-backup"); q.HubData.Export(other); q.Hub.Rename(g, "Newer"); q.Sync(); q.MobileData.Restore(other, q.Time, true); q.Mobile.Reload(); Check(q.Sync().Status == SyncStatus.Unknown && q.F(q.Hub, g).Name == "Newer", "a computer's copy on the phone was not noticed");
        });
        test("sync: one review reminds once on a device", () =>
        {
            var (p, f) = Start(); Study(p.Hub, f); p.Sync(); p.Pass(20); Study(p.Hub, f); p.Pass(-1); Study(p.Mobile, f); p.Pass(70); Check(p.Mobile.ClaimDue().Count == 1); foreach (var n in p.Mobile.State.Notices.ToList()) p.Mobile.NoticeResult(n.Id, true); p.Sync();
            Check(p.Mobile.ClaimDue().Count == 0, "the phone reminds twice"); Check(p.Hub.ClaimDue().Count == 1, "the computer has not reminded yet"); foreach (var n in p.Hub.State.Notices.ToList()) p.Hub.NoticeResult(n.Id, true); Study(p.Hub, f); p.Sync(); p.Pass(9 * 60); Check(p.Mobile.ClaimDue().Count == 1 && p.Hub.ClaimDue().Count == 1, "the next step has to remind again");
        });
        test("sync: random work on both devices always ends in one valid state", () =>
        {
            for (int seed = 0; seed < 60; seed++)
            {
                var p = new Pair(root); var r = new Random(seed); var f0 = p.Hub.CreateFolder("Start"); p.Hub.AddCards(f0, Words("s", 3)); p.Sync(); string step = "";
                try
                {
                    for (int turn = 0; turn < 12; turn++)
                    {
                        for (int act = 0; act < 5; act++)
                        {
                            var e = r.Next(2) == 0 ? p.Hub : p.Mobile; p.Pass(r.Next(1, 90)); var folders = e.WorkspaceFolders.Where(f => !f.Deleted).ToList(); var topics = e.Children(null).Where(n => n.Kind == LibraryKind.Topic).ToList(); int kind = r.Next(12); step = $"{turn}/{act}/{kind}";
                            if (folders.Count == 0 || kind == 0) { e.CreateFolder("F" + turn + act, topics.Count > 0 && r.Next(2) == 0 ? topics[0].Id : null); continue; }
                            var f = folders[r.Next(folders.Count)]; var cards = e.Cards(f.Id);
                            try
                            {
                                switch (kind)
                                {
                                    case 1: e.AddCards(f.Id, Words("w" + seed + turn + act, r.Next(1, 3))); break;
                                    case 2: if (cards.Count > 0) e.EditCard(cards[r.Next(cards.Count)].Id, Words("e" + turn + act, 1)[0]); break;
                                    case 3: if (cards.Count > 0) e.DeleteCards(f.Id, [cards[r.Next(cards.Count)].Id]); break;
                                    case 4: if (r.Next(4) == 0) e.DeleteFolder(f.Id); else e.CreateTopic("T" + turn + act, TopicSize.Small); break;
                                    case 5: if (topics.Count > 0) e.MoveNode(r.Next(2) == 0 ? f.Id : topics[^1].Id, topics[0].Id, 0); break;
                                    case 6: if (topics.Count > 0) e.DeleteTopic(topics[r.Next(topics.Count)].Id, r.Next(2) == 0); break;
                                    case 7: case 8: Study(e, f.Id, false, r.Next(3)); break;
                                    case 9: Study(e, f.Id, true, r.Next(3)); break;
                                    default: { var id = e.Start(f.Id, kind == 10); for (int k = r.Next(1, 5); k > 0; k--) { var s = e.Session(id); if (s.Phase == Phase.Question) Answer(e, id, r.Next(3) > 0); else if (s.Phase == Phase.Feedback) e.Next(id); else if (s.Phase == Phase.Ready) e.AnotherRound(id); } break; }
                                }
                            }
                            catch (RuleException ex) when (ex.Message is "NotDue" or "EmptyFolder" or "InvalidParent" or "InvalidState") { }
                        }
                        int answers = p.Hub.State.Attempts.Select(a => a.Id).Union(p.Mobile.State.Attempts.Select(a => a.Id)).Count(); step = "exchange " + turn; if (r.Next(4) == 0) p.Sync(lose: true); p.Sync();
                        Check(p.Hub.State.Attempts.Count == answers, "answers were lost or doubled"); Check(p.Sync().Status == SyncStatus.Same, "a second exchange still changes something");
                    }
                }
                catch (Exception ex) { throw new Exception($"seed {seed}, step {step}: {ex.Message}", ex); }
            }
        });
    }
}
