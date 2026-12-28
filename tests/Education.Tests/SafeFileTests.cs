using System.Text;
using Education.Core;

// The connection settings after a power cut: on 28 December 2026 the file kept its name and length but held only zeros.
static class SafeFileTests
{
    private static void Check(bool ok, string why = "") { if (!ok) throw new Exception("Assertion failed " + why); }
    public static void Run(string root, Action<string, Action> test)
    {
        static SyncHostSettings Settings(string name) => new() { Port = 5000, Account = name, Cloud = true, Devices = { new SyncDevice { Id = Guid.NewGuid(), Name = name } } };
        string Place() { string d = Path.Combine(root, "safe-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return Path.Combine(d, "sync.json"); }
        test("settings: damaged content is replaced by the second copy", () =>
        {
            foreach (var damage in new Func<byte[], byte[]>[] { b => new byte[b.Length], _ => [], b => b[..(b.Length / 2)], _ => Encoding.UTF8.GetBytes("null") })
            {
                string file = Place(); SafeFile.WriteJson(file, Settings("first")); var now = Settings("second"); SafeFile.WriteJson(file, now); File.WriteAllBytes(file, damage(File.ReadAllBytes(file))); int logged = 0;
                var read = SafeFile.ReadJson<SyncHostSettings>(file, _ => logged++)!; Check(DataJson.Write(read) == DataJson.Write(now) && logged == 1);
                SafeFile.WriteJson(file, read); File.WriteAllBytes(SafeFile.Copy(file), new byte[10]); Check(SafeFile.ReadJson<SyncHostSettings>(file)!.Account == "second", "a damaged second copy does not matter");
            }
        });
        test("settings: a missing file, both damaged and a leftover of a cut write", () =>
        {
            string file = Place(); Check(SafeFile.ReadJson<SyncHostSettings>(file) == null, "nothing yet"); File.WriteAllText(file + ".new", "{"); Check(SafeFile.ReadJson<SyncHostSettings>(file) == null);
            SafeFile.WriteJson(file, Settings("one")); Check(!File.Exists(file + ".new")); File.WriteAllBytes(file + ".new", new byte[9]); Check(SafeFile.ReadJson<SyncHostSettings>(file)!.Account == "one");
            File.Delete(file); Check(SafeFile.ReadJson<SyncHostSettings>(file)!.Account == "one", "only the second copy"); File.WriteAllBytes(file, new byte[9]); File.WriteAllBytes(SafeFile.Copy(file), new byte[9]);
            try { SafeFile.ReadJson<SyncHostSettings>(file); Check(false, "accepted"); } catch (InvalidDataException) { }
        });
        test("settings: a file of the previous version is read", () => { string file = Place(); var old = Settings("old"); File.WriteAllText(file, DataJson.Write(old)); Check(DataJson.Write(SafeFile.ReadJson<SyncHostSettings>(file)!) == DataJson.Write(old)); });
    }
}
