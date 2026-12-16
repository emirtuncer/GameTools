using System.Text;
using System.Text.RegularExpressions;

namespace GameTools.Data;

// Line-preserving INI document: editing a value rewrites only that key's line, so the comments and
// layout of a hand-documented file like OptiScaler.ini survive a save untouched.
public class IniFile
{
    public class Entry
    {
        public required string Section { get; init; }
        public required string Key { get; init; }
        public required int Line { get; init; }
        public string Value { get; set; } = "";
        public string OriginalValue { get; set; } = "";
        // The comment block right above the key, without the leading ';'.
        public string Help { get; init; } = "";
        // Values suggested by the help text (always includes "auto" when the file uses it).
        public List<string> Choices { get; init; } = [];
        public bool Changed => Value != OriginalValue;

        // Help for display: the file's hard-wrapped comment lines joined back into paragraphs.
        public string HelpText
        {
            get
            {
                var sb = new StringBuilder();
                string prev = "";
                foreach (var line in Help.Split('\n'))
                {
                    if (sb.Length > 0) sb.Append(prev.Length >= 60 && !prev.EndsWith(':') ? ' ' : '\n');
                    sb.Append(line);
                    prev = line;
                }
                return sb.ToString();
            }
        }
    }

    readonly List<string> lines;
    readonly Encoding encoding;
    public string Path { get; }
    public List<Entry> Entries { get; } = [];
    public List<string> Sections { get; } = [];

    readonly List<string> endings;

    IniFile(string path, List<string> lines, List<string> endings, Encoding encoding)
    {
        Path = path;
        this.lines = lines;
        this.endings = endings;
        this.encoding = encoding;
        Parse();
    }

    public static IniFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var enc = new UTF8Encoding(bom);
        var text = enc.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        // Each line keeps its own terminator: files like OptiScaler.ini mix CRLF and LF.
        var lines = new List<string>();
        var endings = new List<string>();
        var parts = text.Split('\n');
        for (int i = 0; i < parts.Length; i++)
        {
            bool last = i == parts.Length - 1;
            if (last && parts[i] == "") break;
            var l = parts[i];
            string end = last ? "" : "\n";
            if (l.EndsWith('\r')) { l = l[..^1]; end = last ? "\r" : "\r\n"; }
            lines.Add(l);
            endings.Add(end);
        }
        return new IniFile(path, lines, endings, enc);
    }

    void Parse()
    {
        string section = "";
        var comment = new List<string>();
        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.Length == 0) { comment.Clear(); continue; }
            if (t[0] is ';' or '#') { comment.Add(t.TrimStart(';', '#').Trim()); continue; }
            if (t[0] == '[' && t.EndsWith(']'))
            {
                section = t[1..^1].Trim();
                if (!Sections.Contains(section)) Sections.Add(section);
                comment.Clear();
                continue;
            }
            int eq = t.IndexOf('=');
            if (eq <= 0) { comment.Clear(); continue; }
            string key = t[..eq].Trim(), val = t[(eq + 1)..].Trim();
            string help = string.Join("\n", comment.Where(c => c.Length > 0 && !Regex.IsMatch(c, @"^[-=*_]{3,}$")));
            Entries.Add(new Entry
            {
                Section = section, Key = key, Line = i, Value = val, OriginalValue = val,
                Help = help, Choices = ChoicesFrom(help, val)
            });
            comment.Clear();
        }
    }

    // Pulls candidate values out of comments such as "; true or false", "; 0 = off, 1 = on",
    // "; Options: fsr22, fsr31, xess, dlss" or "; auto | native | balanced".
    static List<string> ChoicesFrom(string help, string current)
    {
        var set = new List<string>();
        void Add(string v)
        {
            v = v.Trim().Trim('"', '\'', '.', '(', ')');
            if (v.Length == 0 || v.Length > 40 || v.Contains(' ')) return;
            if (!set.Contains(v, StringComparer.OrdinalIgnoreCase)) set.Add(v);
        }
        Add("auto");
        foreach (var raw in help.Split('\n'))
        {
            var l = raw.Trim();
            if (Regex.IsMatch(l, @"\btrue\b.*\bfalse\b|\bfalse\b.*\btrue\b", RegexOptions.IgnoreCase)) { Add("true"); Add("false"); }
            // "0 = Off" / "1 - Performance" / "2: Quality"
            foreach (Match m in Regex.Matches(l, @"(?:^|[\s,;(])(-?\d+(?:\.\d+)?)\s*(?:=|:|-(?!\d))\s*[A-Za-z]"))
                Add(m.Groups[1].Value);
            // "0 FSR1, 1 Bicubic, 2 CatmullRom" / "0 off, 1 the picture ..."
            foreach (Match m in Regex.Matches(l, @"(?:^|[,.]\s+|,)(-?\d+)\s+[A-Za-z]"))
                Add(m.Groups[1].Value);
            // Key codes and sentinels: "0x2D", "-1 -> No shortcut key"
            foreach (Match m in Regex.Matches(l, @"\b0x[0-9A-Fa-f]{1,4}\b|(?:^|\s)-?\d+(?=\s*->)"))
                Add(m.Value);
            // "Default (auto) is 1.0"
            var def = Regex.Match(l, @"Default \(auto\) is (-?[\w.]+)", RegexOptions.IgnoreCase);
            if (def.Success) Add(def.Groups[1].Value);
            // A bare list of tokens: "fsr22, fsr31, xess, dlss" / "a | b | c" / "a / b"
            // Drop "(native DX11)"-style notes and a trailing "- Default (auto) is ..." first.
            var body = Regex.Replace(l, @"\([^)]*\)", "");
            body = Regex.Replace(body, @"\s+-\s+Default.*$", "", RegexOptions.IgnoreCase).Trim();
            body = Regex.Replace(body, @"^(options?|values?|possible values?|choices?|supported)\s*[:=-]\s*", "", RegexOptions.IgnoreCase);
            var parts = Regex.Split(body, @"\s*(?:,|\||/| or )\s*");
            if (parts.Length >= 2 && parts.All(p => Regex.IsMatch(p.Trim().Trim('.'), @"^[\w.\-+]{1,24}$")))
                foreach (var p in parts) Add(p);
        }
        Add(current);
        return set;
    }

    public void Save()
    {
        foreach (var e in Entries.Where(e => e.Changed))
        {
            var orig = lines[e.Line];
            int eq = orig.IndexOf('=');
            lines[e.Line] = orig[..(eq + 1)] + e.Value;
            e.OriginalValue = e.Value;
        }
        var tmp = Path + ".tmp";
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++) sb.Append(lines[i]).Append(endings[i]);
        File.WriteAllText(tmp, sb.ToString(), encoding);
        File.Move(tmp, Path, true);
    }
}
