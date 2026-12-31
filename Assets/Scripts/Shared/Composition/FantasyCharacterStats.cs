using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace G4Composition
{
    // Index only the named character packages in the explicitly selected mods folder.
    // Do not scan the export destination or other user mods (including our own output).
    internal static class FantasyCharacterStats
    {
        internal const string PathKey = "fantasyModsPath";
        internal static string Folder => SettingManager.Settings.TryGetValue(PathKey, out string value) ? value ?? "" : "";
        static readonly string[] Packages = { "VictoryRoadDeluxe", "InazumaFantasy" };
        static readonly Regex CharacterFile = new Regex(@"(?:^|/)Characters/Series/(?:[^/]+/)*(c[0-9]{8})(?:_([^/]*))?\.toml$", RegexOptions.IgnoreCase);
        // New character files put defaults at the root and use [cards.<name>.param].
        // Keep legacy [edit.param], [add.param] and their card overrides separate.
        static readonly Regex Sections = new Regex(
            @"(?m)(?:^[ \t]*\[(?:(?:edit|add)\.param|(?:(?:edit|add)\.)?cards\.(?<card>\w+)\.param)\][^\n]*\n|\A)" +
            @"(?<body>(?:(?![ \t]*\[)[^\n]*\n)*)");
        static readonly Regex Stats = new Regex(@"(?m)^[ \t]*stats\s*=\s*\{([^{}]*)\}");
        static readonly Regex Field = new Regex(@"(?:^|,)\s*(\w+)\s*=\s*([0-9]+)\s*(?=,|$)");
        static readonly Dictionary<string, int[]> values = new(StringComparer.OrdinalIgnoreCase);
        static string cachedFolder;
        static long stamp;

        internal static bool Exists(string folder)
        {
            if (!Directory.Exists(folder)) return false;
            foreach (string name in Packages)
                if (File.Exists(Path.Combine(folder, name + ".vrmod")) ||
                    Directory.Exists(Path.Combine(folder, name, "Content", "Characters", "Series"))) return true;
            return false;
        }

        internal static int[] Lookup(string folder, string source, int rarity)
        {
            if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrEmpty(source)) return null;
            long current = 0;
            foreach (var name in Packages) {
                var file = Path.Combine(folder, name + ".vrmod");
                current = unchecked(current * 31 + (File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks : 0));
            }
            if (cachedFolder != folder || current != stamp) {
                values.Clear();
                cachedFolder = folder;
                stamp = current;
                foreach (var name in Packages) {
                    try { ReadPackage(Path.Combine(folder, name)); }
                    catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) {
                        AppLog.Warning(name + " character stats: " + e.Message);
                    }
                }
            }
            string card = rarity == 8 ? "fabled" : rarity >= 5 && rarity <= 7 ? "hero" + rarity : "main";
            if (values.TryGetValue(source + "/" + card, out var specific)) return specific;
            if (values.TryGetValue(source + "/main", out var main)) return main;
            return values.TryGetValue(source + "/", out var basic) ? basic : null;
        }

        internal static void Invalidate() => cachedFolder = null;

        static void ReadPackage(string path)
        {
            if (File.Exists(path + ".vrmod")) {
                using var archive = ZipFile.OpenRead(path + ".vrmod");
                foreach (var entry in archive.Entries) {
                    if (entry.Length > 1024 * 1024 || !entry.Name.EndsWith(".toml", StringComparison.OrdinalIgnoreCase)) continue;
                    var match = CharacterFile.Match(entry.FullName.Replace('\\', '/'));
                    if (!match.Success) continue;
                    using var reader = new StreamReader(entry.Open());
                    ReadCharacter(match, reader.ReadToEnd());
                }
            } else {
                var root = Path.Combine(path, "Content", "Characters", "Series");
                if (!Directory.Exists(root)) return;
                foreach (var file in Directory.EnumerateFiles(root, "*.toml", SearchOption.AllDirectories)) {
                    var match = CharacterFile.Match(file.Replace('\\', '/'));
                    if (match.Success) ReadCharacter(match, File.ReadAllText(file));
                }
            }
        }

        static void ReadCharacter(Match file, string text)
        {
            // _5000_ files describe separate characters with the same filename prefix.
            if (file.Groups[2].Value.StartsWith("5000_", StringComparison.Ordinal)) return;
            foreach (Match section in Sections.Matches(text + "\n")) {
                var stats = Stats.Match(section.Groups["body"].Value);
                if (!stats.Success) continue;
                int mask = 0;
                var row = new int[8];
                foreach (Match field in Field.Matches(stats.Groups[1].Value)) {
                    int i = Array.IndexOf(CharacterIdentityCatalog.StatNames, field.Groups[1].Value);
                    if (i >= 0 && int.TryParse(field.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out row[i]))
                        mask |= 1 << i;
                }
                string card = section.Groups["card"].Value;
                if (mask == 255) values[file.Groups[1].Value + "/" + card] = row;
            }
        }
    }
}
