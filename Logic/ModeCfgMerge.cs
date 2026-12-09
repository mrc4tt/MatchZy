using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MatchZy
{
    // Update merge for the mode cfgs (prac.cfg, live.cfg, warmup.cfg ...), kept free of
    // CounterStrikeSharp and file I/O so it can be unit tested (tests/MatchZy.Tests).
    //
    // These files hold raw engine cvars that admins edit, so the merge is three-way: the reference
    // copy of the defaults that the previous version wrote is the baseline. A value is only
    // replaced when the admin's file still has the previous default, and a setting is only
    // appended when the previous defaults did not have it. Without a baseline nothing changes.
    public static class ModeCfgMerge
    {
        public const string UpdateHeader = "// --- Added by MatchZy update ---";

        public sealed class Change
        {
            public string Name { get; init; } = "";
            // Null for an appended setting.
            public string? OldValue { get; init; }
            public string NewValue { get; init; } = "";
        }

        public sealed class Result
        {
            // The new file content, or null when the file stays untouched.
            public string? NewContent { get; init; }
            public IReadOnlyList<Change> Updated { get; init; } = Array.Empty<Change>();
            public IReadOnlyList<Change> Appended { get; init; } = Array.Empty<Change>();
        }

        private sealed class Setting
        {
            public int Line;
            public string Value = "";
            public string Raw = "";
        }

        public static Result Merge(string existing, string? previousDefault, string newDefault)
        {
            if (string.IsNullOrWhiteSpace(previousDefault))
                return new Result();

            string newline = existing.Contains("\r\n") ? "\r\n" : "\n";
            var lines = existing.Replace("\r\n", "\n").Split('\n').ToList();

            var mentioned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var owner = ParseSettings(lines, mentioned);
            var previous = ParseSettings(previousDefault!.Replace("\r\n", "\n").Split('\n'), null);
            var next = ParseSettings(newDefault.Replace("\r\n", "\n").Split('\n'), null);

            var updated = new List<Change>();
            var appended = new List<Change>();
            var appendLines = new List<string>();

            foreach (var (name, target) in next.OrderBy(kv => kv.Value.Line))
            {
                bool hadBefore = previous.TryGetValue(name, out Setting? before);
                if (owner.TryGetValue(name, out Setting? mine))
                {
                    // Same default as before, or the admin already has the new value: nothing to do.
                    if (!hadBefore || before!.Value == target.Value || mine.Value == target.Value)
                        continue;
                    // The admin changed it: theirs stays.
                    if (mine.Value != before.Value)
                        continue;
                    lines[mine.Line] = target.Raw;
                    updated.Add(new Change { Name = name, OldValue = mine.Value, NewValue = target.Value });
                }
                else if (!hadBefore && !mentioned.Contains(name))
                {
                    // New in this version. A setting the previous defaults had and the admin's file
                    // lacks was removed by the admin, and one that is commented out or sits on a
                    // line this parser does not read (several commands) is left to the admin.
                    appendLines.Add(target.Raw);
                    appended.Add(new Change { Name = name, NewValue = target.Value });
                }
            }

            if (updated.Count == 0 && appended.Count == 0)
                return new Result();

            if (appendLines.Count > 0)
            {
                while (lines.Count > 0 && lines[^1].Trim().Length == 0)
                    lines.RemoveAt(lines.Count - 1);
                if (!lines.Any(l => l.Trim() == UpdateHeader))
                {
                    lines.Add("");
                    lines.Add(UpdateHeader);
                }
                lines.AddRange(appendLines);
                lines.Add("");
            }

            return new Result
            {
                NewContent = string.Join(newline, lines),
                Updated = updated,
                Appended = appended,
            };
        }

        // name -> the one line that sets it. A name set on more than one line is left out (which
        // line counts is the engine's business), and so is a line with several commands.
        // `mentioned` collects every name seen in any form, also commented out.
        private static Dictionary<string, Setting> ParseSettings(IList<string> lines, HashSet<string>? mentioned)
        {
            var found = new Dictionary<string, Setting>(StringComparer.OrdinalIgnoreCase);
            var repeated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                    continue;
                if (line.StartsWith("//"))
                {
                    string commented = FirstToken(line.TrimStart('/').Trim());
                    if (IsCvarName(commented))
                        mentioned?.Add(commented);
                    continue;
                }

                var commands = SplitCommands(line);
                foreach (string command in commands)
                {
                    string commandName = FirstToken(command);
                    if (IsCvarName(commandName))
                        mentioned?.Add(commandName);
                }
                if (commands.Count != 1)
                    continue;

                string name = FirstToken(commands[0]);
                string value = NormalizeValue(commands[0].Substring(name.Length));
                // No value: a command (mp_warmup_start, bot_kick), not a setting.
                if (!IsCvarName(name) || value.Length == 0)
                    continue;
                if (repeated.Contains(name))
                    continue;
                if (found.Remove(name))
                {
                    repeated.Add(name);
                    continue;
                }
                found[name] = new Setting { Line = i, Value = value, Raw = lines[i].TrimEnd() };
            }
            return found;
        }

        // The commands on one line: split at ';' and cut at "//", both only outside quotes.
        private static List<string> SplitCommands(string line)
        {
            var commands = new List<string>();
            var current = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                    quoted = !quoted;
                if (!quoted && c == '/' && i + 1 < line.Length && line[i + 1] == '/')
                    break;
                if (!quoted && c == ';')
                {
                    if (current.ToString().Trim().Length > 0)
                        commands.Add(current.ToString().Trim());
                    current.Clear();
                    continue;
                }
                current.Append(c);
            }
            if (current.ToString().Trim().Length > 0)
                commands.Add(current.ToString().Trim());
            return commands;
        }

        // Quotes and spacing are not a difference, and neither is true/1 or false/0.
        private static string NormalizeValue(string raw)
        {
            string value = raw.Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"' && value.IndexOf('"', 1) == value.Length - 1)
                value = value.Substring(1, value.Length - 2);
            value = string.Join(' ', value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
            if (value.Equals("true", StringComparison.OrdinalIgnoreCase))
                return "1";
            if (value.Equals("false", StringComparison.OrdinalIgnoreCase))
                return "0";
            return value;
        }

        private static bool IsCvarName(string token)
            => token.Length > 0 && (char.IsLetter(token[0]) || token[0] == '_')
                && token.All(c => char.IsLetterOrDigit(c) || c == '_')
                && !token.Equals("exec", StringComparison.OrdinalIgnoreCase)
                && !token.Equals("echo", StringComparison.OrdinalIgnoreCase);

        private static string FirstToken(string line) => line.Split(new[] { ' ', '\t' }, 2)[0];
    }
}
