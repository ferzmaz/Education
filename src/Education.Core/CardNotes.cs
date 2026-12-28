namespace Education.Core;

public static class CardNotes
{
    // Notes are stored in parentheses with escapes. The field shows what the learner sees; several parts are joined.
    public static string Shown(string note)
    {
        var parts=new List<string>();int depth=0,start=0;bool quoted=false;void Part(int end){parts.Add(CardFormat.Display(note[start..end]).Trim());start=end+1;}
        for(int i=0;i<note.Length;i++)
        {
            char c=note[i];if(c=='\\'){i++;continue;}if(c=='"'){quoted=!quoted;continue;}if(quoted)continue;
            if(c=='('&&depth++==0||c==')'&&--depth==0)Part(i);
        }
        Part(note.Length);return string.Join("; ",parts.Where(p=>p.Length>0));
    }
    // An untouched note is kept literally. A typed one is plain text: its brackets, slashes and quotes never become card syntax.
    public static string Write(string typed,string stored)
    {
        if(stored.Length>0&&typed==Shown(stored))return " "+stored;
        string note=typed.Trim();if(stored.Length==0&&note.Length>2&&note[0]=='('&&note[^1]==')'&&note[1..^1].IndexOfAny(['(',')'])<0)note=note[1..^1].Trim();
        return note.Length==0?"":" ("+System.Text.RegularExpressions.Regex.Replace(note,"[()\\\\\"]",@"\$0")+")";
    }
}
