using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using G4Composition;
using G4Runtime;
using Newtonsoft.Json;
using UnityEngine;

// Manual inventory numbers are independent of the technique CRC. Pin them once:
// hashing alone cannot prevent collisions in the framework's finite catalog.
internal static class FantasyManualCatalogNumbers
{
    const int First = 1, Last = 8191;
    internal static string RegistryPath => Path.Combine(SettingManager.DataDirectory, "fantasy-manual-numbers.json");
    internal static string Key(string mod, string skill) => mod + "." + mod + "." + skill + "#catalog";

    // Use the same title regardless of UI language or the order of translations.
    // The framework pin key stays separate so a renamed move keeps its number.
    internal static string Seed(string mod, HissatsuMakerDocument doc)
    {
        string title = doc.info.Where(i => i != null && !string.IsNullOrWhiteSpace(i.name))
            .OrderByDescending(i => string.Equals(i.locale, "en", StringComparison.OrdinalIgnoreCase))
            .ThenBy(i => i.locale, StringComparer.Ordinal)
            .ThenBy(i => i.name, StringComparer.Ordinal)
            .Select(i => i.name.Trim()).FirstOrDefault() ?? doc.newKey;
        return (mod.Trim() + ":" + title).Normalize(NormalizationForm.FormC);
    }

    internal static Dictionary<string, int> Allocate(Dictionary<string, string> requests, string modRoot)
    {
        if (requests.Count == 0) return new Dictionary<string, int>(StringComparer.Ordinal);
        var reserved = new HashSet<int>();
        string path = CharacterIdentityCatalog.Find(Path.Combine(DumpDataManager.CommonPath, "gamedata/item"), "item_config_");
        var items = CfgTable.Read(File.ReadAllBytes(path), path);
        foreach (var row in items.Rows.Where(r => r.Values.Length > 4 && r.Types[4] == 1)) {
            long number = row.Int(4);
            if (number >= First && number <= Last) reserved.Add((int)number);
        }
        var snapshot = Resources.Load<TextAsset>("FantasyItemCatalogReservations");
        if (snapshot == null) throw new InvalidDataException("Missing Fantasy item catalog reservation data.");
        reserved.UnionWith(JsonConvert.DeserializeObject<int[]>(snapshot.text));
        var installed = ReadInstalledPins(Path.GetDirectoryName(Path.GetFullPath(modRoot)));
        return Allocate(requests, reserved, installed, RegistryPath);
    }

    // Explicit arguments keep allocation tests independent of the user's settings.
    internal static Dictionary<string, int> Allocate(Dictionary<string, string> requests, HashSet<int> reserved,
        Dictionary<string, int> installed, string registryPath)
    {
        if (requests.Count == 0) return new Dictionary<string, int>(StringComparer.Ordinal);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(registryPath)));
        // A second editor/build cannot allocate from a stale copy concurrently.
        using var guard = new FileStream(registryPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var registry = File.Exists(registryPath)
            ? JsonConvert.DeserializeObject<Dictionary<string, int>>(File.ReadAllText(registryPath, Encoding.UTF8))
            : new Dictionary<string, int>(StringComparer.Ordinal);
        if (registry == null || registry.Any(p => string.IsNullOrEmpty(p.Key) || p.Value < 1 || p.Value > 65535))
            throw new InvalidDataException("Invalid Fantasy manual number registry; restore its backup instead of resetting owned item numbers: " + registryPath);
        var claims = new Dictionary<string, int>(registry, StringComparer.Ordinal);
        foreach (var pin in installed) {
            if (claims.TryGetValue(pin.Key, out int old) && old != pin.Value)
                throw new InvalidDataException("Installed manual number differs from the saved allocation: " + pin.Key + " (" + old + " / " + pin.Value + ")");
            claims[pin.Key] = pin.Value;
        }
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var used = new HashSet<int>(reserved);
        used.UnionWith(claims.Values);
        void Keep(string key, int number) {
            if (number < 1 || number > 65535 || reserved.Contains(number) || claims.Any(p => p.Key != key && p.Value == number) || result.Any(p => p.Key != key && p.Value == number))
                throw new InvalidDataException("Fantasy manual catalog number conflict: " + key + " = " + number + ". Existing item numbers were not reassigned.");
            result.Add(key, number); used.Add(number);
        }
        // Existing numbers belong to the mod/skill pair, never to a reusable save.
        // All claims are already reserved, including keys outside this export.
        foreach (var request in requests.OrderBy(p => p.Value, StringComparer.Ordinal).ThenBy(p => p.Key, StringComparer.Ordinal)) {
            string key = request.Key;
            if (claims.TryGetValue(key, out int pinned)) { Keep(key, pinned); continue; }
            int start = (int)(G4TextureParser.Crc32Utf8(request.Value) % Last);
            int number = 0;
            for (int i = 0; i < Last; i++) {
                int candidate = First + (start + i) % Last;
                if (!used.Contains(candidate)) { number = candidate; break; }
            }
            if (number == 0) throw new InvalidDataException("Fantasy manual catalog has no free number; no existing allocations were changed.");
            Keep(key, number);
        }
        bool changed = result.Any(p => !registry.TryGetValue(p.Key, out int old) || old != p.Value);
        foreach (var pin in result) registry[pin.Key] = pin.Value;
        if (changed) {
            string temp = registryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temp, JsonConvert.SerializeObject(new SortedDictionary<string, int>(registry, StringComparer.Ordinal), Formatting.Indented), new UTF8Encoding(false));
                if (File.Exists(registryPath)) File.Replace(temp, registryPath, registryPath + ".bak");
                else File.Move(temp, registryPath);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        return result;
    }

    internal static Dictionary<string, int> ReadInstalledPins(string parent, string space = "item_catalog")
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!Directory.Exists(parent)) return result;
        foreach (string directory in Directory.GetDirectories(parent).OrderBy(p => p, StringComparer.Ordinal)) {
            if (!File.Exists(Path.Combine(directory, "mod.toml"))) continue;
            string pins = Path.Combine(directory, "Framework/NumberPins");
            if (!Directory.Exists(pins)) continue;
            foreach (string path in Directory.GetFiles(pins, "*.toml", SearchOption.AllDirectories))
                ReadPins(File.ReadAllText(path, Encoding.UTF8), path, result, space);
        }
        foreach (string path in Directory.GetFiles(parent, "*.vrmod").OrderBy(p => p, StringComparer.Ordinal)) {
            using var archive = ZipFile.OpenRead(path);
            foreach (var entry in archive.Entries.Where(e => e.FullName.Replace('\\', '/').StartsWith("Framework/NumberPins/", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".toml", StringComparison.OrdinalIgnoreCase))) {
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                ReadPins(reader.ReadToEnd(), path + "/" + entry.FullName, result, space);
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
