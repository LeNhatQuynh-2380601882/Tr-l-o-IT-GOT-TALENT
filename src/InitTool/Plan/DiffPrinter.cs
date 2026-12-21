using InitTool.Io;

namespace InitTool.Plan;

/// <summary>In diff dong kieu unified cho moi thay doi; che khoa website; danh dau file co bieu thuc/duong dan do AI de xuat.</summary>
public static class DiffPrinter
{
    private const int Context = 3;
    private const long MaxLcsCells = 4_000_000;
    public const string AiMarker = "[AI de xuat - kiem tra ky]";

    private enum Op { Equal, Remove, Add }

    public static void Print(ChangeSet cs, IConsoleIO io)
    {
        string Mask(string s) => cs.SiteKey.Length == 0 ? s : s.Replace(cs.SiteKey, "****", StringComparison.Ordinal);

        foreach (var f in cs.Files)
        {
            var oldLines = Split(f.OldContent);
            var newLines = Split(f.NewContent);
            var ops = Diff(oldLines, newLines);
            if (ops.All(o => o.Op == Op.Equal) && f.OldContent is not null) continue;

            // AI chi de xuat duong dan/bieu thuc/vai tro (khong bao gio viet code endpoint)
            if (f.AiWritten) io.Warn(Mask("NOI DUNG CO BIEU THUC/DUONG DAN DO AI DE XUAT, CAN KIEM TRA: " + f.RelPath));
            io.Info(Mask(f.OldContent is null ? "--- /dev/null" : "--- a/" + f.RelPath));
            io.Info(Mask("+++ b/" + f.RelPath + (f.AiWritten ? " " + AiMarker : "")));

            foreach (var (start, end) in Hunks(ops))
            {
                var before = ops.Take(start).ToList();
                var oldBefore = before.Count(o => o.Op != Op.Add);
                var newBefore = before.Count(o => o.Op != Op.Remove);
                var slice = ops.Skip(start).Take(end - start).ToList();
                var oldCount = slice.Count(o => o.Op != Op.Add);
                var newCount = slice.Count(o => o.Op != Op.Remove);
                io.Info($"@@ -{(oldCount == 0 ? oldBefore : oldBefore + 1)},{oldCount} +{(newCount == 0 ? newBefore : newBefore + 1)},{newCount} @@");
                foreach (var (op, text) in slice)
                    io.Info(Mask((op == Op.Equal ? " " : op == Op.Remove ? "-" : "+") + text));
            }
        }
    }

    private static List<string> Split(string? content)
    {
        if (string.IsNullOrEmpty(content)) return new List<string>();
        var lines = content.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (content.EndsWith('\n')) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static List<(Op Op, string Text)> Diff(List<string> a, List<string> b)
    {
        var ops = new List<(Op, string)>();
        var prefix = 0;
        while (prefix < a.Count && prefix < b.Count && a[prefix] == b[prefix]) prefix++;
        var suffix = 0;
        while (suffix < a.Count - prefix && suffix < b.Count - prefix && a[a.Count - 1 - suffix] == b[b.Count - 1 - suffix]) suffix++;

        for (var i = 0; i < prefix; i++) ops.Add((Op.Equal, a[i]));

        var n = a.Count - prefix - suffix;
        var m = b.Count - prefix - suffix;
        if ((long)n * m > MaxLcsCells)
        {
            // qua lon de tinh LCS: coi nhu thay toan bo vung giua
            for (var i = 0; i < n; i++) ops.Add((Op.Remove, a[prefix + i]));
            for (var j = 0; j < m; j++) ops.Add((Op.Add, b[prefix + j]));
        }
        else
        {
            var lcs = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    lcs[i, j] = a[prefix + i] == b[prefix + j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            int x = 0, y = 0;
            while (x < n || y < m)
            {
                if (x < n && y < m && a[prefix + x] == b[prefix + y]) { ops.Add((Op.Equal, a[prefix + x])); x++; y++; }
                else if (x < n && (y >= m || lcs[x + 1, y] >= lcs[x, y + 1])) { ops.Add((Op.Remove, a[prefix + x])); x++; }
                else { ops.Add((Op.Add, b[prefix + y])); y++; }
            }
        }

        for (var i = 0; i < suffix; i++) ops.Add((Op.Equal, a[a.Count - suffix + i]));
        return ops;
    }

    /// <summary>Cac khoang [start,end) cua ops quanh cho thay doi, them 3 dong ngu canh, gop khi chong nhau.</summary>
    private static List<(int Start, int End)> Hunks(List<(Op Op, string Text)> ops)
    {
        var result = new List<(int, int)>();
        var i = 0;
        while (i < ops.Count)
        {
            if (ops[i].Op == Op.Equal) { i++; continue; }
            var start = Math.Max(0, i - Context);
            var end = i;
            var lastChange = i;
            while (end < ops.Count && end - lastChange <= Context)
            {
                if (ops[end].Op != Op.Equal) lastChange = end;
                end++;
            }
            end = Math.Min(ops.Count, lastChange + 1 + Context);
            if (result.Count > 0 && start <= result[^1].Item2) result[^1] = (result[^1].Item1, end);
            else result.Add((start, end));
            i = end;
        }
        return result;
    }
}
