using System.Text;
using System.Text.RegularExpressions;

namespace Education.Core;

internal static class AnswerMatcher
{
    private static readonly Regex Spaces=new(@"\s+",RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Pronouns=new(["i","you","he","she","it","we","they","there","that","this","who","what","where","how"],StringComparer.Ordinal);
    private static string Normalize(string value)=>Spaces.Replace(value.Normalize(NormalizationForm.FormKC).Replace('’','\'').Replace('‘','\'').Replace('ʼ','\'').ToLowerInvariant().Trim()," ");

    // Each edge contains one word. Alternative expansions share their end node,
    // so ambiguous contractions do not require enumerating whole sentences.
    private sealed class Graph
    {
        public readonly List<List<(string Word,int Next)>> Nodes=[[]];
        public int End;
        public Graph(string value)
        {
            int current=0;
            foreach(string token in value.Split(' ',StringSplitOptions.RemoveEmptyEntries))
            {
                int end=Nodes.Count;Nodes.Add([]);
                foreach(var words in Expand(token))
                {
                    int from=current;
                    for(int i=0;i<words.Length;i++)
                    {
                        int next=end;if(i<words.Length-1){next=Nodes.Count;Nodes.Add([]);}
                        Nodes[from].Add((words[i],next));from=next;
                    }
                }
                current=end;
            }
            End=current;
        }
    }
    private static IEnumerable<string[]> Expand(string token)
    {
        if(token=="cannot"||token=="can't"){yield return ["can","not"];yield break;}
        if(token=="won't"){yield return ["will","not"];yield break;}
        if(token=="shan't"){yield return ["shall","not"];yield break;}
        if(token=="let's"){yield return ["let","us"];yield break;}
        if(token.EndsWith("'ve",StringComparison.Ordinal)&&token.Length>3)
        {foreach(var words in Expand(token[..^3]))yield return [..words,"have"];yield break;}
        if(token.EndsWith("n't",StringComparison.Ordinal)&&token.Length>3)
        {yield return [token[..^3],"not"];yield break;}
        int apostrophe=token.IndexOf('\'');
        if(apostrophe>0&&Pronouns.Contains(token[..apostrophe]))
        {
            string subject=token[..apostrophe];string suffix=token[apostrophe..];
            string[] alternatives=suffix switch{"'m" when subject=="i"=>["am"],"'re"=>["are"],"'ll"=>["will"],"'s" when subject is not ("i" or "you" or "we" or "they")=>["is","has"],"'d"=>["would","had"],_=>[]};
            if(alternatives.Length>0){foreach(string verb in alternatives)yield return [subject,verb];yield break;}
        }
        yield return [token];
    }
    public static bool Matches(string expected,string answer,bool english=true)
    {
        string left=Normalize(expected),right=Normalize(answer);
        if(left.Length==0||right.Length==0)return false;
        if(left==right)return true;
        if(!english)return false;
        var a=new Graph(left);var b=new Graph(right);var queue=new Queue<(int A,int B)>();var seen=new HashSet<(int,int)>();queue.Enqueue((0,0));
        while(queue.TryDequeue(out var pair))
        {
            if(!seen.Add(pair))continue;
            if(pair.A==a.End&&pair.B==b.End)return true;
            foreach(var x in a.Nodes[pair.A])foreach(var y in b.Nodes[pair.B])if(x.Word==y.Word)queue.Enqueue((x.Next,y.Next));
        }
        return false;
    }
}
