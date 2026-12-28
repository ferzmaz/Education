using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Education.Core;

// More: the computer needs the common state itself, which is not sent over the home network by default.
public enum SyncStatus { Ok, Same, Unknown, Stale, More }
// What a phone sends. Base names the common state it got last time. Without State it only asks for the hub's data.
public sealed class SyncRequest
{
    public Guid? Base { get; set; }
    public byte[]? State { get; set; }
    public bool Join { get; set; } // After "Unknown": join both sides without a common state.
    public bool Old { get; set; } // This phone went back to an old copy, or comes from another computer.
    public long Order { get; set; } // Grows with every request of a phone. A letter from the account can arrive after a later direct exchange.
    public byte[]? Common { get; set; } // The state named by Base, as it was received.
    public Guid? Asked { get; set; } // With Join: the question the learner has answered.
    public Guid Generation { get; set; } // With a letter: the number of the computer's data the phone knew.
    public bool Letter { get; set; } // Came through the account, so it may be older than the question. Set by the computer.
    public bool Foreign { get; set; } // Written for another computer. Set by the computer that found it.
}
// What the computer leaves in the account for one phone. Unlike a direct reply it can be read much later, or not at all.
public sealed class SyncMail
{
    public Guid Hub { get; set; }
    public string Name { get; set; } = "";
    public long Order { get; set; } // The last request that is already in here.
    public SyncStatus Status { get; set; }
    public Guid? Base { get; set; }
    public byte[]? State { get; set; }
    public List<Guid> Known { get; set; } = []; // Earlier states this one continues.
    public Settings? Look { get; set; }
    public SyncNear? Near { get; set; }
    public string Error { get; set; } = ""; // The request could not be taken.
    public Guid? Asked { get; set; }
    public Guid Generation { get; set; } // Of the data this was made from.
    public string Bad { get; set; } = ""; // The file of the phone that could not be read.
}
// The direct connection at home, handed over with the mail so that no code has to be scanned.
public sealed class SyncNear
{
    public string Key { get; set; } = "";
    public string Address { get; set; } = "";
    public int Port { get; set; }
}
public sealed class SyncReply
{
    public SyncStatus Status { get; set; }
    public Guid? Base { get; set; }
    public byte[]? State { get; set; }
    public Settings? Look { get; set; }
    public string Tag { get; set; } = "";
    public long Order { get; set; }
    public Guid? Asked { get; set; }
}
// Order: the last request of this phone that was taken. Asking: it was answered with "Unknown", the learner has to choose.
public sealed record SyncRow(Guid? Base, Guid? Previous, byte[]? State, byte[]? Received, long Order = 0, bool Asking = false, Guid? Asked = null);

public sealed partial class Engine
{
    // Grows with every change another device should learn about. Drafts, reminders and settings do not count.
    public long Changes { get; private set; }
    private readonly string run = Guid.NewGuid().ToString("N")[..12];
    public string SyncTag => run + ":" + Changes;

    public static byte[] Pack(AppState state)
    {
        // Settings, reminder records and half-typed answers stay on their device; mastery is rebuilt from the journal.
        var sessions = state.Sessions.Select(s => { if (s.Draft.Length == 0) return s; var plain = DataJson.Clone(s); plain.Draft = ""; return plain; }).ToList();
        var shared = new AppState { SchemaVersion = state.SchemaVersion, Workspaces = state.Workspaces, WorkspaceNodes = state.WorkspaceNodes, Library = state.Library, Folders = state.Folders, Cards = state.Cards, Sessions = sessions, Rounds = state.Rounds, Attempts = state.Attempts,
            Statistics = new() { Events = state.Statistics.Events, MigrationIssues = state.Statistics.MigrationIssues, RecoveredFull = state.Statistics.RecoveredFull, RecoveredPartial = state.Statistics.RecoveredPartial, RecoveredSkipped = state.Statistics.RecoveredSkipped, LegacyTimeZone = state.Statistics.LegacyTimeZone, MigratedAt = state.Statistics.MigratedAt } };
        using var buffer = new MemoryStream();
        using (var zip = new BrotliStream(buffer, CompressionLevel.Fastest, true)) System.Text.Json.JsonSerializer.Serialize(zip, shared, DataJson.Options);
        return buffer.ToArray();
    }
    // Half-typed answers are not exchanged, but agreeing to replace this device does not cover one typed later.
    public string Drafts => Print(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", State.Sessions.Where(s => s.Draft.Length > 0).OrderBy(s => s.QuestionToken).Select(s => s.QuestionToken + s.Draft))));
    public static AppState Unpack(byte[] data)
    {
        const int limit = 256 * 1024 * 1024; // Far beyond any real library, stops a damaged packet from filling the memory.
        using var zip = new BrotliStream(new MemoryStream(data), CompressionMode.Decompress); using var plain = new MemoryStream(); var part = new byte[81920];
        for (int n; (n = zip.Read(part)) > 0;) { if (plain.Length + n > limit) throw new RuleException("InvalidBackup"); plain.Write(part, 0, n); }
        var state = System.Text.Json.JsonSerializer.Deserialize<AppState>(plain.GetBuffer().AsSpan(0, (int)plain.Length), DataJson.Options) ?? throw new RuleException("InvalidBackup");
        if (state.SchemaVersion != 4) throw new RuleException("SyncVersion");
        StatisticsLedger.Rebuild(state.Statistics); return state;
    }
    public static string Print(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    private static bool SameContent(AppState a, AppState b) => Pack(a).AsSpan().SequenceEqual(Pack(b));

    // Hub side: joins the phone's state into this database and answers with the common result.
    public SyncReply Exchange(Guid device, SyncRequest request)
    {
        var row = db.LoadSync(device); AppState? common = null; long order = Math.Max(request.Order, row?.Order ?? 0);
        if (request.Order > 0 && request.Order <= row?.Order) return new() { Status = SyncStatus.Stale, Tag = SyncTag, Order = row.Order };
        SyncReply Ask() { var asked = row is { Asking: true, Asked: { } open } ? open : Guid.NewGuid(); db.SaveAsking(device, order, asked); return new() { Status = SyncStatus.Unknown, Tag = SyncTag, Order = order, Asked = asked }; }
        // The learner agreed to what this computer held when it asked. After a restore that is something else.
        bool earlier = request is { Order: 0, Asked: null, Letter: false }; // The first phone version, which knows no numbers.
        if (request.Join && !earlier && (request.Asked == null || request.Asked != row?.Asked)) { if (row != null) row = row with { Asking = false }; return Ask(); }
        if (!request.Join && row is { Asking: true }) return Ask();
        if (row == null && !request.Join && request.State != null && request.Letter && request.Generation != Generation) return Ask(); // Its first letter was meant for the data before a restore.
        if (request.Foreign) return Ask(); // Neither its data nor an agreement to join was meant for this computer.
        if (request.Base is Guid known)
        {
            // Previous: the answer to the last exchange never reached the phone, but its data is already in here.
            if (row?.Base == known) common = Unpack(row.State!);
            else if (row?.Previous == known) { if (row.Received != null) common = Unpack(row.Received); else if (!request.Join) return Ask(); }
            // The phone took a state from the account that is not the last one any more. It returns that state; the list proves that it came from here.
            else if (db.Issued(device, known) is { } print && (request.Common == null || Print(request.Common) == print)) { if (request.Common == null) return new() { Status = SyncStatus.More, Tag = SyncTag, Order = order }; common = Unpack(request.Common); }
            else if (!request.Join) return Ask();
        }
        else if (row is { Previous: null, Received: not null } && request.State != null && !request.Join) common = Unpack(row.Received);
        // This phone had agreed with this computer before and now knows nothing about it.
        else if (row is { State: not null } && request.State != null && !request.Join) return Ask();

        AppState merged = State; bool changed = false;
        if (request.State != null)
        {
            var phone = Unpack(request.State); Validator.Validate(phone);
            merged = SyncMerge.Merge(common, State, phone, Now, request.Old); KeepReminded(State, merged); changed = !SameContent(merged, State);
        }
        var id = Guid.NewGuid(); var packed = Pack(merged);
        // Received stays empty when the phone only takes data: if this reply is lost, its old data must not pass for new edits. The same after joining: what was left out is not new. The phone asks again.
        var next = new SyncRow(id, request.Base, packed, request.Join ? null : request.State, order, false, row?.Asked);
        if (changed) { db.SyncBackup(); db.Replace(merged, device, next); State = merged; Changes++; KeepWorkspace(); }
        else db.SaveSync(device, next);
        bool same = request.State != null && request.State.AsSpan().SequenceEqual(packed);
        return new() { Status = same ? SyncStatus.Same : SyncStatus.Ok, Base = id, State = same ? null : packed, Look = State.Settings, Tag = SyncTag, Order = order };
    }
    // Hub side: the present state for a phone that may read it any time later. Calling it again without a change gives the same letter.
    public SyncMail? Mail(Guid device)
    {
        var row = db.LoadSync(device); if (row == null) return null; if (row.Asking) return new() { Order = row.Order, Status = SyncStatus.Unknown, Asked = row.Asked, Generation = Generation }; if (row.State == null) return null;
        var packed = Pack(State); if (!packed.AsSpan().SequenceEqual(row.State)) { row = row with { Base = Guid.NewGuid(), State = packed }; db.SaveSync(device, row); }
        return new() { Generation = Generation, Order = row.Order, Status = SyncStatus.Ok, Base = row.Base, State = row.State, Known = db.IssuedAll(device), Look = State.Settings };
    }
    public long SyncOrder(Guid device) => db.LoadSync(device)?.Order ?? 0;

    public static readonly Guid Hub = Guid.Empty;
    public static readonly Guid Restored = new("ffffffff-ffff-ffff-ffff-ffffffffffff"); // Not a phone: its question number is the number of the last restore.
    public Guid Generation => db.LoadSync(Restored)?.Asked ?? Guid.Empty;
    public SyncRequest PrepareSync(bool join = false) => db.LoadSync(Hub) is var row ? new() { Base = row?.Base, Common = row?.State, State = Pack(State), Join = join, Old = row?.Previous == Guid.Empty } : new();
    // An agreement no computer knows, so that it has to ask.
    public static SyncRow OldCopy() => new(Guid.NewGuid(), Guid.Empty, null, null);
    public bool HasSyncBase => SyncBase != null;
    public Guid? SyncBase => db.LoadSync(Hub)?.Base;
    public void ForgetSync(Guid device) => db.DeleteSync(device);
    // Another computer, or data that may be older than the last exchange: the next one has to ask what to do.
    public void DoubtSync() { if (State.Library.Count == 0) db.DeleteSync(Hub); else db.SaveSync(Hub, OldCopy()); }
    // Both devices finished one review and each named the next date itself. If this device has reminded of it, the common name must not remind again.
    private void KeepReminded(AppState before, AppState after)
    {
        var old = before.Folders.ToDictionary(f => f.Id); var known = after.Notices.Where(n => n.State != "Failed").Select(n => n.Id).ToHashSet();
        foreach (var f in after.Folders.Where(f => !f.Deleted && f.DueId != null && f.DueAt <= Now && !known.Contains(f.DueId.Value)))
            if (old.TryGetValue(f.Id, out var was) && was.DueId != null && known.Contains(was.DueId.Value) && was.Generation == f.Generation && was.CompletedSessions == f.CompletedSessions)
                after.Notices.Add(new Notice { Id = f.DueId!.Value, FolderId = f.Id, State = "Suppressed", At = Now });
    }
    // Nothing on this phone was chosen by hand yet.
    public bool Untouched => !HasSyncBase && State.Library.Count == 0 && DataJson.Write(State.Settings) == DataJson.Write(new Settings());

    // Phone side: takes the common result. False if something changed here meanwhile: the next exchange carries it.
    public bool Accept(SyncReply reply, long changes, bool takeLook = false)
    {
        if (Changes != changes) return false;
        if (reply.Status is not (SyncStatus.Ok or SyncStatus.Same) || reply.Base == null) throw new RuleException("InvalidState");
        var row = new SyncRow(reply.Base, null, reply.State ?? Pack(State), null); // Nothing changed since the request, so this is what was sent.
        if (reply.State == null) { db.SaveSync(Hub, row); return true; }
        var state = Unpack(reply.State); state.Settings = DataJson.Clone(State.Settings); state.Notices = [.. State.Notices];
        if (takeLook && Untouched && reply.Look != null) { state.Settings.Language = reply.Look.Language; state.Settings.Theme = reply.Look.Theme; state.Settings.Look = reply.Look.Look; }
        var drafts = State.Sessions.Where(s => s.Draft.Length > 0).ToDictionary(s => s.QuestionToken, s => s.Draft);
        foreach (var s in state.Sessions) s.Draft = s.State == Life.Active && s.Phase == Phase.Question ? drafts.GetValueOrDefault(s.QuestionToken, "") : "";
        KeepReminded(State, state); Validator.Validate(state); db.Replace(state, Hub, row); State = state; KeepWorkspace(); return true;
    }
    private void KeepWorkspace() { if (!State.Workspaces.Any(w => w.Id == CurrentWorkspaceId)) CurrentWorkspaceId = State.Workspaces[0].Id; }
}

public sealed partial class Database
{
    // Created only when synchronization is used, so other databases keep their exact schema.
    private const string SyncTable = "CREATE TABLE IF NOT EXISTS sync_state(id TEXT PRIMARY KEY,base_id TEXT,previous_id TEXT,state BLOB,received BLOB)";
    public SyncRow? LoadSync(Guid device)
    {
        using var c = Open(); using var q = c.CreateCommand(); q.Parameters.AddWithValue("$id", device.ToString()); SyncRow? row = null;
        q.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='sync_state'"; if (q.ExecuteScalar() != null)
        {
            q.CommandText = "SELECT base_id,previous_id,state,received FROM sync_state WHERE id=$id"; using var r = q.ExecuteReader();
            Guid? Id(int i) => r.IsDBNull(i) ? null : Guid.Parse(r.GetString(i)); byte[]? Data(int i) => r.IsDBNull(i) ? null : r.GetFieldValue<byte[]>(i);
            if (r.Read()) row = new(Id(0), Id(1), Data(2), Data(3));
        }
        // A question can come before anything was agreed.
        q.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='sync_order'"; if (q.ExecuteScalar() == null) return row;
        q.CommandText = "SELECT taken,asking,asked FROM sync_order WHERE id=$id"; using var o = q.ExecuteReader(); return o.Read() ? (row ?? new(null, null, null, null)) with { Order = o.GetInt64(0), Asking = o.GetInt64(1) != 0, Asked = o.IsDBNull(2) ? null : Guid.Parse(o.GetString(2)) } : row;
    }
    // Kept apart from sync_state, which exists on devices that were connected before.
    private const string OrderTables = "CREATE TABLE IF NOT EXISTS sync_order(id TEXT PRIMARY KEY,taken INTEGER NOT NULL,asking INTEGER NOT NULL,asked TEXT);CREATE TABLE IF NOT EXISTS sync_issued(n INTEGER PRIMARY KEY AUTOINCREMENT,device TEXT NOT NULL,id TEXT NOT NULL UNIQUE,hash TEXT NOT NULL)";
    private static void PutOrder(SqliteConnection c, SqliteTransaction tx, Guid device, long order, bool asking, Guid? asked)
    {
        using var q = c.CreateCommand(); q.Transaction = tx; q.CommandText = OrderTables; q.ExecuteNonQuery();
        q.CommandText = "INSERT OR REPLACE INTO sync_order(id,taken,asking,asked) VALUES($id,$taken,$asking,$asked)"; q.Parameters.AddWithValue("$asked", (object?)asked?.ToString() ?? DBNull.Value); q.Parameters.AddWithValue("$id", device.ToString()); q.Parameters.AddWithValue("$taken", order); q.Parameters.AddWithValue("$asking", asking ? 1 : 0); q.ExecuteNonQuery();
    }
    // The agreement itself stays: the learner may still find that nothing was lost.
    // A restored copy: letters that were taken before it stay taken, every phone is asked, and no earlier answer is valid any more.
    private List<(string Id, long Taken)> TakenOrders()
    {
        using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name IN ('sync_order','sync_state')"; if (q.ExecuteScalar() == null) return [];
        q.CommandText = SyncTable + ";" + OrderTables; q.ExecuteNonQuery(); q.CommandText = "SELECT id,taken FROM sync_order UNION ALL SELECT id,0 FROM sync_state WHERE id<>$hub AND id NOT IN (SELECT id FROM sync_order)"; q.Parameters.AddWithValue("$hub", Engine.Hub.ToString());
        using var r = q.ExecuteReader(); var all = new List<(string, long)>(); while (r.Read()) all.Add((r.GetString(0), r.GetInt64(1))); return all;
    }
    private static void AskAll(SqliteConnection c, SqliteTransaction tx, List<(string Id, long Taken)> taken)
    {
        using var q = c.CreateCommand(); q.Transaction = tx; q.CommandText = SyncTable + ";" + OrderTables + ";INSERT OR IGNORE INTO sync_order(id,taken,asking) SELECT id,0,1 FROM sync_state WHERE id<>'" + Engine.Hub + "'"; q.ExecuteNonQuery(); q.CommandText = "INSERT INTO sync_order(id,taken,asking) VALUES($id,$taken,1) ON CONFLICT(id) DO UPDATE SET taken=max(taken,excluded.taken)";
        foreach (var (id, order) in taken) { q.Parameters.Clear(); q.Parameters.AddWithValue("$id", id); q.Parameters.AddWithValue("$taken", order); q.ExecuteNonQuery(); }
        q.Parameters.Clear(); q.CommandText = "UPDATE sync_order SET asking=1,asked=lower(hex(randomblob(16)))"; q.ExecuteNonQuery();
    }
    public void SaveAsking(Guid device, long order, Guid asked) { using var c = Open(); using var tx = c.BeginTransaction(); PutOrder(c, tx, device, order, true, asked); tx.Commit(); }
    public string? Issued(Guid device, Guid id)
    {
        using var c = Open(); using var q = c.CreateCommand(); q.CommandText = OrderTables; q.ExecuteNonQuery(); q.CommandText = "SELECT hash FROM sync_issued WHERE device=$device AND id=$id";
        q.Parameters.AddWithValue("$device", device.ToString()); q.Parameters.AddWithValue("$id", id.ToString()); return (string?)q.ExecuteScalar();
    }
    public List<Guid> IssuedAll(Guid device)
    {
        using var c = Open(); using var q = c.CreateCommand(); q.CommandText = OrderTables; q.ExecuteNonQuery(); q.CommandText = "SELECT id FROM sync_issued WHERE device=$device ORDER BY n";
        q.Parameters.AddWithValue("$device", device.ToString()); using var r = q.ExecuteReader(); var all = new List<Guid>(); while (r.Read()) all.Add(Guid.Parse(r.GetString(0))); return all;
    }
    public void SaveSync(Guid device, SyncRow row) { using var c = Open(); using var tx = c.BeginTransaction(); PutSync(c, tx, device, row); tx.Commit(); }
    public void DeleteSync(Guid device) { using var c = Open(); using var q = c.CreateCommand(); q.CommandText = SyncTable + ";" + OrderTables; q.ExecuteNonQuery(); q.CommandText = "DELETE FROM sync_state WHERE id=$id;DELETE FROM sync_order WHERE id=$id;DELETE FROM sync_issued WHERE device=$id"; q.Parameters.AddWithValue("$id", device.ToString()); q.ExecuteNonQuery(); }
    private static void PutSync(SqliteConnection c, SqliteTransaction tx, Guid device, SyncRow row)
    {
        using var q = c.CreateCommand(); q.Transaction = tx; q.CommandText = SyncTable; q.ExecuteNonQuery();
        q.CommandText = "INSERT OR REPLACE INTO sync_state(id,base_id,previous_id,state,received) VALUES($id,$base,$previous,$state,$received)";
        q.Parameters.AddWithValue("$id", device.ToString()); q.Parameters.AddWithValue("$base", (object?)row.Base?.ToString() ?? DBNull.Value); q.Parameters.AddWithValue("$previous", (object?)row.Previous?.ToString() ?? DBNull.Value);
        q.Parameters.AddWithValue("$state", (object?)row.State ?? DBNull.Value); q.Parameters.AddWithValue("$received", (object?)row.Received ?? DBNull.Value); q.ExecuteNonQuery();
        if (device == Engine.Hub || row.Base == null || row.State == null) return; PutOrder(c, tx, device, row.Order, row.Asking, row.Asked);
        // A phone only goes forward, so states before the one it last worked from are not needed any more.
        q.Parameters.Clear(); q.CommandText = "INSERT OR IGNORE INTO sync_issued(device,id,hash) VALUES($id,$base,$hash);DELETE FROM sync_issued WHERE device=$id AND n<(SELECT n FROM sync_issued WHERE device=$id AND id=$previous)";
        q.Parameters.AddWithValue("$id", device.ToString()); q.Parameters.AddWithValue("$base", row.Base.Value.ToString()); q.Parameters.AddWithValue("$hash", Engine.Print(row.State)); q.Parameters.AddWithValue("$previous", row.Previous?.ToString() ?? ""); q.ExecuteNonQuery();
    }
    // Writes a joined state and the agreement with the other device in one transaction: both or neither.
    // Rows are written anew because the order of cards, attempts and journal entries has to be the same on both devices.
    public void Replace(AppState state, Guid device, SyncRow row)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        using (var q = c.CreateCommand())
        {
            q.Transaction = tx; q.CommandText = "PRAGMA defer_foreign_keys=ON"; q.ExecuteNonQuery();
            foreach (string table in new[] { "attempts", "rounds", "sessions", "cards", "workspace_nodes", "library_nodes", "folders", "workspaces", "notices", "statistics_events", "statistics_meta", "settings" }) { q.CommandText = "DELETE FROM " + table; q.ExecuteNonQuery(); }
        }
        SaveFile(state, FilePath, c, tx); PutSync(c, tx, device, row); stored = null; tx.Commit(); stored = written;
    }
    // Copies before a joined state is written: at most one an hour, the last 10, apart from the ordinary copies.
    public void SyncBackup()
    {
        string dir = Path.Combine(DataDirectory, "backups", "sync"); Directory.CreateDirectory(dir);
        var files = new DirectoryInfo(dir).GetFiles("*.education-backup").OrderByDescending(f => f.Name).ToList();
        if (files.Count > 0 && DateTime.UtcNow - files[0].LastWriteTimeUtc < TimeSpan.FromHours(1)) return;
        Export(Path.Combine(dir, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.education-backup")); foreach (var old in files.Skip(9)) old.Delete();
    }
}
