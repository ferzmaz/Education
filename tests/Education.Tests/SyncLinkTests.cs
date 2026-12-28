using System.Net;
using System.Net.Sockets;
using Education.Core;

// Pairing and exchange over a real connection on this computer.
static class SyncLinkTests
{
    private static void Check(bool ok, string why = "Assertion failed") { if (!ok) throw new Exception(why); }
    private sealed class Side : IDisposable
    {
        public readonly Engine Hub, Mobile; public readonly SyncHostSettings HostSettings = new() { Port = 0, Enabled = true }; public readonly SyncLinkSettings LinkSettings = new(); public readonly SyncHost Host; public readonly SyncAgent Agent; public int Received;
        public Side(string root)
        {
            string dir = Path.Combine(root, "link-" + Guid.NewGuid().ToString("N")); Hub = new(new Database(Path.Combine(dir, "hub"))); Mobile = new(new Database(Path.Combine(dir, "phone")));
            Host = new(HostSettings, () => { }, (id, r) => Task.FromResult(Hub.Exchange(id, r)), () => Hub.SyncTag, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); Host.Log = ex => Console.WriteLine("host: " + ex); Host.Start();
            Agent = new(Mobile, LinkSettings, () => { }, "Test phone", f => Task.FromResult(f())); Agent.Received += () => Received++;
        }
        public string Link() { Host.OpenCode(); return SyncWire.Link(HostSettings.HubId, ["127.0.0.1"], HostSettings.Port, Host.Code!); }
        public void Dispose() => Host.Dispose();
    }
    private static T Wait<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();

    public static void Run(string root, Action<string, Action> test)
    {
        test("link: pairing, automatic exchange and unpairing", () =>
        {
            using var s = new Side(root); var f = s.Hub.CreateFolder("Words"); s.Hub.AddCards(f, [CardFormat.Parse("word — слово")]);
            Check(Wait(s.Agent.Pair(s.Link())), "pairing: " + s.Agent.Error); Check(s.HostSettings.Devices.Single().Name == "Test phone" && s.Host.Code == null, "the code must work once");
            Check(Wait(s.Agent.Run()) && s.Mobile.Cards(f).Count == 1 && s.Agent.State == SyncState.Done && s.Received == 1, "first exchange " + s.Agent.State + s.Agent.Error);
            Check(Wait(s.Agent.Run()) && s.Received == 1, "nothing new"); var id = s.Mobile.Start(f, false); s.Mobile.Answer(id, s.Mobile.Session(id).QuestionToken, "word"); s.Mobile.Next(id); s.Mobile.Finish(id); Check(s.Agent.Pending);
            Check(Wait(s.Agent.Run()) && s.Hub.Folder(f).CompletedSessions == 1 && !s.Agent.Pending, "review on the phone"); s.Hub.Rename(f, "New"); Check(Wait(s.Agent.Run()) && s.Mobile.Folder(f).Name == "New" && s.HostSettings.Devices[0].LastAt > 0);
            s.Host.Remove(s.LinkSettings.Device); Check(!Wait(s.Agent.Run()) && s.Agent.State == SyncState.Denied, "removed device " + s.Agent.State);
        });
        test("link: wrong, used and guessed codes are refused", () =>
        {
            using var s = new Side(root); var link = s.Link(); var code = s.Host.Code!; var wrong = link.Replace(code, new string(code.Reverse().ToArray())); if (wrong == link) return;
            Check(!Wait(s.Agent.Pair(wrong)) && s.Agent.Error == "PairDenied" && !s.Agent.Paired); Check(Wait(s.Agent.Pair(link))); var other = new SyncAgent(s.Mobile, new(), () => { }, "Other", f => Task.FromResult(f())); Check(!Wait(other.Pair(link)) && s.HostSettings.Devices.Count == 1);
            link = s.Link(); code = s.Host.Code!; for (int i = 0; i < 5; i++) Wait(other.Pair(link.Replace(code, SyncWire.NewCode()))); Check(s.Host.Code == null, "guessing must close the code"); Check(!Wait(other.Pair("short")) && other.Error == "PairCode");
        });
        test("link: a recorded or damaged conversation changes nothing", () =>
        {
            using var s = new Side(root); Check(Wait(s.Agent.Pair(s.Link()))); var relay = new TcpListener(IPAddress.Loopback, 0); relay.Start(); byte[] recorded = []; int real = s.LinkSettings.Port;
            async Task Relay() { while (true) { using var from = await relay.AcceptTcpClientAsync(); using var to = new TcpClient(); await to.ConnectAsync(IPAddress.Loopback, real); var a = from.GetStream(); var b = to.GetStream(); var hello = new byte[16]; await b.ReadExactlyAsync(hello); await a.WriteAsync(hello); var buffer = new byte[1 << 20]; int n = await a.ReadAsync(buffer); while (n < 25 || n < 25 + System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(21))) n += await a.ReadAsync(buffer.AsMemory(n)); if (recorded.Length == 0) recorded = buffer[..n]; await b.WriteAsync(buffer.AsMemory(0, n)); await b.CopyToAsync(a); } }
            var pass = Relay(); s.LinkSettings.Port = ((IPEndPoint)relay.LocalEndpoint).Port; Wait(s.Agent.Run()); relay.Stop(); try { pass.Wait(5000); } catch (AggregateException) { } Check(recorded.Length > 50, "nothing was recorded");
            int Send(byte[] data) { using var c = new TcpClient(); c.Connect(IPAddress.Loopback, real); var t = c.GetStream(); t.ReadTimeout = 5000; t.ReadExactly(new byte[16]); t.Write(data); var length = new byte[4]; t.ReadExactly(length); return System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(length); }
            Check(Send(recorded) == 0, "a replayed packet was accepted"); recorded[^1] ^= 1; Check(Send(recorded) == 0); s.LinkSettings.Port = real; Check(Wait(s.Agent.Run()), "the real phone must still work: " + s.Agent.State);
        });
        test("link: the computer is off, then on another port", () =>
        {
            using var s = new Side(root); Check(Wait(s.Agent.Pair(s.Link())) && Wait(s.Agent.Run())); s.Host.Stop(); var f = s.Mobile.CreateFolder("Offline"); Check(!Wait(s.Agent.Run()) && s.Agent.State == SyncState.Offline && s.Agent.Pending); s.Host.Start(); Check(Wait(s.Agent.Run()) && s.Hub.State.Folders.Any(x => x.Id == f));
        });
        test("link: taking over the computer's data stops when the phone is used meanwhile", () =>
        {
            using var s = new Side(root); var f = s.Hub.CreateFolder("Words"); s.Hub.AddCards(f, [CardFormat.Parse("word — слово")]); bool work = false; int calls = 0;
            var agent = new SyncAgent(s.Mobile, new(), () => { }, "Busy phone", x => { var result = x(); if (work && ++calls == 1) s.Mobile.CreateFolder("Meanwhile"); return Task.FromResult(result); });
            Check(Wait(agent.Pair(s.Link())) && Wait(agent.Run())); work = true; Check(!Wait(agent.Run(false, false)) && agent.State == SyncState.Choice, "state " + agent.State); Check(s.Mobile.State.Folders.Any(x => x.Name == "Meanwhile"), "work done after the question was erased"); Check(!Wait(agent.Run()), "it must ask again"); Check(!Wait(agent.Run(false, true)) && agent.State == SyncState.Choice && agent.Settings.Asked != null, "the computer had not asked yet, so it asks first"); Check(Wait(agent.Run(false, true)) && s.Hub.State.Folders.Any(x => x.Name == "Meanwhile"));
        });
        test("link: another computer is not joined without a question", () =>
        {
            using var a = new Side(root); using var b = new Side(root); a.Hub.CreateFolder("Mine"); b.Hub.CreateFolder("Theirs"); Check(Wait(a.Agent.Pair(a.Link())) && Wait(a.Agent.Run())); Check(Wait(a.Agent.Pair(b.Link()))); Check(!Wait(a.Agent.Run()) && a.Agent.State == SyncState.Choice, "state " + a.Agent.State);
            Check(b.Hub.State.Folders.Count == 1 && a.Mobile.State.Folders.Count == 1, "libraries were mixed"); Check(Wait(a.Agent.Run(false, true)) && b.Hub.State.Folders.Count == 2 && a.Hub.State.Folders.Count == 1);
        });
        test("link: disconnecting during an exchange stops it", () =>
        {
            using var s = new Side(root); s.Hub.CreateFolder("Words"); SyncAgent agent = null!; bool cut = false; agent = new SyncAgent(s.Mobile, new(), () => { }, "Phone", x => { var result = x(); if (cut) { cut = false; agent.Unpair(); } return Task.FromResult(result); });
            Check(Wait(agent.Pair(s.Link()))); cut = true; Check(!Wait(agent.Run()) && agent.State == SyncState.Off && s.Mobile.State.Folders.Count == 0, "state " + agent.State + ", folders " + s.Mobile.State.Folders.Count);
        });
        test("link: a phone with only topics is not joined to another computer without a question", () =>
        {
            using var a = new Side(root); using var b = new Side(root); a.Hub.CreateTopic("Mine", TopicSize.Small); Check(Wait(a.Agent.Pair(a.Link())) && Wait(a.Agent.Run())); Check(Wait(a.Agent.Pair(b.Link())) && !Wait(a.Agent.Run()) && a.Agent.State == SyncState.Choice && b.Hub.State.Library.Count == 0);
        });
        test("link: a phone that was set up keeps its look", () =>
        {
            using var s = new Side(root); s.Hub.UpdateSettings(x => x.Language = "en"); s.Hub.CreateFolder("Words"); s.Mobile.UpdateSettings(x => x.Theme = "light"); Check(Wait(s.Agent.Pair(s.Link())) && Wait(s.Agent.Run())); Check(s.Mobile.State.Settings is { Theme: "light", Language: "ru" } && s.Mobile.State.Folders.Count == 1);
        });
        test("link: only home networks and well-formed links", () =>
        {
            foreach (var (a, ok) in new[] { ("192.168.1.5", true), ("10.0.0.2", true), ("172.20.1.1", true), ("26.1.2.3", false), ("8.8.8.8", false), ("172.40.1.1", false) }) Check(SyncWire.IsHome(IPAddress.Parse(a)) == ok, a);
            var hub = Guid.NewGuid(); var code = SyncWire.NewCode(); var link = SyncWire.ReadLink(SyncWire.Link(hub, ["192.168.1.5", "8.8.8.8"], 47815, code)); Check(link is { } l && l.Hub == hub && l.Code == code && l.Addresses.SequenceEqual(new[] { "192.168.1.5" }));
            foreach (var bad in new[] { "", "https://example.com", "education://pair", "education://pair?h=1&p=2&c=3" }) Check(SyncWire.ReadLink(bad) == null, bad); Check(SyncWire.CleanCode(" abcd-efgh-jkmn ") == "ABCDEFGHJKMN");
        });
    }
}
