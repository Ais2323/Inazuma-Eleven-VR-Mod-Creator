using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using G4Composition;
using Newtonsoft.Json;
using UnityEngine;

public sealed class ModInfoDocument
{
    public int schema = 1;
    public string modName = "", author = "", violaVersion = "1.0", fantasyVersion = "1.0.0";
    public string gameVersion = "", modLink = "", description = "Created with Inazuma Eleven VR Mod Creator";
    public ModExportType exportType;
    public bool forceSeries;
    public bool exportVrmod;
    public string manualCatalogId = "";
    public int[] ValidateCatalogId()
    {
        if (string.IsNullOrWhiteSpace(manualCatalogId)) return Array.Empty<int>();
        var seen = new HashSet<int>();
        return manualCatalogId.Split(',', '，').Select(token => {
            if (!int.TryParse(token.Trim(), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int n) || n < 1 || n > 8191 || !seen.Add(n))
                throw new InvalidDataException(LocalizationManager.GetText("InvalidCatalogId", "MergeScene"));
            return n;
        }).ToArray();
    }
    public Dictionary<string,string> seriesNames = new Dictionary<string,string>();
    public byte[] icon, iconOff;
    public byte[] InactiveIcon() => iconOff ?? (icon == null ? null : ConvertIcon(icon, true));

    public static ModInfoDocument Read(string path)
    {
        var data = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
        var doc = data.ToObject<ModInfoDocument>();
        if ((int?)data["schema"] != 1 || data["modName"] == null || doc.seriesNames == null ||
            !Enum.IsDefined(typeof(ModExportType), doc.exportType))
            throw new InvalidDataException("Invalid .infomaker file: " + path);
        doc.modName ??= "";
        doc.author ??= "";
        // Legacy numeric zero meant automatic. Keep draft text, even "0", editable.
        if (doc.manualCatalogId == null ||
            (data["manualCatalogId"]?.Type == Newtonsoft.Json.Linq.JTokenType.Integer && doc.manualCatalogId == "0"))
            doc.manualCatalogId = "";
        doc.gameVersion ??= "";
        doc.modLink ??= "";
        doc.description ??= "";
        doc.violaVersion ??= "1.0";
        doc.fantasyVersion ??= "1.0.0";
        if (doc.icon != null) doc.icon = ConvertIcon(doc.icon);
        if (doc.iconOff != null) doc.iconOff = ConvertIcon(doc.iconOff, true);
        return doc;
    }

    public void Save(string path)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(temp, JsonConvert.SerializeObject(this, Formatting.None), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static byte[] ConvertIcon(byte[] bytes, bool dim = false, bool whiteMask = false)
    {
        var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        Texture2D image = null;
        try {
            if (bytes.Length < 24 || bytes[0]!=137 || bytes[1]!=80 || bytes[2]!=78 || bytes[3]!=71 || !source.LoadImage(bytes))
                throw new InvalidDataException("Invalid series PNG.");
            if (source.width == 144 && source.height == 96) {
                if (!dim && !whiteMask) return bytes;
                return EncodeMask(source, dim);
            }
            image = new Texture2D(144, 96, TextureFormat.RGBA32, false);
            source.wrapMode = TextureWrapMode.Clamp;
            float scale = Mathf.Min(144f / source.width, 96f / source.height);
            for (int y = 0; y < 96; ++y)
                for (int x = 0; x < 144; ++x) {
                    float u = (x - 71.5f) / (scale * source.width) + .5f;
                    float v = (y - 47.5f) / (scale * source.height) + .5f;
                    Color c = u < 0 || u > 1 || v < 0 || v > 1 ? Color.clear : source.GetPixelBilinear(u, v);
                    image.SetPixel(x, y, c);
                }
            image.Apply();
            if (dim || whiteMask) return EncodeMask(image, dim);
            return image.EncodeToPNG();
        } finally {
            Release(source);
            if (image) Release(image);
        }
    }

    // Native series tabs use black at 40% opacity. Keep edge coverage and
    // avoid darkening an already prepared 40% PNG again on every load.
    static byte[] EncodeMask(Texture2D image, bool inactive)
    {
        var pixels = image.GetPixels32();
        int peak = pixels.Max(p => (int)p.a);
        byte rgb = inactive ? (byte)0 : (byte)255;
        for (int i = 0; i < pixels.Length; i++) {
            byte a = pixels[i].a;
            if (inactive && peak > 102) a = (byte)((a * 102 + peak / 2) / peak);
            if (!inactive && peak > 0) a = (byte)((a * 255 + peak / 2) / peak);
            pixels[i] = new Color32(rgb, rgb, rgb, a);
        }
        image.SetPixels32(pixels);
        image.Apply();
        return image.EncodeToPNG();
    }

    static void Release(Texture2D texture)
    {
        if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
        else UnityEngine.Object.DestroyImmediate(texture);
    }

    internal string WriteSeries(string stage, string prefix, string parent)
    {
        var names = CharacterIdentityCatalog.Locales.Where(key => seriesNames.TryGetValue(key, out var s) && !string.IsNullOrWhiteSpace(s)).ToList();
        if (names.Count == 0 || icon == null)
            throw new InvalidDataException(LocalizationManager.GetText("SeriesRequired", "MergeScene"));
        string section = "Maker" + G4Runtime.G4TextureParser.Crc32Utf8(prefix).ToString("X8");
        string folder = Path.Combine(stage, "Content", "Series", section);
        Directory.CreateDirectory(folder);
        string fallback = names.Contains("en") ? "en" : names.First();
        string values = string.Join(", ", CharacterIdentityCatalog.Locales.Select(key =>
            key + " = " + JsonConvert.ToString(seriesNames[names.Contains(key) ? key : fallback].Trim())));
        string text = "type = \"VRFW.Series\"\n[[add]]\nname = { " + values + " }\norder = 100\n" +
            "belong_team = true\nexclusive = true\nalbum_page = 2\n";
        File.WriteAllText(Path.Combine(folder, section + ".toml"), text, new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(folder, "icon.png"), icon);
        File.WriteAllBytes(Path.Combine(folder, "icon_off.png"), InactiveIcon());
        string series = prefix + ".Series." + section;
        WriteSeriesPin(stage, parent, prefix, series);
        return series;
    }

    static void WriteSeriesPin(string stage, string parent, string prefix, string series)
    {
        // VRFW writes 206 + series type into a byte. Types through 18 are reserved by the base pack.
        var pins = FantasyManualCatalogNumbers.ReadInstalledPins(parent, "chara_series_type");
        string key = CharacterFantasyExporter.SeriesKey(series);
        const int first = 19, count = 255 - 206 - first + 1;
        int start = (int)(G4Runtime.G4TextureParser.Crc32Utf8(prefix) % count);
        int number = pins.TryGetValue(key, out int existing) ? existing : Enumerable.Range(0, count)
            .Select(i => first + (start + i) % count).FirstOrDefault(n => !pins.ContainsValue(n));
        if (number < first || number >= first + count || pins.Any(pair => pair.Key != key && pair.Value == number))
            throw new InvalidDataException("No available series type (19-49) for " + key);
        string pinFolder = Path.Combine(stage, "Framework", "NumberPins");
        Directory.CreateDirectory(pinFolder);
        File.WriteAllText(Path.Combine(pinFolder, "chara_series_type.toml"),
            "type = \"VRFW.Framework.NumberPins\"\nspace = \"chara_series_type\"\n\n[numbers]\n" +
            JsonConvert.ToString(key) + " = " + number + "\n", new UTF8Encoding(false));
    }
}
