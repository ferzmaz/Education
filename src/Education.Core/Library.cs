using System.Text.Json.Serialization;

namespace Education.Core;

public enum LibraryKind { Folder, Topic }
public enum TopicSize { Small, Large }

public sealed class LibraryNode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public LibraryKind Kind { get; set; }
    public Guid? ParentId { get; set; }
    public int Position { get; set; }
    public string Name { get; set; } = ""; // Folder titles remain in the original folder record.
    public TopicSize Size { get; set; }
    public bool Expanded { get; set; }
    // Only a topic opened with its arrow stays open whatever the right side shows. Earlier versions also
    // wrote Expanded on every visit and kept topics closed with the arrow; neither has an effect now.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExpansionIsManual { get; set; }
    [JsonIgnore]
    public bool KeptOpen=>ExpansionIsManual&&Expanded;
    public bool Deleted { get; set; }
}

public sealed partial class Engine
{
    public LibraryNode Node(Guid id)=>State.Library.Single(n=>n.Id==id&&!n.Deleted&&InWorkspace(id));
    public List<LibraryNode> Children(Guid? parent)=>WorkspaceLibrary.Where(n=>!n.Deleted&&n.ParentId==parent).OrderBy(n=>n.Position).ThenBy(n=>n.Id).ToList();
    public string NodeName(LibraryNode node)=>node.Kind==LibraryKind.Folder?State.Folders.Single(f=>f.Id==node.Id).Name:node.Name;
    public List<LibraryNode> Ancestors(Guid id)
    {
        var nodes=State.Library.ToDictionary(n=>n.Id);var result=new List<LibraryNode>();var seen=new HashSet<Guid>();
        while(nodes.TryGetValue(id,out var n)&&n.ParentId.HasValue&&seen.Add(id)){id=n.ParentId.Value;result.Add(nodes[id]);}
        result.Reverse();return result;
    }
    public string NodePath(Guid id)=>string.Join(" / ",Ancestors(id).Select(NodeName).Append(NodeName(State.Library.Single(n=>n.Id==id))));
    private void CheckParent(Guid? parent){if(parent.HasValue&&Node(parent.Value).Kind!=LibraryKind.Topic)throw new RuleException("InvalidParent");}
    private int NextPosition(Guid? parent)=>Children(parent).Select(n=>n.Position).DefaultIfEmpty(-1).Max()+1;
    public Guid CreateTopic(string name,TopicSize size,Guid? parent=null)=>Change(()=>
    {
        CheckName(name);CheckParent(parent);if(!Enum.IsDefined(size))throw new RuleException("InvalidState");
        var node=new LibraryNode{Kind=LibraryKind.Topic,Name=name.Trim(),Size=size,ParentId=parent,Position=NextPosition(parent)};State.Library.Add(node);AssignWorkspace(node.Id);return node.Id;
    },true);
    public void RenameTopic(Guid id,string name)=>Change(()=>{CheckName(name);var n=Node(id);if(n.Kind!=LibraryKind.Topic)throw new RuleException("InvalidParent");n.Name=name.Trim();},true);
    public void ResizeTopic(Guid id,TopicSize size)=>Change(()=>{var n=Node(id);if(n.Kind!=LibraryKind.Topic||!Enum.IsDefined(size))throw new RuleException("InvalidParent");n.Size=size;},true);
    // true keeps the topics open, false lets them follow the right side again.
    public void ExpandTopics(IEnumerable<Guid> ids,bool expanded=true)
    {
        var set=ids.ToHashSet();
        var topics=WorkspaceLibrary.Where(n=>!n.Deleted && n.Kind==LibraryKind.Topic && set.Contains(n.Id)
            && (expanded?!n.KeptOpen:n.ExpansionIsManual)).ToList();
        if(topics.Count==0)return;
        Change(()=>{foreach(var n in topics)n.ExpansionIsManual=n.Expanded=expanded;});
    }
    public bool CanMoveNode(Guid id,Guid? parent)
    {
        var n=State.Library.FirstOrDefault(n=>n.Id==id&&!n.Deleted&&InWorkspace(id));if(n==null)return false;
        if(parent==null)return true;
        var p=State.Library.FirstOrDefault(n=>n.Id==parent&&!n.Deleted&&n.Kind==LibraryKind.Topic&&InWorkspace(n.Id));
        return p!=null&&p.Id!=id&&!Ancestors(p.Id).Any(a=>a.Id==id);
    }
    private static void SetPositions(IEnumerable<LibraryNode> nodes){int i=0;foreach(var n in nodes)n.Position=i++;}
    public void MoveNode(Guid id,Guid? parent,int position)=>Change(()=>
    {
        if(!CanMoveNode(id,parent))throw new RuleException("InvalidParent");
        var n=Node(id);var before=n.ParentId;var destination=Children(parent).Where(x=>x.Id!=id).ToList();
        if(position<0||position>destination.Count)throw new RuleException("InvalidState");
        n.ParentId=parent;destination.Insert(position,n);SetPositions(destination);
        if(before!=parent)SetPositions(Children(before));
    },true);
    public List<LibraryNode> Descendants(Guid topic)
    {
        var byParent=State.Library.Where(n=>!n.Deleted&&n.ParentId.HasValue).ToLookup(n=>n.ParentId!.Value);
        var result=new List<LibraryNode>();var pending=new Stack<Guid>();pending.Push(Node(topic).Id);
        while(pending.TryPop(out var id))foreach(var child in byParent[id]){result.Add(child);if(child.Kind==LibraryKind.Topic)pending.Push(child.Id);}
        return result;
    }
    public void DeleteTopic(Guid id,bool deleteContents)=>Change(()=>
    {
        var topic=Node(id);if(topic.Kind!=LibraryKind.Topic)throw new RuleException("InvalidParent");
        if(deleteContents)
        {
            foreach(var n in Descendants(id)){if(n.Kind==LibraryKind.Folder)DeleteFolderCore(n.Id);else n.Deleted=true;}
        }
        else
        {
            var siblings=Children(topic.ParentId);int index=siblings.FindIndex(n=>n.Id==id);siblings.RemoveAt(index);
            var children=Children(id);foreach(var child in children)child.ParentId=topic.ParentId;siblings.InsertRange(index,children);SetPositions(siblings);
        }
        topic.Deleted=true;SetPositions(Children(topic.ParentId));
    },true);
}
