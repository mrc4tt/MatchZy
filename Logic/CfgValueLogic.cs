using System;
using System.Collections.Generic;

namespace MatchZy
{
    // Sets convar values in the text of a cfg file, kept free of CounterStrikeSharp so it can be
    // unit tested (tests/MatchZy.Tests). Used by the admin menu's "Save as server default".
    public static class CfgValueLogic
    {
        // For every (name, value): the first line that sets the convar (not a comment) becomes
        // "name value"; a convar the file does not set is added at the end. Comments, the order of
        // the other lines and the file's line endings stay as they are.
        public static string SetValues(string content, IReadOnlyList<KeyValuePair<string, string>> values)
        {
            string newline = content.Contains("\r\n") ? "\r\n" : "\n";
            var lines = new List<string>(content.Replace("\r\n", "\n").Split('\n'));
            var missing = new List<KeyValuePair<string, string>>();
            foreach (var pair in values)
            {
                int index = lines.FindIndex(line => SetsConvar(line, pair.Key));
                if (index >= 0)
                    lines[index] = $"{pair.Key} {pair.Value}";
                else
                    missing.Add(pair);
            }
            if (missing.Count > 0)
            {
                // One empty line between the old end of the file and the added lines.
                while (lines.Count > 0 && lines[^1].Trim() == "")
                    lines.RemoveAt(lines.Count - 1);
                if (lines.Count > 0)
                    lines.Add("");
                foreach (var pair in missing)
                    lines.Add($"{pair.Key} {pair.Value}");
                lines.Add("");
            }
            return string.Join(newline, lines);
        }

        public static bool SetsConvar(string line, string name)
        {
            string trimmed = line.TrimStart();
            if (!trimmed.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                return false;
            return trimmed.Length == name.Length || char.IsWhiteSpace(trimmed[name.Length]);
        }
    }
}
