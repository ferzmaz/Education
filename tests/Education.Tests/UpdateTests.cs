using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Education.Core;

// The Update button: who may offer an update, what may be installed and what is left after a failure.
static class UpdateTests
{
    private static void Check(bool ok, string why = "") { if (!ok) throw new Exception("Assertion failed " + why); }
    private static string Kind(Action action) { try { action(); return "accepted"; } catch (UpdateException ex) { return ex.Kind; } }
    private static T Wait<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
    private static void Wait(Task task) => task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();

    // GitHub's release page in memory.
    private sealed class Server : HttpMessageHandler
    {
        public readonly Dictionary<string, Func<HttpContent>> Files = []; public readonly List<string> Asked = []; public bool Offline;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            string path = request.RequestUri!.AbsolutePath; Asked.Add(path); if (Offline) throw new HttpRequestException("no connection");
            Check(request.Method == HttpMethod.Get && request.Content == null && request.RequestUri.Query.Length == 0, "nothing about the learner is sent");
            return Task.FromResult(Files.TryGetValue(path, out var file) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = file() } : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
    private sealed class Broken(byte[] start) : Stream
    {
        private int at; public override int Read(byte[] buffer, int offset, int count) { if (at >= start.Length) throw new IOException("the connection was cut"); int n = Math.Min(count, start.Length - at); Array.Copy(start, at, buffer, offset, n); at += n; return n; }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException(); public override long Position { get => at; set => throw new NotSupportedException(); }
        public override void Flush() { } public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
    private sealed class Slow(Task wait, Stream inner) : Stream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default) { await wait; return await inner.ReadAsync(buffer, stop); }
        public override int Read(byte[] buffer, int offset, int count) { wait.Wait(); return inner.Read(buffer, offset, count); }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { } public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
    private sealed class World : IDisposable
    {
        public readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256); public readonly Server Server = new(); public readonly string Folder; public readonly byte[] Package = RandomNumberGenerator.GetBytes(300_000); public readonly Updater Updater; public string Public => Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo());
        public World(string root, string current = "1.2.0") { Folder = Path.Combine(root, "update-" + Guid.NewGuid().ToString("N")); Updater = new(new HttpClient(Server), Folder, i => i.Windows, current, "http://test", Public); }
        public UpdateInfo Info(string version, byte[]? package = null) { package ??= Package; var file = new UpdateFile("Setup.exe", package.Length, Convert.ToHexString(SHA256.HashData(package))); return new(version, "ru", "en", file, file); }
        public void Offer(string version, ECDsa? key = null) { Server.Files["/latest/download/update.json"] = () => new StringContent(UpdateFeed.Sign(Info(version), key ?? Key)); Server.Files[$"/download/v{version}/Setup.exe"] = () => new ByteArrayContent(Package); }
        public string[] Left => Directory.Exists(Folder) ? Directory.GetFiles(Folder).Select(Path.GetFileName).ToArray()! : [];
        public void Dispose() => Key.Dispose();
    }

    public static void Run(string root, Action<string, Action> test)
    {
        test("update: only a higher version is newer", () =>
        {
            Check(AppVersion.Newer("1.2.1", "1.2.0") && AppVersion.Newer("1.10.0", "1.9.9") && AppVersion.Newer("2.0.0", "1.99.99"));
            foreach (string offered in new[] { "1.2.0", "1.1.9", "", "1.3", "1.3.0.0", "v1.3.0", "1.3.0-beta", " 1.3.0", "1.3.x", "1.3.100", "1.100.0", "99999.0.0", "1.3.0\n" }) Check(!AppVersion.Newer(offered, "1.2.0"), "offered " + offered);
            Check(AppVersion.Current.Split('.').Length == 3 && !AppVersion.Newer(AppVersion.Current, AppVersion.Current));
        });
        test("update: only the signature of this program is accepted", () =>
        {
            using var w = new World(root); using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256); string good = UpdateFeed.Sign(w.Info("1.3.0"), w.Key); Check(UpdateFeed.Read(good, w.Public).Version == "1.3.0");
            Check(Kind(() => UpdateFeed.Read(UpdateFeed.Sign(w.Info("1.3.0"), stranger), w.Public)) == "Damaged", "stranger");
            var envelope = DataJson.Read<SignedUpdate>(good); var other = DataJson.Read<SignedUpdate>(UpdateFeed.Sign(w.Info("9.9.9"), stranger)); Check(Kind(() => UpdateFeed.Read(DataJson.Write(envelope with { Data = other.Data }), w.Public)) == "Damaged", "changed content");
            foreach (string text in new[] { "", "{}", "null", "[]", "<html>", "{\"Data\":\"x\",\"Signature\":\"y\"}" }) Check(Kind(() => UpdateFeed.Read(text, w.Public)) == "Damaged", text);
            Check(Kind(() => UpdateFeed.Read(good)) == "Damaged", "the real key does not accept a test signature");
        });
        test("update: a signed list with an unusable file is refused", () =>
        {
            using var w = new World(root); var info = w.Info("1.3.0");
            foreach (var bad in new[] { info.Windows with { Name = @"..\x.exe" }, info.Windows with { Name = "a/b" }, info.Windows with { Name = "" }, info.Windows with { Name = "C:x" }, info.Windows with { Name = ".x" }, info.Windows with { Size = 0 }, info.Windows with { Size = long.MaxValue }, info.Windows with { Sha256 = "00" } })
                Check(Kind(() => UpdateFeed.Read(UpdateFeed.Sign(info with { Windows = bad }, w.Key), w.Public)) == "Damaged" && Kind(() => UpdateFeed.Read(UpdateFeed.Sign(info with { Android = bad }, w.Key), w.Public)) == "Damaged", bad.ToString());
        });
        test("update: nothing is loaded before the button, then the exact file", () =>
        {
            using var w = new World(root); w.Offer("1.3.0"); int changes = 0; w.Updater.Changed += () => changes++; Wait(w.Updater.Check()); Check(w.Updater.Available?.Version == "1.3.0" && w.Server.Asked.Count == 1 && w.Left.Length == 0 && changes > 0);
            Directory.CreateDirectory(w.Folder); File.WriteAllText(Path.Combine(w.Folder, "Old.exe"), "old"); string file = Wait(w.Updater.Download(w.Updater.Available!)); Check(File.ReadAllBytes(file).AsSpan().SequenceEqual(w.Package) && w.Left.SequenceEqual(["Setup.exe"]) && w.Updater.State == UpdateState.Ready && w.Updater.Percent == 100);
            int asked = w.Server.Asked.Count; Wait(w.Updater.Download(w.Updater.Available!)); Check(w.Server.Asked.Count == asked, "a checked file is not loaded twice");
            File.WriteAllText(file, "changed"); Wait(w.Updater.Download(w.Updater.Available!)); Check(File.ReadAllBytes(file).AsSpan().SequenceEqual(w.Package), "a changed file is loaded again"); w.Updater.Clean(); Check(!Directory.Exists(w.Folder));
        });
        test("update: the current and an older version are not offered", () =>
        {
            foreach (string version in new[] { "1.2.0", "1.1.0" }) { using var w = new World(root); w.Offer(version); Wait(w.Updater.Check()); Check(w.Updater.Available == null && w.Updater.State == UpdateState.Current, version); }
        });
        test("update: a wrong, longer, shorter or cut file is never offered for installation", () =>
        {
            using var w = new World(root); w.Offer("1.3.0"); Wait(w.Updater.Check()); string address = "/download/v1.3.0/Setup.exe"; var changed = (byte[])w.Package.Clone(); changed[^1] ^= 1;
            foreach (var (name, content, kind) in new (string, Func<HttpContent>, string)[] { ("wrong", () => new ByteArrayContent(changed), "Damaged"), ("longer", () => new ByteArrayContent([.. w.Package, 0]), "Damaged"), ("shorter", () => new ByteArrayContent(w.Package[..^1]), "Damaged"), ("cut", () => new StreamContent(new Broken(w.Package[..1000])), "Network") })
            {
                w.Server.Files[address] = content; Check(Kind(() => Wait(w.Updater.Download(w.Updater.Available!))) == kind, name); Check(!w.Left.Contains("Setup.exe") && w.Updater.State == UpdateState.Failed && w.Updater.Available != null, name + " left " + string.Join(',', w.Left));
            }
            w.Server.Files.Remove(address); Check(Kind(() => Wait(w.Updater.Download(w.Updater.Available!))) == "Network", "missing"); w.Offer("1.3.0"); Wait(w.Updater.Download(w.Updater.Available!)); Check(w.Left.SequenceEqual(["Setup.exe"]), "works again");
        });
        test("update: the version that was agreed to is loaded, not one found meanwhile", () =>
        {
            using var w = new World(root); w.Offer("1.3.0"); Wait(w.Updater.Check()); var agreed = w.Updater.Available!; w.Offer("1.4.0"); Wait(w.Updater.Check()); Check(w.Updater.Available!.Version == "1.4.0");
            Wait(w.Updater.Download(agreed)); Check(w.Server.Asked[^1] == "/download/v1.3.0/Setup.exe", w.Server.Asked[^1]);
        });
        test("update: without internet everything stays quiet", () =>
        {
            using var w = new World(root); w.Server.Offline = true; Wait(w.Updater.Check()); Check(w.Updater.State == UpdateState.Offline && w.Updater.Available == null); w.Server.Offline = false; w.Offer("1.3.0"); Wait(w.Updater.Check()); Check(w.Updater.Available != null);
            w.Server.Offline = true; Wait(w.Updater.Check()); Check(w.Updater.Available != null, "a known update stays offered"); w.Server.Offline = false; w.Server.Files["/latest/download/update.json"] = () => new ByteArrayContent(new byte[300 * 1024]); Check(Kind(() => Wait(w.Updater.Check())) == "Damaged", "too long");
        });
        test("update: the message comes once for every version, also after a restart and a damaged file", () =>
        {
            using var w = new World(root); string file = Path.Combine(root, "news-" + Guid.NewGuid().ToString("N") + ".json"); var news = new UpdateNews(file); var first = w.Info("1.3.0"); var next = w.Info("1.4.0");
            Check(!news.Fresh(null) && news.Fresh(first) && news.Fresh(first), "looking does not count as a message"); news.Told(first); Check(!news.Fresh(first) && news.Fresh(next)); news = new UpdateNews(file); Check(!news.Fresh(first) && news.Fresh(next) && !news.Asked, "restart");
            news.MarkAsked(); news = new UpdateNews(file); Check(news.Asked && !news.Fresh(first), "both are kept"); File.WriteAllBytes(file, new byte[64]); news = new UpdateNews(file); Check(!news.Fresh(first), "the second copy"); File.WriteAllBytes(SafeFile.Copy(file), new byte[64]); File.WriteAllBytes(file, new byte[64]); news = new UpdateNews(file); Check(news.Fresh(first), "both damaged"); news.Told(first); Check(!new UpdateNews(file).Fresh(first), "written again");
        });
        test("update: a check without internet is repeated soon, and two questions at once are one", () =>
        {
            using var w = new World(root); w.Server.Offline = true; Wait(w.Updater.Check()); Check(w.Updater.Pause == TimeSpan.FromMinutes(15)); w.Server.Offline = false; w.Offer("1.3.0"); var answer = new TaskCompletionSource(); var content = w.Server.Files["/latest/download/update.json"]; w.Server.Files["/latest/download/update.json"] = () => new StreamContent(new Slow(answer.Task, content().ReadAsStream()));
            int asked = w.Server.Asked.Count; var one = w.Updater.Check(); var two = w.Updater.Check(); Check(!one.IsCompleted && !two.IsCompleted && w.Updater.Available == null); answer.SetResult(); Wait(two); Check(w.Updater.Available != null && w.Server.Asked.Count == asked + 1 && w.Updater.Pause == TimeSpan.FromHours(6)); w.Server.Files["/latest/download/update.json"] = content; Wait(w.Updater.Check()); Check(w.Server.Asked.Count == asked + 2, "later it asks again");
            var agreed = w.Updater.Available!; var hold = new TaskCompletionSource(); w.Offer("1.4.0"); var newer = w.Server.Files["/latest/download/update.json"]; w.Server.Files["/latest/download/update.json"] = () => new StreamContent(new Slow(hold.Task, newer().ReadAsStream())); var check = w.Updater.Check(); var load = w.Updater.Download(agreed); Check(!load.IsCompleted, "the press waits for the check"); hold.SetResult(); Check(File.Exists(Wait(load)) && check.IsCompleted && w.Server.Asked[^1] == "/download/v1.3.0/Setup.exe", "and loads the version that was agreed to");
        });
        test("first start: the language follows the system, only for new data", () =>
        {
            foreach (var (culture, language) in new[] { ("ru-RU", "ru"), ("uk-UA", "ru"), ("en-US", "en"), ("sk-SK", "en"), ("", "en") })
            { var e = new Engine(new Database(Path.Combine(root, "first-" + Guid.NewGuid().ToString("N")))); FirstStart.ChooseLanguage(e, CultureInfo.GetCultureInfo(culture)); Check(e.State.Settings.Language == language, culture); }
        });
    }
}
