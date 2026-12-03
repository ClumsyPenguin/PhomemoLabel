using System.Text;

namespace PhomemoLabel.Printing;

/// <summary>One CSV row = one label. Columns: line1,line2,qr,copies (header row optional, extra columns ignored).</summary>
public sealed record LabelRow(string Line1, string Line2, string Qr, int Copies)
{
    public string Text => string.IsNullOrWhiteSpace(Line2) ? Line1 : Line1 + "\n" + Line2;
    public override string ToString() =>
        $"{Line1}{(string.IsNullOrWhiteSpace(Line2) ? "" : " · " + Line2)}{(Copies > 1 ? $"  ×{Copies}" : "")}{(Qr.Length > 0 ? "  [QR]" : "")}";
}

public static class CsvLabels
{
    public static List<LabelRow> Parse(string csv)
    {
        var lines = csv.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var first = lines.FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        var sep = first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';

        var rows = new List<LabelRow>();
        var firstRow = true;
        foreach (var record in SplitRecords(csv, sep))
        {
            if (record.All(string.IsNullOrWhiteSpace)) continue;
            if (firstRow)
            {
                firstRow = false;
                if (record[0].Trim().Equals("line1", StringComparison.OrdinalIgnoreCase)) continue; // header
            }
            string Get(int i) => i < record.Count ? record[i].Trim() : "";
            var copies = int.TryParse(Get(3), out var n) && n > 0 ? Math.Min(n, 99) : 1;
            rows.Add(new LabelRow(Get(0), Get(1), Get(2), copies));
        }
        return rows;
    }

    /// <summary>RFC 4180-style splitter: quoted fields, "" escapes, newlines inside quotes.</summary>
    private static IEnumerable<List<string>> SplitRecords(string text, char sep)
    {
        var rec = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == sep) { rec.Add(sb.ToString()); sb.Clear(); }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                rec.Add(sb.ToString()); sb.Clear();
                yield return rec; rec = [];
            }
            else sb.Append(c);
        }

        if (sb.Length <= 0 && rec.Count <= 0)
        {
            yield break;
        }
        
        rec.Add(sb.ToString()); 
        yield return rec;
    }
}
