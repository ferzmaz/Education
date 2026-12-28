using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Education.Core;
using Microsoft.Data.Sqlite;

// Developer tool. The learner's database is only ever opened read-only. SQLite may leave empty
// -wal/-shm service files next to it; Education removes them itself, do not delete them by hand.
//   snapshot <data folder or sqlite file> <new file>   consistent copy through the SQLite backup API
//   compare  <before> <after>                          every table, row by row; exit code 2 if they differ
//   manifest <candidate folder>                        written by build.ps1 only after all checks passed
//   install  <project folder> <candidate folder>       snapshot, then exchange the app folder as a whole
//   update-key  <new file>                             makes the key that signs updates, prints its public half
//   update-json <version> <notes.json> <setup> <apk> <key> <new file>   what the Update button reads, see Updates.cs
const int Different = 2, Running = 3;
try
{
    switch (args)
    {
        case ["snapshot", var source, var target]: Snapshot(source, target); return 0;
        case ["compare", var before, var after]: return Compare(before, after);
        case ["manifest", var folder]: File.WriteAllText(Manifest(folder), JsonSerializer.Serialize(Files(folder))); return 0;
        case ["update-key", var file]: return UpdateKey(file);
        case ["update-json", var version, var notes, var setup, var apk, var key, var target]: return UpdateJson(version, notes, setup, apk, key, target);
        case ["install", var root, var candidate]: return Install(Path.GetFullPath(root), Path.GetFullPath(candidate));
        default: Console.Error.WriteLine("snapshot <source> <file> | compare <before> <after> | manifest <candidate> | install <project> <candidate>"); return 1;
    }
}
catch (Exception ex) { Console.Error.WriteLine("FAILED: " + ex.Message); return 1; }

static int UpdateKey(string file)
{
    if (File.Exists(file)) throw new IOException("The key already exists. Programs that are in use accept only updates signed with it.");
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256); File.WriteAllText(file, key.ExportPkcs8PrivateKeyPem());
    Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())); return 0;
}

static int UpdateJson(string version, string notes, string setup, string apk, string keyFile, string target)
{
    static UpdateFile Describe(string path) => new(Path.GetFileName(path), new FileInfo(path).Length, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
    var text = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(notes))!; using var key = ECDsa.Create(); key.ImportFromPem(File.ReadAllText(keyFile));
    string signed = UpdateFeed.Sign(new(version, text["ru"], text["en"], Describe(setup), Describe(apk)), key); _ = UpdateFeed.Read(signed); // The programs must accept it.
    File.WriteAllText(target, signed); Console.WriteLine($"{target}: version {version}"); return 0;
}

static string DatabaseFile(string path) => Directory.Exists(path) ? Path.Combine(path, "education.sqlite") : Path.GetFullPath(path);

static SqliteConnection Open(string path, SqliteOpenMode mode = SqliteOpenMode.ReadOnly)
{
    var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
    connection.Open();
    return connection;
}

static List<object[]> Query(SqliteConnection connection, string sql)
{
    using var command = connection.CreateCommand(); command.CommandText = sql;
    using var reader = command.ExecuteReader(); var rows = new List<object[]>();
    while (reader.Read()) { var row = new object[reader.FieldCount]; reader.GetValues(row); rows.Add(row); }
    return rows;
}

static void Snapshot(string source, string target)
{
    source = DatabaseFile(source); target = Path.GetFullPath(target);
    if (File.Exists(target)) throw new IOException("The snapshot file already exists: " + target);
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    using (var from = Open(source))
    using (var to = Open(target, SqliteOpenMode.ReadWriteCreate))
    {
        from.BackupDatabase(to);
        Query(to, "PRAGMA journal_mode=DELETE"); // A snapshot is one self-contained file.
    }
    using var check = Open(target);
    if (Query(check, "PRAGMA integrity_check") is not [[ "ok" ]]) throw new InvalidDataException("integrity_check failed: " + target);
    if (Query(check, "PRAGMA foreign_key_check").Count > 0) throw new InvalidDataException("foreign_key_check failed: " + target);
    Console.WriteLine("Snapshot verified: " + target);
}

static bool Equal(object[] a, object[] b) => a.Length == b.Length && a.Zip(b).All(x => x.First is byte[] p && x.Second is byte[] q ? p.AsSpan().SequenceEqual(q) : x.First.Equals(x.Second));

static int Compare(string before, string after)
{
    using var a = Open(DatabaseFile(before)); using var b = Open(DatabaseFile(after));
    // One read transaction each: a running program may write between the queries.
    Query(a, "BEGIN"); Query(b, "BEGIN");
    bool same = true;
    foreach (string sql in new[] { "PRAGMA user_version", "SELECT type,name,tbl_name,sql FROM sqlite_master ORDER BY type,name" })
    {
        var x = Query(a, sql); var y = Query(b, sql);
        if (x.Count != y.Count || !x.Zip(y).All(p => Equal(p.First, p.Second))) { same = false; Console.WriteLine("DIFFERENT schema: " + sql); }
    }
    const string tables = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
    foreach (string table in Query(a, tables).Concat(Query(b, tables)).Select(r => (string)r[0]).Distinct())
    {
        Dictionary<long, object[]> Rows(SqliteConnection c) => Query(c, $"SELECT 1 FROM sqlite_master WHERE type='table' AND name='{table}'").Count == 0 ? []
            : Query(c, $"SELECT rowid,* FROM \"{table}\" ORDER BY rowid").ToDictionary(r => (long)r[0]);
        var x = Rows(a); var y = Rows(b);
        var added = y.Keys.Except(x.Keys).ToList(); var removed = x.Keys.Except(y.Keys).ToList();
        var changed = x.Keys.Where(k => y.TryGetValue(k, out var row) && !Equal(x[k], row)).ToList();
        bool equal = added.Count + removed.Count + changed.Count == 0; same &= equal;
        Console.WriteLine($"{(equal ? "same     " : "DIFFERENT")} {table}: {x.Count} -> {y.Count}" + (equal ? "" : $", added {added.Count}, removed {removed.Count}, changed {changed.Count}"));
        foreach (long key in changed.Take(20)) Console.WriteLine($"    row {key}: {Fields(x[key], y[key])}");
        foreach (long key in added.Take(20)) Console.WriteLine($"    new row {key}: {y[key][1]}");
    }
    Console.WriteLine(same ? "IDENTICAL: every row of every table" : "DIFFERENCES FOUND");
    return same ? 0 : Different;
}

// Names the changed JSON fields so that an expected difference can be explained.
static string Fields(object[] a, object[] b)
{
    var names = new List<string>();
    foreach (var (x, y) in a.Zip(b).Where(p => !p.First.Equals(p.Second)))
    {
        if (x is not string s || y is not string t || !s.StartsWith('{') || !t.StartsWith('{')) { names.Add($"{x} -> {y}"); continue; }
        using var left = JsonDocument.Parse(s); using var right = JsonDocument.Parse(t);
        var old = left.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
        names.AddRange(right.RootElement.EnumerateObject().Where(p => old.GetValueOrDefault(p.Name) != p.Value.GetRawText()).Select(p => p.Name));
        names.AddRange(old.Keys.Where(k => !right.RootElement.TryGetProperty(k, out _)));
    }
    return string.Join(", ", names);
}

static string Manifest(string candidate) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate)) + ".manifest.json";

static Dictionary<string, string> Files(string folder)
{
    // A link inside a program folder could lead to the learner's data. Such a folder is refused, not followed.
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var pending = new Stack<DirectoryInfo>([new DirectoryInfo(folder)]);
    while (pending.TryPop(out var directory))
    {
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("A program folder must not be or contain a link: " + directory.FullName);
        foreach (var child in directory.GetDirectories()) pending.Push(child);
        foreach (var file in directory.GetFiles())
        {
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("A program folder must not be or contain a link: " + file.FullName);
            result[Path.GetRelativePath(folder, file.FullName)] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.FullName)));
        }
    }
    return result;
}

static bool SameFiles(Dictionary<string, string> a, Dictionary<string, string> b) => a.Count == b.Count && a.All(f => b.GetValueOrDefault(f.Key) == f.Value);

static bool ProcessUses(string program)
{
    foreach (var process in Process.GetProcessesByName("Education"))
        using (process)
            try { if (string.Equals(process.MainModule?.FileName, program, StringComparison.OrdinalIgnoreCase)) return true; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { if (!process.HasExited) return true; }
    return false;
}

static int Install(string root, string candidate)
{
    string app = Path.Combine(root, "app"); var live = DataLocation.Resolve(app, null);
    if (!Directory.Exists(app)) throw new DirectoryNotFoundException($"{app} is missing. If an update was interrupted, move the newest artifacts\\updates\\<time>\\previous-app back to app.");
    // build.ps1 writes the manifest after the tests and a real start of exactly these files.
    if (!File.Exists(Manifest(candidate))) throw new FileNotFoundException("The candidate is not verified. Run build.ps1 without -SkipTests first.");
    var wanted = new Dictionary<string, string>(JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Manifest(candidate)))!, StringComparer.OrdinalIgnoreCase);
    if (wanted.Count == 0 || !SameFiles(Files(candidate), wanted)) throw new InvalidDataException("The candidate changed after it was verified. Run build.ps1 again.");
    using var instance = new Mutex(true, @"Local\" + live.InstanceName, out bool free);
    if (!free || ProcessUses(Path.Combine(app, "Education.exe")))
    {
        Console.Error.WriteLine("Education is running. Use Settings > Exit application and repeat. Nothing was changed.");
        return Running;
    }
    string record = Path.Combine(root, "artifacts", "updates", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
    string before = Path.Combine(record, "before.sqlite"), previous = Path.Combine(record, "previous-app"), staged = Path.Combine(record, "new-app");
    Snapshot(live.DataDirectory, before);
    foreach (string file in wanted.Keys) { string target = Path.Combine(staged, file); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(Path.Combine(candidate, file), target); }
    if (!SameFiles(Files(staged), wanted)) throw new IOException("The copy of the new program could not be verified. Nothing was changed.");
    var present = Files(app);
    File.WriteAllText(Path.Combine(record, "update.json"), JsonSerializer.Serialize(new
    {
        Replaced = wanted.Where(f => present.ContainsKey(f.Key) && present[f.Key] != f.Value).ToDictionary(),
        Added = wanted.Where(f => !present.ContainsKey(f.Key)).ToDictionary(),
        Removed = present.Where(f => !wanted.ContainsKey(f.Key)).ToDictionary()
    }, new JsonSerializerOptions { WriteIndented = true }));
    // Whole folders are exchanged, so the program is never a mix of two versions. An open file makes the first move fail.
    Directory.Move(app, previous);
    try
    {
        Directory.Move(staged, app);
        if (Compare(before, live.DataDirectory) != 0) throw new InvalidDataException("The data changed during the update.");
    }
    catch (Exception ex)
    {
        if (Directory.Exists(app)) Directory.Move(app, staged);
        Directory.Move(previous, app);
        throw new IOException(ex.Message + " The previous program was restored.", ex);
    }
    Console.WriteLine($"Program updated. Snapshot, previous program and list of changes: {record}");
    Console.WriteLine($"Start Education from its shortcut, then run: compare \"{before}\" \"{live.DataDirectory}\"");
    return 0;
}
