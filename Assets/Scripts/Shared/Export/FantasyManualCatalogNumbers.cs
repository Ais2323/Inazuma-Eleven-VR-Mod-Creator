using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using G4Composition;
using G4Runtime;
using Newtonsoft.Json;

internal static class FantasyManualCatalogNumbers
{
    const int First = 1, Last = 8191;
    internal static string Key(string mod, string skill) => mod + "." + mod + "." + skill + "#catalog";

    static string Title(HissatsuMakerDocument doc) =>
        doc.info.Where(i => i != null && !string.IsNullOrWhiteSpace(i.name))
            .OrderByDescending(i => string.Equals(i.locale, "en", StringComparison.OrdinalIgnoreCase))
            .ThenBy(i => i.locale, StringComparer.Ordinal)
            .Select(i => i.name.Trim()).FirstOrDefault() ?? doc.newKey;

    static HashSet<int> ReadRetailItemNumbers()
    {
        // MergeScene can start before any maker has initialized the dump paths.
        if (string.IsNullOrWhiteSpace(DumpDataManager.CommonPath) && !DumpDataManager.ValidateSavedPath())
            throw new InvalidDataException("Cannot load the item catalog. Check the dump folder: " + DumpDataManager.LastError);
        var reserved = new HashSet<int>();
        string path = CharacterIdentityCatalog.Find(Path.Combine(DumpDataManager.CommonPath, "gamedata/item"), "item_config_");
        var items = CfgTable.Read(File.ReadAllBytes(path), path);
        foreach (var row in items.Rows.Where(r => r.Values.Length > 4 && r.Types[4] == 1)) {
            long number = row.Int(4);
            if (number >= First && number <= Last) reserved.Add((int)number);
        }
        return reserved;
    }


    // Read the identity and titles without loading motion and audio banks.
    internal static HissatsuMakerDocument NewSkill(string file)
    {
        using var stream = File.OpenText(file);
        using var reader = new JsonTextReader(stream);
        var doc = new HissatsuMakerDocument();
        bool hasInfo = false;
        while (reader.Read()) {
            if (reader.TokenType != JsonToken.PropertyName || reader.Depth != 1) continue;
            switch ((string)reader.Value) {
                case "isNew":
                    if (reader.ReadAsBoolean() != true) return null;
                    doc.isNew = true;
                    break;
                case "newKey": doc.newKey = reader.ReadAsString(); break;
                case "info":
                    reader.Read();
                    doc.info = JsonSerializer.CreateDefault().Deserialize<List<HissatsuLocalizedInfo>>(reader);
                    foreach (var item in doc.info) item.telopPng = null;
                    hasInfo = true;
                    break;
                default: reader.Skip(); break;
            }
            if (doc.isNew && hasInfo && !string.IsNullOrWhiteSpace(doc.newKey)) return doc;
        }
        return null;
    }

    internal sealed class Inspection
    {
        internal HashSet<int> reserved;
        internal Dictionary<string,int> installed;
        string[] selected;
        int[] selectedIds;
        int first;
        string selectedMod;
        bool shifted;
        Dictionary<string,int> numbers;

        static string Range(int start, int count) => count <= 1 ? start.ToString() : start + "–" + (start + count - 1);

        static string[] Keys(string mod, IEnumerable<HissatsuMakerDocument> docs)
        {
            var keys = docs.Where(d => d.isNew).Select(d => Key(mod, HissatsuFantasyExporter.TechniqueVoiceCue(d)))
                .OrderBy(k => k, StringComparer.Ordinal).ToArray();
            for (int i = 1; i < keys.Length; i++)
                if (keys[i] == keys[i - 1]) throw new InvalidDataException("Duplicate new skill save: " + keys[i]);
            return keys;
        }

        void Resolve(string mod, int[] ids, string[] keys)
        {
            if (selected != null && selectedMod == mod && selectedIds.SequenceEqual(ids) && selected.SequenceEqual(keys)) return;
            if (ids.Length > keys.Length) throw new InvalidDataException(LocalizationManager.GetText("CatalogIdMultiple", "MergeScene"));
            int start = ids.Length > 0 ? ids[0] : First + (int)(G4TextureParser.Crc32Utf8(mod.Trim().Normalize(NormalizationForm.FormC)) % Last);
            var used = new HashSet<int>(reserved);
            var own = new HashSet<string>(keys, StringComparer.Ordinal);
            used.UnionWith(installed.Where(p => !own.Contains(p.Key)).Select(p => p.Value));
            var planned = new Dictionary<string,int>(StringComparer.Ordinal);
            var taken = new HashSet<int>();
            bool unavailable = false;
            for (int i = 0; i < keys.Length; i++) {
                int n = i < ids.Length ? ids[i] : ids.Length == 0 ? start + i : ids[ids.Length - 1] + (i - ids.Length + 1);
                if (n > Last || used.Contains(n) || !taken.Add(n)) {
                    unavailable = true;
                    break;
                }
                planned.Add(keys[i], n);
            }
            int candidate = unavailable ? Available(start, keys.Length, used) : start;
            if (unavailable) {
                planned.Clear();
                for (int i = 0; i < keys.Length; i++) planned.Add(keys[i], candidate + i);
            }
            numbers = planned;
            shifted = unavailable;
            first = candidate;
            selected = keys;
            selectedMod = mod;
            selectedIds = ids;
        }

        string Warning() => LocalizationManager.GetText(
            selectedIds.Length == 0 ? "CatalogIdAutoShift" : "CatalogIdUsed", "MergeScene")
            + "\n" + LocalizationManager.GetText(selectedIds.Length == 0 ? "CatalogIdWillUse" : "CatalogIdFree", "MergeScene")
            + " " + Range(first, selected.Length);

        internal Dictionary<string,int> Allocate(string mod, IEnumerable<HissatsuMakerDocument> docs, ModInfoDocument settings)
        {
            var ids = settings?.ValidateCatalogId() ?? Array.Empty<int>();
            var keys = Keys(mod, docs);
            if (keys.Length == 0) return new Dictionary<string,int>();
            Resolve(mod, ids, keys);
            if (shifted && ids.Length > 0) throw new InvalidDataException(Warning());
            if (shifted) AppLog.Warning(Warning());
            return numbers;
        }

        internal string Status(string mod, int[] ids, HissatsuMakerDocument[] skills, out bool conflict)
        {
            var keys = Keys(mod, skills);
            conflict = false;
            if (keys.Length == 0 && ids.Length == 0) return null;
            Resolve(mod, ids, keys.Length == 0 ? ids.Select(n => "#" + n).ToArray() : keys);
            conflict = shifted;
            if (shifted && ids.Length > 0) return Warning();
            string status = shifted ? Warning() : LocalizationManager.GetText(
                ids.Length == 0 ? "CatalogIdAutomatic" : "CatalogAvailable", "MergeScene") + " " + (ids.Length > 1 ? string.Join(", ", selected.Select(k => numbers[k])) : Range(first, keys.Length));
            if (keys.Length <= 1) return status;
            var titles = skills.Where(d => d.isNew).ToDictionary(
                d => Key(mod, HissatsuFantasyExporter.TechniqueVoiceCue(d)), Title);
            return status + "\n" + string.Join("\n", keys.Select(k => numbers[k] + "  " + titles[k]));
        }
    }

    internal static Task<Inspection> InspectAsync()
    {
        string folder = FantasyCharacterStats.Folder;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder) ||
            !Directory.EnumerateFileSystemEntries(folder).Any())
            return Task.FromResult(new Inspection {
                reserved = new HashSet<int>(),
                installed = new Dictionary<string,int>(StringComparer.Ordinal)
            });
        var reserved = ReadRetailItemNumbers();
        return Task.Run(() => new Inspection {
            reserved = reserved,
            installed = ReadInstalledPins(folder, fixedItems: reserved)
        });
    }

    // Search for a whole block. Never split a batch across occupied IDs or 8191/1.
    static int Available(int start, int count, HashSet<int> used)
    {
        int run = 0, fallback = 0;
        for (int n = First; n <= Last; n++) {
            run = used.Contains(n) ? 0 : run + 1;
            if (run < count) continue;
            int candidate = n - count + 1;
            if (candidate >= start) return candidate;
            if (fallback == 0) fallback = candidate;
        }
        if (fallback != 0) return fallback;
        throw new InvalidDataException(LocalizationManager.GetText("CatalogIdFull", "MergeScene"));
    }

    // Fixed item rows in VRFW.Game.Table bypass Framework/NumberPins.
    static void ReadFixedItems(string text, HashSet<int> numbers)
    {
        if (text.IndexOf("catalog_no", StringComparison.Ordinal) < 0) return;
        foreach (string raw in text.Split('\n')) {
            int comment = raw.IndexOf('#');
            string line = comment < 0 ? raw : raw.Substring(0, comment);
            foreach (Match match in Regex.Matches(line, @"\bcatalog_no\s*=\s*(0x[\da-fA-F_]+|[0-9_]+)\b")) {
                string token = match.Groups[1].Value.Replace("_", "");
                bool hex = token.StartsWith("0x", StringComparison.Ordinal);
                if (int.TryParse(hex ? token.Substring(2) : token, hex ? NumberStyles.HexNumber : NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int number) && number > 0) numbers.Add(number);
            }
        }
    }

    internal static Dictionary<string, int> ReadInstalledPins(string parent, string space = "item_catalog", HashSet<int> fixedItems = null)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!Directory.Exists(parent)) return result;
        foreach (string directory in Directory.GetDirectories(parent).OrderBy(p => p, StringComparer.Ordinal)) {
            if (!File.Exists(Path.Combine(directory, "mod.toml"))) continue;
            string content = Path.Combine(directory, "Content");
            if (fixedItems != null && Directory.Exists(content))
                foreach (string file in Directory.EnumerateFiles(content, "*.toml", SearchOption.AllDirectories))
                    ReadFixedItems(File.ReadAllText(file, Encoding.UTF8), fixedItems);
            string pins = Path.Combine(directory, "Framework/NumberPins");
            if (!Directory.Exists(pins)) continue;
            foreach (string path in Directory.GetFiles(pins, "*.toml", SearchOption.AllDirectories))
                ReadPins(File.ReadAllText(path, Encoding.UTF8), path, result, space);
        }
        foreach (string path in Directory.GetFiles(parent, "*.vrmod").OrderBy(p => p, StringComparer.Ordinal)) {
            using var archive = ZipFile.OpenRead(path);
            foreach (var entry in archive.Entries.Where(e => e.FullName.EndsWith(".toml", StringComparison.OrdinalIgnoreCase))) {
                string name = entry.FullName.Replace('\\', '/');
                bool pins = name.StartsWith("Framework/NumberPins/", StringComparison.OrdinalIgnoreCase);
                if (!pins && (fixedItems == null || !name.StartsWith("Content/", StringComparison.OrdinalIgnoreCase))) continue;
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                if (pins) ReadPins(reader.ReadToEnd(), path + "/" + entry.FullName, result, space);
                else ReadFixedItems(reader.ReadToEnd(), fixedItems);
            }
        }
        return result;
    }

    internal static void ReadPins(string text, string source, Dictionary<string, int> result, string space = "item_catalog")
    {
        if (!Regex.IsMatch(text, @"(?m)^\s*space\s*=\s*[""']" + Regex.Escape(space) + @"[""']\s*(?:#.*)?$")) return;
        bool numbers = false;
        foreach (string raw in text.Split('\n')) {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            if (line.StartsWith("[", StringComparison.Ordinal)) { numbers = Regex.IsMatch(line, @"^\[numbers\]\s*(?:#.*)?$"); continue; }
            if (!numbers) continue;
            var match = Regex.Match(line, "^(\"(?:\\\\.|[^\"\\\\])*\"|'[^']*')\\s*=\\s*(0x[0-9a-fA-F_]+|[0-9_]+)\\s*(?:#.*)?$");
            if (!match.Success) throw new InvalidDataException("Unsupported " + space + " pin syntax: " + source + " / " + line);
            string token = match.Groups[1].Value;
            string key = token[0] == '\'' ? token.Substring(1, token.Length - 2) : JsonConvert.DeserializeObject<string>(token);
            string value = match.Groups[2].Value.Replace("_", "");
            int number = value.StartsWith("0x", StringComparison.Ordinal) ? int.Parse(value.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) : int.Parse(value, CultureInfo.InvariantCulture);
            if (result.TryGetValue(key, out int old) && old != number) throw new InvalidDataException("Conflicting installed manual pins: " + key + " / " + source);
            result[key] = number;
        }
    }
}
