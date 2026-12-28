namespace Education.Core;

// Small settings files that have to survive a power cut. The bytes are on the disk before the file gets its name;
// without that Windows can keep the new name and lose the content. A second copy is read when the first one is damaged.
public static class SafeFile
{
    public static string Copy(string path) => path + ".copy";
    public static void Write(string path, byte[] data)
    {
        string next = path + ".new";
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None)) { stream.Write(data); stream.Flush(true); }
        File.Move(next, path, true);
    }
    public static void WriteJson<T>(string path, T value) { var data = System.Text.Encoding.UTF8.GetBytes(DataJson.Write(value)); Write(path, data); Write(Copy(path), data); }
    // null: there is no such file yet. Throws when neither copy can be read.
    public static T? ReadJson<T>(string path, Action<Exception>? log = null) where T : class
    {
        Exception? damaged = null;
        foreach (string file in new[] { path, Copy(path) })
        {
            if (!File.Exists(file)) continue;
            try { return DataJson.Read<T>(File.ReadAllText(file)); } catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException or IOException or UnauthorizedAccessException) { damaged ??= ex; log?.Invoke(ex); }
        }
        return damaged == null ? null : throw new InvalidDataException("Damaged settings: " + Path.GetFileName(path), damaged);
    }
}
