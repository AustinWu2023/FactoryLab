using System.Collections.Frozen;
using System.Text;

namespace FactoryLab.Assistant;

/// <summary>
/// Finds Simplified-only Chinese characters and replaces them, character by character, with the Taiwan
/// Traditional form. Characters that are also valid Traditional (后、干、里) are not in the table.
/// The table is generated from OpenCC (Apache-2.0) by scripts/generate-zh-tw-table.py.
/// </summary>
public static class TaiwanChinese
{
    private static readonly FrozenDictionary<int, string> Table = Load();

    /// <summary>Distinct Simplified-only characters in the text, in order of first appearance.</summary>
    public static IReadOnlyList<string> FindSimplified(string text)
    {
        List<string> found = [];
        foreach (var rune in text.EnumerateRunes())
        {
            if (Table.ContainsKey(rune.Value) && !found.Contains(rune.ToString())) found.Add(rune.ToString());
        }
        return found;
    }

    public static string ToTraditional(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Table.TryGetValue(rune.Value, out var traditional)) sb.Append(traditional);
            else sb.Append(rune.ToString());
        }
        return sb.ToString();
    }

    private static FrozenDictionary<int, string> Load()
    {
        using var stream = typeof(TaiwanChinese).Assembly.GetManifestResourceStream("FactoryLab.Assistant.simplified-to-taiwan.txt")
            ?? throw new InvalidOperationException("Embedded resource simplified-to-taiwan.txt is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);

        Dictionary<int, string> table = [];
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var tab = line.IndexOf('\t');
            table[Rune.GetRuneAt(line, 0).Value] = line[(tab + 1)..];
        }
        return table.ToFrozenDictionary();
    }
}
