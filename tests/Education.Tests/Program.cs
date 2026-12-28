using Education.Core;
using System.IO.Compression;

// These commands may migrate or change a database, so they never accept an installation's data folder.
static string TestData(string path)=>DataLocation.Resolve(AppContext.BaseDirectory,path,true).DataDirectory;
if(args.Length==2&&args[0]=="--inspect-workspaces")
{
    var e=new Engine(new Database(TestData(args[1])));
    Console.WriteLine(DataJson.Write(new{e.State.SchemaVersion,e.State.Workspaces,e.State.WorkspaceNodes,Summary=e.Statistics.Summary(),Attempts=e.State.Attempts.Count,Events=e.State.Statistics.Events.Count}));return;
}

if(args.Length==2&&args[0]=="--inspect-statistics")
{
    var engine=new Engine(new Database(TestData(args[1])));Console.WriteLine(DataJson.Write(new{Summary=engine.Statistics.Summary(),engine.State.Statistics.RecoveredFull,engine.State.Statistics.RecoveredPartial,engine.State.Statistics.RecoveredSkipped,engine.State.Statistics.MigrationIssues,Events=engine.State.Statistics.Events.Count}));return;
}

if(args.Length==2&&args[0] is "--notification-fixture" or "--notification-timer-fixture")
{
    var database=new Database(TestData(args[1]));var engine=new Engine(database,()=>args[0]=="--notification-timer-fixture"?DateTimeOffset.UtcNow.AddMinutes(-15).AddSeconds(12).ToUnixTimeMilliseconds():DateTimeOffset.UtcNow.AddMinutes(-20).ToUnixTimeMilliseconds());
    var folder=engine.CreateFolder("Проверка уведомления");engine.AddCards(folder,[CardFormat.Parse("test — проверка")]);var session=engine.Start(folder,false);engine.Answer(session,engine.Session(session).QuestionToken,"test");engine.Finish(session);
    File.WriteAllText(Path.Combine(database.DataDirectory,"folder-id.txt"),folder.ToString());Console.WriteLine(folder);return;
}
if(args.Length==2&&args[0]=="--inspect-notices")
{
    using var c=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=Path.Combine(Path.GetFullPath(args[1]),"education.sqlite"),Mode=Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,Pooling=false}.ToString());c.Open();using var q=c.CreateCommand();q.CommandText="SELECT json FROM notices";using var reader=q.ExecuteReader();while(reader.Read())Console.WriteLine(reader.GetString(0));return;
}

int passed=0,failed=0;
string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../artifacts/tests",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")));
Directory.CreateDirectory(root);
void Check(bool condition,string why="Assertion failed"){if(!condition)throw new Exception(why);}
void Throws(Action action){try{action();}catch{ return;}throw new Exception("Expected failure");}
void Test(string name,Action action){if(args.Length==2&&args[0]=="--only"&&!name.Contains(args[1],StringComparison.OrdinalIgnoreCase))return;try{action();Console.WriteLine("PASS "+name);passed++;}catch(Exception ex){Console.WriteLine("FAIL "+name+"\n"+ex);failed++;}}
(Engine e,Database db,Clock clock,Guid folder) Setup(int count=1)
{
    var db=new Database(Path.Combine(root,Guid.NewGuid().ToString("N")));var clock=new Clock();var e=new Engine(db,()=>clock.Time,new Random(1234));var f=e.CreateFolder("Words");
    if(count>0)e.AddCards(f,Enumerable.Range(0,count).Select(i=>CardFormat.Parse($"word{i} — слово{i}")));
    return(e,db,clock,f);
}
void Answer(Engine e,Guid id,bool correct=true,bool forget=false)
{var s=e.Session(id);var r=e.CurrentRound(s)!;var c=r.Cards.Single(c=>c.CardId==s.CurrentCardId);e.Answer(id,s.QuestionToken,correct?c.Text.Variants[0].Answer:"WRONG",forget);}
void ClearRound(Engine e,Guid id)
{
    for(int guard=0;guard<1000;guard++)
    {var s=e.Session(id);if(s.Phase==Phase.Results)return;if(s.Phase==Phase.Ready)e.AnotherRound(id);else if(s.Phase==Phase.Question)Answer(e,id);else e.Next(id);}
    throw new Exception("Queue did not finish");
}
Test("strict alternatives and normalization",()=>
{
    var t=CardFormat.Parse("start / begin — начинать; приступать");Check(CardFormat.Matches(t," BEGIN "));Check(!CardFormat.Matches(t,"start / begin"));Check(!CardFormat.Matches(CardFormat.Parse("start — начинать"),"begin"));
    Check(CardFormat.Matches(CardFormat.Parse("instead of — вместо"),"instead  of"));Check(CardFormat.Matches(CardFormat.Parse("don't — не"),"don’t"));Check(!CardFormat.Matches(CardFormat.Parse("learn (study) — учить"),"study"));
});
Test("spacing case and contractions preserve actual words",()=>
{
    bool Match(string expected,string answer)=>CardFormat.Matches(CardFormat.ParseParts(expected,"перевод"),answer);
    foreach(var pair in new[]{("If I'm not mistaken","  IF   I am\t not\u00a0mistaken  "),("I am ready","I'm ready"),("you're right","you are right"),("we've arrived","we have arrived"),("she's ready","she is ready"),("she's arrived","she has arrived"),("I'd like to go","I would like to go"),("I'd already left","I had already left"),("I'll go","I will go"),("don't know","do not know"),("can't go","cannot go"),("won't go","will not go"),("couldn't've known","could not have known"),("advantage","  ADVANTAGE  "),("I'm here","I’m here")})
    {Check(Match(pair.Item1,pair.Item2),pair.ToString());Check(Match(pair.Item2,pair.Item1),"reverse "+pair);}
    foreach(var pair in new[]{("advantage","adv antage"),("advantage","advantages"),("I'm ready","I are ready"),("don't know","do know"),("John's book","John is book"),("she has arrived","she is arrived"),("well-known","well known"),("I'm here","Im here"),("instead of","instead off")})Check(!Match(pair.Item1,pair.Item2),pair.ToString());
});
Test("equivalent answer is recorded correctly without rewriting cards",()=>
{
    var(e,db,clock,f)=Setup();var card=e.Cards(f).Single();e.EditCard(card.Id,CardFormat.Parse("If I'm not mistaken — если я не ошибаюсь"));var text=DataJson.Write(e.Cards(f).Single().Text);var session=e.Start(f,false);const string typed=" IF  I am not mistaken ";e.Answer(session,e.Session(session).QuestionToken,typed);Check(e.State.Attempts.Single().Outcome==Outcome.Correct);Check(e.State.Attempts.Single().Answer==typed);Check(DataJson.Write(e.Cards(f).Single().Text)==text);e=new Engine(db,()=>clock.Time);Check(e.State.Attempts.Single().Outcome==Outcome.Correct);Check(DataJson.Write(e.Cards(f).Single().Text)==text);
});
Test("parser round trip and invalid input",()=>
{
    foreach(var line in new[]{"well-known — известный","start / begin — начинать; приступать","learn (study (verb)) — учить (что-либо)","\"a/b\" — дробь","a\\(b\\) — скобки","foo — \"часть — с тире\""})
    {var a=CardFormat.Parse(line);var b=CardFormat.Parse(CardFormat.Export(a));Check(DataJson.Write(a)==DataJson.Write(b),line);}
    foreach(var line in new[]{"bad","a / / b — слово","a — ","a — ; b","take (something) off — снимать","a (b — слово","a — b — c","a\\x — b","a — \"b"})Throws(()=>CardFormat.Parse(line));
});
Test("correct first try completes one round, not schedule",()=>
{var(e,_,__,f)=Setup(8);var s=e.Start(f,false);ClearRound(e,s);Check(e.State.Attempts.Count==8);Check(e.CanFinish(e.Session(s)));Check(e.Folder(f).DueAt==null);e.Finish(s);Check(e.Folder(f).DueAt==e.Now+900000);});
Test("one error then success",()=>
{var(e,_,__,f)=Setup();var s=e.Start(f,false);Answer(e,s,false);Check(e.CurrentRound(e.Session(s))!.Cards[0].Color==CardColor.Yellow);e.Next(s);Answer(e,s);Check(e.CurrentRound(e.Session(s))!.Cards[0].Color==CardColor.Green);Check(e.State.Attempts.Count(a=>a.Outcome==Outcome.Incorrect)==1);});
Test("red card requires two successes, reset on another error",()=>
{var(e,_,__,f)=Setup();var s=e.Start(f,false);foreach(bool ok in new[]{false,false,true,false,true}){Answer(e,s,ok);Check(e.CurrentRound(e.Session(s))!.Cards[0].Color!=CardColor.Green);e.Next(s);}Answer(e,s);Check(e.CurrentRound(e.Session(s))!.Cards[0].Color==CardColor.Green);});
Test("dont remember is an error",()=>
{var(e,_,__,f)=Setup();var s=e.Start(f,true);Answer(e,s,true,true);Check(e.State.Attempts.Single().Outcome==Outcome.DontRemember);Check(e.CurrentRound(e.Session(s))!.Cards[0].Errors==1);});
Test("idempotent answer and feedback survives reload",()=>
{var(e,db,c,f)=Setup(4);var s=e.Start(f,false);var token=e.Session(s).QuestionToken;Answer(e,s);var json=DataJson.Write(e.State);e.Answer(s,token,"WRONG");Check(e.State.Attempts.Count==1);e=new Engine(db,()=>c.Time);Check(DataJson.Write(e.State)==json);Check(e.Session(s).Phase==Phase.Feedback);});
Test("first circle cannot finish, draft and queue restore",()=>
{var(e,db,c,f)=Setup(4);var s=e.Start(f,false);e.SaveDraft(s,"wo");Throws(()=>e.Finish(s));var before=DataJson.Write(e.State);e=new Engine(db,()=>c.Time);Check(before==DataJson.Write(e.State));Check(e.Session(s).Draft=="wo");Check(e.Folder(f).DueAt==null);});
Test("finish partial additional round advances exactly once",()=>
{var(e,_,__,f)=Setup(3);var s=e.Start(f,false);ClearRound(e,s);e.AnotherRound(s);Answer(e,s,false);e.Finish(s);Check(e.State.Attempts.Count==4);Check(e.State.Rounds.Last().State==Life.Cancelled);long? due=e.Folder(f).DueAt;e.Finish(s);Check(e.Folder(f).CompletedSessions==1&&e.Folder(f).DueAt==due);});
Test("schedule intervals late finish and 30-day continuation",()=>
{var(e,_,clock,f)=Setup();for(int i=0;i<10;i++){if(e.Folder(f).DueAt is long due)clock.Time=due+1234567;var s=e.Start(f,false);ClearRound(e,s);clock.Time+=5000;e.Finish(s);Check(e.Folder(f).DueAt==clock.Time+(long)Engine.Intervals[Math.Min(i,6)].TotalMilliseconds);}});
Test("free and scheduled coexist without schedule leakage",()=>
{var(e,_,clock,f)=Setup(2);var first=e.Start(f,false);ClearRound(e,first);e.Finish(first);var free=e.Start(f,true);var due=e.Folder(f).DueAt;Throws(()=>e.Start(f,false));clock.Time=due!.Value;var scheduled=e.Start(f,false);Check(free!=scheduled);Answer(e,free,false);ClearRound(e,scheduled);e.Finish(scheduled);var next=e.Folder(f).DueAt;ClearRound(e,free);e.Finish(free);Check(e.Folder(f).DueAt==next&&e.Folder(f).CompletedSessions==2);});
Test("free on new folder never initializes schedule",()=>
{var(e,_,__,f)=Setup();var s=e.Start(f,true);ClearRound(e,s);e.Finish(s);Check(e.Folder(f).DueAt==null&&e.Folder(f).CompletedSessions==0);});
Test("folders and copied cards are independent",()=>
{var(e,_,__,f)=Setup();var other=e.CreateFolder("Other");e.AddCards(other,e.Cards(f).Select(c=>c.Text));var s=e.Start(f,false);ClearRound(e,s);e.Finish(s);Check(e.Folder(other).DueAt==null);var c=e.Cards(other).Single();e.EditCard(c.Id,CardFormat.Parse("changed — изменено"));Check(e.Cards(f).Single().Text.Variants[0].Answer=="word0");Check(e.State.Attempts.All(a=>a.CardId!=c.Id));});
Test("addition resets long schedule and cancels both modes",()=>
{var(e,_,clock,f)=Setup();for(int i=0;i<7;i++){clock.Time=e.Folder(f).DueAt??clock.Time;var id=e.Start(f,false);ClearRound(e,id);e.Finish(id);}clock.Time=e.Folder(f).DueAt!.Value;var scheduled=e.Start(f,false);ClearRound(e,scheduled);var free=e.Start(f,true);int attempts=e.State.Attempts.Count;e.AddCards(f,[CardFormat.Parse("new — новый")]);Check(e.Folder(f).DueAt==null&&e.Folder(f).CompletedSessions==0);Check(e.Session(scheduled).State==Life.Cancelled&&e.Session(free).State==Life.Cancelled);Check(e.State.Attempts.Count==attempts);var s=e.Start(f,false);Throws(()=>e.Finish(s));ClearRound(e,s);e.Finish(s);Check(e.Folder(f).DueAt==clock.Time+900000);});
Test("edit preserves completed-round eligibility and historical text",()=>
{var(e,_,__,f)=Setup(2);var s=e.Start(f,false);ClearRound(e,s);e.AnotherRound(s);Answer(e,s,false);var card=e.Cards(f)[0];e.EditCard(card.Id,CardFormat.Parse("edited — исправлено"));Check(e.Session(s).Phase==Phase.Ready&&e.CanFinish(e.Session(s)));Check(e.State.Rounds[0].Cards.Any(c=>c.Text.Variants[0].Answer=="word0"));e.Finish(s);Check(e.Folder(f).DueAt!=null);});
Test("edit first circle cancels both unfinished rounds",()=>
{var(e,_,__,f)=Setup(2);var scheduled=e.Start(f,false);var free=e.Start(f,true);Answer(e,scheduled,false);e.EditCard(e.Cards(f)[0].Id,CardFormat.Parse("edited — правка"));Check(e.Session(free).Phase==Phase.Ready&&e.Session(scheduled).Phase==Phase.Ready);Check(!e.CanFinish(e.Session(scheduled)));Check(e.State.Attempts.Count==1);});
Test("partial deletion preserves eligibility; empty folder cancels timer",()=>
{var(e,_,__,f)=Setup(2);var s=e.Start(f,false);ClearRound(e,s);e.DeleteCards(f,[e.Cards(f)[0].Id]);Check(e.CanFinish(e.Session(s)));e.Finish(s);Check(e.Folder(f).DueAt!=null);e.DeleteCards(f,e.Cards(f).Select(c=>c.Id));Check(e.Folder(f).DueAt==null);Throws(()=>e.Start(f,false));Check(e.State.Attempts.Count==2);});
Test("duplicates only no-op does not reset timer",()=>
{var(e,_,__,f)=Setup();var s=e.Start(f,false);ClearRound(e,s);e.Finish(s);var due=e.Folder(f).DueAt;Check(e.AddCards(f,[e.Cards(f)[0].Text])==0);Check(e.Folder(f).DueAt==due);});
Test("repeat insertion respects gap and small queues",()=>
{foreach(int count in new[]{1,2,3,4,12}){var(e,_,__,f)=Setup(count);var id=e.Start(f,false);var card=e.Session(id).CurrentCardId!.Value;Answer(e,id,false);var q=e.CurrentRound(e.Session(id))!.Queue;int position=q.IndexOf(card);Check(position==(count<4?count-1:position));if(count>=4)Check(position>=3&&position<=7);ClearRound(e,id);}});
Test("many errors never duplicate or deadlock queue",()=>
{var(e,_,__,f)=Setup(5);var s=e.Start(f,false);for(int i=0;i<100;i++){Answer(e,s,false);e.Next(s);Validator.Validate(e.State);}ClearRound(e,s);Check(e.CurrentRound(e.Session(s))!.State==Life.Completed);});
Test("paused reminders age normally and do not duplicate",()=>
{var(e,db,clock,f)=Setup();var s=e.Start(f,false);ClearRound(e,s);e.Finish(s);long due=e.Folder(f).DueAt!.Value;e.Pause(f,true);clock.Time=due+1;Check(e.ClaimDue().Count==0);e.Pause(f,false);var notice=e.ClaimDue().Single();Check(e.ClaimDue().Count==0);e=new Engine(db,()=>clock.Time);Check(e.ClaimDue().Count==0);e.Pause(f,true);e.Pause(f,false);Check(e.ClaimDue().Count==0);Check(e.Folder(f).DueAt==due);});
Test("backup restore unfinished state and suppress overdue replay",()=>
{var(e,db,clock,f)=Setup(3);var s=e.Start(f,false);Answer(e,s,false);string path=Path.Combine(root,"restore.education-backup");db.Export(path);var state=DataJson.Write(e.State);e.Next(s);Answer(e,s);db.Restore(path,clock.Time);e.Reload();Check(DataJson.Write(e.State)==state);ClearRound(e,s);e.Finish(s);db.Export(path);clock.Time=e.Folder(f).DueAt!.Value+1;e.ClaimDue();db.Restore(path,clock.Time);e.Reload();Check(e.ClaimDue().Count==0);});
Test("invalid backup cannot change current state",()=>
{var(e,db,clock,f)=Setup();string file=Path.Combine(root,"bad.education-backup");using(var zip=ZipFile.Open(file,ZipArchiveMode.Create)){using var w=new StreamWriter(zip.CreateEntry("../escape").Open());w.Write("bad");}var state=DataJson.Write(e.State);Throws(()=>db.Restore(file,clock.Time));e.Reload();Check(DataJson.Write(e.State)==state);});
Test("10 automatic backups, manual backup retained",()=>
{var(e,db,_,f)=Setup();string manual=Path.Combine(db.DataDirectory,"backups","manual","keep.education-backup");db.Export(manual);for(int i=0;i<12;i++)e.Rename(f,"Words "+i);Check(Directory.GetFiles(Path.Combine(db.DataDirectory,"backups","auto")).Length==10);Check(File.Exists(manual));});
Test("failed validation rolls back in-memory and database state",()=>
{var(e,db,_,f)=Setup();string before=DataJson.Write(e.State);Throws(()=>e.EditCard(e.Cards(f)[0].Id,new CardText()));Check(DataJson.Write(e.State)==before);Check(DataJson.Write(db.Load())==before);});
Test("theme language settings survive restart",()=>
{var(e,db,_,f)=Setup(0);e.UpdateSettings(s=>{s.Language="en";s.Theme="light";s.AutoStart=true;});e=new Engine(db);Check(e.State.Settings.Language=="en"&&e.State.Settings.Theme=="light"&&e.State.Settings.AutoStart);});
Test("reminder delivery waits for permission and retries confirmed failures after restart",()=>
{
    var(e,db,clock,f)=Setup();var s=e.Start(f,false);ClearRound(e,s);Check(e.Folder(f).DueAt==null);e.Finish(s);clock.Time=e.Folder(f).DueAt!.Value;
    var sink=new FakeReminderSink{Available=false};var delivery=new ReminderDelivery(e,sink);delivery.Poll();Check(e.State.Notices.Count==0&&sink.Calls==0);
    sink.Available=true;sink.Result=new(false,"temporary platform error");delivery.Poll();var notice=e.State.Notices.Single();Check(notice.State=="Failed"&&notice.Attempts==1&&notice.LastError.Length>0);delivery.Poll();Check(sink.Calls==1);
    clock.Time=notice.RetryAt;e=new Engine(db,()=>clock.Time);sink.Result=new(true,PlatformId:123);delivery=new ReminderDelivery(e,sink);delivery.Poll();Check(sink.Calls==2&&e.State.Notices.Single().State=="Submitted"&&e.State.Notices.Single().PlatformId==123);delivery.Poll();Check(sink.Calls==2);
});
Test("failed reminder cannot leak after reset pause or new schedule",()=>
{
    var(e,_,clock,f)=Setup();var s=e.Start(f,false);ClearRound(e,s);e.Finish(s);clock.Time=e.Folder(f).DueAt!.Value;var sink=new FakeReminderSink{Result=new(false,"blocked")};var delivery=new ReminderDelivery(e,sink);delivery.Poll();var retry=e.State.Notices.Single().RetryAt;e.Pause(f,true);clock.Time=retry;delivery.Poll();Check(sink.Calls==1);e.Pause(f,false);delivery.Poll();Check(sink.Calls==2);
    e.AddCards(f,[CardFormat.Parse("new — новое")]);clock.Time+=3600000;delivery.Poll();Check(sink.Calls==2&&e.Folder(f).DueAt==null);
});
Test("uncertain claim after crash stays suppressed",()=>
{
    var(e,db,clock,f)=Setup();var s=e.Start(f,false);ClearRound(e,s);e.Finish(s);clock.Time=e.Folder(f).DueAt!.Value;e.ClaimDue();e=new Engine(db,()=>clock.Time);var sink=new FakeReminderSink();new ReminderDelivery(e,sink).Poll();Check(sink.Calls==0&&e.State.Notices.Single().State=="Claimed");
});
Guid Pass(Engine e,Guid folder,bool error=false,bool free=true)
{var id=e.Start(folder,free);if(error)Answer(e,id,false);ClearRound(e,id);e.Finish(id);return id;}
Test("statistics counts sessions not rounds and uses first answers",()=>
{
    var(e,_,__,f)=Setup(2);var id=e.Start(f,true);Answer(e,id,false);ClearRound(e,id);e.AnotherRound(id);ClearRound(e,id);Check(e.Statistics.Summary().LearnedCards==0);e.Finish(id);Check(e.Statistics.LastRate(f).Rate==50);Check(e.Statistics.Folder(f).Streak==0);var n=e.State.Statistics.Events.Count;e.Finish(id);Check(e.State.Statistics.Events.Count==n);Pass(e,f);Check(e.Statistics.Summary().LearnedCards==1);Pass(e,f);Check(e.Statistics.Folder(f).Status==Mastery.Learned&&e.Statistics.Summary().LearnedCards==2);
});
Test("statistics failure resets then two successes; refresh needs one",()=>
{
    var(e,_,__,f)=Setup();Pass(e,f);Pass(e,f,true);Pass(e,f);Check(e.Statistics.Folder(f).Streak==1);Pass(e,f);var date=e.Statistics.Card(e.Cards(f)[0].Id).FirstAt;Pass(e,f,true);Check(e.Statistics.Summary().RefreshCards==1&&e.Statistics.Summary().LearnedFolders==0);Pass(e,f,true);Check(e.Statistics.Folder(f).Status==Mastery.Refresh);Pass(e,f);Check(e.Statistics.Folder(f).Status==Mastery.Learned&&e.Statistics.Card(e.Cards(f)[0].Id).FirstAt==date);
});
Test("statistics mixes modes without changing free schedule",()=>
{
    var(e,_,clock,f)=Setup();Pass(e,f,false,false);var due=e.Folder(f).DueAt;Pass(e,f);Check(e.Folder(f).DueAt==due&&e.Statistics.Folder(f).Status==Mastery.Learned);clock.Time=due!.Value;Pass(e,f,false,false);Check(e.State.Statistics.Events.Count(x=>x.Kind==StatisticsEventKind.Submission)==3);
});
Test("statistics finishing during extra round uses first full round",()=>
{
    var(e,_,__,f)=Setup(2);Pass(e,f);var id=e.Start(f,true);ClearRound(e,id);e.AnotherRound(id);Answer(e,id,false);e.Finish(id);Check(e.Statistics.Summary().LearnedCards==2&&e.Statistics.LastRate(f).Rate==100);
});
Test("statistics card edit resets only its cycle; stale folder is ungraded",()=>
{
    var(e,_,__,f)=Setup(2);Pass(e,f);Pass(e,f);var c=e.Cards(f)[0];var first=e.Statistics.Card(c.Id).FirstAt;e.EditCard(c.Id,CardFormat.Parse("updated — новое"));Check(e.Statistics.Folder(f).Status==Mastery.Learned&&e.Statistics.Card(c.Id).Streak==0);Pass(e,f);Check(e.Statistics.Card(c.Id).Status==Mastery.Learning);Pass(e,f);Check(e.Statistics.Card(c.Id).FirstAt==first);
    var id=e.Start(f,true);ClearRound(e,id);e.EditCard(c.Id,CardFormat.Parse("newer — новее"));e.Finish(id);Check(e.Statistics.LastRate(f).Rate==null&&e.Statistics.Card(c.Id).Streak==0&&e.Statistics.Folder(f).Status==Mastery.Learned);
});
Test("statistics stale finish cannot reset a newer graded version",()=>
{
    var(e,_,clock,f)=Setup();var id=e.Start(f,true);ClearRound(e,id);var card=e.Cards(f)[0];e.EditCard(card.Id,CardFormat.Parse("updated — новое"));
    var current=e.Start(f,false);ClearRound(e,current);e.Finish(current);Check(e.Statistics.Card(card.Id).Streak==1);
    e.Finish(id);Check(e.Statistics.Card(card.Id).Version==card.Version&&e.Statistics.Card(card.Id).Streak==1);
});
Test("statistics additions accumulate including copies, duplicates excluded",()=>
{
    var(e,_,__,f)=Setup();Pass(e,f);Pass(e,f);e.AddCards(f,[CardFormat.Parse("a — а"),CardFormat.Parse("b — б")]);Check(e.Statistics.Folder(f).Status==Mastery.Learned&&e.Folder(f).DueAt==null);e.AddCards(f,[CardFormat.Parse("a — а")]);Check(e.Statistics.Folder(f).Additions==2);e.AddCards(f,[CardFormat.Parse("c — в"),CardFormat.Parse("d — г")]);Check(e.Statistics.Folder(f).Status==Mastery.Learning&&e.Statistics.Folder(f).Streak==0&&e.Statistics.Folder(f).Additions==4);Pass(e,f);Check(e.Statistics.Folder(f).Streak==1&&e.Statistics.Folder(f).Additions==0);Pass(e,f);var g=e.CreateFolder("copy");e.AddCards(g,e.Cards(f).Select(c=>c.Text),true);Check(e.Statistics.Summary(g).LearnedCards==0);
});
Test("statistics deletion preserves historical achievements",()=>
{
    var(e,_,clock,f)=Setup(2);Pass(e,f);Pass(e,f);var day=DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(clock.Time).LocalDateTime);e.DeleteCards(f,[e.Cards(f)[0].Id]);Check(e.Statistics.Summary().LearnedCards==1&&e.Statistics.Folder(f).Status==Mastery.Learned);Check(e.Statistics.Days(day,day,day).Single().Cards==2);e.DeleteCards(f,e.Cards(f).Select(c=>c.Id));Check(e.Statistics.Summary().TotalFolders==0&&e.Statistics.Folder(f).Status==Mastery.Learning);e.DeleteFolder(f);Check(e.Statistics.Days(day,day,day,f).Single().Folders==1);
});
Test("statistics periods, future dates and stored local day",()=>
{
    var(e,_,clock,f)=Setup();Pass(e,f);Pass(e,f);var p=e.Statistics.Folder(f);var day=DateOnly.Parse(p.FirstDay!);Check(e.Statistics.Days(day,day.AddDays(1),day)[1].Cards==null);Check(StatisticsReader.Period(new(2026,10,4),false).Start==new DateOnly(2026,9,28));Check(StatisticsReader.Period(new(2028,2,20),true).End==new DateOnly(2028,2,29));var original=e.State.Statistics.Events.Last(x=>x.Kind==StatisticsEventKind.Submission);original.LocalDay="2026-10-31";StatisticsLedger.Rebuild(e.State.Statistics);Check(e.Statistics.Folder(f).FirstDay=="2026-10-31");
});
Test("statistics rebuild restart restore rollback and identical timestamps",()=>
{
    var(e,db,clock,f)=Setup();Pass(e,f);Pass(e,f);string before=DataJson.Write(e.State.Statistics);e.Reload();Check(DataJson.Write(e.State.Statistics)==before);var path=Path.Combine(root,"statistics.education-backup");db.Export(path);Pass(e,f,true);Check(e.Statistics.Summary().RefreshCards==1);db.Restore(path,clock.Time);e.Reload();Check(DataJson.Write(e.State.Statistics)==before);Throws(()=>e.EditCard(e.Cards(f)[0].Id,new CardText()));Check(DataJson.Write(e.State.Statistics)==before);Check(e.State.Statistics.Events.Select(x=>x.Sequence).Distinct().Count()==e.State.Statistics.Events.Count);
});
Test("statistics legacy migration backup and restore v1",()=>
{
    var(e,db,clock,f)=Setup();Pass(e,f);Pass(e,f);using(var c=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+db.FilePath+";Pooling=False")){c.Open();using var q=c.CreateCommand();q.CommandText="DROP TABLE workspace_nodes; DROP TABLE workspaces; DROP TABLE library_nodes; DROP TABLE statistics_events; DROP TABLE statistics_meta; PRAGMA user_version=1";q.ExecuteNonQuery();}
    var old=Path.Combine(root,"legacy.education-backup");db.Export(old);var migrated=new Database(db.DataDirectory);var engine=new Engine(migrated,()=>clock.Time);Check(engine.Statistics.Summary().LearnedCards==1&&engine.State.Statistics.RecoveredFull==2);Check(Directory.GetFiles(Path.Combine(db.DataDirectory,"backups","migration"),"statistics-v1-*").Length==1);var events=engine.State.Statistics.Events.Count;engine=new Engine(new Database(db.DataDirectory),()=>clock.Time);Check(engine.State.Statistics.Events.Count==events);migrated.Restore(old,clock.Time);engine.Reload();Check(engine.Statistics.Summary().LearnedCards==1);
});
Test("statistics legacy ambiguous version does not transfer achievements",()=>
{
    var(e,_,clock,f)=Setup();Pass(e,f);Pass(e,f);e.EditCard(e.Cards(f)[0].Id,CardFormat.Parse("edited — правка"));var copy=DataJson.Clone(e.State);StatisticsLedger.RecoverLegacy(copy,clock.Time);Check(new StatisticsReader(copy).Summary().LearnedCards==0);Check(copy.Statistics.RecoveredPartial+copy.Statistics.RecoveredSkipped>0&&copy.Statistics.MigrationIssues.Count>0);
});
Test("statistics large registry queries",()=>
{
    var state=new AppState();var folder=new Folder{Name="Large"};state.Folders.Add(folder);state.Cards=Enumerable.Range(0,10000).Select(i=>new Card{FolderId=folder.Id,Text=CardFormat.Parse($"word{i} — перевод{i}")}).ToList();var s=new StatisticsReader(state).Summary();Check(s.TotalCards==10000&&s.LearnedCards==0);Check(state.Cards.Where(c=>c.Text.English.Contains("9999")).Count()==1);
});
Test("statistics first attempt follows recording order after clock correction",()=>
{
    var(e,_,clock,f)=Setup();var id=e.Start(f,true);Answer(e,id,false,true);clock.Time-=60000;ClearRound(e,id);e.Finish(id);Check(e.Statistics.LastRate(f).Rate==0);
});
Test("statistics partial deletion before finish grades only remaining versions",()=>
{
    var(e,_,__,f)=Setup(2);var id=e.Start(f,true);ClearRound(e,id);var deleted=e.Cards(f)[0].Id;e.DeleteCards(f,[deleted]);e.Finish(id);Check(e.Statistics.LastRate(f).Rate==null&&e.Statistics.Card(deleted).Streak==0&&e.Statistics.Card(e.Cards(f)[0].Id).Streak==1);
});
Test("statistics percentage point change and historical dates survive reattainment",()=>
{
    var(e,_,clock,f)=Setup(2);Pass(e,f,true);Pass(e,f);Check(e.Statistics.LastRate(f).Delta==50);Pass(e,f);var first=e.Statistics.Folder(f).FirstAt;clock.Time+=86400000;e.AddCards(f,Enumerable.Range(0,4).Select(i=>CardFormat.Parse($"extra{i} — добавление{i}")));Pass(e,f);Check(e.Statistics.Folder(f).Status==Mastery.Learning);Pass(e,f);Check(e.Statistics.Folder(f).FirstAt==first);
});
Test("library duplicate titles are allowed alongside each other and across kinds",()=>
{
    var(e,_,__,f)=Setup();var other=e.CreateFolder("Words");var a=e.CreateTopic("Words",TopicSize.Large);var b=e.CreateTopic("Words",TopicSize.Small);var c=e.CreateFolder("Words",a);e.Rename(other,"Words");e.RenameTopic(b,"Words");Check(new[]{f,other,a,b,c}.Distinct().Count()==5);Check(e.Children(null).Count==4&&e.Node(c).ParentId==a);e.Reload();Check(e.Children(null).Count==4);
});
Test("library size is independent of depth and folders never accept children",()=>
{
    var(e,_,__,f)=Setup();var small=e.CreateTopic("Small",TopicSize.Small);var big=e.CreateTopic("Big",TopicSize.Large,small);var nested=e.CreateTopic("Small",TopicSize.Small,big);e.ResizeTopic(small,TopicSize.Large);Check(e.Node(big).ParentId==small&&e.Node(nested).ParentId==big);Throws(()=>e.CreateFolder("invalid",f));Throws(()=>e.CreateTopic("invalid",TopicSize.Small,f));
});
Test("library ordering and reparenting preserve both active sessions and statistics",()=>
{
    var(e,_,clock,f)=Setup(2);Pass(e,f);Pass(e,f);var planned=e.Start(f,false);var free=e.Start(f,true);Answer(e,free);var topic=e.CreateTopic("Topic",TopicSize.Small);
    string study=DataJson.Write(new{e.State.Folders,e.State.Cards,e.State.Sessions,e.State.Rounds,e.State.Attempts,e.State.Statistics});e.MoveNode(f,topic,0);Check(e.Node(f).ParentId==topic);e.RenameTopic(topic,"Renamed");e.ResizeTopic(topic,TopicSize.Large);e.ExpandTopics([topic]);e.MoveNode(f,null,0);
    Check(DataJson.Write(new{e.State.Folders,e.State.Cards,e.State.Sessions,e.State.Rounds,e.State.Attempts,e.State.Statistics})==study);e.Reload();Check(e.Active(f,false)!.Id==planned&&e.Active(f,true)!.Id==free&&e.Children(null)[0].Id==f);
});
Test("only a topic opened by hand is kept open, across reload and with marks of earlier versions",()=>
{
    var(e,db,_,f)=Setup();Pass(e,f);
    var a=e.CreateTopic("Same",TopicSize.Small);var b=e.CreateTopic("Same",TopicSize.Small);
    e.Node(a).Expanded=true;db.Save(e.State);e.Reload();
    string records=DataJson.Write(new{e.State.Folders,e.State.Cards,e.State.Sessions,e.State.Rounds,e.State.Attempts,e.State.Statistics});
    Check(!e.Node(a).KeptOpen&&!DataJson.Write(e.Node(a)).Contains("ExpansionIsManual"));
    // Earlier versions stored a topic closed with its arrow like this. It must not stay closed for good.
    e.Node(b).ExpansionIsManual=true;db.Save(e.State);e.Reload();Check(e.Node(b).ExpansionIsManual&&!e.Node(b).KeptOpen);
    e.ExpandTopics([a,b]);e.Reload();Check(e.Node(a).KeptOpen&&e.Node(b).KeptOpen&&!DataJson.Write(e.Node(a)).Contains("KeptOpen"));
    Guid original=e.CurrentWorkspaceId;
    e.SelectWorkspace(e.CreateWorkspace("Other",new()));e.ExpandTopics([a,b],false);
    e.SelectWorkspace(original);e.Reload();Check(e.Node(a).KeptOpen&&e.Node(b).KeptOpen);
    e.ExpandTopics([a],false);e.Reload();Check(!e.Node(a).KeptOpen&&!DataJson.Write(e.Node(a)).Contains("ExpansionIsManual")&&e.Node(b).KeptOpen);
    Check(records==DataJson.Write(new{e.State.Folders,e.State.Cards,e.State.Sessions,e.State.Rounds,e.State.Attempts,e.State.Statistics}));
});
Test("appearance choices survive reload and backup, old settings stay valid",()=>
{
    var(e,db,_,f)=Setup();Pass(e,f);string records=DataJson.Write(new{e.State.Folders,e.State.Cards,e.State.Sessions,e.State.Rounds,e.State.Attempts,e.State.Statistics});
    Check(e.State.Settings.Look==null&&!DataJson.Write(e.State.Settings).Contains("Look"));
    e.UpdateSettings(s=>s.Look=new Look{DarkBoard="green",Accent="yellow",Scale=110});e.Reload();Check(e.State.Settings.Look is {DarkBoard:"green",Accent:"yellow",Scale:110,Caps:true});
    string backup=Path.Combine(db.DataDirectory,"look.education-backup");db.Export(backup);e.UpdateSettings(s=>s.Look=null);db.Restore(backup,e.Now);e.Reload();Check(e.State.Settings.Look?.DarkBoard=="green");
    Check(records==DataJson.Write(new{e.State.Folders,e.State.Cards,e.State.Sessions,e.State.Rounds,e.State.Attempts,e.State.Statistics}));
});
Test("library root and sibling reorder use insertion positions after removal",()=>
{
    var(e,_,__,f)=Setup();var a=e.CreateTopic("A",TopicSize.Large);var b=e.CreateFolder("B");e.MoveNode(b,null,0);Check(e.Children(null).Select(n=>n.Id).SequenceEqual(new[]{b,f,a}));e.MoveNode(b,null,2);Check(e.Children(null).Select(n=>n.Id).SequenceEqual(new[]{f,a,b}));e.MoveNode(a,null,0);e.Reload();Check(e.Children(null).Select(n=>n.Position).SequenceEqual(new[]{0,1,2}));
});
Test("library invalid and cyclic moves are rejected without changing saved state",()=>
{
    var(e,db,__,f)=Setup();var a=e.CreateTopic("A",TopicSize.Small);var b=e.CreateTopic("B",TopicSize.Large,a);string before=DataJson.Write(e.State);Throws(()=>e.MoveNode(a,b,0));Throws(()=>e.MoveNode(a,a,0));Throws(()=>e.MoveNode(b,f,0));Throws(()=>e.MoveNode(b,null,999));Check(DataJson.Write(e.State)==before);Check(DataJson.Write(db.Load())==before);
});
Test("library deleting only topic promotes ordered contents with identical names",()=>
{
    var(e,_,__,f)=Setup();Pass(e,f);Pass(e,f);var t=e.CreateTopic("Words",TopicSize.Small);e.MoveNode(f,t,0);var inner=e.CreateTopic("Words",TopicSize.Large,t);var same=e.CreateFolder("Words",t);string stats=DataJson.Write(e.State.Statistics);e.DeleteTopic(t,false);Check(e.Children(null).Select(n=>n.Id).SequenceEqual(new[]{f,inner,same}));Check(Eq(e.Node(f).ParentId,null)&&e.Statistics.Card(e.Cards(f)[0].Id).Status==Mastery.Learned);Check(DataJson.Write(e.State.Statistics)==stats);e.Reload();Check(e.Children(null).Count==3);
    static bool Eq(Guid? x,Guid? y)=>x==y;
});
Test("library deleting subtree cancels its sessions only and retains achievements",()=>
{
    var(e,_,clock,f)=Setup();Pass(e,f);Pass(e,f);var other=e.CreateFolder("Words");e.AddCards(other,[CardFormat.Parse("other — другое")]);var a=e.CreateTopic("A",TopicSize.Large);var b=e.CreateTopic("B",TopicSize.Small,a);e.MoveNode(f,b,0);var active=e.Start(f,true);var first=e.Statistics.Card(e.Cards(f)[0].Id).FirstAt;e.DeleteTopic(a,true);Check(e.Folder(other).Name=="Words"&&e.State.Folders.Single(x=>x.Id==f).Deleted&&e.Session(active).State==Life.Cancelled);Check(e.State.Library.Where(n=>n.Id==a||n.Id==b||n.Id==f).All(n=>n.Deleted));Check(e.Statistics.Card(e.State.Cards.Single(c=>c.FolderId==f).Id).FirstAt==first&&e.Statistics.Summary().TotalCards==1);e.Reload();
});
Test("library new items append even after gaps left by deleted folders",()=>
{
    var(e,_,__,f)=Setup();var a=e.CreateFolder("A");var b=e.CreateFolder("B");e.DeleteFolder(a);var topic=e.CreateTopic("T",TopicSize.Small);var c=e.CreateFolder("C");Check(e.Children(null).Select(n=>n.Id).SequenceEqual(new[]{f,b,topic,c}));e.Reload();
});
Test("library deep nesting validates and reloads without a fixed level limit",()=>
{
    var(e,db,__,f)=Setup();Guid? parent=null;for(int i=0;i<150;i++){var n=new LibraryNode{Kind=LibraryKind.Topic,Name="Topic",Size=i%2==0?TopicSize.Small:TopicSize.Large,ParentId=parent,Position=parent==null?1:0};e.State.Library.Add(n);e.State.WorkspaceNodes.Add(new(){Id=n.Id,WorkspaceId=e.CurrentWorkspaceId});parent=n.Id;}e.MoveNode(f,parent,0);e.Reload();Check(e.Ancestors(f).Count==150);Validator.Validate(e.State);Throws(()=>e.MoveNode(e.Ancestors(f)[0].Id,parent,0));
});
Test("library backup v3 restores hierarchy order sizes expansion and original statistics",()=>
{
    var(e,db,clock,f)=Setup();Pass(e,f);Pass(e,f);var t=e.CreateTopic("Same",TopicSize.Large);e.MoveNode(f,t,0);e.ExpandTopics([t]);var file=Path.Combine(db.DataDirectory,"all.education-backup");db.Export(file);string library=DataJson.Write(e.State.Library),stats=DataJson.Write(e.State.Statistics);e.ResizeTopic(t,TopicSize.Small);e.DeleteTopic(t,true);db.Restore(file,clock.Time);e.Reload();Check(DataJson.Write(e.State.Library)==library&&DataJson.Write(e.State.Statistics)==stats);Check(e.Cards(f).Count==1);
});
Test("library v2 migration changes no learning record and runs once",()=>
{
    var(e,db,clock,f)=Setup(2);Pass(e,f);Pass(e,f);e.Start(f,true);string learning=DataJson.Write(new{e.State.Folders,e.State.Cards,e.State.Sessions,e.State.Rounds,e.State.Attempts,e.State.Statistics});
    using(var c=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+db.FilePath+";Pooling=False")){c.Open();using var q=c.CreateCommand();q.CommandText="DROP TABLE workspace_nodes; DROP TABLE workspaces; DROP TABLE library_nodes; PRAGMA user_version=2";q.ExecuteNonQuery();}
    string v2=Path.Combine(db.DataDirectory,"old-v2.education-backup");db.Export(v2);var migrated=new Engine(new Database(db.DataDirectory),()=>clock.Time);Check(migrated.State.SchemaVersion==4&&migrated.Children(null).Single().Id==f);Check(DataJson.Write(new{migrated.State.Folders,migrated.State.Cards,migrated.State.Sessions,migrated.State.Rounds,migrated.State.Attempts,migrated.State.Statistics})==learning);
    int copies=Directory.GetFiles(Path.Combine(db.DataDirectory,"backups","migration"),"hierarchy-v2-*").Length;Check(copies==1);_=new Database(db.DataDirectory);Check(Directory.GetFiles(Path.Combine(db.DataDirectory,"backups","migration"),"hierarchy-v2-*").Length==copies);db.Restore(v2,clock.Time);e.Reload();Check(e.State.SchemaVersion==4&&e.Children(null).Single().Id==f&&e.Active(f,true)!=null);
});
Test("library validator rejects orphaned parents cycles and duplicated positions",()=>
{
    var(e,_,__,f)=Setup();var a=e.CreateTopic("A",TopicSize.Small);var b=e.CreateTopic("B",TopicSize.Small);var bad=DataJson.Clone(e.State);bad.Library.Single(n=>n.Id==f).ParentId=Guid.NewGuid();Throws(()=>Validator.Validate(bad));bad=DataJson.Clone(e.State);bad.Library.Single(n=>n.Id==a).ParentId=b;bad.Library.Single(n=>n.Id==b).ParentId=a;Throws(()=>Validator.Validate(bad));bad=DataJson.Clone(e.State);bad.Library.Single(n=>n.Id==a).Position=0;Throws(()=>Validator.Validate(bad));bad=DataJson.Clone(e.State);bad.Library.RemoveAll(n=>n.Id==f);Throws(()=>Validator.Validate(bad));
});
CardText Input(Engine engine,string line)
{var text=CardFormat.Parse(line);text.Languages=DataJson.Clone(engine.CurrentWorkspace.InputLanguages);return text;}
Test("workspaces isolate navigation statistics mutations and duplicate names",()=>
{
    var(e,db,clock,englishFolder)=Setup();Pass(e,englishFolder);Pass(e,englishFolder);
    var englishStats=e.Statistics.Summary();var other=e.CreateWorkspace("Words",new(){Question="uk",Answer="sk"});e.SelectWorkspace(other);
    Check(e.Children(null).Count==0&&e.WorkspaceFolders.Count==0&&e.Statistics.Summary().TotalCards==0);Throws(()=>e.Folder(englishFolder));Throws(()=>e.Cards(englishFolder));Throws(()=>e.EditCard(e.State.Cards[0].Id,CardFormat.Parse("x — y")));
    var topic=e.CreateTopic("Words",TopicSize.Large);var f=e.CreateFolder("Words",topic);e.AddCards(f,[Input(e,"pracovať — працювати")]);Pass(e,f);Pass(e,f);
    Check(e.Statistics.Summary().LearnedCards==1&&e.Statistics.Summary().TotalCards==1);Check(!e.CanMoveNode(f,englishFolder));Check(e.Statistics.LastRate(englishFolder).Rate==null);
    var day=DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(clock.Time).LocalDateTime);Check(e.Statistics.Days(day,day,day).Single().Cards==1);
    e.SelectWorkspace(Workspace.LegacyId);Check(e.Statistics.Summary()==englishStats);Check(e.Children(null).Single().Id==englishFolder);Check(!e.CanMoveNode(englishFolder,topic));Throws(()=>e.CreateFolder("Foreign",topic));
    e=new Engine(db,()=>clock.Time);e.SelectWorkspace(other);Check(e.Children(null).Single().Id==topic&&e.Cards(f).Single().Text.AnswerLanguage=="sk");
});
Test("workspace input defaults never rewrite cards rounds history schedule or mastery",()=>
{
    var(e,db,clock,f)=Setup();var initial=e.Start(f,false);e.SaveDraft(initial,"wo");
    string Learning()=>DataJson.Write(new{e.State.Folders,e.State.Cards,e.State.Sessions,e.State.Rounds,e.State.Attempts,e.State.Statistics,e.State.Library});
    string before=Learning();e.UpdateInputLanguages(new(){Question="uk",Answer="sk"});Check(before==Learning());
    var text=Input(e,"byť — бути");Check(text.QuestionLanguage=="uk"&&text.AnswerLanguage=="sk");
    e.UpdateInputLanguages(new(){Question="ru",Answer="sk"});Check(text.QuestionLanguage=="uk"&&before==Learning());
    e.Reload();Check(e.CurrentWorkspace.InputLanguages.Question=="ru"&&e.CurrentWorkspace.InputLanguages.Answer=="sk");Check(e.Session(initial).Draft=="wo");
    Answer(e,initial);Check(e.State.Attempts.Single().Outcome==Outcome.Correct);e.Finish(initial);Check(e.Folder(f).DueAt==clock.Time+900000);
    var copy=e.CreateFolder("Copy");e.AddCards(copy,[text]);var card=e.Cards(copy).Single();Check(card.Text.QuestionLanguage=="uk");e.Reload();Check(e.Cards(copy).Single().Text.AnswerLanguage=="sk");
});
Test("all language directions and significant diacritics with English-only contractions",()=>
{
    foreach(string q in StudyLanguages.Codes)foreach(string a in StudyLanguages.Codes)
    {
        var text=CardFormat.Parse("work — слово");text.Languages=new(){Question=q,Answer=a};Check(CardFormat.Matches(text,"  WORK  "));
    }
    var sk=CardFormat.Parse("byť / pracovať — бути; працювати");sk.Languages=new(){Question="uk",Answer="sk"};
    Check(CardFormat.Matches(sk," BYŤ ")&&CardFormat.Matches(sk,"pracovat\u030c"));Check(!CardFormat.Matches(sk,"byt")&&!CardFormat.Matches(sk,"pracovat"));
    var decomposed=CardFormat.Parse("ďakujem — дякую");decomposed.Languages=new(){Question="uk",Answer="sk"};Check(CardFormat.Matches(decomposed,"d\u030cakujem"));
    var ua=CardFormat.Parse("їсти — есть");ua.Languages=new(){Question="ru",Answer="uk"};Check(!CardFormat.Matches(ua,"істи"));
    var contraction=CardFormat.Parse("I'm ready — готовий");contraction.Languages=new(){Question="uk",Answer="sk"};Check(!CardFormat.Matches(contraction,"I am ready"));contraction.Languages.Answer="en";Check(CardFormat.Matches(contraction,"I am ready"));
});
Test("mixed language cards use saved languages in answers across restart",()=>
{
    var(e,db,clock,f)=Setup(0);e.UpdateInputLanguages(new(){Question="uk",Answer="sk"});e.AddCards(f,[Input(e,"byť — бути")]);
    e.UpdateInputLanguages(new(){Question="ru",Answer="sk"});e.AddCards(f,[Input(e,"pracovať — работать")]);
    var s=e.Start(f,true);var rc=e.CurrentRound(e.Session(s))!.Cards.Single(c=>c.CardId==e.Session(s).CurrentCardId);e.UpdateInputLanguages(new(){Question="en",Answer="ru"});e.Reload();
    Check(e.CurrentRound(e.Session(s))!.Cards.All(c=>c.Text.AnswerLanguage=="sk"));e.Answer(s,e.Session(s).QuestionToken,rc.Text.Variants[0].Answer.Replace("ť","t"));Check(e.State.Attempts.Last().Outcome==Outcome.Incorrect);
    ClearRound(e,s);e.Finish(s);Check(e.Folder(f).DueAt==null&&e.Statistics.Summary().TotalCards==2);
});
Test("cross-workspace active queues drafts feedback survive switches independently",()=>
{
    var(e,db,clock,f)=Setup(3);var a=e.Start(f,false);e.SaveDraft(a,"draft one");var b=e.Start(f,true);Answer(e,b,false);string first=DataJson.Write(new{e.State.Sessions,e.State.Rounds,e.State.Attempts});
    var other=e.CreateWorkspace("Second",new(){Question="uk",Answer="sk"});e.SelectWorkspace(other);var g=e.CreateFolder("Words");e.AddCards(g,[Input(e,"byť — бути")]);var c=e.Start(g,false);e.SaveDraft(c,"druhý");Throws(()=>e.Session(a));e.Reload();e.SelectWorkspace(Workspace.LegacyId);
    Check(e.Session(a).Draft=="draft one"&&e.Session(b).Phase==Phase.Feedback);Check(DataJson.Write(new{Sessions=e.State.Sessions.Where(s=>s.FolderId==f),Rounds=e.State.Rounds.Where(r=>r.SessionId==a||r.SessionId==b),Attempts=e.State.Attempts.Where(x=>e.State.Rounds.Any(r=>r.Id==x.RoundId&&(r.SessionId==a||r.SessionId==b)))})==first);
    e.SelectWorkspace(other);Check(e.Session(c).Draft=="druhý");
});
Test("reminders from every workspace do not change selected workspace or duplicate",()=>
{
    var(e,_,clock,f)=Setup();Pass(e,f,false,false);var other=e.CreateWorkspace("Slovak",new(){Question="uk",Answer="sk"});e.SelectWorkspace(other);var g=e.CreateFolder("Words");e.AddCards(g,[Input(e,"byť — бути")]);Pass(e,g,false,false);clock.Time+=900001;
    var sink=new FakeReminderSink();new ReminderDelivery(e,sink).Poll();Check(sink.Calls==2&&e.CurrentWorkspaceId==other);new ReminderDelivery(e,sink).Poll();Check(sink.Calls==2);
    e.SelectWorkspace(Workspace.LegacyId);Check(e.ClaimDue().Count==0);e.Pause(f,true);
});
Test("workspace membership and input languages are validated transactionally",()=>
{
    var(e,_,__,f)=Setup();string state=DataJson.Write(e.State);Throws(()=>e.UpdateInputLanguages(new(){Question="unknown",Answer="sk"}));Check(DataJson.Write(e.State)==state);
    Throws(()=>e.CreateWorkspace(" ",new()));Check(DataJson.Write(e.State)==state);var other=e.CreateWorkspace("X",new());
    var bad=DataJson.Clone(e.State);bad.WorkspaceNodes.Clear();Throws(()=>Validator.Validate(bad));bad=DataJson.Clone(e.State);bad.WorkspaceNodes[0].WorkspaceId=Guid.NewGuid();Throws(()=>Validator.Validate(bad));
    var topic=e.CreateTopic("Topic",TopicSize.Small);e.MoveNode(f,topic,0);bad=DataJson.Clone(e.State);bad.WorkspaceNodes.Single(n=>n.Id==f).WorkspaceId=other;Throws(()=>Validator.Validate(bad));
    bad=DataJson.Clone(e.State);bad.Cards[0].Text.Languages=new(){Question="xx",Answer="en"};Throws(()=>Validator.Validate(bad));
});
Test("language-aware duplicates and independent copies preserve directions",()=>
{
    var(e,_,__,f)=Setup(0);var legacy=CardFormat.Parse("work — слово");var same=DataJson.Clone(legacy);same.Languages=new();Check(CardFormat.DuplicateKey(legacy)==CardFormat.DuplicateKey(same));
    var different=DataJson.Clone(same);different.Languages!.Answer="sk";Check(CardFormat.DuplicateKey(same)!=CardFormat.DuplicateKey(different));Check(e.AddCards(f,[legacy,same,different])==2);
    var other=e.CreateFolder("Other");e.AddCards(other,e.Cards(f).Select(c=>c.Text));Check(e.Cards(other).All(c=>e.Cards(f).All(x=>x.Id!=c.Id)));Check(e.Cards(other).Last().Text.AnswerLanguage=="sk");
});
Test("workspace v3 migration preserves every old JSON table and backup restores all spaces",()=>
{
    var(e,db,clock,f)=Setup();Pass(e,f);Pass(e,f);var topic=e.CreateTopic("Topic",TopicSize.Small);e.MoveNode(f,topic,0);var active=e.Start(f,true);e.SaveDraft(active,"saved");
    using(var c=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+db.FilePath+";Pooling=False")){c.Open();using var q=c.CreateCommand();q.CommandText="DROP TABLE workspace_nodes; DROP TABLE workspaces; PRAGMA user_version=3";q.ExecuteNonQuery();}
    string Rows(){using var c=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+db.FilePath+";Pooling=False");c.Open();var values=new List<string>();foreach(string name in new[]{"settings","folders","cards","sessions","rounds","attempts","notices","library_nodes","statistics_events","statistics_meta"}){using var q=c.CreateCommand();q.CommandText="SELECT json FROM "+name+" ORDER BY rowid";using var r=q.ExecuteReader();while(r.Read())values.Add(r.GetString(0));}return DataJson.Write(values);}
    string raw=Rows();e=new Engine(new Database(db.DataDirectory),()=>clock.Time);Check(raw==Rows());Check(e.State.SchemaVersion==4&&e.State.Workspaces.Count==1&&e.WorkspaceForNode(f)==Workspace.LegacyId&&e.Session(active).Draft=="saved");
    Check(Directory.GetFiles(Path.Combine(db.DataDirectory,"backups","migration"),"workspaces-v3-*").Length==1);e=new Engine(new Database(db.DataDirectory),()=>clock.Time);Check(raw==Rows());
    var v3=Directory.GetFiles(Path.Combine(db.DataDirectory,"backups","migration"),"workspaces-v3-*").Single();
    var w=e.CreateWorkspace("Slovak",new(){Question="uk",Answer="sk"});e.SelectWorkspace(w);var g=e.CreateFolder("Words");e.AddCards(g,[Input(e,"byť — бути")]);Pass(e,g);Pass(e,g);var backup=Path.Combine(db.DataDirectory,"spaces.education-backup");db.Export(backup);string saved=DataJson.Write(e.State);
    e.UpdateInputLanguages(new(){Question="ru",Answer="en"});e.DeleteFolder(g);db.Restore(backup,clock.Time);e.Reload();Check(DataJson.Write(e.State)==saved&&e.Statistics.Summary().LearnedCards==1);
    db.Restore(v3,clock.Time);e.Reload();Check(e.State.Workspaces.Count==1&&e.CurrentWorkspaceId==Workspace.LegacyId&&e.Session(active).Draft=="saved");
});
Test("workspace migration failure rolls back schema and leaves legacy records intact",()=>
{
    var(e,db,__,f)=Setup();string folders=DataJson.Write(e.State.Folders),cards=DataJson.Write(e.State.Cards);
    using(var c=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+db.FilePath+";Pooling=False")){c.Open();using var q=c.CreateCommand();q.CommandText="DROP TABLE workspace_nodes; DROP TABLE workspaces; CREATE TABLE workspace_nodes(conflict TEXT); PRAGMA user_version=3";q.ExecuteNonQuery();}
    Throws(()=>new Database(db.DataDirectory));
    using(var c=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+db.FilePath+";Pooling=False")){c.Open();using var q=c.CreateCommand();q.CommandText="PRAGMA user_version";Check(Convert.ToInt32(q.ExecuteScalar())==3);q.CommandText="SELECT count(*) FROM sqlite_master WHERE name='workspaces'";Check(Convert.ToInt32(q.ExecuteScalar())==0);q.CommandText="DROP TABLE workspace_nodes";q.ExecuteNonQuery();}
    e=new Engine(new Database(db.DataDirectory));Check(DataJson.Write(e.State.Folders)==folders&&DataJson.Write(e.State.Cards)==cards);
});
Test("slash alternatives differ from an explicitly saved literal slash answer",()=>
{
    var fullForms=CardFormat.Parse("on má / ona má — Він / вона має");fullForms.Languages=new(){Question="uk",Answer="sk"};
    Check(CardFormat.Matches(fullForms,"on má")&&CardFormat.Matches(fullForms,"ona má"));
    Check(!CardFormat.Matches(fullForms,"on")&&!CardFormat.Matches(fullForms,"on / ona má")&&!CardFormat.Matches(fullForms,"on má / ona má"));
    var alternatives=CardFormat.Parse("on / ona má — Він / вона має");alternatives.Languages=new(){Question="uk",Answer="sk"};
    Check(alternatives.Variants.Select(v=>v.Answer).SequenceEqual(new[]{"on","ona má"}));Check(CardFormat.Matches(alternatives,"on")&&CardFormat.Matches(alternatives," ONA   MÁ "));
    Check(!CardFormat.Matches(alternatives,"on / ona má")&&!CardFormat.Matches(alternatives,"ona ma"));
    var literal=CardFormat.ParseParts(CardFormat.Literal("on / ona má"),"Він / вона має");literal.Languages=new(){Question="uk",Answer="sk"};
    Check(literal.Variants.Count==1&&CardFormat.Matches(literal,"on / ona má"));Check(!CardFormat.Matches(literal,"on")&&!CardFormat.Matches(literal,"ona má"));
    var restored=CardFormat.Parse(CardFormat.Export(literal));Check(restored.Variants.Single().Answer=="on / ona má");
});
void Refused(string code,Action action){try{action();}catch(RuleException ex) when(ex.Message==code){return;}throw new Exception("Expected refusal "+code);}
void Linked(string link,string target,Action action)
{
    using(var make=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",$"/c mklink /J \"{link}\" \"{target}\""){RedirectStandardOutput=true})!)make.WaitForExit();
    Check(Directory.Exists(link));try{action();}finally{Directory.Delete(link);}
}
(string Home,string App,string Data,string[] Builds) Layout()
{
    string home=Path.Combine(root,Guid.NewGuid().ToString("N"));string app=Path.Combine(home,"app"),data=Path.Combine(home,"data");Directory.CreateDirectory(app);Directory.CreateDirectory(data);File.WriteAllText(Path.Combine(home,"PLAN.md"),"");
    return(home,app,data,[Path.Combine(home,"src","Education.Desktop","bin","Debug","win-x64"),Path.Combine(home,"artifacts","build","win-x64"),Path.Combine(app,"backup"),home]);
}
Test("data location: only the installed program finds the live database",()=>
{
    var(home,app,data,builds)=Layout();
    foreach(string program in new[]{app,app+Path.DirectorySeparatorChar})foreach(string? path in new[]{null,data})Check(DataLocation.Resolve(program,path)==new DataLocation(data,true));
    foreach(string build in builds)
    {
        Refused("DataDirectoryRequired",()=>DataLocation.Resolve(build,null));
        foreach(string path in new[]{data,data+Path.DirectorySeparatorChar,Path.Combine(home,"src","..","data"),data.ToUpperInvariant(),Path.Combine(data,"check")})Refused("LiveDataProtected",()=>DataLocation.Resolve(build,path));
        // Another name of the live folder, directly or through a parent folder, is still the live folder.
        string link=Path.Combine(root,"link-"+Guid.NewGuid().ToString("N"));
        Linked(link,data,()=>{foreach(string path in new[]{link,Path.Combine(link,"check")})Refused("LiveDataProtected",()=>DataLocation.Resolve(build,path));});
        Linked(link,home,()=>Refused("LiveDataProtected",()=>DataLocation.Resolve(build,Path.Combine(link,"data"))));
    }
    // An installed copy opens only its own data, never those of another installation.
    var other=Layout();Refused("LiveDataProtected",()=>DataLocation.Resolve(app,other.Data));
    // An interrupted update leaves the project without "app". The data stay protected.
    File.WriteAllText(Path.Combine(home,"Education.slnx"),"");Directory.Delete(app);string alias=Path.Combine(root,"link-"+Guid.NewGuid().ToString("N"));
    Linked(alias,data,()=>{foreach(string path in new[]{data,Path.Combine(data,"check"),alias})Refused("LiveDataProtected",()=>DataLocation.Resolve(builds[1],path,true));});
    // The live folder may be moved to another place behind a link. Its real name is protected as well.
    Directory.CreateDirectory(app);Directory.Delete(data);string moved=Path.Combine(root,"moved-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(moved);
    Linked(data,moved,()=>{foreach(string path in new[]{data,moved,Path.Combine(moved,"check")})Refused("LiveDataProtected",()=>DataLocation.Resolve(builds[1],path));Check(DataLocation.Resolve(app,null)==new DataLocation(moved,true));});
});
Test("data location: diagnostics and an empty --data never reach the live database",()=>
{
    var(home,app,data,builds)=Layout();string separate=Path.Combine(home,"artifacts","manual-check");
    foreach(string build in builds)
    {
        Refused("DataDirectoryRequired",()=>DataLocation.Resolve(build,null,true));Refused("LiveDataProtected",()=>DataLocation.Resolve(build,data,true));
        foreach(bool diagnostics in new[]{false,true})Check(DataLocation.Resolve(build,separate,diagnostics)==new DataLocation(separate,false));
    }
    foreach(string? path in new[]{null,"",data,separate})Refused("LiveDataProtected",()=>DataLocation.Resolve(app,path,true));
    Check(DataLocation.Resolve(app,separate)==new DataLocation(separate,false));
    foreach(string program in builds.Append(app))foreach(string missing in new[]{""," ","--smoke"})Refused("DataDirectoryRequired",()=>DataLocation.Resolve(program,missing));
});
Test("data location: one instance name per data directory regardless of spelling",()=>
{
    var(home,app,data,_)=Layout();string name=DataLocation.Resolve(app,null).InstanceName;
    Check(name==DataLocation.Resolve(app.ToUpperInvariant(),null).InstanceName&&name==DataLocation.Resolve(app,data.ToLowerInvariant()+Path.DirectorySeparatorChar).InstanceName);
    string link=Path.Combine(root,"link-"+Guid.NewGuid().ToString("N"));Linked(link,home,()=>Check(DataLocation.Resolve(Path.Combine(link,"app"),null)==new DataLocation(data,true)));
    Check(name!=DataLocation.Resolve(Layout().App,null).InstanceName&&name.StartsWith("Education-")&&name.Length==30);
});
SyncTests.Run(root,Test);SyncLinkTests.Run(root,Test);SaveTests.Run(root,Test);SyncCloudTests.Run(root,Test);UpdateTests.Run(root,Test);SafeFileTests.Run(root,Test);
Console.WriteLine($"\n{passed} passed, {failed} failed. Test artifacts: {root}");
Environment.ExitCode=failed==0?0:1;
sealed class Clock { public long Time=DateTimeOffset.Parse("2026-09-29T10:00:00Z").ToUnixTimeMilliseconds(); }
sealed class FakeReminderSink:IReminderSink {public bool Available{get;set;}=true;public int Calls;public DeliveryResult Result=new(true,PlatformId:1);public DeliveryResult Send(Folder folder,Notice notice){Calls++;return Result;}}
