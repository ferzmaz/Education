using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Education.Core;

// The computer and phones that meet only through a folder in an account, sometimes also directly.
static class SyncCloudTests
{
    private static void Check(bool ok, string why = "Assertion failed") { if (!ok) throw new Exception(why); }
    private sealed class Folder_ : ICloudStore
    {
        private readonly object gate = new(); private long clock; public readonly List<(CloudFile File, byte[] Data)> Files = []; public Func<string, string?>? Fault; public int Writes;
        private void Trouble(string what) { if (Fault?.Invoke(what) is { } kind) throw new CloudException(kind); }
        public Task<List<CloudFile>> List(CancellationToken stop) { Trouble("list"); lock (gate) return Task.FromResult(Files.Select(f => f.File).ToList()); }
        public Task<byte[]> Read(string id, CancellationToken stop) { Trouble("read"); lock (gate) return Task.FromResult(Files.FirstOrDefault(f => f.File.Id == id).Data ?? throw new CloudException("Gone")); }
        public readonly Guid Number = Guid.NewGuid(); public Task<Guid> Account(CancellationToken stop) { Trouble("account"); return Task.FromResult(Number); }
        public Task<string> Write(string name, byte[] data, CancellationToken stop, Func<bool>? still = null)
        {
            if (still?.Invoke() == false) throw new CloudException("Stopped");
            Trouble("write"); string id; lock (gate) { Writes++; id = Guid.NewGuid().ToString("N"); var old = Files.Where(f => f.File.Name == name).ToList(); Files.Add((new(id, name, id, (++clock).ToString("D12")), data)); if (Fault?.Invoke("leave old") == null) foreach (var f in old) Files.Remove(f); }
            Trouble("written"); return Task.FromResult(id);
        }
        public Task Delete(string id, CancellationToken stop) { lock (gate) Files.RemoveAll(f => f.File.Id == id); return Task.CompletedTask; }
    }
    // The account in use, with a first step that takes long. As a real one it ends when it is stopped.
    private sealed class Switch : ICloudStore
    {
        public ICloudStore Now = null!; public Task Gate = Task.CompletedTask;
        public async Task<List<CloudFile>> List(CancellationToken stop) { var files = await Now.List(stop); await Gate; stop.ThrowIfCancellationRequested(); return files; }
        public Task<byte[]> Read(string id, CancellationToken stop) { stop.ThrowIfCancellationRequested(); return Now.Read(id, stop); }
        public Func<string, Task>? Before; public Task<Guid> Account(CancellationToken stop) => Now.Account(stop);
        public async Task<string> Write(string name, byte[] data, CancellationToken stop, Func<bool>? still = null) { if (Before != null) await Before(name); stop.ThrowIfCancellationRequested(); return await Now.Write(name, data, stop, still); }
        public Task Delete(string id, CancellationToken stop) => Now.Delete(id, stop);
    }
    private sealed class World : IDisposable
    {
        public readonly string Root; public readonly Folder_ Cloud = new(); public readonly Engine Hub; public readonly Database HubData; public readonly SyncHostSettings HostSettings; public readonly SyncHost Direct; public CloudHost Host; public readonly List<Mobile> Phones = []; public readonly List<string> Log = []; public bool GiveWay;
        public World(string root, Folder_? cloud = null)
        {
            Root = Path.Combine(root, "cloud-" + Guid.NewGuid().ToString("N")); if (cloud != null) Cloud = cloud; HubData = new(Path.Combine(Root, "hub")); Hub = new(HubData); HostSettings = new() { Port = 0, Cloud = true };
            Direct = new(HostSettings, () => { }, (id, r) => Task.FromResult(Hub.Exchange(id, r)), () => Hub.SyncTag, Now); Host = NewHost();
        }
        private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // As after a restart of the computer's program.
        public ICloudStore? Store; public CloudHost NewHost() => Host = new(Store ?? Cloud, HostSettings, () => { }, (id, r) => Task.FromResult(Hub.Exchange(id, r)), id => Task.FromResult(Hub.Mail(id)), Hub.SyncOrder, () => Hub.SyncTag, Now, Way, () => Hub.Generation) { Log = ex => Log.Add(ex.ToString()) };
        private SyncNear? Way(Guid id) { if (!GiveWay || !Direct.Running) return null; var d = HostSettings.Devices.First(d => d.Id == id); if (d.CloudKey.Length == 0) d.CloudKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)); return new() { Key = d.CloudKey, Address = "127.0.0.1", Port = HostSettings.Port }; }
        public bool Turn(bool takeOver = false) { bool ok = Wait(Host.Turn(takeOver, true)); Check(Log.Count == 0, "computer: " + string.Join('\n', Log)); return ok; }
        public Mobile Phone(bool signIn = true) { var p = new Mobile(this, Path.Combine(Root, "phone" + Phones.Count)); Phones.Add(p); if (signIn) Wait(p.Agent.SignedIn("me@example.com")); return p; }
        // As the button on the page.
        public void Remove(Mobile p) { var id = p.Link.Device; HostSettings.Disconnect(id); Direct.Remove(id); Hub.ForgetSync(id); Host.Forget(id); }
        public void Dispose() => Direct.Dispose();
    }
    private sealed class Mobile
    {
        private readonly World world; private readonly string dir; public Database Data; public Engine E; public SyncLinkSettings Link = new(); public SyncAgent Agent; public bool Home = true; public Action? After; public ICloudStore? Store;
        public Mobile(World w, string folder) { world = w; dir = folder; Data = new(dir); E = new(Data); Agent = New(); }
        private SyncAgent New() => new(E, Link, () => { }, "Phone", f => { var r = f(); After?.Invoke(); return Task.FromResult(r); }, Store ?? world.Cloud, () => Home);
        // The program was closed by Android: only what was written down is left.
        public void Restart() { After = null; Link = DataJson.Clone(Link); Data = new(dir); E = new(Data); Agent = New(); }
        public bool Run(bool? choice = null) => Wait(Agent.Run(false, choice, default, true));
        public void Restore(string copy) { Data.Restore(copy, E.Now, true); E.Reload(); }
    }
    private static T Wait<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
    private static CardText[] Words(string p, int n) => Enumerable.Range(0, n).Select(i => CardFormat.Parse($"{p}{i} — слово {p}{i}")).ToArray();
    private static void Answer(Engine e, Guid id, bool right = true) { var s = e.Session(id); var c = e.CurrentRound(s)!.Cards.Single(c => c.CardId == s.CurrentCardId); e.Answer(id, s.QuestionToken, right ? c.Text.Variants[0].Answer : "wrong"); }
    private static void Study(Engine e, Guid folder, bool free = false) { var id = e.Start(folder, free); for (int i = 0; i < 500; i++) { var s = e.Session(id); if (s.Phase == Phase.Results) break; if (s.Phase == Phase.Ready) e.AnotherRound(id); else if (s.Phase == Phase.Question) Answer(e, id); else e.Next(id); } e.Finish(id); }
    private static bool Same(Engine a, Engine b) => Engine.Pack(a.State).AsSpan().SequenceEqual(Engine.Pack(b.State));
    private static void Settle(World w, Mobile p, string why = "")
    {
        for (int i = 0; i < 6; i++) { p.Run(); w.Turn(); p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); if (p.Agent.State == SyncState.Done && Same(w.Hub, p.E)) return; }
        throw new Exception($"not settled {why}: {p.Agent.State} {p.Agent.Error}, same {Same(w.Hub, p.E)}");
    }

    public static void Run(string root, Action<string, Action> test)
    {
        test("account: words, reviews and dates travel while the other device is off", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); Check(p.Run() && p.Agent.State == SyncState.Waiting && !p.Agent.ComputerHere, "state " + p.Agent.State); w.Turn(); Check(p.Run() && p.Agent.State == SyncState.Waiting && p.Agent.ComputerHere, "address " + p.Agent.State); w.Turn(); Check(w.HostSettings.Devices.Single() is { Cloud: true, Name: "Phone" });
            Check(p.Run() && p.Agent.State == SyncState.Done && p.Agent.ComputerHere && p.E.Cards(f).Count == 2, "first letter " + p.Agent.State + p.Agent.Error);
            // The computer adds words and is switched off; the phone reviews, is closed and opened again.
            w.Hub.Rename(f, "New name"); w.Turn(); p.Restart(); Check(p.Run() && p.E.Folder(f).Name == "New name"); Study(p.E, f); Check(p.Agent.Pending && p.Run() && p.Agent.State == SyncState.Waiting && !p.Agent.Pending); p.Restart(); Check(p.Run() && p.Agent.State == SyncState.Waiting);
            w.NewHost(); w.Turn(); Check(w.Hub.Folder(f).CompletedSessions == 1 && w.Hub.Folder(f).DueAt == p.E.Folder(f).DueAt, "the review did not arrive"); Check(p.Run() && p.Agent.State == SyncState.Done && Same(w.Hub, p.E));
            int writes = w.Cloud.Writes; for (int i = 0; i < 5; i++) { w.Turn(); p.Run(); } Check(w.Cloud.Writes == writes, "letters without news: " + (w.Cloud.Writes - writes));
        });
        test("account: a phone used before signing in brings its own words", () =>
        {
            using var w = new World(root); var a = w.Hub.CreateFolder("Computer"); w.Hub.AddCards(a, Words("a", 2)); var p = w.Phone(); var b = p.E.CreateFolder("Phone"); p.E.AddCards(b, Words("b", 2)); Study(p.E, b); Settle(w, p); Check(w.Hub.State.Folders.Count == 2 && w.Hub.Folder(b).CompletedSessions == 1 && p.E.Cards(a).Count == 2);
        });
        test("account: an old letter never undoes a later direct exchange", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 3)); var p = w.Phone(); p.Home = false; Settle(w, p); Check(p.Agent.Direct, "the way home was not handed over");
            // The request waits in the account, then everything goes directly, then the computer finds the old request.
            p.E.Rename(f, "First"); p.Run(); Check(p.Agent.State == SyncState.Waiting); p.Home = true; p.E.Rename(f, "Second"); p.E.DeleteCards(f, [p.E.Cards(f)[0].Id]); Check(p.Run() && !p.Agent.ByAccount && p.Agent.State == SyncState.Done, "direct " + p.Agent.State + p.Agent.Error); Check(w.Hub.Folder(f).Name == "Second");
            w.Turn(); Check(w.Hub.Folder(f).Name == "Second" && w.Hub.Cards(f).Count == 2, "the old letter won"); p.Home = false; p.Run(); Check(p.E.Folder(f).Name == "Second" && p.Agent.State == SyncState.Done, "phone " + p.Agent.State);
            // The same the other way: the computer's old letter after a direct exchange.
            w.Hub.Rename(f, "Third"); w.Turn(); p.Home = true; w.Hub.Rename(f, "Fourth"); Check(p.Run() && p.E.Folder(f).Name == "Fourth"); p.Home = false; p.Restart(); p.Run(); Check(p.E.Folder(f).Name == "Fourth", "the phone went back"); Settle(w, p); Check(w.Hub.Folder(f).Name == "Fourth");
        });
        test("account: many letters unread, then work on top of an earlier one", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); Settle(w, p); w.Hub.Rename(f, "1"); w.Turn(); p.Run(); Check(p.E.Folder(f).Name == "1"); for (int i = 2; i < 9; i++) { w.Hub.Rename(f, i.ToString()); w.Turn(); }
            // The phone works from state 1 although the computer has issued eight more.
            w.Cloud.Fault = what => what == "read" ? "Network" : null; Study(p.E, f); Check(!p.Run() && p.Agent.State == SyncState.Offline); w.Cloud.Fault = null; p.Run(); w.Turn(); Check(w.Hub.Folder(f).Name == "8" && w.Hub.Folder(f).CompletedSessions == 1); Settle(w, p); Check(p.E.Folder(f).Name == "8");
        });
        test("account: a computer brought back to an old copy asks, also when the phone has nothing new", () =>
        {
            foreach (bool restart in new[] { false, true }) foreach (bool changed in new[] { false, true })
            {
                using var w = new World(root); var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); Settle(w, p); string copy = Path.Combine(w.Root, "old.education-backup"); w.HubData.Export(copy); w.Hub.Rename(f, "Later"); Study(w.Hub, f); w.Turn(); p.Run(); Check(p.E.Folder(f).Name == "Later");
                w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); if (restart) w.NewHost(); if (changed) p.E.CreateFolder("Own"); w.Turn(); for (int i = 0; i < 3; i++) { p.Run(); w.Turn(); } p.Run();
                Check(p.Agent.State == SyncState.Choice, $"restart {restart}, changed {changed}: {p.Agent.State}"); Check(p.E.Folder(f).Name == "Later" && w.Hub.Folder(f).Name == "Words", "silently mixed"); p.Restart(); p.Run(); Check(p.Agent.State == SyncState.Choice, "the question was forgotten");
                p.Run(true); Settle(w, p); Check(w.Hub.Folder(f).Name == "Later" && w.Hub.Folder(f).CompletedSessions == 1 && w.Hub.State.Folders.Count == (changed ? 2 : 1), "joined");
            }
        });
        test("account: a phone brought back to an old copy asks", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); Settle(w, p); string copy = Path.Combine(w.Root, "phone.education-backup"); p.Data.Export(copy); p.E.Rename(f, "Later"); Settle(w, p); p.Restore(copy); Check(p.E.Folder(f).Name == "Words"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && w.Hub.Folder(f).Name == "Later", "state " + p.Agent.State);
            // Taking the computer's data is not carried out if the phone was used after the answer.
            Check(p.Run(false) && p.Agent.State == SyncState.Waiting); var own = p.E.CreateFolder("After the answer"); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && p.E.State.Folders.Any(x => x.Id == own), "work after the answer was erased"); Check(p.Run(false)); w.Turn(); Check(p.Run() && p.Agent.State == SyncState.Done && p.E.Folder(f).Name == "Later" && p.E.State.Folders.Count == 1, "take " + p.Agent.State);
        });
        test("account: a removed phone stops, and comes back only after signing in", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); w.Remove(p); p.E.Rename(f, "Secret"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Denied && w.Hub.Folder(f).Name == "Words" && w.HostSettings.Devices.Count == 0, "state " + p.Agent.State); w.NewHost(); w.Turn(); Check(w.HostSettings.Devices.Count == 0);
            p.Agent.Unpair(); Check(!p.Run() && p.Agent.State == SyncState.Off); Wait(p.Agent.SignedIn("me@example.com")); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice, "again " + p.Agent.State); p.Run(true); Settle(w, p); Check(w.HostSettings.Devices.Count == 1);
        });
        test("account: another computer is not used without a decision", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); b.Hub.CreateFolder("B"); var p = a.Phone(); Settle(a, p); Check(!b.Turn() && b.Host.State == CloudState.Other && b.Host.OtherName.Length > 0 && b.Hub.State.Folders.Count == 1);
            Check(b.Turn(true) && !a.Turn() && a.Host.State == CloudState.Other); p.E.CreateFolder("P"); p.Run(); b.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && b.Hub.State.Folders.Count == 1, "state " + p.Agent.State); p.Run(true); Settle(b, p); Check(b.Hub.State.Folders.Count == 3 && a.Hub.State.Folders.Count == 1);
        });
        test("account: trouble with the network, the sign-in or a letter loses nothing", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); Settle(w, p);
            foreach (var (kind, state) in new[] { ("Network", SyncState.Offline), ("SignIn", SyncState.SignIn), ("Full", SyncState.Full), ("Refused", SyncState.Failed) }) { w.Cloud.Fault = what => what == "write" ? kind : null; p.E.Rename(f, kind); Check(!p.Run() && p.Agent.State == state, kind + " " + p.Agent.State); Check(p.Agent.Pending, "forgotten"); w.Cloud.Fault = null; Settle(w, p, kind); Check(w.Hub.Folder(f).Name == kind); }
            // Written, but the answer to the upload was lost.
            w.Cloud.Fault = what => what == "written" ? "Network" : null; p.E.Rename(f, "Twice"); Check(!p.Run()); w.Cloud.Fault = null; Settle(w, p); Check(w.Hub.Folder(f).Name == "Twice");
            // A damaged letter is replaced by a new one.
            w.Hub.Rename(f, "Again"); w.Turn(); var i = w.Cloud.Files.FindIndex(x => x.File.Name == CloudMail.For(p.Link.Device, w.HostSettings.HubId)); w.Cloud.Files[i].Data[40] ^= 1; p.Restart(); Settle(w, p); Check(p.E.Folder(f).Name == "Again");
            // The learner has emptied the folder.
            w.Cloud.Files.Clear(); w.Hub.Rename(f, "Emptied"); Settle(w, p); Check(p.E.Folder(f).Name == "Emptied");
        });
        test("account: changing the account stops an exchange that is under way", () =>
        {
            using var a = new World(root); var other = new Folder_(); var p = a.Phone(false); var gate = new TaskCompletionSource(); var slow = new Switch { Now = a.Cloud, Gate = gate.Task }; p.Store = slow; p.Restart(); slow.Gate = Task.CompletedTask; Wait(p.Agent.SignedIn("a@example.com")); slow.Gate = gate.Task; p.E.CreateFolder("Private");
            var run = p.Agent.Run(false, null, default, true); Check(!run.IsCompleted); var change = p.Agent.Alone(() => { slow.Now = other; slow.Gate = Task.CompletedTask; return p.Agent.SignedIn("b@example.com"); }); gate.SetResult(); Wait(change); Wait(run); Check(a.Cloud.Files.Count == 0 && other.Files.Count == 0, "the old exchange went on"); Check(p.Run() && other.Files.Count == 1 && a.Cloud.Files.Count == 0);
            using var stop = new CancellationTokenSource(); var hold = new TaskCompletionSource(); var held = new Switch { Now = other, Gate = hold.Task }; using var w = new World(root); var host = new CloudHost(held, w.HostSettings, () => { }, (id, r) => Task.FromResult(w.Hub.Exchange(id, r)), id => Task.FromResult(w.Hub.Mail(id)), w.Hub.SyncOrder, () => w.Hub.SyncTag, () => 1, _ => null, () => Guid.Empty); var turn = host.Turn(false, true, stop.Token); stop.Cancel(); hold.SetResult(); Check(!Wait(turn) && other.Files.Count == 1 && w.Hub.State.Folders.Count == 0, "the computer went on");
        });
        test("account: letters meant for one computer are not joined by another", () =>
        {
            foreach (int kind in new[] { 0, 1, 2 })
            {
                var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); b.Hub.CreateFolder("B"); var p = a.Phone(); p.E.CreateFolder("P");
                if (kind == 0) { p.Run(); a.Turn(); p.Run(); a.Turn(); } // The first letter is taken and stays in the account.
                else if (kind == 1) { Settle(a, p); string copy = Path.Combine(a.Root, "old.education-backup"); p.Data.Export(copy); p.E.CreateFolder("Q"); Settle(a, p); p.Restore(copy); p.Run(); a.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice); p.Run(true); } // An agreement to join, not read yet.
                else { a.Turn(); p.Run(); } // Addressed to the first computer.
                Check(b.Turn(true) && b.Hub.State.Folders.Count == 1, $"kind {kind}: joined without a question"); p.Run(); Check(p.Agent.State == SyncState.Choice, $"kind {kind}: {p.Agent.State}"); b.Turn(); Check(b.Hub.State.Folders.Count == 1); p.Restart(); p.Run(); Check(p.Agent.State == SyncState.Choice); p.Run(true); Settle(b, p); Check(b.Hub.State.Folders.Any(f => f.Name == "P") && b.Hub.State.Folders.Any(f => f.Name == "B"), $"kind {kind}: not joined afterwards");
            }
        });
        test("account: an answer given the moment a letter is taken is not lost", () =>
        {
            foreach (bool direct in new[] { false, true })
            {
                using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); p.Home = false; Settle(w, p); p.Home = direct; w.Hub.Rename(f, "B"); if (!direct) w.Turn(); var at = p.E.SyncBase; Guid mine = Guid.Empty;
                p.After = () => { if (mine == Guid.Empty && p.E.SyncBase != at) mine = p.E.CreateFolder("Mine"); }; p.Run(); Check(mine != Guid.Empty && p.E.Folder(f).Name == "B" && p.Agent.Pending, "not simulated"); p.After = null; w.Hub.Rename(f, "C"); p.Home = false; w.Turn(); p.Run(); Check(p.E.State.Folders.Any(x => x.Id == mine), $"direct {direct}: overwritten"); Settle(w, p); Check(w.Hub.State.Folders.Any(x => x.Id == mine) && p.E.Folder(f).Name == "C");
            }
        });
        test("account: only a sign-in after the removal brings a phone back", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); w.Turn(); var p = w.Phone(); p.Run(); w.Turn(); p.E.CreateFolder("Early"); p.Run(); w.Remove(p); w.Turn(); Check(w.HostSettings.Devices.Count == 0 && w.Hub.State.Folders.Count == 1, "an earlier letter brought it back"); p.Run(); Check(p.Agent.State == SyncState.Denied);
            p.Agent.Unpair(); Wait(p.Agent.SignedIn("me@example.com")); p.Run(); w.Turn(); p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); Settle(w, p); Check(w.HostSettings.Devices.Count == 1 && w.Hub.State.Folders.Count == 2);
            // Removed while the computer was signed out.
            foreach (var d in w.HostSettings.Devices) { d.Cloud = false; d.Left = ""; } w.NewHost(); w.Remove(p); w.Turn(); Check(w.HostSettings.Devices.Count == 0, "back after signing in on the computer"); p.E.CreateFolder("Late"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Denied && w.Hub.State.Folders.Count == 2);
        });
        test("account: a sign-in before the removal does not end it", () =>
        {
            using var w = new World(root); w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); Wait(p.Agent.SignedIn("me@example.com")); w.Cloud.Fault = what => what == "write" ? "Network" : null; p.E.CreateFolder("Mine"); Check(!p.Run()); w.Cloud.Fault = null; w.Remove(p); w.Turn(); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Denied && w.HostSettings.Devices.Count == 0 && w.Hub.State.Folders.Count == 1, "state " + p.Agent.State);
            // One sign-in after it is enough.
            p.Agent.Unpair(); Wait(p.Agent.SignedIn("me@example.com")); p.Run(); w.Turn(); p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); Settle(w, p); Check(w.HostSettings.Devices.Count == 1 && w.Hub.State.Folders.Count == 2);
        });
        test("account: a removed phone stays removed for the next main computer and after a code", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); var p = a.Phone(); Settle(a, p); p.E.CreateFolder("Mine"); p.Run(); a.Remove(p); a.Turn(); Check(b.Turn(true)); b.Turn(); Check(b.HostSettings.Devices.Count == 0 && b.Hub.State.Folders.Count == 0, "known to the next computer"); p.Run(); Check(p.Agent.State == SyncState.Denied);
            using var w = new World(root); w.Direct.Start(); w.Hub.CreateFolder("W"); var q = w.Phone(); Settle(w, q); q.E.CreateFolder("Mine"); q.Run(); w.Remove(q); q.Agent.Unpair(); Check(Wait(q.Agent.Pair(SyncWire.Link(w.HostSettings.HubId, ["127.0.0.1"], w.HostSettings.Port, w.Direct.OpenCode()))), "code " + q.Agent.Error); w.Turn(); Check(w.HostSettings.Devices.Single() is { Cloud: false }, "the code brought it back into the account");
        });
        test("account: phones of one account are not known in another", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); var other = new Folder_(); w.Store = other; w.NewHost(); w.Turn(); Check(other.Files.Count == 1 && other.Files[0].File.Name == CloudMail.Computer && w.HostSettings.Devices.Count == 0, string.Join(',', other.Files.Select(f => f.File.Name)));
            w.Store = null; w.NewHost(); w.Turn(); p.E.CreateFolder("Mine"); Settle(w, p); Check(w.HostSettings.Devices.Single().Cloud && w.Hub.State.Folders.Count == 2);
        });
        test("account: a late reply of the earlier computer does not hide the question", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); b.Hub.CreateFolder("B"); var p = a.Phone(); Settle(a, p); p.E.CreateFolder("P"); p.Run(); var gate = new TaskCompletionSource(); a.Store = new Switch { Now = cloud, Before = _ => gate.Task }; a.NewHost(); a.Hub.CreateFolder("A2"); var late = a.Host.Turn(false, true); Check(!late.IsCompleted, "not simulated");
            Check(b.Turn(true)); gate.SetResult(); Wait(late); b.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && !p.E.State.Folders.Any(f => f.Name == "A2"), "state " + p.Agent.State); p.Run(true); Settle(b, p); Check(b.Hub.State.Folders.Any(f => f.Name == "P"));
        });
        test("account: a disconnection ends the way home that came through the account", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); b.Direct.Start(); b.GiveWay = true; b.Hub.CreateFolder("B"); var p = b.Phone(); Settle(b, p); p.Home = true; Check(p.Run() && !p.Agent.ByAccount); Check(a.Turn(true)); a.Remove(p); a.Turn(); Check(b.Turn(true)); Check(b.HostSettings.Devices.Count == 0, "the key still works"); p.E.CreateFolder("Mine"); p.Run(); Check(b.Hub.State.Folders.Count == 1 && p.Agent.State == SyncState.Denied, "state " + p.Agent.State);
        });
        test("account: a computer that is no longer the main one ends the way home it gave", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Direct.Start(); a.GiveWay = true; a.Hub.CreateFolder("A"); var p = a.Phone(); Settle(a, p); p.Home = true; Check(p.Run() && !p.Agent.ByAccount); b.Turn(true); b.Remove(p); b.Turn(); a.Turn(); Check(a.Host.State == CloudState.Other); p.E.CreateFolder("Mine"); p.Run(); Check(a.Hub.State.Folders.Count == 1 && p.Agent.State == SyncState.Denied, "state " + p.Agent.State);
        });
        test("account: a restored computer does not take an earlier letter again", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); p.Home = false; Settle(w, p); string copy = Path.Combine(w.Root, "old.education-backup"); w.HubData.Export(copy); p.E.Rename(f, "First"); p.Run(); w.Turn(); Check(w.Hub.Folder(f).Name == "First"); p.Home = true; p.E.Rename(f, "Second"); Check(p.Run() && !p.Agent.ByAccount && w.Hub.Folder(f).Name == "Second");
            w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); w.NewHost(); w.Turn(); Check(w.Hub.Folder(f).Name == "Words", "the earlier letter was taken again"); p.Home = false; p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && p.E.Folder(f).Name == "Second", "state " + p.Agent.State); p.Run(true); Settle(w, p); Check(w.Hub.Folder(f).Name == "Second");
        });
        test("account: signing in again without a change connects the phone again", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); w.Remove(p); w.Turn(); p.Agent.Unpair(); Wait(p.Agent.SignedIn("me@example.com")); p.Run(); w.Turn(); p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); Settle(w, p); Check(w.HostSettings.Devices.Count == 1, "still disconnected"); w.Hub.Rename(f, "New"); w.Turn(); p.Run(); Check(p.E.Folder(f).Name == "New", "no news from the computer");
        });
        test("account: an earlier main computer does not disconnect a phone that came back", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); var p = a.Phone(); Settle(a, p); a.Remove(p); a.Turn(); b.Turn(true); p.Agent.Unpair(); Wait(p.Agent.SignedIn("me@example.com")); p.E.CreateFolder("Mine"); p.Run(); b.Turn(); p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); Settle(b, p); Check(b.HostSettings.Devices.Count == 1);
            a.NewHost(); a.Turn(); b.Turn(); Check(b.HostSettings.Devices.Count == 1, "disconnected again"); var n = b.Hub.CreateFolder("New"); b.Turn(); p.Run(); Check(p.E.State.Folders.Any(f => f.Id == n) && p.Agent.State == SyncState.Done, "no news: " + p.Agent.State);
            // The first computer can become the main one again.
            Check(a.Turn(true)); p.Run(); a.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice, "state " + p.Agent.State); p.Run(true); Settle(a, p);
        });
        test("account: a stop right after writing a disconnection does not repeat it", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); var p = a.Phone(); Settle(a, p); a.Remove(p); cloud.Fault = what => what == "written" ? "Network" : null; a.Turn(); cloud.Fault = null; Check(cloud.Files.Any(f => f.File.Name.StartsWith("gone-")) && !a.HostSettings.Removed.Single().Kept, "not simulated");
            b.Turn(true); p.Agent.Unpair(); Wait(p.Agent.SignedIn("me@example.com")); p.E.CreateFolder("Mine"); p.Run(); b.Turn(); p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); Settle(b, p); a.NewHost(); a.Turn(); b.Turn(); Check(b.HostSettings.Devices.Count == 1, "disconnected again");
        });
        test("account: a disconnection written late or stopped before writing does no harm", () =>
        {
            // The first disconnection is written once more, after the phone came back and after a second disconnection.
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); var p = a.Phone(); Settle(a, p); a.Remove(p); a.Turn(); string first = cloud.Files.Single(f => f.File.Name.StartsWith("gone-")).File.Name;
            void Back() { p.Agent.Unpair(); Wait(p.Agent.SignedIn("me@example.com")); p.Run(); b.Turn(); p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); Settle(b, p); }
            b.Turn(true); Back(); Wait(cloud.Write(first, [1], default)); b.NewHost(); b.Turn(); var n = b.Hub.CreateFolder("New"); b.Turn(); p.Run(); Check(b.HostSettings.Devices.Count == 1 && p.E.State.Folders.Any(f => f.Id == n), "disconnected again: " + p.Agent.State);
            b.Remove(p); b.Turn(); Wait(cloud.Write(first, [1], default)); b.NewHost(); b.Turn(); Check(b.HostSettings.Devices.Count == 0, "the earlier mark brought it back"); p.Run(); Check(p.Agent.State == SyncState.Denied, "second time " + p.Agent.State); Back(); Check(b.HostSettings.Devices.Count == 1);
            // Stopped before anything was written, then another main computer, then this one again.
            var folder = new Folder_(); using var c = new World(root, folder); using var d = new World(root, folder); c.Hub.CreateFolder("C"); c.Turn(); var q = c.Phone(); q.Run(); c.Turn(); c.Remove(q); folder.Fault = what => what == "write" ? "Network" : null; c.Turn(); folder.Fault = null; d.Turn(true); c.NewHost(); c.Turn(); c.Turn(true); q.Run(); Check(c.HostSettings.Devices.Count == 0 && q.Agent.State == SyncState.Denied, "forgotten " + q.Agent.State);
        });
        test("account: two computers that sign in at once agree on the account", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); b.Hub.CreateFolder("B"); var gate = new TaskCompletionSource(); a.Store = new Switch { Now = cloud, Before = _ => gate.Task }; a.NewHost(); var late = a.Host.Turn(false, true); Check(!late.IsCompleted, "not simulated"); b.Turn(); var p = b.Phone(); p.Run(); b.Turn(); Check(b.HostSettings.Devices.Count == 1, "not known"); b.Remove(p); gate.SetResult(); Wait(late);
            Check(!b.Turn()); Check(b.Turn(true)); b.Turn(); Check(b.HostSettings.Devices.Count == 0, "came back"); p.Run(); Check(p.Agent.State == SyncState.Denied, "state " + p.Agent.State);
        });
        test("account: a reply from before a restore is not taken", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); string old = Path.Combine(w.Root, "phone.education-backup"), hub = Path.Combine(w.Root, "hub.education-backup"); p.Data.Export(old); w.HubData.Export(hub); p.E.Rename(f, "Later"); Settle(w, p); p.Restore(old); var mine = p.E.CreateFolder("Mine"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice); p.Run(false); w.Turn(); string name = CloudMail.For(p.Link.Device, w.HostSettings.HubId); var reply = w.Cloud.Files.Single(x => x.File.Name == name).Data;
            w.HubData.Restore(hub, w.Hub.Now); w.Hub.Reload(); w.NewHost(); w.Turn(); Wait(w.Cloud.Write(name, reply, default)); p.Run(); Check(p.Agent.State != SyncState.Done && p.E.State.Folders.Any(x => x.Id == mine), "replaced without a question: " + p.Agent.State); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && p.E.State.Folders.Any(x => x.Id == mine), "state " + p.Agent.State); p.Run(true); Settle(w, p); Check(w.Hub.State.Folders.Count == 2);
        });
        test("account: a computer restored while its reply is being read does not replace the phone", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); string old = Path.Combine(w.Root, "phone.education-backup"), hub = Path.Combine(w.Root, "hub.education-backup"); p.Data.Export(old); w.HubData.Export(hub); p.E.Rename(f, "Later"); Settle(w, p); p.Restore(old); var mine = p.E.CreateFolder("Mine"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice); p.Run(false); w.Turn();
            bool done = false; p.After = () => { if (done) return; done = true; w.HubData.Restore(hub, w.Hub.Now); w.Hub.Reload(); w.NewHost(); w.Turn(); }; p.Run(); p.After = null; Check(done && p.E.State.Folders.Any(x => x.Id == mine), "replaced"); p.Run(); Check(p.Agent.State == SyncState.Choice && p.E.State.Folders.Any(x => x.Id == mine), "state " + p.Agent.State);
        });
        test("account: agreeing to replace the phone does not cover an answer typed later", () =>
        {
            foreach (bool direct in new[] { false, true })
            {
                using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); p.Home = false; Settle(w, p); string old = Path.Combine(w.Root, "phone.education-backup"); p.Data.Export(old); p.E.Rename(f, "Later"); Settle(w, p); p.Restore(old); var mine = p.E.CreateFolder("Mine"); p.E.AddCards(mine, Words("m", 2)); var id = p.E.Start(mine, false); p.E.SaveDraft(id, "ha"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice); p.Home = direct; int calls = 0;
                if (direct) { p.After = () => { if (++calls == 2) p.E.SaveDraft(id, "half"); }; p.Run(false); p.After = null; } else { p.Run(false); p.E.SaveDraft(id, "half"); w.Turn(); p.Run(); }
                Check(p.Agent.State == SyncState.Choice && p.E.Session(id).Draft == "half", $"direct {direct}: {p.Agent.State}"); p.Home = false; p.Restart(); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && p.E.Session(id).Draft == "half", $"direct {direct}, opened again: {p.Agent.State}");
                p.Run(false); w.Turn(); p.Run(); if (p.Agent.State == SyncState.Choice) { p.Run(false); w.Turn(); p.Run(); } Check(p.Agent.State == SyncState.Done && p.E.State.Folders.Count == 1, "take " + p.Agent.State);
            }
        });
        test("account: a phone remembers its first computer before the first reply", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); b.Hub.CreateFolder("B"); a.Turn(); var p = a.Phone(); p.E.CreateFolder("P"); p.Run(); a.Turn(); Check(a.Hub.State.Folders.Count == 2); cloud.Files.Clear(); b.Turn(); p.Restart(); p.Run(); b.Turn(); p.Run(); Check(b.Hub.State.Folders.Count == 1 && p.Agent.State == SyncState.Choice, "joined without a question: " + p.Agent.State); p.Run(true); Settle(b, p); Check(b.Hub.State.Folders.Count >= 2);
        });
        test("account: a disconnection stops a reply that has not left yet", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); w.Hub.Rename(f, "Secret"); var gate = new TaskCompletionSource(); w.Store = new Switch { Now = w.Cloud, Before = n => n.StartsWith("for-") ? gate.Task : Task.CompletedTask }; w.NewHost(); int writes = w.Cloud.Writes; var turn = w.Host.Turn(false, true); Check(!turn.IsCompleted, "not simulated"); w.Remove(p); gate.SetResult(); Wait(turn); Check(w.Cloud.Writes == writes, "it left after the disconnection"); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Denied && p.E.Folder(f).Name == "Words", "state " + p.Agent.State);
        });
        test("account: disconnections of one phone in two accounts do not replace each other", () =>
        {
            using var w = new World(root); w.Hub.CreateFolder("Words"); w.Turn(); var p = w.Phone(); p.Run(); w.Turn(); Check(w.HostSettings.Devices.Count == 1); w.Remove(p); var other = new Folder_(); w.Store = other; w.NewHost(); w.Turn(); p.Agent.Unpair(); p.Store = other; p.Restart(); Wait(p.Agent.SignedIn("other@example.com")); for (int i = 0; i < 3; i++) { p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); w.Turn(); } Check(w.HostSettings.Devices.Count == 1, "not simulated");
            w.Remove(p); w.Turn(); Check(other.Files.Count(f => f.File.Name.StartsWith("gone-")) == 1); w.Store = null; w.NewHost(); w.Turn(); Check(w.HostSettings.Devices.Count == 0 && w.Cloud.Files.Count(f => f.File.Name.StartsWith("gone-")) == 1, "the first one was forgotten");
        });
        test("account: a first letter from before a restore asks, whatever the clocks say", () =>
        {
            foreach (long ahead in new long[] { 0, 3_600_000 }) {
            using var w = new World(root); w.Hub.CreateFolder("Words"); string copy = Path.Combine(w.Root, "old.education-backup"); w.HubData.Export(copy); w.Turn(); var p = w.Phone(); p.Link.Order = ahead == 0 ? 0 : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + ahead; p.E.CreateFolder("Mine"); p.Run(); w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); w.NewHost(); w.Turn(); Check(w.Hub.State.Folders.Count == 1, "joined without a question"); p.Run(); Check(p.Agent.State == SyncState.Choice); p.Run(true); Settle(w, p); Check(w.Hub.State.Folders.Count == 2);
            var q = w.Phone(); q.E.CreateFolder("Later phone"); q.Run(); w.Turn(); q.Run(); Check(q.Agent.State == SyncState.Done, "a phone that comes later is not asked: " + q.Agent.State); }
        });
        test("account: a disconnection waits for its own account", () =>
        {
            using var w = new World(root); w.Hub.CreateFolder("Words"); w.Turn(); var p = w.Phone(); p.Run(); w.Turn(); Check(w.HostSettings.Devices.Count == 1); w.Remove(p); var other = new Folder_(); w.Store = other; w.NewHost(); w.Turn(); Check(!other.Files.Any(f => f.File.Name.StartsWith("gone-")), "written to another account"); w.Store = null; w.NewHost(); w.Turn(); Check(w.HostSettings.Devices.Count == 0 && w.Cloud.Files.Any(f => f.File.Name.StartsWith("gone-")), "forgotten"); p.Run(); Check(p.Agent.State == SyncState.Denied);
            // In the other account the phone may be used at once.
            w.Store = other; w.NewHost(); w.Turn(); p.Agent.Unpair(); p.Store = other; p.Restart(); Wait(p.Agent.SignedIn("other@example.com")); for (int i = 0; i < 3; i++) { p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); w.Turn(); } p.Run(); Check(p.Agent.State == SyncState.Done && w.HostSettings.Devices.Count == 1, "other account " + p.Agent.State);
        });
        test("account: a choice without a number does not answer a numbered question", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); string copy = Path.Combine(w.Root, "old.education-backup"); w.HubData.Export(copy); w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); var id = p.Link.Device; var take = new SyncRequest { Join = true, Order = w.Hub.SyncOrder(id) + 1 }; Check(w.Hub.Exchange(id, take).Status == SyncStatus.Unknown, "answered"); Check(w.Hub.Exchange(id, new() { Join = true }).Status == SyncStatus.Ok, "the earlier phone version"); Check(w.Hub.Exchange(Guid.NewGuid(), new() { Join = true, Order = 5 }).Status == SyncStatus.Unknown, "answered without a question");
        });
        test("account: a question after a restore is not passed at home either", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); p.Home = false; Settle(w, p); string copy = Path.Combine(w.Root, "old.education-backup"); w.HubData.Export(copy); p.E.DeleteCards(f, [p.E.Cards(f)[0].Id]); p.Run(); w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); p.Home = true; p.Run(); Check(w.Hub.Cards(f).Count == 2 && p.Agent.State == SyncState.Choice, "state " + p.Agent.State); p.Run(true); Settle(w, p);
        });
        test("account: a key made by a code stays out of the account and ends with a disconnection", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); b.Direct.Start(); b.GiveWay = true; b.Hub.CreateFolder("B"); var p = b.Phone(false); bool Code() => Wait(p.Agent.Pair(SyncWire.Link(b.HostSettings.HubId, ["127.0.0.1"], b.HostSettings.Port, b.Direct.OpenCode()))); Check(Code() && p.Run()); string key = p.Link.Key; Wait(p.Agent.SignedIn("me@example.com")); Settle(b, p); p.Home = false; Settle(b, p);
            Check(!cloud.Files.Any(x => System.Text.Encoding.UTF8.GetString(x.Data).Contains(key)) && p.Link.Key == key && b.HostSettings.Devices.Single() is { Key: var kept, CloudKey.Length: > 0 } && kept == key, "the key of the code is in the account");
            // The next main computer disconnects the phone; the first one learns it and ends its code as well.
            Check(a.Turn(true)); a.Remove(p); a.Turn(); Check(b.Turn(true)); b.Turn(); Check(b.HostSettings.Devices.Count == 0, "the code still works"); p.Home = true; p.E.CreateFolder("Mine"); p.Run(); Check(b.Hub.State.Folders.Count == 1, "exchanged"); p.Agent.Unpair(); Check(Code()); b.Turn(); b.Turn(); Check(b.HostSettings.Devices.Count == 1 && p.Agent.Paired, "a later code was ended"); p.Run(); if (p.Agent.State == SyncState.Choice) p.Run(true); Check(b.Hub.State.Folders.Count == 2, "a later code does not work: " + p.Agent.State);
        });
        test("account: two computers that sign in at once do not both take the phone's words", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); b.Hub.CreateFolder("B"); var p = a.Phone(); p.E.CreateFolder("P"); p.Run(); var gate = new TaskCompletionSource(); a.Store = new Switch { Now = cloud, Before = _ => gate.Task }; a.NewHost(); var first = a.Host.Turn(false, true); Check(!first.IsCompleted); b.Turn(); gate.SetResult(); Wait(first);
            Check(a.Hub.State.Folders.Count == 1 && b.Hub.State.Folders.Count == 1, "taken without an address"); a.Turn(); b.Turn(); p.Run(); a.Turn(); b.Turn(); Check(a.Hub.State.Folders.Count + b.Hub.State.Folders.Count == 3, "taken by both");
        });
        test("account: a copy from before the account is asked about too", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); Settle(w, p); void Forget() { using var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + w.HubData.FilePath + ";Pooling=False"); c.Open(); using var q = c.CreateCommand(); q.CommandText = "DROP TABLE sync_order;DROP TABLE sync_issued"; q.ExecuteNonQuery(); }
            Forget(); string copy = Path.Combine(w.Root, "old.education-backup"); w.HubData.Export(copy); p.E.DeleteCards(f, [p.E.Cards(f)[0].Id]); p.Run(); w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); w.NewHost(); w.Turn(); Check(w.Hub.Cards(f).Count == 2, "deleted without a question"); p.Run(); Check(p.Agent.State == SyncState.Choice, "state " + p.Agent.State);
        });
        test("account: a refused choice does not answer the next question", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); p.Home = false; Settle(w, p); string old = Path.Combine(w.Root, "phone.education-backup"), hub = Path.Combine(w.Root, "hub.education-backup"); p.Data.Export(old); w.HubData.Export(hub); p.E.Rename(f, "Later"); Settle(w, p); p.Restore(old); p.E.CreateFolder("Mine"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice);
            p.Run(true); w.HubData.Restore(hub, w.Hub.Now); w.Hub.Reload(); w.NewHost(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && w.Hub.State.Folders.Count == 1); foreach (bool home in new[] { true, false }) { p.Restart(); p.Home = home; p.Run(); w.Turn(); Check(p.Agent.State == SyncState.Choice && w.Hub.State.Folders.Count == 1, $"home {home}: {p.Agent.State}"); } p.Run(true); Settle(w, p); Check(w.Hub.State.Folders.Count == 2);
        });
        test("account: a letter on its way does not pass the question of a restored computer", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); string copy = Path.Combine(w.Root, "old.education-backup"); w.HubData.Export(copy); p.E.Rename(f, "Phone"); p.Run(); w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); w.NewHost(); w.Turn(); Check(w.Hub.Folder(f).Name == "Words", "merged without a question"); p.Run(); Check(p.Agent.State == SyncState.Choice); p.Run(true); Settle(w, p); Check(w.Hub.Folder(f).Name == "Phone");
        });
        test("account: agreeing to replace the phone does not cover what was added while the way changed", () =>
        {
            foreach (bool reached in new[] { false, true })
            {
                using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); p.Home = false; Settle(w, p); string old = Path.Combine(w.Root, "old.education-backup"); p.Data.Export(old); p.E.Rename(f, "Later"); Settle(w, p); Check(p.Agent.Direct); p.Restore(old); p.E.CreateFolder("Before"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice); p.Home = true; Guid late = Guid.Empty; int calls = 0;
                if (!reached) w.Direct.Stop(); p.After = () => { calls++; if (late == Guid.Empty && (!reached || calls == 2)) { late = p.E.CreateFolder("Late"); if (reached) w.Direct.Stop(); } }; p.Run(false); p.After = null; Check(late != Guid.Empty, "not simulated"); p.Home = false; for (int i = 0; i < 3; i++) { w.Turn(); p.Run(); } Check(p.E.State.Folders.Any(x => x.Id == late) && p.Agent.State == SyncState.Choice, $"reached {reached}: {p.Agent.State}");
            }
        });
        test("account: signing out on the computer ends the way home it gave", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); p.Home = true; Check(p.Run() && !p.Agent.ByAccount); w.HostSettings.DropCloud(); Check(w.HostSettings.Devices.Count == 0); p.E.CreateFolder("Mine"); p.Run(); Check(w.Hub.State.Folders.Count == 1 && p.Agent.State == SyncState.Waiting, "state " + p.Agent.State);
            // Signed in again: the letter is still there and nothing is asked.
            w.NewHost(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Done && w.Hub.State.Folders.Count == 2 && w.HostSettings.Devices.Count == 1, "again " + p.Agent.State);
            using var c = new World(root); c.Direct.Start(); var q = c.Phone(false); Check(Wait(q.Agent.Pair(SyncWire.Link(c.HostSettings.HubId, ["127.0.0.1"], c.HostSettings.Port, c.Direct.OpenCode())))); c.HostSettings.DropCloud(); Check(q.Run() && c.HostSettings.Devices.Count == 1, "a pairing by code ended");
        });
        test("account: a key that ends while a request arrives is not used", () =>
        {
            using var w = new World(root); w.Hub.CreateFolder("Words"); int taken = 0; SyncHost? host = null; var settings = new SyncHostSettings { Port = 0 }; Guid device = Guid.Empty; host = new(settings, () => { }, (id, r) => { taken++; host!.Remove(id); return Task.FromResult(w.Hub.Exchange(id, r)); }, () => w.Hub.SyncTag, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); using var _ = host; host.Start(); var p = w.Phone(false); Check(Wait(p.Agent.Pair(SyncWire.Link(settings.HubId, ["127.0.0.1"], settings.Port, host.OpenCode())))); device = p.Link.Device; Check(host.Allows(device)); p.Run(); Check(taken == 1 && p.E.State.Folders.Count == 0 && p.Agent.State == SyncState.Denied && !host.Allows(device), $"taken {taken}, {p.Agent.State}");
        });
        test("account: a copy restored while a choice is being sent is not replaced", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); string old = Path.Combine(w.Root, "old.education-backup"); p.Data.Export(old); p.E.Rename(f, "Later"); Settle(w, p); p.Restore(old); var mine = p.E.CreateFolder("Mine"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice); string same = Path.Combine(w.Root, "same.education-backup"); p.Data.Export(same); w.Cloud.Fault = what => what == "write" ? "Network" : null; Check(!p.Run(false)); w.Cloud.Fault = null;
            int calls = 0; p.After = () => { if (++calls == 1) p.Restore(same); }; p.Run(); p.After = null; for (int i = 0; i < 3; i++) { w.Turn(); p.Run(); } Check(calls > 0 && p.Agent.State == SyncState.Choice && p.E.State.Folders.Any(x => x.Id == mine), "state " + p.Agent.State);
        });
        test("account: a choice is not repeated for a restored phone", () =>
        {
            foreach (bool join in new[] { false, true })
            {
                using var w = new World(root); var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 2)); var p = w.Phone(); Settle(w, p); string old = Path.Combine(w.Root, "old.education-backup"); p.Data.Export(old); p.E.Rename(f, "Later"); Settle(w, p); p.Restore(old); var mine = p.E.CreateFolder("Mine"); p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice); string same = Path.Combine(w.Root, "same.education-backup"); p.Data.Export(same);
                Check(p.Run(join)); w.Turn(); p.Restore(same); for (int i = 0; i < 3; i++) { p.Run(); w.Turn(); } p.Run(); Check(p.Agent.State == SyncState.Choice && p.E.State.Folders.Any(x => x.Id == mine), $"join {join}: {p.Agent.State}");
            }
        });
        test("account: a choice made before the computer was restored is asked again", () =>
        {
            foreach (bool direct in new[] { false, true }) foreach (bool paired in new[] { false, true })
            {
                using var w = new World(root); w.Direct.Start(); w.GiveWay = true; string old = Path.Combine(w.Root, "old.education-backup"); var f = w.Hub.CreateFolder("Words"); if (!paired) w.HubData.Export(old); var p = w.Phone(); p.Home = false; Settle(w, p); if (paired) w.HubData.Export(old); var word = w.Hub.CreateFolder("New word"); Settle(w, p); string copy = Path.Combine(w.Root, "phone.education-backup"); p.Data.Export(copy); p.Restore(copy); p.Home = direct; p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice);
                if (!direct) p.Run(false); w.HubData.Restore(old, w.Hub.Now); w.Hub.Reload(); w.NewHost(); if (direct) p.Run(false); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Choice && p.E.State.Folders.Any(x => x.Id == word), $"direct {direct}, paired {paired}: {p.Agent.State}"); p.Run(true); Settle(w, p); Check(w.Hub.State.Folders.Any(x => x.Id == word));
            }
        });
        test("account: a lost sign of the computer does not hand its letters to another", () =>
        {
            var cloud = new Folder_(); using var a = new World(root, cloud); using var b = new World(root, cloud); a.Hub.CreateFolder("A"); b.Hub.CreateFolder("B"); var p = a.Phone(); p.E.CreateFolder("P"); Settle(a, p); cloud.Files.RemoveAll(f => f.File.Name == CloudMail.Computer); b.Turn(); Check(b.Hub.State.Folders.Count == 1, "joined without a question"); p.Run(); Check(p.Agent.State == SyncState.Choice, "state " + p.Agent.State);
            using var w = new World(root); w.Hub.CreateFolder("W"); var q = w.Phone(); Settle(w, q); w.Cloud.Files.RemoveAll(f => f.File.Name == CloudMail.Computer); q.E.CreateFolder("Mine"); Settle(w, q); Check(w.Hub.State.Folders.Count == 2, "the same computer");
        });
        test("account: a copy with the same words restored before the answer arrives still asks", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); w.Hub.AddCards(f, Words("a", 3)); var p = w.Phone(); p.Home = false; Settle(w, p); string copy = Path.Combine(w.Root, "phone.education-backup"); p.Data.Export(copy); p.Home = true; Check(p.Run()); w.Hub.DeleteCards(f, [w.Hub.Cards(f)[0].Id]); p.Home = false; p.Run(); w.Turn(); p.Restore(copy); p.Run(); w.Turn(); p.Run();
            Check(p.Agent.State == SyncState.Choice && p.E.Cards(f).Count == 3, $"state {p.Agent.State}, cards {p.E.Cards(f).Count}");
        });
        test("account: a late reply of the same computer is replaced", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); var name = CloudMail.For(p.Link.Device, w.HostSettings.HubId); var old = w.Cloud.Files.Single(x => x.File.Name == name).Data; var mine = p.E.CreateFolder("Mine"); p.Run(); w.Turn(); Wait(w.Cloud.Write(name, old, default)); for (int i = 0; i < 2; i++) { w.Turn(); Wait(p.Agent.Run(false, null, default, true)); } Check(p.Agent.State == SyncState.Done && w.Hub.State.Folders.Any(x => x.Id == mine), "state " + p.Agent.State);
        });
        test("account: a lost request is sent again by itself", () =>
        {
            using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); Settle(w, p); var old = w.Cloud.Files.Single(x => x.File.Name == CloudMail.Phone(p.Link.Device)); var mine = p.E.CreateFolder("Mine"); p.Run(); w.Cloud.Files.RemoveAll(x => x.File.Name == CloudMail.Phone(p.Link.Device)); w.Cloud.Files.Add(old); p.Restart(); Wait(p.Agent.Run()); w.Turn(); Check(w.Hub.State.Folders.Any(x => x.Id == mine), "still waiting");
        });
        test("account: a damaged request is sent again", () =>
        {
            foreach (bool known in new[] { false, true })
            {
                using var w = new World(root); var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); if (known) Settle(w, p); var mine = p.E.CreateFolder("Mine"); p.Run(); var i = w.Cloud.Files.FindIndex(x => x.File.Name == CloudMail.Phone(p.Link.Device)); w.Cloud.Files[i].Data[40] ^= 1; Wait(w.Host.Turn(false, true)); w.Log.Clear(); p.Restart(); w.NewHost(); Wait(w.Host.Turn(false, true)); w.Log.Clear();
                p.Run(); w.Turn(); p.Run(); Check(p.Agent.State == SyncState.Done && w.Hub.State.Folders.Any(x => x.Id == mine), $"known {known}: {p.Agent.State}");
            }
        });
        test("account: a computer that went back after a direct exchange is noticed", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); p.Home = false; Settle(w, p); string copy = Path.Combine(w.Root, "old.education-backup"); w.HubData.Export(copy); p.Home = true; p.E.Rename(f, "Later"); Check(p.Run() && !p.Agent.ByAccount && w.Hub.Folder(f).Name == "Later"); w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); w.NewHost(); p.Home = false;
            for (int i = 0; i < 3 && p.Agent.State != SyncState.Choice; i++) { w.Turn(); p.Run(); } Check(p.Agent.State == SyncState.Choice && p.E.Folder(f).Name == "Later", "state " + p.Agent.State);
        });
        test("account: what waits in the account goes directly at home", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); p.Home = false; Settle(w, p); p.Home = true; Check(p.Run() && !p.Agent.ByAccount); p.Home = false; var mine = p.E.CreateFolder("Mine"); p.Run(); Check(p.Agent.State == SyncState.Waiting); p.Home = true; Check(p.Run() && !p.Agent.ByAccount && w.Hub.State.Folders.Any(x => x.Id == mine), "stayed in the account");
        });
        test("account: the home network carries the common state only when it is needed", () =>
        {
            using var w = new World(root); w.Direct.Start(); w.GiveWay = true; var f = w.Hub.CreateFolder("Words"); var p = w.Phone(); p.Home = false; Settle(w, p); w.Hub.Rename(f, "1"); w.Turn(); p.Run(); for (int i = 2; i < 5; i++) { w.Hub.Rename(f, i.ToString()); w.Turn(); } var mine = p.E.CreateFolder("Mine");
            var asked = w.Hub.Exchange(p.Link.Device, new() { Base = p.E.SyncBase, State = Engine.Pack(p.E.State), Order = long.MaxValue - 5 }); Check(asked.Status == SyncStatus.More && w.Hub.SyncOrder(p.Link.Device) < long.MaxValue - 5 && !w.Hub.State.Folders.Any(x => x.Id == mine), "status " + asked.Status); p.Home = true; Check(p.Run() && !p.Agent.ByAccount && p.Agent.State == SyncState.Done && w.Hub.State.Folders.Any(x => x.Id == mine) && p.E.Folder(f).Name == "4", "state " + p.Agent.State);
        });
        test("account: a new computer can ask before anything was agreed", () =>
        {
            using var w = new World(root); var id = Guid.NewGuid(); Check(w.Hub.Exchange(id, new() { Base = Guid.NewGuid(), State = Engine.Pack(w.Hub.State), Order = 5 }).Status == SyncStatus.Unknown && w.Hub.Mail(id) is { Status: SyncStatus.Unknown, Order: 5 }, "the question was forgotten");
        });
        test("account: random work, both ways, lost and late letters, old copies", () =>
        {
            int seeds = int.TryParse(Environment.GetEnvironmentVariable("EDUCATION_SEEDS"), out int wanted) ? wanted : 25, first = int.TryParse(Environment.GetEnvironmentVariable("EDUCATION_FIRST_SEED"), out int from) ? from : 0;
            for (int seed = first; seed < first + seeds; seed++)
            {
                using var w = new World(root); w.Direct.Start(); var r = new Random(7000 + seed); w.GiveWay = r.Next(2) == 0; var f = w.Hub.CreateFolder("Start"); w.Hub.AddCards(f, Words("s", 3)); var phones = Enumerable.Range(0, r.Next(3) == 0 ? 2 : 1).Select(_ => w.Phone()).ToList(); foreach (var p in phones) { p.Home = false; Settle(w, p); } string step = ""; var copies = new List<(Mobile?, string)>(); bool old = false; var deleted = new HashSet<Guid>();
                try
                {
                    for (int turn = 0; turn < 40; turn++)
                    {
                        var p = phones[r.Next(phones.Count)]; var e = r.Next(3) == 0 ? w.Hub : p.E; int kind = r.Next(20); step = $"{turn}/{kind}"; p.Home = r.Next(3) == 0;
                        w.Cloud.Fault = r.Next(4) == 0 ? what => r.Next(4) == 0 && what != "leave old" ? "Network" : null : r.Next(8) == 0 ? what => what == "leave old" ? "x" : null : null;
                        try
                        {
                            if (kind < 2) e.AddCards(f, Words("w" + seed + "-" + turn, 1)); else if (kind == 2) e.EditCard(e.Cards(f)[r.Next(e.Cards(f).Count)].Id, Words("e" + turn, 1)[0]); else if (kind == 3 && e.Cards(f).Count > 1) { var c = e.Cards(f)[^1].Id; e.DeleteCards(f, [c]); } else if (kind == 4) e.Rename(f, "N" + turn);
                            else if (kind < 9) { var id = e.Start(f, r.Next(3) > 0); for (int k = r.Next(2, 9); k > 0; k--) { var s = e.Session(id); if (s.Phase == Phase.Question) Answer(e, id, r.Next(4) > 0); else if (s.Phase == Phase.Feedback) e.Next(id); else if (s.Phase == Phase.Ready) e.AnotherRound(id); else { e.Finish(id); break; } } }
                            else if (kind == 9) p.Restart(); else if (kind == 10) w.NewHost();
                            else if (kind == 11) { string copy = Path.Combine(w.Root, $"copy{turn}.education-backup"); if (r.Next(2) == 0) { w.HubData.Export(copy); copies.Add((null, copy)); } else { p.Data.Export(copy); copies.Add((p, copy)); } }
                            else if (kind == 12 && copies.Count > 0 && r.Next(2) == 0) { old = true; var (whose, copy) = copies[r.Next(copies.Count)]; if (whose == null) { w.HubData.Restore(copy, w.Hub.Now); w.Hub.Reload(); } else whose.Restore(copy); }
                            else if (kind < 16) w.Turn(); else { p.Run(); if (p.Agent.State == SyncState.Choice) { Check(old, "asked without a reason"); if (r.Next(2) == 0) p.Run(true); } }
                        }
                        catch (RuleException ex) when (ex.Message is "NotDue" or "EmptyFolder" or "InvalidState" or "CompleteRoundFirst") { }
                    }
                    w.Cloud.Fault = null; step = "end"; var answers = w.Hub.State.Attempts.Select(a => a.Id).ToHashSet(); var cards = w.Hub.State.Cards.Select(c => c.Id).ToHashSet(); foreach (var p in phones) { p.Home = false; answers.UnionWith(p.E.State.Attempts.Select(a => a.Id)); cards.UnionWith(p.E.State.Cards.Select(c => c.Id)); }
                    for (int i = 0; i < 2; i++) foreach (var p in phones) Settle(w, p); foreach (var p in phones) { Settle(w, p); Check(DataJson.Write(p.Data.Load()) == DataJson.Write(p.E.State), "the phone's file"); }
                    Check(w.Hub.State.Attempts.Select(a => a.Id).ToHashSet().SetEquals(answers), $"answers {w.Hub.State.Attempts.Count} of {answers.Count}"); Check(w.Hub.State.Cards.Select(c => c.Id).ToHashSet().SetEquals(cards), "cards"); Check(DataJson.Write(w.HubData.Load()) == DataJson.Write(w.Hub.State), "the computer's file"); Validator.Validate(w.Hub.State);
                }
                catch (Exception ex) { throw new Exception($"seed {seed}, step {step}, old {old}: {ex.Message}", ex); }
            }
        });
        test("account: Google's folder is used as documented", () =>
        {
            using var g = new FakeGoogle(); using var http = new HttpClient(); int tokens = 0; var store = new GoogleStore(http, (fresh, _) => { if (fresh) tokens++; return Task.FromResult(g.Token); }, g.Url);
            Wait(Kept(store.Write("computer", [1, 2, 3], default))); Wait(Kept(store.Write("computer", [4, 5], default))); Wait(Kept(store.Write("other", new byte[5 * 1024 * 1024], default))); var files = Wait(store.List(default)); Check(files.Count == 2 && files.Select(f => f.Name).Order().SequenceEqual(["computer", "other"]), "files " + files.Count); Check(Wait(store.Read(CloudMail.Last(files, "computer")!.Id, default)).SequenceEqual(new byte[] { 4, 5 })); Check(Wait(store.Read(CloudMail.Last(files, "other")!.Id, default)).Length == 5 * 1024 * 1024);
            string Kind(Func<Task> action) { try { action().GetAwaiter().GetResult(); return ""; } catch (CloudException ex) { return ex.Kind; } }
            Check(Kind(() => store.Read("missing", default)) == "Gone"); Check(Wait(store.Address(default)) == "me@example.com"); Check(Wait(store.Account(default)) is var number && number != Guid.Empty && Wait(new GoogleStore(http, (_, _) => Task.FromResult(g.Token), g.Url).Account(default)) == number, "the number of the account"); foreach (int size in new[] { 10, 5 * 1024 * 1024 }) { bool sent = true; try { store.Write("stopped", new byte[size], default, () => false).GetAwaiter().GetResult(); } catch (CloudException ex) when (ex.Kind == "Stopped") { sent = false; } Check(!sent && Wait(store.List(default)).Count == 2, "sent although it was stopped"); } string good = g.Token; g.Token = "new"; var stale = new GoogleStore(http, (fresh, _) => Task.FromResult(fresh ? "new" : good), g.Url); Check(Wait(stale.List(default)).Count == 2, "an expired pass was not renewed"); var wrong = new GoogleStore(http, (_, _) => Task.FromResult("bad"), g.Url); Check(Kind(() => wrong.List(default)) == "SignIn");
            foreach (var (code, text, kind) in new[] { (403, "storageQuotaExceeded", "Full"), (403, "userRateLimitExceeded", "Network"), (503, "", "Network"), (400, "bad", "Refused") }) { g.Fail = (code, text); Check(Kind(() => store.List(default)) == kind, text); } g.Fail = null;
        });
        test("account: signing in on the computer", () =>
        {
            using var g = new FakeGoogle(); using var http = new HttpClient(); var google = new GoogleSignIn(http, new("client", "secret"), g.Url, g.Url); string opened = "";
            var sign = google.SignIn(url => { opened = url; _ = Task.Run(async () => { using var browser = new HttpClient(); await browser.GetAsync(url); }); }, "done", default); var saved = Wait(sign); Check(saved.Length > 0 && opened.Contains("code_challenge_method=S256") && opened.Contains("drive.appdata") && opened.Contains("access_type=offline"), opened);
            Check(Wait(google.Token(saved, default)) == g.Token); string Kind(Func<Task> a) { try { a().GetAwaiter().GetResult(); return ""; } catch (CloudException ex) { return ex.Kind; } } Check(Kind(() => google.Token("revoked", default)) == "SignIn"); g.Refuse = true; Check(Kind(() => google.SignIn(url => { _ = Task.Run(async () => { using var b = new HttpClient(); await b.GetAsync(url); }); }, "done", default)) == "Cancelled");
            // A stranger's page cannot hand over its own code.
            g.Refuse = false; g.WrongState = true; using var stop = new CancellationTokenSource(1500); try { google.SignIn(url => { _ = Task.Run(async () => { using var b = new HttpClient(); await b.GetAsync(url); }); }, "done", stop.Token).GetAwaiter().GetResult(); throw new Exception("accepted a foreign answer"); } catch (OperationCanceledException) { }
        });
    }
    private static async Task<bool> Kept(Task<string> t) { Check((await t).Length > 0, "no number of the file"); return true; }

    // Enough of Google for the requests above, on this computer.
    private sealed class FakeGoogle : IDisposable
    {
        private readonly HttpListener listener = new(); private readonly Dictionary<string, (string Name, byte[] Data, string At)> files = []; private int count; public string Token = "pass"; public (int, string)? Fail; public bool Refuse, WrongState; private string challenge = ""; public string Url { get; }
        public FakeGoogle() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); Url = $"http://127.0.0.1:{port}"; listener.Prefixes.Add(Url + "/"); listener.Start(); _ = Loop(); }
        public void Dispose() => listener.Close();
        private async Task Loop() { while (listener.IsListening) try { var c = await listener.GetContextAsync(); try { await Serve(c); } catch (Exception ex) { c.Response.StatusCode = 500; c.Response.Close(Encoding.UTF8.GetBytes(ex.Message), false); } } catch (Exception) { return; } }
        private async Task Serve(HttpListenerContext c)
        {
            var q = c.Request; var a = c.Response; using var m = new MemoryStream(); await q.InputStream.CopyToAsync(m); var body = m.ToArray(); string path = q.Url!.AbsolutePath; string query(string n) => q.QueryString[n] ?? "";
            void Text(string t, int code = 200) { a.StatusCode = code; a.ContentType = "application/json"; a.Close(Encoding.UTF8.GetBytes(t), false); }
            if (path == "/o/oauth2/v2/auth") { challenge = query("code_challenge"); a.StatusCode = 302; a.RedirectLocation = query("redirect_uri") + (Refuse ? "?error=access_denied" : "?code=abc&scope=x") + "&state=" + Uri.EscapeDataString(WrongState ? "foreign" : query("state")); a.Close(); return; }
            if (path == "/token")
            {
                var form = Encoding.UTF8.GetString(body).Split('&').Select(x => x.Split('=')).ToDictionary(x => x[0], x => Uri.UnescapeDataString(x[1])); if (form["grant_type"] == "refresh_token") { if (form["refresh_token"] == "revoked") Text("{\"error\":\"invalid_grant\"}", 400); else Text($"{{\"access_token\":\"{Token}\",\"expires_in\":3599}}"); return; }
                bool ok = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_') == challenge && form["code"] == "abc"; Text(ok ? $"{{\"access_token\":\"{Token}\",\"refresh_token\":\"keep\",\"expires_in\":3599,\"scope\":\"https://www.googleapis.com/auth/drive.appdata\"}}" : "{\"error\":\"invalid_grant\"}", ok ? 200 : 400); return;
            }
            if (q.Headers["Authorization"] != "Bearer " + Token) { Text("{}", 401); return; } if (Fail is { } f) { Text($"{{\"error\":{{\"errors\":[{{\"reason\":\"{f.Item2}\"}}]}}}}", f.Item1); return; }
            string Add(string name, byte[] data) { string id = "f" + ++count; files[id] = (name, data, DateTime.UtcNow.ToString("o")); return id; }
            if (path == "/drive/v3/about") { Text("{\"user\":{\"emailAddress\":\"me@example.com\",\"permissionId\":\"12345\"}}"); return; }
            if (path == "/drive/v3/files" && q.HttpMethod == "GET") { if (query("spaces") != "appDataFolder") { Text("{}", 403); return; } int skip = int.TryParse(query("pageToken"), out int s) ? s : 0; var page = files.Skip(skip).Take(1).ToList(); Text(JsonSerializer.Serialize(new { nextPageToken = skip + 1 < files.Count ? (skip + 1).ToString() : null, files = page.Select(x => new { id = x.Key, name = x.Value.Name, md5Checksum = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(x.Value.Data)), modifiedTime = x.Value.At }) }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull })); return; }
            if (path == "/upload/drive/v3/files" && q.HttpMethod == "POST")
            {
                static string Name(string json) { using var j = JsonDocument.Parse(json); if (j.RootElement.GetProperty("parents")[0].GetString() != "appDataFolder") throw new Exception("place"); return j.RootElement.GetProperty("name").GetString()!; }
                if (query("uploadType") == "resumable") { a.Headers["Location"] = Url + "/session/" + Name(Encoding.UTF8.GetString(body)); Text(""); return; }
                string all = Encoding.Latin1.GetString(body), line = "--" + q.ContentType!.Split("boundary=")[1].Trim('"'); var parts = all.Split(line); string meta = parts[1][(parts[1].IndexOf("\r\n\r\n") + 4)..].TrimEnd(), data = parts[2][(parts[2].IndexOf("\r\n\r\n") + 4)..^2]; Text($"{{\"id\":\"{Add(Name(meta), Encoding.Latin1.GetBytes(data))}\"}}"); return;
            }
            if (path.StartsWith("/session/") && q.HttpMethod == "PUT") { Text($"{{\"id\":\"{Add(path[9..], body)}\"}}"); return; }
            string one = path.Split('/')[^1]; if (!files.TryGetValue(one, out var file)) { Text("{}", 404); return; } if (q.HttpMethod == "DELETE") { files.Remove(one); a.StatusCode = 204; a.Close(); return; } a.Close(file.Data, false);
        }
    }
}
