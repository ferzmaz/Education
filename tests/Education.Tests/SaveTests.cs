using Education.Core;
using Microsoft.Data.Sqlite;

// Saving writes only changed rows. The file must always hold exactly what the program shows, also after failures.
static class SaveTests
{
    public static void Run(string root, Action<string, Action> test)
    {
        static void Need(bool ok, string what) { if (!ok) throw new Exception(what); }
        static string Text(AppState s) => DataJson.Write(s);
        static void Same(Engine e, string dir, string when) => Need(Text(new Database(dir).Load()) == Text(e.State), "the file differs " + when);
        static Engine New(string dir, int seed) { long t = 1_800_000_000_000; return new(new Database(dir), () => t += 1000, new Random(seed)); }

        test("save: the file equals the program after every kind of change", () =>
        {
            string dir = Path.Combine(root, "save-random"); var random = new Random(41); var e = New(dir, 5); Same(e, dir, "at the start");
            for (int step = 0; step < 260; step++)
            {
                var folders = e.State.Folders.Where(f => !f.Deleted).ToList(); var f = folders.Count == 0 ? null : folders[random.Next(folders.Count)]; int kind = random.Next(folders.Count < 2 ? 1 : 14);
                try
                {
                    if (kind == 0) { var id = e.CreateFolder("F" + step, random.Next(2) == 0 ? null : e.State.Library.Where(n => n.Kind == LibraryKind.Topic && !n.Deleted).Select(n => (Guid?)n.Id).FirstOrDefault()); e.AddCards(id, [CardFormat.Parse($"a{step} — б{step}"), CardFormat.Parse($"c{step} / d{step} (note) — г{step}")]); }
                    else if (kind == 1) e.CreateTopic("T" + step, TopicSize.Small, null);
                    else if (kind == 2) e.Rename(f!.Id, "R" + step);
                    else if (kind == 3) e.EditCard(e.Cards(f!.Id)[0].Id, CardFormat.Parse($"e{step} — е{step}"));
                    else if (kind == 4) e.DeleteCards(f!.Id, [e.Cards(f.Id)[0].Id]);
                    else if (kind == 5) e.UpdateSettings(s => s.Language = s.Language == "en" ? "ru" : "en");
                    else if (kind == 6 && folders.Count > 3) e.DeleteFolder(f!.Id);
                    else if (kind == 7) e.ClaimDue();
                    else if (kind == 8) e.CreateWorkspace("W" + step, new() { Question = "uk", Answer = "sk" });
                    else
                    {
                        var id = e.Start(f!.Id, random.Next(2) == 0); for (int i = 0; i < 9; i++) { var s = e.Session(id); if (s.Phase == Phase.Question) { if (i == 3) e.SaveDraft(id, "draft" + step); e.Answer(id, s.QuestionToken, random.Next(4) == 0 ? "wrong" : e.CurrentRound(s)!.Cards.Single(c => c.CardId == s.CurrentCardId).Text.Variants[0].Answer); } else if (s.Phase == Phase.Feedback) e.Next(id); else if (s.Phase == Phase.Results) { if (random.Next(3) == 0) e.AnotherRound(id); else { e.Finish(id); break; } } else e.AnotherRound(id); }
                    }
                }
                catch (RuleException) { } catch (ArgumentOutOfRangeException) { }
                if (step % 5 == 0) Same(e, dir, "at step " + step + ", kind " + kind);
            }
            Same(e, dir, "at the end"); Need(e.State.Attempts.Count > 100 && e.State.Rounds.Count(r => r.State != Life.Active) > 10, "the run was too small");
        });
        test("save: a refused change leaves the program and the file as they were", () =>
        {
            string dir = Path.Combine(root, "save-refused"); var e = New(dir, 6); var f = e.CreateFolder("One"); e.AddCards(f, [CardFormat.Parse("a — б"), CardFormat.Parse("c — г")]); var id = e.Start(f, false); e.Answer(id, e.Session(id).QuestionToken, "wrong"); e.Next(id);
            foreach (var trigger in new[] { "attempts", "sessions", "rounds" })
            {
                string before = Text(e.State); using (var c = new SqliteConnection($"Data Source={Path.Combine(dir, "education.sqlite")};Pooling=False")) { c.Open(); using var q = c.CreateCommand(); q.CommandText = $"CREATE TRIGGER stop_it BEFORE {(trigger == "attempts" ? "INSERT" : "UPDATE")} ON {trigger} BEGIN SELECT RAISE(ABORT,'disk'); END"; q.ExecuteNonQuery(); }
                bool failed = false; try { e.Answer(id, e.Session(id).QuestionToken, "wrong again"); } catch (SqliteException) { failed = true; } Need(failed, "the failure was not reported"); Need(Text(e.State) == before, "the program kept a change that was not saved: " + trigger);
                using (var c = new SqliteConnection($"Data Source={Path.Combine(dir, "education.sqlite")};Pooling=False")) { c.Open(); using var q = c.CreateCommand(); q.CommandText = "DROP TRIGGER stop_it"; q.ExecuteNonQuery(); }
                Same(e, dir, "after a failure in " + trigger); e.Answer(id, e.Session(id).QuestionToken, "wrong"); Same(e, dir, "after the retry"); if (e.Session(id).Phase == Phase.Feedback) e.Next(id); Same(e, dir, "after going on");
            }
        });
        test("save: a restored copy is followed by correct changes", () =>
        {
            string dir = Path.Combine(root, "save-restored"); var db = new Database(dir); var e = new Engine(db); var f = e.CreateFolder("Old"); e.AddCards(f, [CardFormat.Parse("a — б")]); string copy = Path.Combine(root, "save-restored.education-backup"); db.Export(copy);
            e.Rename(f, "New"); e.AddCards(f, [CardFormat.Parse("c — г")]); db.Restore(copy, e.Now); e.Reload(); Same(e, dir, "after the restore"); Need(e.Folder(f).Name == "Old" && e.Cards(f).Count == 1, "not restored"); e.Rename(f, "New"); Same(e, dir, "after a change that repeats the lost one");
        });
        test("validation: broken links between records are still refused", () =>
        {
            string dir = Path.Combine(root, "save-broken"); var e = New(dir, 7); var f = e.CreateFolder("One"); var other = e.CreateFolder("Two"); e.AddCards(f, [CardFormat.Parse("a — б")]); e.AddCards(other, [CardFormat.Parse("z — я")]); var id = e.Start(f, false); e.Answer(id, e.Session(id).QuestionToken, "a"); e.Next(id); e.Finish(id); e.Start(f, true); Validator.Validate(DataJson.Clone(e.State));
            void Refused(string what, Action<AppState> spoil) { var s = DataJson.Clone(e.State); spoil(s); try { Validator.Validate(s); } catch (Exception ex) when (ex is RuleException or InvalidOperationException or ArgumentException) { return; } throw new Exception("accepted: " + what); }
            Refused("an answer without a round", s => s.Attempts[0].RoundId = Guid.NewGuid()); Refused("an answer to a card outside the round", s => s.Attempts[0].CardId = s.Cards.Single(c => c.FolderId == other).Id);
            Refused("a round with a card of another folder", s => s.Rounds[0].Cards[0].CardId = s.Cards.Single(c => c.FolderId == other).Id); Refused("a round without a session", s => s.Rounds[0].SessionId = Guid.NewGuid()); Refused("a session without a folder", s => s.Sessions[0].FolderId = Guid.NewGuid());
            Refused("a card without a folder", s => s.Cards[0].FolderId = Guid.NewGuid()); Refused("two active sessions", s => { var x = DataJson.Clone(s.Sessions.Single(x => x.State == Life.Active)); x.Id = Guid.NewGuid(); s.Sessions.Add(x); }); Refused("a due empty folder", s => { foreach (var c in s.Cards.Where(c => c.FolderId == f)) c.Deleted = true; });
            Refused("a journal entry without a folder", s => s.Statistics.Events[0].FolderId = Guid.NewGuid()); Refused("a journal entry of an unfinished session", s => s.Statistics.Events.Last(x => x.Kind == StatisticsEventKind.Submission).SessionId = s.Sessions.Single(x => x.State == Life.Active).Id);
            Refused("changed answer text", s => s.Cards[0].Text.Variants[0].Answer = "b"); Refused("changed text in a round", s => s.Rounds[0].Cards[0].Text.English = "b"); Refused("a note that is not there at all", s => s.Cards[0].Text.Variants[0].Notes = null!); Refused("changed note", s => s.Cards[0].Text.Variants[0].Notes = "x"); Refused("two records with one id", s => s.Cards.Add(s.Cards[0]));
        });
    }
}
