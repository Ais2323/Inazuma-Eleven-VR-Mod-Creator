using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

internal static class TelopMakerCli
{
    internal const string PathKey = "hissatsuTelopMakerPath";
    internal static string Folder => SettingManager.Settings.TryGetValue(PathKey, out var path) ? path : "";
    const string Cli = "HissatsuTelopCLI.exe", Maker = "HissatsuTelopMaker.exe";
    static string Presets(string root) => Path.Combine(root, "assets", "presets");

    internal static bool Available(string root)
    {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        return !string.IsNullOrWhiteSpace(root) && Path.IsPathRooted(root)
            && File.Exists(Path.Combine(root, Cli)) && File.Exists(Path.Combine(root, Maker))
            && Directory.Exists(Presets(root));
#else
        return false;
#endif
    }

    internal static (string id, string label)[] Fonts(string root)
    {
        var fonts = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (string dir in new[] { Path.Combine(root, "assets", "fonts"), Path.Combine(root, "custom", "fonts") }) {
            if (!Directory.Exists(dir)) continue;
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string manifest = Path.Combine(dir, "manifest.json");
            if (File.Exists(manifest) && JObject.Parse(File.ReadAllText(manifest))["fonts"] is JArray entries) {
                foreach (var entry in entries.OfType<JObject>()) {
                    string id = (string)entry["id"], file = (string)entry["file"];
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(file) || !File.Exists(Path.Combine(dir, file))) continue;
                    known.Add(file);
                    fonts[id] = (string)entry["label"] ?? Path.GetFileNameWithoutExtension(file);
                }
            }
            // HLM assigns an ID from the filename to loose fonts without a manifest entry.
            foreach (string path in Directory.EnumerateFiles(dir)) {
                string file = Path.GetFileName(path);
                if (known.Contains(file) || !(Path.GetExtension(file).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc")) continue;
                string id = "custom_" + new string(file.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
                fonts[id] = Path.GetFileNameWithoutExtension(file);
            }
        }
        return fonts.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase).Select(p => (p.Key, p.Value)).ToArray();
    }

    internal static bool IsHan(char c) => c >= '\u3400' && c <= '\u9fff';

    internal static string ResolveFont(string name, string selectedFont)
    {
        if (!string.IsNullOrEmpty(selectedFont)) return selectedFont;
        if (name.Any(c => c >= '\u3040' && c <= '\u30ff' || c >= '\uff66' && c <= '\uff9f'))
            return "custom_1738076207_A_OTF_HarucraftStd_Heavy_otf";
        if (name.Any(IsHan)) return "custom_Yu_Gi_Oh_DFKaiW5_A_SC_ttf";
        return ""; // Use the element preset's Latin font in every locale.
    }

    internal static string Automatic(string root, int element)
    {
        string file = element switch {
            1 => "00_hissatsu_blue", 2 => "01_hissatsu_green", 3 => "02_hissatsu_fire",
            4 => "03_hissatsu_earth", _ => "09_hissatsu_void"
        };
        return Path.Combine(Presets(root), "default", file + ".json");
    }

    internal sealed class Result
    {
        internal readonly Dictionary<string, byte[]> images = new();
        internal readonly Dictionary<string, byte[]> glyphs = new();
        internal readonly Dictionary<string, List<string>> checks = new();
        internal readonly List<string> errors = new();
    }

    static string Quote(string value) => "\"" + value.Replace("\"", "\"\"").Replace('\r',' ').Replace('\n',' ') + "\"";

    // No language column: each row already contains localized text. Keep one renderer batch.
    internal static Result Render(string root, string preset, (string locale,string name,string fontId)[] jobs,
        CancellationToken token, IProgress<int> progress = null)
    {
        token.ThrowIfCancellationRequested();
        var result = new Result();
        var canvas = JObject.Parse(File.ReadAllText(preset))["canvas"];
        int scale = (int?)canvas?["w"] > 2048 || (int?)canvas?["h"] > 2048 ? 1 : 2;
        string temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "HLM_" + Guid.NewGuid().ToString("N"))).FullName;
        try {
            string csv = Path.Combine(temp, "jobs.csv"), output = Directory.CreateDirectory(Path.Combine(temp, "output")).FullName;
            var probes = new Dictionary<string,string>();
            using (var writer = new StreamWriter(csv, false, new UTF8Encoding(true))) {
                writer.WriteLine("preset,header,name,output,scale,font");
                for (int i = 0; i < jobs.Length; i++) {
                    string font = ResolveFont(jobs[i].name, jobs[i].fontId);
                    writer.WriteLine($"{Quote(preset)},,{Quote(jobs[i].name)},title{i},{scale},{Quote(font)}");
                    // HLM 3.1 can silently drop individual Han glyphs even with a valid font.
                    // Test the actual renderer in the same batch, sharing probes across languages.
                    var checks = result.checks[jobs[i].locale] = new List<string>();
                    foreach (char ch in jobs[i].name.Where(IsHan).Distinct()) {
                        string key = font + ":" + ch;
                        checks.Add(key);
                        if (probes.ContainsKey(key)) continue;
                        string id = "check" + probes.Count;
                        probes.Add(key, id);
                        writer.WriteLine($"{Quote(preset)},,{ch},{id},1,{Quote(font)}");
                    }
                }
            }
            var start = new ProcessStartInfo(Path.Combine(root, Cli),
                $"\"{csv}\" --out \"{output}\" --exe \"{Path.Combine(root, Maker)}\"") {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var process = Process.Start(start);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            var watch = Stopwatch.StartNew();
            int last = -1;
            while (!process.WaitForExit(250)) {
                if (token.IsCancellationRequested || watch.Elapsed.TotalSeconds > 240 + 10 * probes.Count) {
                    Stop(process);
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("HissatsuTelopCLI");
                }
                int count = Directory.GetFiles(output, "*.png", SearchOption.AllDirectories).Length;
                if (last != count) progress?.Report(5 + 80 * count / (jobs.Length + probes.Count));
                last = count;
            }
            token.ThrowIfCancellationRequested();
            var files = Directory.GetFiles(output, "*.png", SearchOption.AllDirectories);
            foreach (var probe in probes) {
                string path = files.FirstOrDefault(p => Path.GetFileName(p) == probe.Value + ".png");
                if (path != null && new FileInfo(path).Length <= 16 * 1024 * 1024)
                    result.glyphs[probe.Key] = File.ReadAllBytes(path);
            }
            for (int i = 0; i < jobs.Length; i++) {
                string file = files.FirstOrDefault(p => Path.GetFileName(p).Equals($"title{i}.png", StringComparison.OrdinalIgnoreCase));
                try {
                    if (file == null) throw new InvalidDataException("Missing PNG");
                    if (new FileInfo(file).Length > 16 * 1024 * 1024) throw new InvalidDataException("PNG > 16 MB");
                    var bytes = File.ReadAllBytes(file);
                    HissatsuTelop.ValidatePng(bytes);
                    result.images.Add(jobs[i].locale, bytes);
                } catch (Exception e) { result.errors.Add(jobs[i].locale + " · " + e.Message); }
            }
            if (process.ExitCode != 0 || result.errors.Count > 0) {
                string log = (stderr.Result + "\n" + stdout.Result).Trim();
                result.errors.Add($"CLI ({process.ExitCode}) " + log.Substring(0, Math.Min(400, log.Length)));
            }
            return result;
        } finally {
            try { Directory.Delete(temp, true); }
            catch (IOException) { result.errors.Add(temp); }
            catch (UnauthorizedAccessException) { result.errors.Add(temp); }
        }
    }

    static void Stop(Process process)
    {
        if (process.HasExited) return;
        using var kill = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
            $"/PID {process.Id} /T /F") { UseShellExecute = false, CreateNoWindow = true });
        kill.WaitForExit(5000);
        if (!process.HasExited) process.Kill();
        process.WaitForExit(3000);
    }
}
