namespace Education.Core;

public sealed partial class Database
{
    private void MigrateWorkspaces(string path)
    {
        var state=LoadFile(path);
        if(path==FilePath&&state.Library.Count>0)
            Export(Path.Combine(DataDirectory,"backups","migration",$"workspaces-v3-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.education-backup"));
        var workspace=new Workspace{Id=Workspace.LegacyId,Name="Английский"};
        state.SchemaVersion=4;state.Workspaces=[workspace];
        state.WorkspaceNodes=state.Library.Select(n=>new WorkspaceNode{Id=n.Id,WorkspaceId=workspace.Id}).ToList();
        Validator.Validate(state);
        using var c=Open(path);using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;
        q.CommandText="CREATE TABLE workspaces(id TEXT PRIMARY KEY,json TEXT NOT NULL); CREATE TABLE workspace_nodes(id TEXT PRIMARY KEY REFERENCES library_nodes(id),workspace_id TEXT NOT NULL REFERENCES workspaces(id),json TEXT NOT NULL); CREATE INDEX workspace_members ON workspace_nodes(workspace_id);";q.ExecuteNonQuery();
        q.CommandText="INSERT INTO workspaces(id,json) VALUES($id,$json)";q.Parameters.AddWithValue("$id",workspace.Id.ToString());q.Parameters.AddWithValue("$json",DataJson.Write(workspace));q.ExecuteNonQuery();
        foreach(var member in state.WorkspaceNodes)
        {
            q.Parameters.Clear();q.CommandText="INSERT INTO workspace_nodes(id,workspace_id,json) VALUES($id,$workspace,$json)";
            q.Parameters.AddWithValue("$id",member.Id.ToString());q.Parameters.AddWithValue("$workspace",member.WorkspaceId.ToString());q.Parameters.AddWithValue("$json",DataJson.Write(member));q.ExecuteNonQuery();
        }
        q.Parameters.Clear();q.CommandText="PRAGMA user_version=4";q.ExecuteNonQuery();tx.Commit();
    }
}
