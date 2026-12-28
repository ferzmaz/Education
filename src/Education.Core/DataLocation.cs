using System.Security.Cryptography;
using System.Text;

namespace Education.Core;

// Sources, test builds and the installed program share one project folder, so a build must
// never find the learner's database on its own. <root>\data belongs to the copy installed in
// <root>\app; every other build has to name a separate directory. Diagnostics never run from
// the installed copy: it owns the live data, the Windows notifications and the startup entry.
public sealed record DataLocation(string DataDirectory, bool Installed)
{
    // One process per data directory. The update tool takes the same name before replacing the program.
    public string InstanceName => "Education-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DataDirectory.ToUpperInvariant())))[..20];

    public static DataLocation Resolve(string programDirectory, string? requested, bool diagnostics = false)
    {
        string program = Physical(programDirectory);
        string? own = Path.GetDirectoryName(program) is string root && Same(Path.GetFileName(program), "app") ? Physical(Path.Combine(root, "data")) : null;
        if (own != null && diagnostics) throw new RuleException("LiveDataProtected");
        if (requested == null)
            return own != null ? new(own, true) : throw new RuleException("DataDirectoryRequired");
        // "--data" without a value must not silently fall back to the live database.
        if (string.IsNullOrWhiteSpace(requested) || requested.StartsWith("--", StringComparison.Ordinal))
            throw new RuleException("DataDirectoryRequired");
        string data = Physical(requested);
        if (Same(data, own)) return new(data, true);
        string? project = ProjectData(program);
        for (string? folder = data; folder != null; folder = Path.GetDirectoryName(folder))
            if (IsLive(folder) || Same(folder, project)) throw new RuleException("LiveDataProtected");
        return new(data, false);
    }

    // The data folder of the project a build belongs to. It may itself be a link to another place.
    private static string? ProjectData(string program)
    {
        for (string? folder = program; folder != null; folder = Path.GetDirectoryName(folder))
            if (File.Exists(Path.Combine(folder, "Education.slnx"))) return Physical(Path.Combine(folder, "data"));
        return null;
    }

    // Recognize any installation, not only this one: a "data" folder next to an "app" folder or to the sources.
    // During an update "app" is absent for a moment, the sources stay.
    private static bool IsLive(string folder) => Same(Path.GetFileName(folder), "data")
        && Path.GetDirectoryName(folder) is string root && (Directory.Exists(Path.Combine(root, "app")) || File.Exists(Path.Combine(root, "Education.slnx")));

    // Follow junctions and symbolic links anywhere in the path, so that another name of the live folder is recognized.
    private static string Physical(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetDirectoryName(path) is not string parent) return path;
        path = Path.Combine(Physical(parent), Path.GetFileName(path));
        return Directory.Exists(path) && Directory.ResolveLinkTarget(path, true) is { } target ? Physical(target.FullName) : path;
    }
    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
