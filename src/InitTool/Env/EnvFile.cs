using System.Text;
using System.Text.RegularExpressions;

namespace InitTool.Env;

/// <summary>
/// Doc/ghi file .env, cung ngu nghia voi scripts/env-file.ps1: giu CRLF/LF, ghi UTF-8 khong BOM,
/// dong khac giu nguyen tung byte, khoa thieu thi them o cuoi file; khoa khong phan biet hoa thuong
/// (nhu -match cua PowerShell). Danh sach = gia tri phan tach dau phay, cat khoang trang, khong trung.
/// </summary>
public sealed class EnvFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly string _path;
    private readonly List<Line> _lines;
    private readonly string _newline;
    private bool _dirty;

    private sealed class Line(string text, string eol)
    {
        public string Text = text;
        public string Eol = eol;
    }

    private EnvFile(string path, List<Line> lines, string newline)
    {
        _path = path;
        _lines = lines;
        _newline = newline;
    }

    public static EnvFile Load(string path)
    {
        var content = File.Exists(path) ? File.ReadAllText(path, Utf8NoBom) : "";
        var newline = content.Contains("\r\n") ? "\r\n" : "\n";
        var lines = new List<Line>();
        var start = 0;
        while (start < content.Length)
        {
            var lf = content.IndexOf('\n', start);
            if (lf < 0) { lines.Add(new Line(content[start..], "")); break; }
            var crlf = lf > start && content[lf - 1] == '\r';
            lines.Add(new Line(content[start..(crlf ? lf - 1 : lf)], crlf ? "\r\n" : "\n"));
            start = lf + 1;
        }
        return new EnvFile(path, lines, newline);
    }

    public string? Get(string key)
    {
        var line = Find(key);
        return line is null ? null : line.Text[(line.Text.IndexOf('=') + 1)..];
    }

    /// <summary>Gia tri da cat khoang trang va bo mot cap nhay don/kep bao quanh (KEY="..." / KEY='...'); null khi khong co khoa.</summary>
    public string? GetValue(string key) => Unquote(Get(key)?.Trim());

    /// <summary>Bo mot cap nhay don/kep bao quanh (cach viet pho bien trong .env).</summary>
    public static string? Unquote(string? v)
        => v is { Length: >= 2 } && (v[0] == '"' || v[0] == '\'') && v[^1] == v[0] ? v[1..^1].Trim() : v;

    /// <summary>Cac phan tu cua danh sach (gia tri da bo nhay, tach dau phay, cat khoang trang).</summary>
    public IReadOnlyList<string> GetList(string key) => ReadList(key);

    public void Set(string key, string value)
    {
        var line = Find(key);
        if (line is not null)
        {
            var updated = key + "=" + value;
            if (line.Text == updated) return;
            line.Text = updated;
        }
        else
        {
            if (_lines.Count > 0 && _lines[^1].Eol.Length == 0) _lines[^1].Eol = _newline;
            _lines.Add(new Line(key + "=" + value, _newline));
        }
        _dirty = true;
    }

    public void AddToList(string key, string item)
    {
        item = item.Trim();
        if (item.Length == 0) return;
        var items = ReadList(key);
        if (items.Contains(item, StringComparer.Ordinal)) return;
        items.Add(item);
        Set(key, string.Join(",", items));
    }

    public bool ListContains(string key, string item)
        => ReadList(key).Contains(item.Trim(), StringComparer.Ordinal);

    public void RemoveFromList(string key, string item)
        => RemoveWhere(key, x => string.Equals(x, item.Trim(), StringComparison.Ordinal));

    public void RemoveFromListByPrefix(string key, string prefix)
        => RemoveWhere(key, x => x.StartsWith(prefix, StringComparison.Ordinal));

    public void Save()
    {
        if (!_dirty) return;
        if (_lines.Count > 0 && _lines[^1].Eol.Length == 0) _lines[^1].Eol = _newline;
        var sb = new StringBuilder();
        foreach (var l in _lines) sb.Append(l.Text).Append(l.Eol);
        File.WriteAllText(_path, sb.ToString(), Utf8NoBom);
        _dirty = false;
    }

    private void RemoveWhere(string key, Func<string, bool> predicate)
    {
        if (Find(key) is null) return;
        var items = ReadList(key);
        if (items.RemoveAll(x => predicate(x)) == 0) return;
        Set(key, string.Join(",", items));
    }

    private List<string> ReadList(string key)
        => (GetValue(key) ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private Line? Find(string key)
    {
        var pattern = new Regex(@"^\s*" + Regex.Escape(key) + "=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return _lines.FirstOrDefault(l => pattern.IsMatch(l.Text));
    }
}
