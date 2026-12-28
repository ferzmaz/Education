using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Education.Core;

// Direct connection between the computer and the phone inside the home network.
// Everything is encrypted with AES-256-GCM. The key of a device is created while pairing, under a one-time
// code from the computer's screen. The computer opens each connection with a random challenge that is part of
// every encrypted packet, so a recorded conversation cannot be replayed.
public sealed class SyncDevice
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
    public long PairedAt { get; set; }
    public long LastAt { get; set; }
    public bool Cloud { get; set; } // Also comes through the account.
    public string Left { get; set; } = ""; // The last letter for it.
    public string LeftFile { get; set; } = "";
    public List<Guid> Tickets { get; set; } = []; // The disconnections the phone knew in its last letter.
    public string CloudKey { get; set; } = ""; // For the home network too, but handed over through the account. The key made by a code never goes there.
    [System.Text.Json.Serialization.JsonIgnore] public long NearAt { get; set; } // The last direct exchange.
}
// Ticket: what a new sign-in on the phone has to return. Kept: it is written in the account.
public sealed class SyncRemoval { public Guid Device { get; set; } public Guid Ticket { get; set; } public bool Kept { get; set; } public Guid Account { get; set; } }
public sealed class SyncHostSettings
{
    public bool Cloud { get; set; }
    public string Account { get; set; } = "";
    // Ends everything that came through the account. A pairing by code stays.
    public bool DropCloud()
    {
        lock (this)
        {
            bool any = Devices.Any(d => d.Cloud || d.CloudKey.Length > 0); foreach (var d in Devices) { d.Cloud = false; d.Left = d.CloudKey = ""; }
            return Devices.RemoveAll(d => d.Key.Length == 0 && d.CloudKey.Length == 0) > 0 || any;
        }
    }
    // A disconnection seen for the first time ends every way of that phone, unless it has signed in since. A code made afterwards stays.
    public bool EndGone(Dictionary<Guid, HashSet<Guid>> gone, Guid account)
    {
        lock (this)
        {
            bool any = false;
            foreach (var (id, tickets) in gone)
            {
                var first = tickets.Where(t => !Removed.Any(r => r.Device == id && r.Ticket == t)).ToList(); Removed.AddRange(first.Select(t => new SyncRemoval { Device = id, Ticket = t, Kept = true, Account = account }));
                foreach (var d in Devices.Where(d => d.Id == id && !tickets.IsSubsetOf(d.Tickets)))
                {
                    if (d.Cloud || d.CloudKey.Length > 0) { any = true; d.Cloud = false; d.Left = d.CloudKey = ""; }
                    if (d.Key.Length > 0 && first.Any(t => !d.Tickets.Contains(t))) { any = true; d.Key = ""; }
                }
            }
            return Devices.RemoveAll(d => d.Key.Length == 0 && d.CloudKey.Length == 0 && gone.TryGetValue(d.Id, out var of) && !of.IsSubsetOf(d.Tickets)) > 0 || any;
        }
    }
    public bool Ending(Guid device) { lock (this) return Removed.Any(r => r.Device == device && !r.Kept && (r.Account == Guid.Empty || r.Account == CloudAccount)); } // Disconnected here, not yet in the account.
    public Guid Permission { get; set; } // The sign-in under which the phones marked with Cloud are known.
    public Guid CloudAccount { get; set; } // The folder in which the phones marked with Cloud are known.
    public void Disconnect(Guid device) { lock (this) Removed.Add(new() { Device = device, Ticket = Guid.NewGuid(), Account = CloudAccount }); }
    public List<SyncRemoval> Removed { get; set; } = []; // Phones the learner disconnected. Only a new sign-in with Google ends it, a code for the home network does not.
    public Guid HubId { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; }
    public int Port { get; set; } = SyncWire.DefaultPort;
    public List<SyncDevice> Devices { get; set; } = [];
}
public sealed class SyncCall
{
    public string Op { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid Device { get; set; }
    public SyncRequest? Request { get; set; }
}
public sealed class SyncAnswer
{
    public string Error { get; set; } = "";
    public string Tag { get; set; } = "";
    public long Time { get; set; }
    public string Name { get; set; } = "";
    public Guid Hub { get; set; }
    public string Key { get; set; } = "";
    public SyncReply? Reply { get; set; }
}

public static class SyncWire
{
    public const int DefaultPort = 47815;
    internal const byte Pair = 1, Call = 2; internal const int Header = 25, Limit = 96 * 1024 * 1024, PairLimit = 4096;
    internal static readonly byte[] Magic = "EDU1"u8.ToArray(); internal static readonly byte[] Ask = "EDU1?"u8.ToArray(); internal static readonly byte[] Here = "EDU1!"u8.ToArray();
    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // Without look-alikes.

    public static string NewCode() => RandomNumberGenerator.GetString(Letters, 12);
    public static string ShowCode(string code) => string.Join('-', code.Chunk(4).Select(c => new string(c)));
    public static string CleanCode(string text) => new(text.ToUpperInvariant().Where(Letters.Contains).ToArray());
    internal static byte[] CodeKey(string code, Guid hub) => Rfc2898DeriveBytes.Pbkdf2(Encoding.ASCII.GetBytes(code), hub.ToByteArray(), 200_000, HashAlgorithmName.SHA256, 32);

    public static string Link(Guid hub, IEnumerable<string> addresses, int port, string code) => $"education://pair?h={hub:N}&a={string.Join(',', addresses)}&p={port}&c={code}";
    public static (Guid Hub, string[] Addresses, int Port, string Code)? ReadLink(string text)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != "education") return null;
        var q = uri.Query.TrimStart('?').Split('&').Select(x => x.Split('=', 2)).Where(x => x.Length == 2).GroupBy(x => x[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
        return Guid.TryParse(q.GetValueOrDefault("h"), out var hub) && int.TryParse(q.GetValueOrDefault("p"), out int port) && port is > 0 and < 65536 && CleanCode(q.GetValueOrDefault("c", "")) is { Length: 12 } code
            ? (hub, q.GetValueOrDefault("a", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(a => IPAddress.TryParse(a, out var ip) && IsHome(ip)).ToArray(), port, code) : null;
    }

    // Only ordinary home networks. Virtual networks such as Radmin VPN (26.x) are refused.
    public static bool IsHome(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4(); if (address.AddressFamily != AddressFamily.InterNetwork) return false; var b = address.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 169 && b[1] == 254;
    }
    // The same network this device is in right now, not one behind a router or a tunnel.
    public static bool IsNear(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4(); if (!IsHome(address)) return false; if (IPAddress.IsLoopback(address)) return true; var networks = Networks(); return networks.Count == 0 || networks.Any(n => Inside(n, address));
    }
    internal static bool Inside((IPAddress Address, IPAddress Mask) network, IPAddress address)
    { var there = address.GetAddressBytes(); var here = network.Address.GetAddressBytes(); var mask = network.Mask?.GetAddressBytes() ?? [255, 255, 255, 0]; return Enumerable.Range(0, 4).All(i => (here[i] & mask[i]) == (there[i] & mask[i])); }
    public static List<(IPAddress Address, IPAddress Mask)> Networks()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)).Select(n => n.GetIPProperties())
                .OrderByDescending(p => { try { return p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork); } catch (Exception) { return false; } }) // Android hides the routes.
                .SelectMany(p => p.UnicastAddresses).Where(a => IsHome(a.Address) && !IPAddress.IsLoopback(a.Address)).Select(a => (a.Address, a.IPv4Mask)).ToList();
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or UnauthorizedAccessException or IOException) { return []; }
    }

    internal static byte[] Seal(byte[] key, byte[] context, byte[] plain)
    {
        var data = new byte[12 + plain.Length + 16]; RandomNumberGenerator.Fill(data.AsSpan(0, 12)); using var aes = new AesGcm(key, 16);
        aes.Encrypt(data.AsSpan(0, 12), plain, data.AsSpan(12, plain.Length), data.AsSpan(12 + plain.Length), context); return data;
    }
    internal static byte[] Open(byte[] key, byte[] context, byte[] data)
    {
        if (data.Length < 28) throw new CryptographicException("Short packet"); var plain = new byte[data.Length - 28]; using var aes = new AesGcm(key, 16);
        aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(12, plain.Length), data.AsSpan(12 + plain.Length), plain, context); return plain;
    }
    internal static byte[] Context(byte kind, Guid device, byte[] challenge, char side) => [.. Magic, kind, .. device.ToByteArray(), .. challenge, (byte)side];
    internal static async Task<byte[]> Read(Stream s, int count, CancellationToken stop)
    {
        // The buffer grows with what really arrives, not with what a packet claims.
        if (count <= 65536) { var all = new byte[count]; await s.ReadExactlyAsync(all, stop); return all; }
        using var buffer = new MemoryStream(); var part = new byte[65536];
        while (buffer.Length < count) { int n = await s.ReadAsync(part.AsMemory(0, (int)Math.Min(part.Length, count - buffer.Length)), stop); if (n == 0) throw new EndOfStreamException(); buffer.Write(part, 0, n); }
        return buffer.ToArray();
    }
    internal static async Task Send(Stream s, byte[] head, byte[] body, CancellationToken stop)
    { var length = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(length, body.Length); await s.WriteAsync((byte[])[.. head, .. length], stop); await s.WriteAsync(body, stop); await s.FlushAsync(stop); }
}

// The computer's side. It only listens while synchronization is switched on.
public sealed class SyncHost(SyncHostSettings settings, Action save, Func<Guid, SyncRequest, Task<SyncReply>> exchange, Func<string> tag, Func<long> now) : IDisposable
{
    private TcpListener? listener; private UdpClient? finder; private CancellationTokenSource? stop; private readonly SemaphoreSlim places = new(6); private readonly SemaphoreSlim work = new(1); private readonly object gate = settings; // The list of phones is shared with the account.
    private readonly Dictionary<Guid, (Guid Base, byte[] Data)> commons = []; // Sent ahead of an exchange that needs it. Used one at a time, see Handle.
    private string? code; private byte[]? codeKey; private long codeUntil; private int codeFailures;
    public event Action? Changed;
    public Action<Exception>? Log { get; set; }
    public bool Running => listener != null;
    public int Port => settings.Port;
    public string? Code { get { lock (gate) return code != null && now() < codeUntil ? code : null; } }

    public void Start()
    {
        if (listener != null) return; var l = new TcpListener(IPAddress.Any, settings.Port); l.Start(8); settings.Port = ((IPEndPoint)l.LocalEndpoint).Port;
        listener = l; stop = new(); _ = Accept(l, stop.Token);
        try { finder = new UdpClient(new IPEndPoint(IPAddress.Any, settings.Port)); _ = Answer(finder, stop.Token); } catch (SocketException ex) { Log?.Invoke(ex); }
    }
    public void Stop() { stop?.Cancel(); listener?.Stop(); finder?.Dispose(); listener = null; finder = null; CloseCode(); }
    public void Dispose() => Stop();
    public string OpenCode()
    {
        var fresh = SyncWire.NewCode(); var key = SyncWire.CodeKey(fresh, settings.HubId); lock (gate) { code = fresh; codeKey = key; codeUntil = now() + 10 * 60000; codeFailures = 0; }
        Changed?.Invoke(); return fresh;
    }
    public void CloseCode() { lock (gate) { code = null; codeKey = null; } }
    public string Link() => SyncWire.Link(settings.HubId, SyncWire.Networks().Select(n => n.Address.ToString()).Distinct().Take(4), settings.Port, Code ?? OpenCode());
    // The key may have ended while its request was still arriving.
    public bool Allows(Guid device, byte[]? key = null) { lock (gate) return settings.Devices.FirstOrDefault(d => d.Id == device) is { } d && Keys(d).Any(k => key == null || k == Convert.ToBase64String(key)); }
    private static IEnumerable<string> Keys(SyncDevice d) => new[] { d.Key, d.CloudKey }.Where(k => k.Length > 0);
    public void Remove(Guid device) { lock (gate) settings.Devices.RemoveAll(d => d.Id == device); save(); Changed?.Invoke(); }

    private async Task Answer(UdpClient udp, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
            try
            {
                var got = await udp.ReceiveAsync(token); var b = got.Buffer; if (!SyncWire.IsNear(got.RemoteEndPoint.Address) || b.Length != 21 || !b.AsSpan(0, 5).SequenceEqual(SyncWire.Ask)) continue;
                var wanted = new Guid(b.AsSpan(5, 16)); if (wanted != settings.HubId && !(wanted == Guid.Empty && Code != null)) continue;
                var port = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(port, (ushort)settings.Port); await udp.SendAsync((byte[])[.. SyncWire.Here, .. settings.HubId.ToByteArray(), .. port], got.RemoteEndPoint, token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { await Task.Delay(200); }
    }
    private async Task Accept(TcpListener l, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
            try { var client = await l.AcceptTcpClientAsync(token); if (client.Client.RemoteEndPoint is not IPEndPoint from || !SyncWire.IsNear(from.Address) || !places.Wait(0)) { client.Dispose(); continue; } _ = Serve(client, token); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { if (token.IsCancellationRequested) return; await Task.Delay(200); }
    }
    private async Task Serve(TcpClient client, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token); limit.CancelAfter(TimeSpan.FromSeconds(30)); var end = limit.Token;
        try
        {
            using (client)
            {
                client.NoDelay = true; var s = client.GetStream(); var challenge = RandomNumberGenerator.GetBytes(16); await s.WriteAsync(challenge, end);
                var head = await SyncWire.Read(s, SyncWire.Header, end); byte kind = head[4]; var id = new Guid(head.AsSpan(5, 16)); int length = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(21));
                if (!head.AsSpan(0, 4).SequenceEqual(SyncWire.Magic) || length < 28 || length > (kind == SyncWire.Pair ? SyncWire.PairLimit : SyncWire.Limit)) return;
                List<byte[]> keys; lock (gate) keys = kind == SyncWire.Call ? settings.Devices.FirstOrDefault(d => d.Id == id) is { } known ? Keys(known).Select(Convert.FromBase64String).ToList() : [] : kind == SyncWire.Pair && Code != null && codeKey != null ? [codeKey] : [];
                // Closing with unread data would cut off the refusal, and the phone would take the computer for switched off.
                if (keys.Count == 0) { if (length <= 65536) await SyncWire.Read(s, length, end); await s.WriteAsync(new byte[4], end); return; }
                byte[]? plain = null, key = null; var body = await SyncWire.Read(s, length, end);
                foreach (var k in keys) try { plain = SyncWire.Open(k, SyncWire.Context(kind, id, challenge, 'C'), body); key = k; break; } catch (CryptographicException) { }
                if (plain == null || key == null)
                {
                    if (kind == SyncWire.Pair) lock (gate) if (++codeFailures >= 5) { code = null; codeKey = null; }
                    await s.WriteAsync(new byte[4], end); return;
                }
                var call = DataJson.Read<SyncCall>(Encoding.UTF8.GetString(plain)); SyncAnswer answer;
                if (kind == SyncWire.Pair) { answer = Register(id, call, key); if (answer.Key.Length == 0) { await s.WriteAsync(new byte[4], end); return; } } else { answer = await Handle(id, call, key); }
                var reply = SyncWire.Seal(key, SyncWire.Context(kind, id, challenge, 'S'), Encoding.UTF8.GetBytes(DataJson.Write(answer))); Task sending;
                lock (gate) sending = kind == SyncWire.Pair || Allows(id, key) ? SyncWire.Send(s, [], reply, end) : s.WriteAsync(new byte[4], end).AsTask(); // It starts before a disconnection or not at all.
                await sending;
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        catch (Exception ex) { Log?.Invoke(ex); }
        finally { places.Release(); }
    }
    private SyncAnswer Register(Guid id, SyncCall call, byte[] used)
    {
        var device = new SyncDevice { Id = id, Name = call.Name.Trim() is { Length: > 0 } n ? n[..Math.Min(n.Length, 60)] : "Phone", Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), PairedAt = now() };
        lock (gate) { if (Code == null || codeKey != used || id == Guid.Empty) return new(); code = null; codeKey = null; if (settings.Devices.FirstOrDefault(d => d.Id == id) is { } before) { device.Cloud = before.Cloud; device.Left = before.Left; device.LeftFile = before.LeftFile; device.Tickets = before.Tickets; device.CloudKey = before.CloudKey; } settings.Devices.RemoveAll(d => d.Id == id); settings.Devices.Add(device); }
        save(); Changed?.Invoke(); return new() { Hub = settings.HubId, Name = Environment.MachineName, Key = device.Key, Time = now() };
    }
    private async Task<SyncAnswer> Handle(Guid id, SyncCall call, byte[] key)
    {
        await work.WaitAsync();
        try
        {
            if (!Allows(id, key)) return new();
            var answer = new SyncAnswer { Hub = settings.HubId, Name = Environment.MachineName };
            if (call.Op == "common" && call.Request is { Base: { } from, Common: { } data }) { commons[id] = (from, data); answer.Tag = tag(); }
            else if (call.Op == "exchange" && call.Request != null) { if (commons.Remove(id, out var held) && call.Request.Common == null && held.Base == call.Request.Base) call.Request.Common = held.Data; answer.Reply = await exchange(id, call.Request); answer.Tag = answer.Reply.Tag; }
            else answer.Tag = tag();
            lock (gate) if (settings.Devices.FirstOrDefault(d => d.Id == id) is { } device) { device.LastAt = device.NearAt = now(); if (call.Name.Length > 0) device.Name = call.Name[..Math.Min(call.Name.Length, 60)]; }
            if (call.Op == "exchange") save(); Changed?.Invoke(); answer.Time = now(); return answer;
        }
        catch (RuleException ex) { return new() { Error = ex.Message, Time = now() }; }
        catch (Exception ex) { Log?.Invoke(ex); return new() { Error = "Internal", Time = now() }; }
        finally { work.Release(); }
    }
}

// Waiting: the letter is in the account, the computer has not taken it yet. SignIn: the account asks to sign in again.
public enum SyncState { Off, Idle, Working, Done, Offline, Denied, Choice, Failed, Waiting, SignIn, Full }
public sealed class SyncLinkSettings
{
    public Guid Device { get; set; } = Guid.NewGuid();
    public Guid Hub { get; set; }
    public string HubName { get; set; } = "";
    public string Key { get; set; } = "";
    public string Address { get; set; } = "";
    public int Port { get; set; } = SyncWire.DefaultPort;
    public long LastAt { get; set; }
    public bool Cloud { get; set; }
    public string Account { get; set; } = "";
    public long Order { get; set; } // The last request, sent either way.
    public string Print { get; set; } = ""; // What this phone held at that request, or when it last took a common state.
    public bool Sent { get; set; } // The request has certainly left.
    public bool Taken { get; set; } // A common state was taken after it.
    public string Choice { get; set; } = ""; // "join" or "take", until it is answered.
    public long CloudOrder { get; set; } // The last request that was put into the account.
    public string CloudFile { get; set; } = "";
    public bool Fresh { get; set; } // Signed in and nothing was sent since: earlier letters do not count.
    public bool KeyByCode { get; set; } = true; // The account does not replace it. False: it came from the account, or the computer refused it.
    public string Drafts { get; set; } = ""; // The half-typed answers when the learner agreed to take everything from the computer.
    public Guid? Asked { get; set; } // The last question of the computer.
    public Guid? Base { get; set; } // The agreement the last request was made from.
    public List<Guid> Tickets { get; set; } = []; // The disconnections known at the last sign-in.
}

// The phone's side: finds the computer, asks whether anything is new and exchanges only then.
public sealed class SyncAgent(Engine engine, SyncLinkSettings settings, Action save, string deviceName, Func<Func<object?>, Task<object?>> onEngine, ICloudStore? cloud = null, Func<bool>? atHome = null)
{
    private readonly SemaphoreSlim busy = new(1); private string hubTag = ""; private long sentChanges = -1, searchedAt; private int failures; private CancellationTokenSource session = new(); private (string Print, Guid? Base) approved;
    public SyncState State { get; private set; } = settings.Key.Length > 0 || settings.Cloud ? SyncState.Idle : SyncState.Off;
    public string Error { get; private set; } = "";
    public long Skew { get; private set; }
    public bool Paired => Direct || settings.Cloud;
    public bool Direct => settings.Key.Length > 0;
    public bool ByAccount { get; private set; } // The way of the last exchange.
    public bool ComputerHere { get; private set; } = true; // The computer has signed in to the same account.
    public SyncLinkSettings Settings => settings;
    public bool Pending => engine.Changes != sentChanges;
    public event Action? Changed;
    public event Action? Received;
    private void Set(SyncState state, string error = "") { if (State == state && Error == error) return; State = state; Error = error; Changed?.Invoke(); }
    private async Task<T> Ui<T>(Func<T> action) => (T)(await onEngine(() => action()))!;

    public async Task<bool> Pair(string text, CancellationToken stop = default)
    {
        await busy.WaitAsync(stop);
        try
        {
            Set(SyncState.Working); var link = SyncWire.ReadLink(text); string code = link?.Code ?? SyncWire.CleanCode(text); if (code.Length != 12) { Set(Paired ? SyncState.Idle : SyncState.Off, "PairCode"); return false; }
            var places = link is { } l ? l.Addresses.Where(a => SyncWire.IsNear(IPAddress.Parse(a))).Select(a => (Hub: l.Hub, Address: a, l.Port)).ToList() : []; if (places.Count == 0) places = await Discover(link?.Hub ?? Guid.Empty, stop);
            string problem = "PairNotFound";
            foreach (var place in places)
            {
                try
                {
                    var answer = await Talk(place.Address, place.Port, SyncWire.Pair, await Task.Run(() => SyncWire.CodeKey(code, place.Hub), stop), new SyncCall { Op = "pair", Name = deviceName }, TimeSpan.FromSeconds(4), stop);
                    if (answer == null || answer.Hub != place.Hub || answer.Key.Length == 0) { problem = "PairDenied"; continue; }
                    if (settings.Hub != Guid.Empty && settings.Hub != answer.Hub) { await Ui(() => { engine.DoubtSync(); return 0; }); settings.Choice = ""; settings.Taken = false; }
                    settings.Hub = answer.Hub; settings.HubName = answer.Name; settings.Key = answer.Key; settings.KeyByCode = true; settings.Address = place.Address; settings.Port = place.Port; save(); hubTag = ""; sentChanges = -1; failures = 0; Set(SyncState.Idle); return true;
                }
                catch (Exception ex) when (IsNetwork(ex)) { }
            }
            Set(Paired ? SyncState.Idle : SyncState.Off, problem); return false;
        }
        finally { busy.Release(); }
    }
    public void Unpair() { settings.Key = ""; settings.Address = ""; settings.Cloud = false; settings.Account = ""; settings.Choice = ""; save(); hubTag = ""; sentChanges = -1; letter = null; letterVersion = ""; Set(SyncState.Off); }
    // Belongs to the learner's sign-in itself: a mark of disconnection found now is answered by it, a later one is not.
    public async Task<bool> SignedIn(string account)
    {
        settings.Cloud = true; settings.Account = account; settings.Sent = false; settings.Fresh = true; settings.Tickets = []; save(); letter = null; letterVersion = ""; cloudAt = 0; Set(SyncState.Idle); if (cloud == null) return true;
        try { settings.Tickets = [.. Marks(await cloud.List(session.Token))]; save(); } catch (Exception ex) when (ex is CloudException or OperationCanceledException) { } // The page will ask to sign in again if there is one.
        return true;
    }
    private HashSet<Guid> Marks(List<CloudFile> files) => CloudMail.Marks(files).GetValueOrDefault(settings.Device) ?? [];
    // Every request, either way, is written down before it leaves: whatever arrives, its answer can be recognised.
    private void Note(SyncRequest request, byte[] held, string choice) { request.Asked = request.Join || choice.Length > 0 ? settings.Asked : null; request.Order = settings.Order = Math.Max(settings.Order + 1, Clock()); settings.Print = Engine.Print(held); settings.Base = request.Base; settings.Sent = settings.Taken = false; settings.Choice = choice; save(); }
    // Takes a common state and describes it in one step: an answer given right after it must not pass for exchanged.
    private async Task<bool> Take(SyncReply reply, long changes, bool look, Func<bool> still)
    {
        var (ok, print) = await Ui(() => still() && (settings.Choice != "take" || engine.Drafts == settings.Drafts) && engine.Accept(reply, changes, look) ? (true, Engine.Print(Engine.Pack(engine.State))) : (false, "")); if (!ok) return false;
        settings.Print = print; settings.Sent = settings.Taken = true; settings.Choice = ""; settings.LastAt = Clock(); save(); sentChanges = changes; return true;
    }
    // Signing in or out: stops an exchange that is under way and lets none begin, so that nothing goes to the wrong account.
    public async Task<T> Alone<T>(Func<Task<T>> action) { session.Cancel(); await busy.WaitAsync(); try { session = new(); return await action(); } finally { busy.Release(); } }

    // choice: null for an ordinary exchange, true to join both sides, false to take over the computer's data.
    // now: do not wait for a quiet moment, the learner leaves the program.
    public async Task<bool> Run(bool search = false, bool? choice = null, CancellationToken stop = default, bool now = false)
    {
        if (!Paired || State == SyncState.Choice && choice == null || !await busy.WaitAsync(0, stop)) return false;
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, session.Token); stop = both.Token;
        try
        {
            if (choice == false) { (approved, settings.Drafts) = await Ui(() => ((Engine.Print(Engine.Pack(engine.State)), engine.SyncBase), engine.Drafts)); save(); }
            if (Direct && (!settings.Cloud || cloud == null || atHome?.Invoke() != false) && await RunDirect(search, choice, stop) is { } done) return done;
            return Paired && settings.Cloud && cloud != null && await RunCloud(search, choice, now, stop);
        }
        finally { busy.Release(); }
    }
    // null: the computer is not near, the account may help.
    private async Task<bool?> RunDirect(bool search, bool? choice, CancellationToken stop)
    {
        string mine = settings.Key; bool Cut() { if (settings.Key == mine) return false; Set(Paired ? SyncState.Idle : SyncState.Off); return true; } bool other = settings.Cloud && cloud != null;
        try
        {
            if (!other && (State is not SyncState.Done || search || Pending)) Set(SyncState.Working);
            var key = Convert.FromBase64String(mine); if (!await Reach(key, search, stop)) return other ? null : false; if (Cut()) return false; ByAccount = false; if (Pending) Set(SyncState.Working);
            for (int turn = 0; turn < 5; turn++)
            {
                if (Cut()) return false;
                if (choice == null && hubTag == lastSeen && !Pending && settings.Taken) { settings.LastAt = Clock(); Set(SyncState.Done); return true; }
                var (changes, request, fresh) = await Ui(() => (engine.Changes, engine.PrepareSync(choice == true), engine.Untouched)); if (Cut()) return false; bool join = choice == true || choice == null && settings.Choice == "join" && request.Base == settings.Base; request.Join = join; if (choice == false && (Engine.Print(request.State!) != approved.Print || request.Base != approved.Base || await Ui(() => engine.Drafts) != settings.Drafts)) { settings.Choice = ""; save(); Set(SyncState.Choice); return false; } // Used since the agreement to replace it.
                var agreed = request.Common; request.Common = null; // It would double every exchange.
                Note(request, request.State!, choice == false ? "take" : join ? "join" : ""); if (choice == false) { request.State = null; request.Join = true; }
                var answer = await Talk(settings.Address, settings.Port, SyncWire.Call, key, new SyncCall { Op = "exchange", Name = deviceName, Request = request }, TimeSpan.FromSeconds(60), stop);
                if (Cut()) return false; if (answer == null) { settings.KeyByCode = false; save(); if (other) return null; Set(SyncState.Denied); return false; }
                if (answer.Error.Length > 0 || answer.Reply == null) { Set(SyncState.Failed, answer.Error); return false; }
                if (answer.Reply.Status == SyncStatus.Stale) { settings.Order = answer.Reply.Order; save(); continue; }
                if (answer.Reply.Status == SyncStatus.More)
                {
                    var got = await Talk(settings.Address, settings.Port, SyncWire.Call, key, new SyncCall { Op = "common", Name = deviceName, Request = new() { Base = request.Base, Common = agreed } }, TimeSpan.FromSeconds(60), stop);
                    if (Cut()) return false; if (got == null || got.Error.Length > 0) { Set(SyncState.Failed, got?.Error ?? ""); return false; } continue;
                }
                if (answer.Reply.Status == SyncStatus.Unknown) { settings.Asked = answer.Reply.Asked; settings.Choice = ""; save(); Set(SyncState.Choice); return false; }
                if (!await Take(answer.Reply, changes, fresh, () => settings.Key == mine))
                {
                    if (Cut()) return false;
                    if (choice != false) continue; // Something was answered or added meanwhile: the next turn carries it.
                    Set(SyncState.Choice); return false; // Agreeing to lose the phone's data did not cover this. Ask again.
                }
                hubTag = lastSeen = answer.Tag; Set(SyncState.Done); if (answer.Reply.State != null) Received?.Invoke(); return true;
            }
            Set(SyncState.Idle); return false;
        }
        catch (Exception ex) when (IsNetwork(ex)) { if (Cut()) return false; if (other) return null; Set(SyncState.Offline); return false; }
        catch (Exception ex) { if (!Cut()) Set(SyncState.Failed, ex.Message); return false; }
    }

    private SyncMail? letter; private string letterVersion = ""; private long cloudAt, cloudQuick, cloudSent; private string signVersion = ""; private Guid main, generation;
    // Asks the account rarely by itself: more often just after something was sent, otherwise once a minute.
    private async Task<bool> RunCloud(bool search, bool? choice, bool now, CancellationToken stop)
    {
        now |= search || choice != null; if (!now && Clock() < cloudAt && !(Pending && State is SyncState.Done or SyncState.Idle)) return false; string account = settings.Account; bool Cut() { if (settings.Cloud && settings.Account == account) return false; Set(Paired ? SyncState.Idle : SyncState.Off); return true; }
        cloudAt = Clock() + (Clock() < cloudQuick ? 10_000 : 60_000);
        try
        {
            if (State is not (SyncState.Done or SyncState.Waiting) || search || Pending) Set(SyncState.Working); ByAccount = true;
            var files = await cloud!.List(stop); if (Cut()) return false; 
            if (!Marks(files).IsSubsetOf(settings.Tickets)) { Set(SyncState.Denied); return false; }
            var sign = CloudMail.Last(files, CloudMail.Computer); ComputerHere = sign != null; if (sign == null) { main = Guid.Empty; signVersion = ""; }
            else if (sign.Version != signVersion) { var data = await cloud.Read(sign.Id, stop); if (Cut()) return false; try { var there = CloudMail.Open<CloudComputer>(data); main = there.Hub; generation = there.Generation; } catch (Exception ex) when (ex is System.Text.Json.JsonException or CloudException) { main = Guid.Empty; } signVersion = sign.Version; }
            var post = main == Guid.Empty ? null : CloudMail.Last(files, CloudMail.For(settings.Device, main)); var sent = CloudMail.Last(files, CloudMail.Phone(settings.Device));
            if (post == null) { letter = null; letterVersion = ""; } else if (post.Version != letterVersion)
            { 
                var data = await cloud.Read(post.Id, stop); if (Cut()) return false; letterVersion = post.Version;
                try { letter = CloudMail.Open<SyncMail>(data); } catch (Exception ex) when (ex is System.Text.Json.JsonException or CloudException) { letter = null; settings.Sent = false; } // Unreadable: a new request brings a new letter.
            }
            var (changes, held, at, drafts) = await Ui(() => (engine.Changes, Engine.Pack(engine.State), engine.SyncBase, engine.Drafts)); bool same = Engine.Print(held) == settings.Print, back = false, typed = drafts != settings.Drafts;
            if (letter is { Bad.Length: > 0 } && letter.Bad == sent?.Id) settings.Sent = false; // It arrived damaged.
            if (letter != null && letter.Generation == generation && choice == null && !settings.Fresh) // Otherwise it was written before the computer went back to an old copy.
            {
                if (letter.Order > settings.Order) { settings.Order = letter.Order; settings.Sent = false; save(); }
                else if (letter.Order == settings.Order)
                {
                    if (letter.Status == SyncStatus.Unknown)
                    {
                        if (settings.Hub != letter.Hub) { await Ui(() => { engine.DoubtSync(); return 0; }); settings.Hub = letter.Hub; settings.HubName = letter.Name; settings.Key = ""; settings.Choice = ""; settings.Taken = false; save(); } // Another computer.
                        if (settings.Asked != letter.Asked || settings.Choice.Length > 0) { settings.Asked = letter.Asked; settings.Choice = ""; save(); }
                        Set(SyncState.Choice); return false;
                    }
                    if (letter.Error.Length > 0) { if (same) { Set(SyncState.Failed, letter.Error); return false; } }
                    else if (settings.Choice == "take" && !settings.Taken && (!same || typed) && at == settings.Base) { Set(SyncState.Choice); return false; } // Agreeing to lose the phone's data did not cover the newest of it.
                    else if (same && (settings.Taken ? at is { } mine && letter.Known.Contains(mine) : at == settings.Base || at == letter.Base)) // A restored copy may hold the same words and still be another agreement.
                    {
                        if (letter.Base != at)
                        {
                            // The computer may have gone back to an old copy while the letter was being read.
                            var latest = CloudMail.Last(await cloud.List(stop), CloudMail.Computer); if (Cut()) return false; if (latest?.Version != signVersion) { cloudAt = 0; Set(SyncState.Idle); return false; }
                            var reply = new SyncReply { Status = SyncStatus.Ok, Base = letter.Base, State = letter.State, Look = letter.Look };
                            if (!await Take(reply, changes, true, () => settings.Cloud)) { cloudAt = 0; Set(SyncState.Idle); return false; } // Something was answered this moment.
                            Home(letter); Set(SyncState.Done); Received?.Invoke(); return true;
                        }
                        Home(letter); sentChanges = changes; settings.LastAt = Clock(); Set(SyncState.Done); return true;
                    }
                    else back = same; // The computer does not know the state this phone took from it: it went back in time.
                }
            }
            if (choice == null && same && settings.Sent && !settings.Fresh && !back && sent?.Id == settings.CloudFile && settings.CloudOrder == settings.Order && !(search && !settings.Taken && Clock() - cloudSent > 60_000)) { sentChanges = changes; Set(settings.Taken ? SyncState.Done : SyncState.Waiting); return true; }
            if (choice == null && settings.Choice == "take" && !settings.Taken) 
            {
                if (same && !typed && at == settings.Base) { choice = false; approved = (settings.Print, settings.Base); }
                else if (at == settings.Base) { Set(SyncState.Choice); return false; }
                else { settings.Choice = ""; settings.Sent = false; save(); } // A copy was restored after the choice: the computer is asked anew.
            }
            if (!now && !same && settings.Sent && Clock() - cloudSent < 45_000) { Set(SyncState.Waiting); return true; } // Not after every single answer.
            var to = settings.Hub != Guid.Empty ? settings.Hub : main; settings.Hub = to; // Remembered before the first letter leaves: another computer must not take it for a first one.
            bool join = choice == true || choice == null && settings.Choice == "join" && at == settings.Base; SyncRequest request; (changes, request) = await Ui(() => (engine.Changes, engine.PrepareSync(join))); if (choice == false && (Engine.Print(request.State!) != approved.Print || request.Base != approved.Base)) { settings.Choice = ""; save(); Set(SyncState.Choice); return false; }
            if (choice == false && await Ui(() => engine.Drafts) != settings.Drafts) { settings.Choice = ""; save(); Set(SyncState.Choice); return false; }
            if ((join || choice == false) && request.Base != at) { settings.Choice = ""; save(); Set(SyncState.Choice); return false; } // A copy was restored this moment: the approval was not for it.
            Note(request, request.State!, choice == false ? "take" : join ? "join" : ""); if (choice == false) { request.State = null; request.Join = true; }
            request.Generation = generation; string file = await cloud.Write(CloudMail.Phone(settings.Device), CloudMail.Seal(new CloudCall { Device = settings.Device, Name = deviceName, Hub = to, Tickets = settings.Tickets, Request = request }), stop); if (Cut()) return false;
            settings.Sent = true; settings.Fresh = false; settings.CloudFile = file; settings.CloudOrder = request.Order; save(); sentChanges = changes; cloudSent = Clock(); cloudQuick = Clock() + 90_000; cloudAt = Clock() + 10_000; Set(SyncState.Waiting); return true;
        }
        catch (CloudException ex) { if (!Cut()) Set(ex.Kind switch { "SignIn" => SyncState.SignIn, "Full" => SyncState.Full, "Network" or "Gone" => SyncState.Offline, _ => SyncState.Failed }, ex.Kind is "Refused" or "Damaged" ? "Cloud" : ""); return false; }
        catch (Exception ex) when (IsNetwork(ex) || ex is HttpRequestException) { if (!Cut()) Set(SyncState.Offline); return false; }
        catch (Exception ex) { if (!Cut()) Set(SyncState.Failed, ex.Message); return false; }
    }
    private void Home(SyncMail from)
    {
        var way = from.Near; if (settings.Key.Length > 0 && settings.KeyByCode && settings.Hub == from.Hub || way?.Key == settings.Key) way = null; if (way == null && settings.Hub == from.Hub && settings.HubName == from.Name) return; settings.Hub = from.Hub; settings.HubName = from.Name;
        if (way != null) { settings.KeyByCode = false; settings.Key = way.Key; settings.Address = way.Address; settings.Port = way.Port; failures = 0; } save();
    }
    private string lastSeen = "";
    private static long Clock() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static bool IsNetwork(Exception ex) => ex is IOException or SocketException or OperationCanceledException or EndOfStreamException or ObjectDisposedException or CryptographicException;

    private async Task<bool> Reach(byte[] key, bool search, CancellationToken stop)
    {
        async Task<bool> Ask(string address, int port)
        {
            try
            {
                var answer = await Talk(address, port, SyncWire.Call, key, new SyncCall { Op = "status", Name = deviceName }, TimeSpan.FromSeconds(3), stop); if (answer == null) { settings.KeyByCode = false; save(); if (!settings.Cloud) Set(SyncState.Denied); return false; }
                if (answer.Hub != settings.Hub || !Paired) return false; lastSeen = answer.Tag; Skew = Clock() - answer.Time; failures = 0; if (settings.Address != address || settings.Port != port) { settings.Address = address; settings.Port = port; save(); }
                return true;
            }
            catch (Exception ex) when (IsNetwork(ex) && !stop.IsCancellationRequested) { return false; }
        }
        if (IPAddress.TryParse(settings.Address, out var last) && SyncWire.IsNear(last) && await Ask(settings.Address, settings.Port)) return true; if (State == SyncState.Denied && !search) return false;
        failures++; if (search || failures <= 2 || Clock() - searchedAt > 90_000)
        {
            searchedAt = Clock(); foreach (var place in await Discover(settings.Hub, stop)) if (Paired && await Ask(place.Address, place.Port)) return true;
        }
        if (State != SyncState.Denied && !settings.Cloud) Set(SyncState.Offline); return false;
    }

    // First a broadcast; some routers drop it between Wi-Fi and cable, then every neighbour is tried.
    // A VPN may accept a connection to any address, also where nobody is. Only the computer speaks first, with 16 bytes.
    private async Task<List<(Guid Hub, string Address, int Port)>> Discover(Guid hub, CancellationToken stop)
    {
        var found = new List<(Guid, string, int)>(); var networks = SyncWire.Networks();
        try
        {
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true }; byte[] ask = [.. SyncWire.Ask, .. hub.ToByteArray()];
            var targets = networks.Select(n => new IPAddress(n.Address.GetAddressBytes().Zip(n.Mask.GetAddressBytes(), (a, m) => (byte)(a | ~m)).ToArray())).Append(IPAddress.Broadcast).Distinct();
            foreach (var t in targets) try { await udp.SendAsync(ask, new IPEndPoint(t, SyncWire.DefaultPort), stop); } catch (SocketException) { }
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop); wait.CancelAfter(1200);
            while (true)
            {
                var got = await udp.ReceiveAsync(wait.Token); var b = got.Buffer; if (b.Length != 23 || !b.AsSpan(0, 5).SequenceEqual(SyncWire.Here) || !SyncWire.IsNear(got.RemoteEndPoint.Address)) continue;
                var id = new Guid(b.AsSpan(5, 16)); found.Add((id, got.RemoteEndPoint.Address.ToString(), BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(21)))); if (hub != Guid.Empty && id == hub) return found;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException && !stop.IsCancellationRequested) { }
        if (found.Count > 0 || hub == Guid.Empty) return found;
        var neighbours = networks.Take(2).SelectMany(n => { var b = n.Address.GetAddressBytes(); return Enumerable.Range(1, 254).Where(i => i != b[3]).Select(i => $"{b[0]}.{b[1]}.{b[2]}.{i}").Where(a => SyncWire.Inside(n, IPAddress.Parse(a))); }).Distinct().ToList(); using var slots = new SemaphoreSlim(64);
        var open = await Task.WhenAll(neighbours.Select(async a =>
        {
            await slots.WaitAsync(stop); try { using var c = new TcpClient(); using var t = CancellationTokenSource.CreateLinkedTokenSource(stop); t.CancelAfter(500); await c.ConnectAsync(a, settings.Port, t.Token); t.CancelAfter(700); await SyncWire.Read(c.GetStream(), 16, t.Token); return a; } catch (Exception ex) when (IsNetwork(ex)) { return null; } finally { slots.Release(); }
        }));
        return open.Where(a => a != null).Select(a => (hub, a!, settings.Port)).ToList();
    }

    // null: the computer does not know this phone or the code is wrong.
    private async Task<SyncAnswer?> Talk(string address, int port, byte kind, byte[] key, SyncCall call, TimeSpan limit, CancellationToken stop)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stop); end.CancelAfter(limit); using var client = new TcpClient { NoDelay = true };
        using (var connect = CancellationTokenSource.CreateLinkedTokenSource(end.Token)) { connect.CancelAfter(2500); await client.ConnectAsync(address, port, connect.Token); }
        var s = client.GetStream(); var challenge = await SyncWire.Read(s, 16, end.Token);
        await SyncWire.Send(s, [.. SyncWire.Magic, kind, .. settings.Device.ToByteArray()], SyncWire.Seal(key, SyncWire.Context(kind, settings.Device, challenge, 'C'), Encoding.UTF8.GetBytes(DataJson.Write(call))), end.Token);
        int length = BinaryPrimitives.ReadInt32BigEndian(await SyncWire.Read(s, 4, end.Token)); if (length == 0) return null; if (length < 28 || length > SyncWire.Limit) throw new IOException("Unexpected answer");
        return DataJson.Read<SyncAnswer>(Encoding.UTF8.GetString(SyncWire.Open(key, SyncWire.Context(kind, settings.Device, challenge, 'S'), await SyncWire.Read(s, length, end.Token))));
    }
}
