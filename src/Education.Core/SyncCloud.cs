using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Education.Core;

// The second way between the devices: letters in a hidden folder of the learner's own Google Drive.
// The computer stays the one that joins the data. A phone leaves its state, the computer leaves the common result.
// Both may be read late, twice or never. Three rules keep that harmless:
//  - every request of a phone has a growing number, and the computer remembers the last one together with the data;
//  - a phone takes a letter only if it has not changed since the request or the state that letter continues;
//  - a state the computer did not issue is never taken for a common one, the learner is asked instead.
public sealed record CloudFile(string Id, string Name, string Version, string Modified);
public interface ICloudStore
{
    Task<List<CloudFile>> List(CancellationToken stop);
    Task<byte[]> Read(string id, CancellationToken stop);
    // Puts a new file in place of all earlier ones with this name. Readers see the old or the new one, never a part.
    // still: asked right before anything leaves this device. If it says no, nothing is sent.
    Task<string> Write(string name, byte[] data, CancellationToken stop, Func<bool>? still = null);
    Task Delete(string id, CancellationToken stop);
    // The same for every device that signed in to this account, and for no other account.
    Task<Guid> Account(CancellationToken stop);
}
public sealed class CloudException(string kind, Exception? inner = null) : Exception(kind, inner) { public string Kind => kind; } // SignIn, Full, Network, Refused

public static class CloudMail
{
    public const string Computer = "computer";
    public static string Phone(Guid device) => "phone-" + device.ToString("N");
    // Named after the computer too: a late reply of an earlier main computer cannot take the place of a present one.
    public static string For(Guid device, Guid hub) => $"for-{device:N}-{hub:N}";
    // Every disconnection of a phone is a file of its own and stays in the account. The phone has to know all of them, and it reads them only while the learner signs in.
    // None is ever changed or taken back, so writing one late or twice does no harm.
    public static string Gone(Guid device, Guid ticket) => $"gone-{device:N}-{ticket:N}";
    public static Dictionary<Guid, HashSet<Guid>> Marks(IEnumerable<CloudFile> files)
    {
        var all = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var part in files.Select(f => f.Name.Split('-')).Where(p => p.Length == 3 && p[0] == "gone")) if (Guid.TryParseExact(part[1], "N", out var id) && Guid.TryParseExact(part[2], "N", out var ticket)) { if (!all.TryGetValue(id, out var of)) all[id] = of = []; of.Add(ticket); }
        return all;
    }
    public static CloudFile? Last(IEnumerable<CloudFile> files, string name) => files.Where(f => f.Name == name).OrderByDescending(f => f.Modified, StringComparer.Ordinal).ThenByDescending(f => f.Id, StringComparer.Ordinal).FirstOrDefault();
    // A checksum in front: a damaged letter is never opened.
    public static byte[] Seal<T>(T value) { var body = Encoding.UTF8.GetBytes(DataJson.Write(value)); return [.. SHA256.HashData(body), .. body]; }
    public static T Open<T>(byte[] data)
    {
        if (data.Length < 33 || !SHA256.HashData(data.AsSpan(32)).AsSpan().SequenceEqual(data.AsSpan(0, 32))) throw new CloudException("Damaged");
        return DataJson.Read<T>(Encoding.UTF8.GetString(data, 32, data.Length - 32));
    }
}
// Generation: changes when the computer goes back to an old copy.
public sealed class CloudComputer { public Guid Generation { get; set; } public Guid Hub { get; set; } public string Name { get; set; } = ""; }
public sealed class CloudCall
{
    public Guid Device { get; set; }
    public string Name { get; set; } = "";
    public Guid Hub { get; set; } // The computer it is meant for. Empty: no computer was there yet, and the phone has to send it again to a certain one.
    public List<Guid> Tickets { get; set; } = []; // The disconnections that were there while the learner signed in on this phone.
    public SyncRequest Request { get; set; } = new();
}

public sealed class GoogleStore(HttpClient http, Func<bool, CancellationToken, Task<string>> token, string api = "https://www.googleapis.com") : ICloudStore
{
    private const int Small = 4 * 1024 * 1024;
    private async Task<HttpResponseMessage> Send(Func<HttpRequestMessage> make, CancellationToken stop)
    {
        for (int turn = 0; ; turn++)
        {
            HttpResponseMessage answer;
            try { string pass = await token(turn > 0, stop); using var ask = make(); ask.Headers.Authorization = new("Bearer", pass); answer = await http.SendAsync(ask, stop); }
            catch (HttpRequestException ex) { throw new CloudException("Network", ex); }
            catch (OperationCanceledException ex) when (!stop.IsCancellationRequested) { throw new CloudException("Network", ex); }
            if (answer.IsSuccessStatusCode || answer.StatusCode == HttpStatusCode.PermanentRedirect) return answer;
            using (answer)
            {
                if (answer.StatusCode == HttpStatusCode.Unauthorized) { if (turn == 0) continue; throw new CloudException("SignIn"); }
                string text = await answer.Content.ReadAsStringAsync(stop); if (answer.StatusCode == HttpStatusCode.NotFound) throw new CloudException("Gone");
                if (text.Contains("storageQuotaExceeded")) throw new CloudException("Full");
                if ((int)answer.StatusCode >= 500 || answer.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || text.Contains("ateLimitExceeded")) throw new CloudException("Network");
                if (text.Contains("insufficientPermissions") || text.Contains("ACCESS_TOKEN_SCOPE_INSUFFICIENT")) throw new CloudException("SignIn");
                throw new CloudException("Refused", new HttpRequestException((int)answer.StatusCode + " " + text[..Math.Min(text.Length, 600)]));
            }
        }
    }
    public async Task<List<CloudFile>> List(CancellationToken stop)
    {
        var all = new List<CloudFile>(); string page = "";
        do
        {
            string url = $"{api}/drive/v3/files?spaces=appDataFolder&pageSize=1000&fields=nextPageToken,files(id,name,md5Checksum,modifiedTime)" + (page.Length > 0 ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            using var answer = await Send(() => new(HttpMethod.Get, url), stop); using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(stop));
            foreach (var f in json.RootElement.GetProperty("files").EnumerateArray()) { string Text(string n) => f.TryGetProperty(n, out var v) ? v.GetString() ?? "" : ""; all.Add(new(Text("id"), Text("name"), Text("id") + Text("md5Checksum"), Text("modifiedTime"))); }
            page = json.RootElement.TryGetProperty("nextPageToken", out var next) ? next.GetString() ?? "" : "";
        } while (page.Length > 0);
        return all;
    }
    public async Task<byte[]> Read(string id, CancellationToken stop) { using var answer = await Send(() => new(HttpMethod.Get, $"{api}/drive/v3/files/{Uri.EscapeDataString(id)}?alt=media"), stop); return await answer.Content.ReadAsByteArrayAsync(stop); }
    // A new file instead of a new version: Drive would keep the old versions and count them against the learner's space.
    public async Task<string> Write(string name, byte[] data, CancellationToken stop, Func<bool>? still = null)
    {
        void Ask() { if (still?.Invoke() == false) throw new CloudException("Stopped"); }
        string id; async Task<string> Id(HttpResponseMessage m) { using var json = JsonDocument.Parse(await m.Content.ReadAsStringAsync(stop)); return json.RootElement.GetProperty("id").GetString()!; }
        var old = (await List(stop)).Where(f => f.Name == name).ToList(); string about = JsonSerializer.Serialize(new { name, parents = new[] { "appDataFolder" } });
        if (data.Length <= Small)
        {
            using var made = await Send(() =>
            {
                Ask(); var meta = new StringContent(about, Encoding.UTF8, "application/json"); var body = new ByteArrayContent(data); body.Headers.ContentType = new("application/octet-stream");
                return new(HttpMethod.Post, $"{api}/upload/drive/v3/files?uploadType=multipart&fields=id") { Content = new MultipartContent("related") { meta, body } };
            }, stop); id = await Id(made);
        }
        else
        {
            using var begin = await Send(() => new(HttpMethod.Post, $"{api}/upload/drive/v3/files?uploadType=resumable&fields=id") { Content = new StringContent(about, Encoding.UTF8, "application/json") }, stop); var place = begin.Headers.Location ?? throw new CloudException("Refused");
            using var made = await Send(() => { Ask(); return new(HttpMethod.Put, place) { Content = new ByteArrayContent(data) }; }, stop); if (!made.IsSuccessStatusCode) throw new CloudException("Network"); id = await Id(made);
        }
        foreach (var f in old) await Delete(f.Id, stop); return id;
    }
    public async Task Delete(string id, CancellationToken stop) { try { using var _ = await Send(() => new(HttpMethod.Delete, $"{api}/drive/v3/files/{Uri.EscapeDataString(id)}"), stop); } catch (CloudException ex) when (ex.Kind == "Gone") { } }
    // The address only tells the learner which account is in use. The number is Google's own for this user.
    public async Task<string> Address(CancellationToken stop) { using var json = await About(stop); return json.RootElement.GetProperty("user").TryGetProperty("emailAddress", out var a) ? a.GetString() ?? "" : ""; }
    private Guid number;
    public async Task<Guid> Account(CancellationToken stop)
    {
        if (number != Guid.Empty) return number; using var json = await About(stop); if (!json.RootElement.GetProperty("user").TryGetProperty("permissionId", out var id) || id.GetString() is not { Length: > 0 } text) throw new CloudException("Refused");
        return number = new(SHA256.HashData(Encoding.UTF8.GetBytes("education " + text)).AsSpan(0, 16));
    }
    private async Task<JsonDocument> About(CancellationToken stop) { using var answer = await Send(() => new(HttpMethod.Get, $"{api}/drive/v3/about?fields=user(emailAddress,permissionId)"), stop); return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(stop)); }
}

public enum CloudState { Off, Idle, Working, Done, Offline, SignIn, Other, Full, Failed }
// The computer's side: takes letters of the phones and leaves the common state for each of them.
public sealed class CloudHost(ICloudStore store, SyncHostSettings settings, Action save, Func<Guid, SyncRequest, Task<SyncReply>> exchange, Func<Guid, Task<SyncMail?>> mail, Func<Guid, long> order, Func<string> tag, Func<long> now, Func<Guid, SyncNear?> near, Func<Guid> generation)
{
    private readonly SemaphoreSlim busy = new(1); private readonly Dictionary<Guid, (string Version, long Order)> seen = []; private readonly Dictionary<Guid, string> left = []; private readonly Dictionary<Guid, string> bad = []; private readonly Dictionary<Guid, (long Order, string Error)> failed = [];
    public CloudState State { get; private set; } = CloudState.Idle;
    public string OtherName { get; private set; } = "";
    public Action<Exception>? Log { get; set; }
    public event Action? Changed;
    public bool Took { get; private set; } // The last turn brought something.
    private void Set(CloudState state) { if (State == state) return; State = state; Changed?.Invoke(); }

    // takeOver: this computer becomes the one all phones exchange with.
    public async Task<bool> Turn(bool takeOver = false, bool hurry = false, CancellationToken stop = default)
    {
        await busy.WaitAsync(stop); Took = false;
        try
        {
            var files = await store.List(stop); var sign = CloudMail.Last(files, CloudMail.Computer); CloudComputer? there = null;
            if (sign != null) try { there = CloudMail.Open<CloudComputer>(await store.Read(sign.Id, stop)); } catch (Exception ex) when (ex is JsonException or CloudException { Kind: "Damaged" }) { Log?.Invoke(ex); }
            var account = await store.Account(stop);
            var gone = await Gone(files, account, stop); if (settings.EndGone(gone, account)) Changed?.Invoke(); save();
            if (there != null && there.Hub != settings.HubId && !takeOver)
            {
                // Disconnections are now made on the other computer. What came through the account ends here; a pairing by code stays.
                if (settings.DropCloud()) { save(); seen.Clear(); left.Clear(); Changed?.Invoke(); }
                OtherName = there.Name; Set(CloudState.Other); return false; }
            if (account != settings.CloudAccount) { settings.DropCloud(); seen.Clear(); left.Clear(); bad.Clear(); settings.CloudAccount = account; save(); }
            if (there?.Hub != settings.HubId) { lock (settings) foreach (var d in settings.Devices) d.Left = ""; left.Clear(); }
            var present = generation();
            if (there?.Hub != settings.HubId || there.Generation != present) await store.Write(CloudMail.Computer, CloudMail.Seal(new CloudComputer { Generation = present, Hub = settings.HubId, Name = Environment.MachineName }), stop);
            foreach (var f in files.Where(f => f.Name.StartsWith("for-") && !f.Name.EndsWith(settings.HubId.ToString("N")))) await store.Delete(f.Id, stop); // Of an earlier main computer.
            foreach (string name in files.Select(f => f.Name).Where(n => n.StartsWith("phone-")).Distinct().ToList()) if (Guid.TryParseExact(name["phone-".Length..], "N", out var id)) await Take(id, CloudMail.Last(files, name)!, gone, stop);
            foreach (var device in Phones()) await Leave(device, CloudMail.Last(files, CloudMail.For(device.Id, settings.HubId))?.Id == device.LeftFile, hurry, stop);
            Set(CloudState.Done); return true;
        }
        catch (CloudException ex) { if (ex.Kind is not ("Network" or "Gone")) Log?.Invoke(ex); Set(ex.Kind switch { "SignIn" => CloudState.SignIn, "Full" => CloudState.Full, "Network" or "Gone" => CloudState.Offline, _ => CloudState.Failed }); return false; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { Log?.Invoke(ex); Set(CloudState.Failed); return false; }
        finally { busy.Release(); }
    }
    private List<SyncDevice> Phones() { lock (settings) return settings.Devices.Where(d => d.Cloud).ToList(); }
    // Marks of disconnected phones. A disconnection made here goes into the account first; until then it holds here.
    private async Task<Dictionary<Guid, HashSet<Guid>>> Gone(List<CloudFile> files, Guid account, CancellationToken stop)
    {
        var gone = CloudMail.Marks(files); List<SyncRemoval> here; lock (settings) here = settings.Removed.Where(r => r.Account == Guid.Empty || r.Account == account).ToList(); // Others were made in another account and wait for it.
        foreach (var what in here)
        {
            if (!gone.TryGetValue(what.Device, out var of)) gone[what.Device] = of = [];
            if (of.Add(what.Ticket)) await store.Write(CloudMail.Gone(what.Device, what.Ticket), [1], stop);
            if (!what.Kept) { what.Kept = true; what.Account = account; save(); }
        }
        return gone;
    }
    private async Task Take(Guid id, CloudFile file, Dictionary<Guid, HashSet<Guid>> gone, CancellationToken stop)
    {
        // A computer that was brought back to an old copy takes the last request again.
        if (seen.TryGetValue(id, out var last) && last.Version == file.Version && last.Order <= order(id)) return; CloudCall call;
        try { call = CloudMail.Open<CloudCall>(await store.Read(file.Id, stop)); if (call.Device != id) throw new CloudException("Damaged"); if (call.Hub == Guid.Empty) throw new CloudException("NoAddress"); }
        catch (CloudException ex) when (ex.Kind == "Gone") { return; } // Replaced meanwhile: the next turn reads the new one.
        catch (Exception ex) when (ex is JsonException or CloudException { Kind: "Damaged" or "NoAddress" }) 
        {
            if (ex is not CloudException { Kind: "NoAddress" }) Log?.Invoke(ex); bad[id] = file.Id; bool known; lock (settings) known = settings.Devices.Any(d => d.Id == id && d.Cloud);
            if (!known) await Write(id, new() { Bad = file.Id, Generation = generation() }, stop); seen[id] = (file.Version, 0); return; // The phone sends it again. A known one learns it with its next letter.
        }
        if (gone.TryGetValue(id, out var tickets) && !tickets.IsSubsetOf(call.Tickets)) { seen[id] = (file.Version, 0); return; } // The phone finds the mark itself.
        if (settings.Ending(id)) return; // Disconnected this moment.
        call.Request.Letter = true; call.Request.Foreign = call.Hub != settings.HubId;
        if (call.Request.Order > order(id))
        {
            try { await exchange(id, call.Request); Took = true; }
            catch (RuleException ex) 
            {
                Log?.Invoke(ex); failed[id] = (call.Request.Order, ex.Message); bool known; lock (settings) known = settings.Devices.Any(d => d.Id == id && d.Cloud);
                if (!known) await Write(id, new() { Order = call.Request.Order, Error = ex.Message, Generation = generation() }, stop); seen[id] = (file.Version, 0); return;
            } // The phone keeps everything and says so.
        }
        bad.Remove(id); failed.Remove(id);
        lock (settings)
        {
            if (settings.Ending(id)) return; // Disconnected this moment.
            var device = settings.Devices.FirstOrDefault(d => d.Id == id); if (device == null) settings.Devices.Add(device = new() { Id = id, PairedAt = now() });
            if (call.Name.Trim() is { Length: > 0 } n) device.Name = n[..Math.Min(n.Length, 60)]; else if (device.Name.Length == 0) device.Name = "Phone"; device.Cloud = true; device.Tickets = call.Tickets; device.LastAt = Math.Max(device.LastAt, DateTimeOffset.TryParse(file.Modified, out var at) ? at.ToUnixTimeMilliseconds() : now());
        }
        save(); seen[id] = (file.Version, call.Request.Order); Changed?.Invoke();
    }
    private bool Belongs(SyncDevice device) { lock (settings) return settings.Devices.Contains(device) && !settings.Ending(device.Id); }
    private async Task Leave(SyncDevice device, bool exists, bool hurry, CancellationToken stop)
    {
        var id = device.Id; if (!hurry && now() - device.NearAt < 60_000) return; // It is at home and gets everything directly.
        if (!Belongs(device)) return;
        // Letters are made only when something is new: the data, a request or the way home.
        var way = near(id); string mark = tag() + "|" + order(id) + "|" + way?.Key + way?.Address + way?.Port + "|" + bad.GetValueOrDefault(id) + "|" + failed.GetValueOrDefault(id); if (exists && left.GetValueOrDefault(id) == mark) return;
        var letter = failed.TryGetValue(id, out var fault) ? new() { Order = fault.Order, Error = fault.Error, Generation = generation() } : await mail(id); if (letter == null) return; letter.Near = way; letter.Bad = bad.GetValueOrDefault(id) ?? ""; string face = $"{letter.Order}|{letter.Status}|{letter.Base}|{way?.Address}|{way?.Port}|{letter.Bad}|{letter.Error}|{letter.Generation}";
        if (!exists || device.Left != face) { try { device.LeftFile = await Write(id, letter, stop, () => Belongs(device)); } catch (CloudException ex) when (ex.Kind == "Stopped") { return; } device.Left = face; save(); }
        left[id] = mark;
    }
    private Task<string> Write(Guid id, SyncMail letter, CancellationToken stop, Func<bool>? still = null) { letter.Hub = settings.HubId; letter.Name = Environment.MachineName; return store.Write(CloudMail.For(id, settings.HubId), CloudMail.Seal(letter), stop, still); }
    public bool Behind => Phones().Any(d => !(left.GetValueOrDefault(d.Id) ?? "").StartsWith(tag() + "|"));
    public void Forget(Guid device) { seen.Remove(device); left.Remove(device); bad.Remove(device); failed.Remove(device); }
    // Disconnected here, but the account does not know it yet.
    public bool Telling { get { lock (settings) return settings.Removed.Any(r => !r.Kept && (r.Account == Guid.Empty || r.Account == settings.CloudAccount)); } }
}
