namespace Education.Core;

public sealed class CardLanguages
{
    public string Question { get; set; } = "ru";
    public string Answer { get; set; } = "en";
}

public static class StudyLanguages
{
    public static readonly string[] Codes = ["ru", "uk", "en", "sk"];
    public static bool Supported(string code) => Codes.Contains(code, StringComparer.Ordinal);
    public static bool Valid(CardLanguages pair) => Supported(pair.Question) && Supported(pair.Answer);
    public static string Name(string code, string ui = "ru") => (code, ui == "en") switch
    {
        ("ru", false) => "Русский", ("ru", true) => "Russian",
        ("uk", false) => "Украинский", ("uk", true) => "Ukrainian",
        ("en", false) => "Английский", ("en", true) => "English",
        ("sk", false) => "Словацкий", ("sk", true) => "Slovak", _ => code
    };
}

public sealed class Workspace
{
    public static readonly Guid LegacyId = Guid.Parse("55c61779-1e66-4b29-8b4c-1993f9cd1241");
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public CardLanguages InputLanguages { get; set; } = new();
}

// Separate membership records keep all pre-existing learning and library JSON untouched.
public sealed class WorkspaceNode
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
}

public sealed partial class Engine
{
    public Guid CurrentWorkspaceId { get; private set; } = Workspace.LegacyId;
    public Workspace CurrentWorkspace => State.Workspaces.Single(w => w.Id == CurrentWorkspaceId);
    public Guid WorkspaceForNode(Guid id) => State.WorkspaceNodes.Single(n => n.Id == id).WorkspaceId;
    public List<LibraryNode> WorkspaceLibrary
    {
        get { var ids = WorkspaceNodeIds(); return State.Library.Where(n => ids.Contains(n.Id)).ToList(); }
    }
    public List<Folder> WorkspaceFolders
    {
        get { var ids = WorkspaceNodeIds(); return State.Folders.Where(f => ids.Contains(f.Id)).ToList(); }
    }
    private HashSet<Guid> WorkspaceNodeIds() => State.WorkspaceNodes.Where(n => n.WorkspaceId == CurrentWorkspaceId).Select(n => n.Id).ToHashSet();
    private bool InWorkspace(Guid id) => State.WorkspaceNodes.Any(n => n.Id == id && n.WorkspaceId == CurrentWorkspaceId);
    private void AssignWorkspace(Guid node) => State.WorkspaceNodes.Add(new() { Id = node, WorkspaceId = CurrentWorkspaceId });
    public void SelectWorkspace(Guid id)
    {
        if (!State.Workspaces.Any(w => w.Id == id)) throw new RuleException("InvalidState");
        CurrentWorkspaceId = id;
    }
    public Guid CreateWorkspace(string name, CardLanguages languages) => Change(() =>
    {
        CheckName(name); if (!StudyLanguages.Valid(languages)) throw new RuleException("InvalidState");
        var workspace = new Workspace { Name = name.Trim(), InputLanguages = DataJson.Clone(languages) };
        State.Workspaces.Add(workspace); return workspace.Id;
    }, true);
    public void RenameWorkspace(Guid id, string name) => Change(() =>
    { CheckName(name); State.Workspaces.Single(w => w.Id == id).Name = name.Trim(); }, true);
    public void UpdateInputLanguages(CardLanguages languages) => Change(() =>
    {
        if (!StudyLanguages.Valid(languages)) throw new RuleException("InvalidState");
        CurrentWorkspace.InputLanguages = DataJson.Clone(languages);
    });
}
