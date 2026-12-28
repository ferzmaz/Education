using System.Text;

namespace Education.Core;

public static class CardFormat
{
    // Scan before splitting so punctuation in notes/quotes is never silently discarded.
    private static List<int> Separators(string text, Func<int, bool> isSeparator)
    {
        var result = new List<int>(); int depth = 0; bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\\')
            {
                if (++i >= text.Length || !"/;()\\\"—–-".Contains(text[i])) throw new RuleException("Escape");
                continue;
            }
            if (ch == '"') { quoted = !quoted; continue; }
            if (quoted) continue;
            if (ch == '(') depth++;
            else if (ch == ')') { if (--depth < 0) throw new RuleException("Brackets"); }
            else if (depth == 0 && isSeparator(i)) result.Add(i);
        }
        if (quoted || depth != 0) throw new RuleException("Brackets");
        return result;
    }
    private static List<string> Split(string text, char separator)
    {
        var positions = Separators(text, i => text[i] == separator);
        var parts = new List<string>(); int start = 0;
        foreach (int i in positions) { parts.Add(text[start..i].Trim()); start = i + 1; }
        parts.Add(text[start..].Trim());
        if (parts.Any(string.IsNullOrWhiteSpace)) throw new RuleException("EmptyPart");
        return parts;
    }
    private static string Decode(string text)
    {
        var b = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\') { b.Append(text[++i]); }
            else if (text[i] != '"') b.Append(text[i]);
        }
        return b.ToString();
    }
    public static string Literal(string text)
    {
        var b = new StringBuilder();
        foreach (char c in text) { if ("/;()\\\"—–-".Contains(c)) b.Append('\\'); b.Append(c); }
        return b.ToString();
    }
    public static CardText Parse(string line)
    {
        if (line.Contains('\n') || line.Contains('\r')) throw new RuleException("OneLine");
        var delimiters = Separators(line, i => "—–-".Contains(line[i]) && i > 0 && i + 1 < line.Length && char.IsWhiteSpace(line[i-1]) && char.IsWhiteSpace(line[i+1]));
        if (delimiters.Count != 1) throw new RuleException("Delimiter");
        int d = delimiters[0];
        return ParseParts(line[..d].Trim(), line[(d+1)..].Trim());
    }
    public static CardText ParseParts(string english, string russian)
    {
        if (english.Contains('\n') || russian.Contains('\n') || english.Contains('\r') || russian.Contains('\r')) throw new RuleException("OneLine");
        english = english.Trim(); russian = russian.Trim();
        var variants = new List<Variant>();
        foreach (string part in Split(english, '/'))
        {
            bool quote = false; int firstNote = -1, depth = 0, end = -1;
            for (int i=0; i<part.Length; i++)
            {
                char ch=part[i];
                if(ch=='\\') { i++; continue; }
                if(ch=='"') {quote=!quote;continue;}
                if(quote) continue;
                if(ch=='(') { if(firstNote<0) firstNote=i; depth++; }
                if(ch==')') {depth--;end=i;}
                if(firstNote>=0 && depth==0 && i>end && !char.IsWhiteSpace(ch)) throw new RuleException("NotePosition");
            }
            string answer=Decode(firstNote<0?part:part[..firstNote]).Trim();
            if(answer.Length==0) throw new RuleException("EmptyPart");
            variants.Add(new Variant {Answer=answer, Notes=firstNote<0?"":part[firstNote..].Trim()});
        }
        _ = Split(russian, ';');
        if (string.IsNullOrWhiteSpace(Decode(russian))) throw new RuleException("EmptyPart");
        return new CardText {Variants=variants, English=string.Join(" / ", variants.Select(v=>Literal(v.Answer)+(v.Notes.Length>0?" "+v.Notes:""))), Russian=russian};
    }
    public static string Display(string text) => Decode(text);
    public static string Export(CardText text) => text.English + " — " + text.Russian;
    public static string DisplayPair(CardText text) => Display(text.English) + " — " + Display(text.Russian);
    public static bool Matches(CardText text, string answer) => text.Variants.Any(v => AnswerMatcher.Matches(v.Answer,answer,text.AnswerLanguage=="en"));
    public static string DuplicateKey(CardText text) => (text.QuestionLanguage=="ru"&&text.AnswerLanguage=="en"?"":text.QuestionLanguage+"\u001c"+text.AnswerLanguage+"\u001c")+string.Join("\u001f",text.Variants.Select(v=>v.Answer.Trim().ToUpperInvariant()+"\u001e"+v.Notes.Trim()).OrderBy(x=>x,StringComparer.Ordinal)) + "\u001d"+text.Russian.Trim();
}
