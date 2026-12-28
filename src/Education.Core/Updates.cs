using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Education.Core;

// How a new version reaches the learner. Every release on GitHub carries update.json: the version, what is new and
// the size and SHA-256 of both packages, signed with a key that is not on GitHub. The program reads it, shows a button
// and does nothing until the button is pressed. Nothing about the learner is sent.
public sealed record UpdateFile(string Name, long Size, string Sha256);
public sealed record UpdateInfo(string Version, string Ru, string En, UpdateFile Windows, UpdateFile Android);
public sealed record SignedUpdate(string Data, string Signature);
public enum UpdateState { Idle, Checking, Current, Offline, Loading, Ready, Failed }
public sealed class UpdateException(string kind, Exception? inner = null) : Exception(kind, inner) { public string Kind => kind; } // Network, Damaged, Space

public static class AppVersion
{
    public static string Current { get; } = typeof(AppVersion).Assembly.GetName().Version!.ToString(3);
    // Only packages from the release page can replace themselves. A program built from the sources has another
    // signature or place, so there the button opens the release page.
#if OFFICIAL
    public static bool Official => true;
#else
    public static bool Official => false;
#endif
    public static bool Newer(string offered, string current) => Parse(offered) is { } a && Parse(current) is { } b && a > b;
    // At most 99 for the last two parts: the number Android compares is made from them, see Education.Mobile.csproj.
    private static Version? Parse(string text) => Regex.IsMatch(text, @"^\d{1,4}\.\d{1,2}\.\d{1,2}\z", RegexOptions.CultureInvariant) ? System.Version.Parse(text) : null;
}

public static class UpdateFeed
{
    public const string Releases = "https://github.com/ferzmaz/Education/releases";
    public const string Page = Releases + "/latest";
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEr55ZXZNOqMdK8h++QFZ94dydgGoogSzjeNO8HJKY7DJAUOCzPCnkZaOssNZgYxJ+ujjEPfuO1L4ujIU8+Bhbxw==";

    public static string Sign(UpdateInfo info, ECDsa key)
    {
        byte[] data = Encoding.UTF8.GetBytes(DataJson.Write(info));
        return DataJson.Write(new SignedUpdate(Convert.ToBase64String(data), Convert.ToBase64String(key.SignData(data, HashAlgorithmName.SHA256))));
    }
    // Throws Damaged for anything that was not signed with the key of this program.
    public static UpdateInfo Read(string text, string publicKey = PublicKey)
    {
        try
        {
            var envelope = DataJson.Read<SignedUpdate>(text); byte[] data = Convert.FromBase64String(envelope.Data);
            using var key = ECDsa.Create(); key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            if (!key.VerifyData(data, Convert.FromBase64String(envelope.Signature), HashAlgorithmName.SHA256)) throw new UpdateException("Damaged");
            var info = DataJson.Read<UpdateInfo>(Encoding.UTF8.GetString(data));
            foreach (var file in new[] { info.Windows, info.Android })
                if (!Regex.IsMatch(file.Name, @"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z") || !Regex.IsMatch(file.Sha256, @"^[0-9A-F]{64}\z") || file.Size is <= 0 or > 1024L * 1024 * 1024) throw new UpdateException("Damaged");
            return info;
        }
        catch (Exception ex) when (ex is not UpdateException) { throw new UpdateException("Damaged", ex); }
    }
}

// Used from the thread of the window only. Changed is raised there too.
public sealed class Updater(HttpClient http, string folder, Func<UpdateInfo, UpdateFile> package, string current, string? releases = null, string publicKey = UpdateFeed.PublicKey)
{
    private readonly string root = releases ?? UpdateFeed.Releases; private readonly TimeSpan stall = TimeSpan.FromSeconds(60);
    private bool busy; private int shown = -1; private Task? checking;
    public UpdateInfo? Available { get; private set; }
    public UpdateState State { get; private set; }
    public int Percent { get; private set; }
    public event Action? Changed;
    private void Set(UpdateState state) { State = state; Changed?.Invoke(); }

    // How long to wait before asking again. After a failure sooner: a computer that has just started may not be online yet.
    public TimeSpan Pause => State is UpdateState.Offline or UpdateState.Failed ? TimeSpan.FromMinutes(15) : TimeSpan.FromHours(6);
    // Quiet: a computer without internet is not an error. Whoever asks during a check waits for the same answer.
    public Task Check(CancellationToken stop = default) => checking is { IsCompleted: false } ? checking : checking = Look(stop);
    private async Task Look(CancellationToken stop)
    {
        if (busy) return; busy = true; var before = State; if (before != UpdateState.Ready) Set(UpdateState.Checking);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop); limit.CancelAfter(stall);
            using var answer = await http.GetAsync(root + "/latest/download/update.json", HttpCompletionOption.ResponseHeadersRead, limit.Token); answer.EnsureSuccessStatusCode();
            var info = UpdateFeed.Read(Encoding.UTF8.GetString(await Bytes(answer, 256 * 1024, limit.Token)), publicKey);
            Available = AppVersion.Newer(info.Version, current) ? info : null; Set(Available == null ? UpdateState.Current : UpdateState.Idle);
        }
        catch (UpdateException) { Set(UpdateState.Failed); throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { Set(UpdateState.Offline); }
        finally { busy = false; }
    }
    private static async Task<byte[]> Bytes(HttpResponseMessage answer, int most, CancellationToken stop)
    {
        await using var from = await answer.Content.ReadAsStreamAsync(stop); using var to = new MemoryStream(); var part = new byte[16 * 1024];
        for (int n; (n = await from.ReadAsync(part, stop)) > 0;) { if (to.Length + n > most) throw new UpdateException("Damaged"); to.Write(part, 0, n); }
        return to.ToArray();
    }

    // Returns the checked package of the version the learner agreed to, even if a newer one was found meanwhile.
    // Its name appears in the folder only when every byte is right.
    public async Task<string> Download(UpdateInfo info, CancellationToken stop = default)
    {
        if (checking is { IsCompleted: false } check) try { await check; } catch (UpdateException) { }
        if (busy) throw new UpdateException("Busy"); busy = true; var file = package(info); string done = Path.Combine(folder, file.Name), part = done + ".part";
        Percent = 0; shown = -1; Set(UpdateState.Loading);
        try
        {
            Directory.CreateDirectory(folder);
            foreach (string old in Directory.GetFiles(folder)) if (old != done) File.Delete(old);
            if (!await Right(done, file, stop))
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop); limit.CancelAfter(stall);
                using var answer = await http.GetAsync($"{root}/download/v{info.Version}/{file.Name}", HttpCompletionOption.ResponseHeadersRead, limit.Token); answer.EnsureSuccessStatusCode();
                await using (var from = await answer.Content.ReadAsStreamAsync(limit.Token))
                await using (var to = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, true))
                {
                    var bytes = new byte[128 * 1024]; long have = 0;
                    for (int n; (n = await from.ReadAsync(bytes, limit.Token)) > 0;)
                    {
                        limit.CancelAfter(stall); have += n; if (have > file.Size) throw new UpdateException("Damaged");
                        await to.WriteAsync(bytes.AsMemory(0, n), limit.Token); Percent = (int)(have * 100 / file.Size); if (Percent != shown) { shown = Percent; Changed?.Invoke(); }
                    }
                }
                if (!await Right(part, file, stop)) { File.Delete(part); throw new UpdateException("Damaged"); }
                File.Move(part, done, true);
            }
            Percent = 100; Set(UpdateState.Ready); return done;
        }
        catch (Exception ex)
        {
            Set(UpdateState.Failed);
            throw ex switch { UpdateException => ex, HttpRequestException or OperationCanceledException => new UpdateException("Network", ex), IOException io when (io.HResult & 0xFFFF) is 112 or 28 => new UpdateException("Space", ex), IOException => new UpdateException("Network", ex), _ => ex };
        }
        finally { busy = false; }
    }
    private static async Task<bool> Right(string path, UpdateFile file, CancellationToken stop)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != file.Size) return false;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, stop)) == file.Sha256;
    }
    // Packages of an update that is over.
    public void Clean() { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
}

// The message about a new version comes by itself, once for every version. The button stays until the update is done.
public sealed record UpdateMemory(string Told = "", bool Asked = false);
public sealed class UpdateNews(string file, Action<Exception>? log = null)
{
    private UpdateMemory memory = Read(file, log);
    public bool Fresh(UpdateInfo? info) => info != null && info.Version != memory.Told;
    public void Told(UpdateInfo info) => Save(memory with { Told = info.Version });
    // Android asks for the permission to show messages. The program raises that question by itself only once.
    public bool Asked => memory.Asked;
    public void MarkAsked() => Save(memory with { Asked = true });
    private void Save(UpdateMemory next) { memory = next; try { SafeFile.WriteJson(file, next); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log?.Invoke(ex); } }
    // A damaged file costs at most one repeated message.
    private static UpdateMemory Read(string file, Action<Exception>? log) { try { return SafeFile.ReadJson<UpdateMemory>(file, log) ?? new(); } catch (InvalidDataException) { return new(); } }
}
