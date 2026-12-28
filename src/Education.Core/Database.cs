using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Education.Core;

public sealed partial class Database
{
    public string DataDirectory { get; }
    public string FilePath => Path.Combine(DataDirectory,"education.sqlite");
    public Database(string directory)
    {
        DataDirectory=Path.GetFullPath(directory);Directory.CreateDirectory(DataDirectory);
        Recover();using var c=Open();
        using(var q=c.CreateCommand()){q.CommandText="PRAGMA user_version";var version=Convert.ToInt32(q.ExecuteScalar());if(version>4)throw new RuleException("NewerBackup");}
        using var cmd=c.CreateCommand();
        cmd.CommandText="""
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS settings(id INTEGER PRIMARY KEY CHECK(id=1),json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS folders(id TEXT PRIMARY KEY,json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS cards(id TEXT PRIMARY KEY,folder_id TEXT NOT NULL REFERENCES folders(id),json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS sessions(id TEXT PRIMARY KEY,folder_id TEXT NOT NULL REFERENCES folders(id),json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS rounds(id TEXT PRIMARY KEY,session_id TEXT NOT NULL REFERENCES sessions(id),json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS attempts(id TEXT PRIMARY KEY,round_id TEXT NOT NULL REFERENCES rounds(id),card_id TEXT NOT NULL REFERENCES cards(id),token TEXT NOT NULL UNIQUE,json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS notices(id TEXT PRIMARY KEY,json TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS cards_folder ON cards(folder_id);
            CREATE INDEX IF NOT EXISTS sessions_folder ON sessions(folder_id);
            CREATE INDEX IF NOT EXISTS rounds_session ON rounds(session_id);
            CREATE INDEX IF NOT EXISTS attempts_round ON attempts(round_id);
            """;
        cmd.ExecuteNonQuery();
        using(var q=c.CreateCommand()){q.CommandText="PRAGMA user_version";if(Convert.ToInt32(q.ExecuteScalar())==0){q.CommandText="PRAGMA user_version=1";q.ExecuteNonQuery();}}
        Migrate(FilePath);
    }
    private SqliteConnection Open(string? path=null)
    {
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path??FilePath,Pooling=false}.ToString());c.Open();
        using var q=c.CreateCommand();q.CommandText="PRAGMA foreign_keys=ON; PRAGMA synchronous=FULL; PRAGMA busy_timeout=5000;";q.ExecuteNonQuery();return c;
    }
    // What the open database holds, by table and id. Answers, journal entries and finished rounds never change once written: null instead of the text.
    // Null after the file was replaced: the next save compares every row again.
    private Dictionary<(string Table,string Id),string?>? stored,written;
    private static bool Permanent(string table,object value)=>table is "attempts" or "statistics_events"||value is Round{State:not Life.Active};
    public AppState Load(){stored=null;var rows=new Dictionary<(string,string),string?>();var state=LoadFile(FilePath,rows);stored=rows;return state;}
    private AppState LoadFile(string path,Dictionary<(string,string),string?>? rows=null)
    {
        using var c=Open(path);
        using var schema=c.CreateCommand();schema.CommandText="PRAGMA user_version";int version=Convert.ToInt32(schema.ExecuteScalar());
        List<T> Rows<T>(string table)
        {using var q=c.CreateCommand();q.CommandText=$"SELECT json,id FROM {table} ORDER BY rowid";using var r=q.ExecuteReader();var list=new List<T>();while(r.Read()){string json=r.GetString(0);var value=DataJson.Read<T>(json);list.Add(value);if(rows!=null)rows[(table,r.GetValue(1).ToString()!)]=Permanent(table,value!)?null:json;}return list;}
        var state=new AppState{SchemaVersion=version,Library=version>=3?Rows<LibraryNode>("library_nodes"):[],Settings=Rows<Settings>("settings").FirstOrDefault()??new(),Folders=Rows<Folder>("folders"),Cards=Rows<Card>("cards"),Sessions=Rows<Session>("sessions"),Rounds=Rows<Round>("rounds"),Attempts=Rows<Attempt>("attempts"),Notices=Rows<Notice>("notices")};
        if(version>=4){state.Workspaces=Rows<Workspace>("workspaces");state.WorkspaceNodes=Rows<WorkspaceNode>("workspace_nodes");}
        using(var q=c.CreateCommand())
        {
            q.CommandText="PRAGMA user_version";
            if(Convert.ToInt32(q.ExecuteScalar())>=2)
            {state.Statistics=Rows<StatisticsState>("statistics_meta").FirstOrDefault()??new();state.Statistics.Events=Rows<StatisticsEvent>("statistics_events");StatisticsLedger.Rebuild(state.Statistics);}
        }
        Validator.Validate(state);return state;
    }
    public void Save(AppState state)=>SaveFile(state,FilePath);
    private void SaveFile(AppState state,string path,SqliteConnection? connection=null,SqliteTransaction? transaction=null)
    {
        using var owned=connection==null?Open(path):null;var c=connection??owned!;using var ownedTx=transaction==null?c.BeginTransaction():null;var tx=transaction??ownedTx!;
        var known=connection==null&&path==FilePath?stored:null;var fresh=new Dictionary<(string,string),string?>();
        void Put(string table,string id,object value,params (string,string)[] parents)
        {
            if(known!=null&&known.TryGetValue((table,id),out var old)&&old==null)return;
            string json=DataJson.Write(value);if(known!=null&&known.TryGetValue((table,id),out old)&&old==json)return;
            fresh[(table,id)]=Permanent(table,value)?null:json;
            using var q=c.CreateCommand();q.Transaction=tx;
            var columns=new List<string>{"id","json"};columns.AddRange(parents.Select(p=>p.Item1));
            q.CommandText=$"INSERT INTO {table}({string.Join(',',columns)}) VALUES({string.Join(',',columns.Select(x=>"$"+x))}) ON CONFLICT(id) DO UPDATE SET json=excluded.json WHERE json<>excluded.json";
            q.Parameters.AddWithValue("$id",id);q.Parameters.AddWithValue("$json",json);foreach(var p in parents)q.Parameters.AddWithValue("$"+p.Item1,p.Item2);q.ExecuteNonQuery();
        }
        Put("settings","1",state.Settings);
        foreach(var x in state.Folders)Put("folders",x.Id.ToString(),x);
        foreach(var x in state.Cards)Put("cards",x.Id.ToString(),x,("folder_id",x.FolderId.ToString()));
        foreach(var x in state.Sessions)Put("sessions",x.Id.ToString(),x,("folder_id",x.FolderId.ToString()));
        foreach(var x in state.Rounds)Put("rounds",x.Id.ToString(),x,("session_id",x.SessionId.ToString()));
        foreach(var x in state.Attempts)Put("attempts",x.Id.ToString(),x,("round_id",x.RoundId.ToString()),("card_id",x.CardId.ToString()),("token",x.Token.ToString()));
        foreach(var x in state.Notices)Put("notices",x.Id.ToString(),x);
        if(state.SchemaVersion>=3)foreach(var x in state.Library)Put("library_nodes",x.Id.ToString(),x);
        if(state.SchemaVersion>=4)
        {
            foreach(var x in state.Workspaces)Put("workspaces",x.Id.ToString(),x);
            foreach(var x in state.WorkspaceNodes)Put("workspace_nodes",x.Id.ToString(),x,("workspace_id",x.WorkspaceId.ToString()));
        }
        foreach(var x in state.Statistics.Events)Put("statistics_events",x.Id.ToString(),x,("sequence",x.Sequence.ToString()));
        var source=state.Statistics;var meta=new StatisticsState{Cards=source.Cards,Folders=source.Folders,MigrationIssues=source.MigrationIssues,RecoveredFull=source.RecoveredFull,RecoveredPartial=source.RecoveredPartial,RecoveredSkipped=source.RecoveredSkipped,LegacyTimeZone=source.LegacyTimeZone,MigratedAt=source.MigratedAt};Put("statistics_meta","1",meta);
        if(transaction!=null){written=fresh;return;} // The caller commits.
        try{tx.Commit();}catch{if(path==FilePath)stored=null;throw;} // Unknown what reached the disk.
        if(path==FilePath){if(known==null)stored=fresh;else foreach(var (row,json) in fresh)known[row]=json;}
    }
    private void Migrate(string path)
    {
        using var c=Open(path);using var check=c.CreateCommand();check.CommandText="PRAGMA user_version";int version=Convert.ToInt32(check.ExecuteScalar());if(version==4)return;
        if(version==1)MigrateStatistics(path);
        if(version<3)MigrateHierarchy(path);
        MigrateWorkspaces(path);
    }
    private void MigrateHierarchy(string path)
    {
        using var c=Open(path);
        var state=LoadFile(path);
        if(path==FilePath&&state.Folders.Count>0)Export(Path.Combine(DataDirectory,"backups","migration",$"hierarchy-v2-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.education-backup"));
        state.SchemaVersion=3;state.Library=state.Folders.Select((f,i)=>new LibraryNode{Id=f.Id,Kind=LibraryKind.Folder,Position=i,Deleted=f.Deleted}).ToList();Validator.Validate(state);
        using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="CREATE TABLE library_nodes(id TEXT PRIMARY KEY,json TEXT NOT NULL);";q.ExecuteNonQuery();
        // Existing learning records and the statistics journal are deliberately untouched.
        foreach(var node in state.Library){q.CommandText="INSERT INTO library_nodes(id,json) VALUES($id,$json)";q.Parameters.Clear();q.Parameters.AddWithValue("$id",node.Id.ToString());q.Parameters.AddWithValue("$json",DataJson.Write(node));q.ExecuteNonQuery();}
        q.Parameters.Clear();q.CommandText="PRAGMA user_version=3";q.ExecuteNonQuery();tx.Commit();
    }
    private void MigrateStatistics(string path)
    {
        using var c=Open(path);var state=LoadFile(path);
        // Export the untouched v1 database before publishing any new schema or events.
        if(path==FilePath&&state.Folders.Count>0)Export(Path.Combine(DataDirectory,"backups","migration",$"statistics-v1-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.education-backup"));
        StatisticsLedger.RecoverLegacy(state,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());Validator.Validate(state);
        using var tx=c.BeginTransaction();using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="CREATE TABLE statistics_events(id TEXT PRIMARY KEY,sequence INTEGER NOT NULL UNIQUE,json TEXT NOT NULL); CREATE TABLE statistics_meta(id INTEGER PRIMARY KEY CHECK(id=1),json TEXT NOT NULL);";q.ExecuteNonQuery();
        SaveFile(state,path,c,tx);q.CommandText="PRAGMA user_version=2";q.ExecuteNonQuery();tx.Commit();
    }
    public string AutoBackup()
    {
        string dir=Path.Combine(DataDirectory,"backups","auto");Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,$"{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.education-backup");Export(path);
        foreach(var old in new DirectoryInfo(dir).GetFiles("*.education-backup").OrderByDescending(f=>f.Name).Skip(10))old.Delete();
        return path;
    }
    public void Export(string destination)
    {
        destination=Path.GetFullPath(destination);
        if(string.Equals(destination,FilePath,StringComparison.OrdinalIgnoreCase))throw new RuleException("InvalidBackup");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string work=Path.Combine(DataDirectory,"recovery",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
        string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            string snapshot=Path.Combine(work,"snapshot.sqlite");
            using(var source=Open())using(var target=Open(snapshot))source.BackupDatabase(target);
            CheckSqlite(snapshot);_ = LoadFile(snapshot);
            var manifest=new BackupManifest{Hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(snapshot))),CreatedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()};
            using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(snapshot,"database.sqlite",CompressionLevel.Optimal);
                using var w=new StreamWriter(zip.CreateEntry("manifest.json").Open());w.Write(DataJson.Write(manifest));
            }
            using(var stream=new FileStream(temp,FileMode.Open,FileAccess.ReadWrite))stream.Flush(true);
            File.Move(temp,destination,true);
        }
        finally {if(File.Exists(temp))File.Delete(temp);Directory.Delete(work,true);}
    }
    public BackupSummary InspectBackup(string file)
    {
        var (path,manifest)=Extract(file);
        try{var state=LoadFile(path);return new BackupSummary(manifest.CreatedAt,state.Folders.Count(f=>!f.Deleted),state.Cards.Count(c=>!c.Deleted));}
        finally {Directory.Delete(Path.GetDirectoryName(path)!,true);}
    }
    private (string,BackupManifest) Extract(string file)
    {
        string dir=Path.Combine(DataDirectory,"recovery",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            using var zip=ZipFile.OpenRead(file);
            if(zip.Entries.Count!=2||zip.Entries.Any(e=>e.FullName is not ("database.sqlite" or "manifest.json"))||zip.Entries.Sum(e=>e.Length)>1024L*1024*1024)throw new RuleException("InvalidBackup");
            var m=zip.GetEntry("manifest.json")??throw new RuleException("InvalidBackup");if(m.Length>16384)throw new RuleException("InvalidBackup");
            using var reader=new StreamReader(m.Open());var manifest=DataJson.Read<BackupManifest>(reader.ReadToEnd());
            if(manifest.Format!=1)throw new RuleException("NewerBackup");
            string path=Path.Combine(dir,"database.sqlite");(zip.GetEntry("database.sqlite")??throw new RuleException("InvalidBackup")).ExtractToFile(path);
            if(!string.Equals(manifest.Hash,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),StringComparison.Ordinal))throw new RuleException("InvalidBackup");
            CheckSqlite(path);_ = LoadFile(path);Migrate(path);return(path,manifest);
        }
        catch {Directory.Delete(dir,true);throw;}
    }
    private void CheckSqlite(string path)
    {
        using var c=Open(path);using var q=c.CreateCommand();q.CommandText="PRAGMA user_version";if(Convert.ToInt32(q.ExecuteScalar()) is not (1 or 2 or 3 or 4))throw new RuleException("NewerBackup");
        q.CommandText="PRAGMA integrity_check";if((string?)q.ExecuteScalar()!="ok")throw new RuleException("InvalidBackup");
        q.CommandText="PRAGMA foreign_key_check";using var r=q.ExecuteReader();if(r.Read())throw new RuleException("InvalidBackup");
    }
    // Phone: after going back in time it must ask before the next exchange, even if no answer of the computer ever arrived.
    public void Restore(string file,long now,bool phone=false)
    {
        var (candidate,_)=Extract(file);
        try
        {
            var restored=LoadFile(candidate);var current=Load();
            foreach(var n in current.Notices)if(restored.Notices.All(x=>x.Id!=n.Id))restored.Notices.Add(n);
            foreach(var f in restored.Folders.Where(f=>!f.Deleted&&f.DueAt<=now&&f.DueId!=null))
                if(restored.Notices.All(n=>n.Id!=f.DueId))restored.Notices.Add(new Notice{Id=f.DueId!.Value,FolderId=f.Id,State="Suppressed",At=now});
            Validator.Validate(restored);SaveFile(restored,candidate);
            // Published together with the data: a phone that goes back in time must not be taken for one with new edits.
            if(LoadSync(Engine.Hub)!=null||phone){using var c=Open(candidate);using var tx=c.BeginTransaction();PutSync(c,tx,Engine.Hub,Engine.OldCopy());tx.Commit();}
            var taken=TakenOrders();if(!phone)taken.Add((Engine.Restored.ToString(),0));using(var c=Open(candidate)){using var q=c.CreateCommand();q.CommandText="SELECT 1 FROM sqlite_master WHERE type='table' AND name IN ('sync_order','sync_state')";if(taken.Count>0||q.ExecuteScalar()!=null){using var tx=c.BeginTransaction();AskAll(c,tx,taken);tx.Commit();}}
            Checkpoint(candidate);AutoBackup();Checkpoint(FilePath);
            string incoming=Path.Combine(DataDirectory,"restore.incoming");File.Copy(candidate,incoming,true);
            using(var stream=new FileStream(incoming,FileMode.Open,FileAccess.ReadWrite))stream.Flush(true);
            string rollback=Path.Combine(DataDirectory,"restore.previous");
            // File.Replace atomically publishes a complete, closed SQLite file on the same volume.
            stored=null;File.Replace(incoming,FilePath,rollback,true);
            try{CheckSqlite(FilePath);_ = Load();File.Delete(rollback);}
            catch{stored=null;File.Move(rollback,FilePath,true);throw;}
        }
        finally {Directory.Delete(Path.GetDirectoryName(candidate)!,true);}
    }
    private void Checkpoint(string path)
    {using(var c=Open(path)){using var q=c.CreateCommand();q.CommandText="PRAGMA wal_checkpoint(TRUNCATE); PRAGMA journal_mode=DELETE;";q.ExecuteNonQuery();} foreach(string suffix in new[]{"-wal","-shm"})if(File.Exists(path+suffix))File.Delete(path+suffix);}
    private void Recover()
    {
        string previous=Path.Combine(DataDirectory,"restore.previous");
        if(File.Exists(previous))
        {
            try{CheckSqlite(FilePath);_ = LoadFile(FilePath);File.Delete(previous);}
            catch{foreach(string suffix in new[]{"-wal","-shm"})if(File.Exists(FilePath+suffix))File.Delete(FilePath+suffix);File.Move(previous,FilePath,true);}
        }
        string incoming=Path.Combine(DataDirectory,"restore.incoming");if(File.Exists(incoming))File.Delete(incoming);
    }
    private sealed class BackupManifest {public int Format {get;set;}=1;public long CreatedAt {get;set;}public string Hash {get;set;}="";}
}
public sealed record BackupSummary(long CreatedAt,int Folders,int Cards);
