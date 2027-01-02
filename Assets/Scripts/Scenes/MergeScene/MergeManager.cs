using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SFB;
using UnityEngine;
using UnityEngine.UI;
using Newtonsoft.Json.Linq;
using System.Text;

public enum ModExportType { Viola, InazumaFantasy }

public partial class MergeManager : MonoBehaviour
{
    static string ModPrefix(string modName) =>
        new string(modName.Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray()).Trim(' ', '.', '_');
    public GameObject SelectBarPrefab;
    public Transform SelectBarContentParent;
    public InputField modNameInput;
    public Dropdown exportTypeDropdown;

    public void OnClickOpen() => Loading.Perform(() => OnClickOpenCore(), "LoadingRead");

    public void OnClickExport() => Loading.Run(() => ExportSelected(), () => AppLog.Info("Mod export cancelled."));

    System.Collections.IEnumerator ExportSelected()
    {
        string[] paths = SelectBarContentParent.GetComponentsInChildren<SelectBarController>(true)
            .Select(value => value.path).Where(value => !string.IsNullOrWhiteSpace(value) && !IsInfo(value))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        if (paths.Length == 0) { AppLog.Error("Add .charamaker, .uniformmaker or .hissatsumaker saves first."); yield break; }
        string modName = modNameInput != null ? modNameInput.text.Trim() : "";
        if (string.IsNullOrWhiteSpace(modName)) { AppLog.Error("Enter a Mod name first."); yield break; }
        string[] folders = StandaloneFileBrowser.OpenFolderPanel("Export Mod", SettingManager.GetExportDirectory("modExportDirectory"), false);
        if (folders == null || folders.Length == 0 || string.IsNullOrWhiteSpace(folders[0])) yield break;
        SettingManager.RememberExportDirectory("modExportDirectory", folders[0]);
        var exportType = exportTypeDropdown != null ? (ModExportType)exportTypeDropdown.value : ModExportType.Viola;
        var documents = new List<CharacterMakerDocument>();
        var uniforms = new List<UniformMakerDocument>();
        var skills = new List<HissatsuMakerDocument>();
        for (int i = 0; i < paths.Length; i++) {
            string path = paths[i];
            Loading.UpdateText(LocalizationManager.GetText("LoadingRead") + " " + Path.GetFileName(path));
            Loading.UpdateProgress(i * 30 / paths.Length);
            yield return null;
            bool failed = false;
            try {
                if (Path.GetExtension(path).Equals(".uniformmaker", StringComparison.OrdinalIgnoreCase)) uniforms.Add(UniformMakerDocument.Read(path));
                else if (Path.GetExtension(path).Equals(".charamaker", StringComparison.OrdinalIgnoreCase)) documents.Add(CharacterMakerDocument.Read(path));
                else if (Path.GetExtension(path).Equals(".hissatsumaker", StringComparison.OrdinalIgnoreCase)) skills.Add(HissatsuMakerDocument.Read(path));
                else throw new InvalidDataException("Unsupported Maker save: " + path);
            } catch (Exception error) { AppLog.Error(Path.GetFileName(path) + ": " + error.Message); failed = true; }
            if (failed) yield break;
        }
        Loading.UpdateText(LocalizationManager.GetText("LoadingExport") + " " + modName);
        Loading.UpdateProgress(35);
        yield return null;
        string modRoot = null;
        FantasyManualCatalogNumbers.Inspection inspection = null;
        if (exportType == ModExportType.InazumaFantasy && skills.Any(s => s.isNew)) {
            if (catalogScan == null) throw new InvalidDataException(catalogError);
            while (!catalogScan.IsCompleted) yield return null;
            inspection = catalogScan.GetAwaiter().GetResult();
        }
        yield return ExportModSteps(modName, folders[0], documents, uniforms, exportType, skills, value => modRoot = value, info, inspection);
        AppLog.Result("Mod exported: " + modRoot);
        Loading.UpdateProgress(100);
    }
    public static string ExportMod(string modName, string parent, IEnumerable<CharacterMakerDocument> documents, IEnumerable<UniformMakerDocument> uniforms = null,
        ModExportType exportType = ModExportType.Viola, IEnumerable<HissatsuMakerDocument> skills = null, ModInfoDocument metadata = null)
    {
        string result = null;
        HissatsuFantasyExporter.Drain(ExportModSteps(modName, parent, documents, uniforms, exportType, skills, value => result = value, metadata));
        return result;
    }
    internal static System.Collections.IEnumerator ExportModSteps(string modName, string parent, IEnumerable<CharacterMakerDocument> documents,
        IEnumerable<UniformMakerDocument> uniforms, ModExportType exportType, IEnumerable<HissatsuMakerDocument> skills, Action<string> ready, ModInfoDocument settings = null,
        FantasyManualCatalogNumbers.Inspection inspection = null)
    {
        if (!Enum.IsDefined(typeof(ModExportType), exportType)) throw new ArgumentOutOfRangeException(nameof(exportType));
        modName = (modName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(modName)) throw new InvalidDataException("請輸入模組名稱。");
        string prefix = ModPrefix(modName);
        if (string.IsNullOrWhiteSpace(prefix)) throw new InvalidDataException("模組名稱沒有可用的資料夾字元。");
        string directory = Path.GetFullPath(parent);
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        bool packed = exportType == ModExportType.InazumaFantasy && settings?.exportVrmod == true;
        string target = Path.Combine(directory, packed ? prefix + ".vrmod" : prefix);
        if (Directory.Exists(target) || File.Exists(target))
            throw new InvalidDataException("輸出位置已有同名模組：" + target + "。請選擇其他輸出位置；不會自動附加編號或覆蓋原檔。");
        string stage = Path.Combine(directory, ".cmp-" + Guid.NewGuid().ToString("N").Substring(0, 12));
        if (Path.GetDirectoryName(Path.GetFullPath(stage)) != directory || Path.GetDirectoryName(Path.GetFullPath(target)) != directory)
            throw new InvalidDataException("Invalid mod output path.");
        Directory.CreateDirectory(stage);
        try {
            var characters = documents?.ToArray() ?? Array.Empty<CharacterMakerDocument>();
            var kits = uniforms?.ToArray() ?? Array.Empty<UniformMakerDocument>();
            var moves = skills?.ToArray() ?? Array.Empty<HissatsuMakerDocument>();
            if (moves.Length > 0 && exportType != ModExportType.InazumaFantasy) throw new InvalidDataException("HissatsuMaker saves require Inazuma Fantasy export.");
            if (characters.Length == 0 && kits.Length == 0 && moves.Length == 0) throw new InvalidDataException("No Maker documents selected.");
            string data = Path.Combine(stage, "data");
            Directory.CreateDirectory(data);
            bool viola = exportType == ModExportType.Viola;
            settings ??= new ModInfoDocument();
            if (string.IsNullOrWhiteSpace(viola ? settings.violaVersion : settings.fantasyVersion))
                throw new InvalidDataException(LocalizationManager.GetText("VersionRequired", "MergeScene"));
            bool force = !viola && settings.forceSeries;
            bool hasSeries = force || (!viola && characters.Any(c => c.identity?.useModSeries == true));
            string seriesStage = Path.Combine(stage, ".package");
            string series = hasSeries ? settings.WriteSeries(seriesStage, prefix, directory) : null;
            string[] characterIds = characters.Length > 0
                ? CharacterMakerExportBatch.Export(characters, data, modName, writeRegistry: viola,
                    techniques: moves, techniqueNamespace: exportType == ModExportType.InazumaFantasy ? prefix : null, customSeries: series)
                : Array.Empty<string>();
            if (kits.Length > 0) UniformMakerExporter.Export(kits, data, modName, writeRegistry: viola);
            if (viola) {
                var metadata = new JObject { ["Name"] = modName, ["Author"] = settings.author, ["ModVersion"] = settings.violaVersion, ["GameVersion"] = settings.gameVersion, ["ModLink"] = settings.modLink };
                File.WriteAllText(Path.Combine(stage, "mod_data.json"), metadata.ToString());
            }
            else {
                UniformMakerExporter.WriteFantasyShop(kits, data, stage, modName, force ? series : null);
                if (kits.Length > 0)
                    UniformMakerExporter.WriteFantasyUniformResources(data, stage, modName, preserveCharacterData: characters.Length > 0);
                if (characters.Length > 0)
                    CharacterFantasyExporter.WriteResources(characters, characterIds, data, stage, series, force);
                yield return HissatsuFantasyExporter.ExportSteps(moves, stage, prefix, force ? series : null, settings, inspection);
                Loading.UpdateText("Package mod " + modName);Loading.UpdateProgress(92);
                yield return null;
                WriteFantasyPackage(stage, data, prefix, modName, settings, force ? series : null);
            }
            // A newly owned staging folder is moved into a checked sibling, never an existing mod.
            yield return null;
            if (!viola) CharacterFantasyExporter.ValidatePackage(stage, characterIds);
            if (hasSeries)
                FantasyLayout.Build(stage, seriesStage, prefix);
            string package = hasSeries ? seriesStage : stage;
            if (packed) {
                string pending = Path.Combine(stage, ".archive.tmp");
                Loading.UpdateText(LocalizationManager.GetText("LoadingExport") + " " + prefix + ".vrmod");
                yield return VrmodWriter.Write(package, prefix, pending, percent => Loading.UpdateProgress(92 + percent * 7 / 100));
                File.Move(pending, target);
            } else Directory.Move(package, target);
            ready(target);
        } finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    // The Fantasy ModLoader reads assets by their game-relative path (without
    // data/common or data/dx11). It infers the root from the native file type and
    // game catalog. In particular, cpk_list.cfg.bin must never be overridden.
    static void WriteFantasyPackage(string stage, string data, string id, string name, ModInfoDocument settings, string series)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(data)), Path.GetFullPath(stage), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Fantasy data must belong to the current staging directory.");
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in new[] { "common", "dx11" }) {
            string source = Path.Combine(data, root);
            if (!Directory.Exists(source)) continue;
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal)) {
                string relative = file.Substring(source.Length + 1);
                if (files.TryGetValue(relative, out var previous))
                    throw new InvalidDataException("Inazuma Fantasy asset path occurs in both common and dx11: " + relative + " (" + previous + ")");
                files.Add(relative, file);
            }
        }
        foreach (var file in files) {
            string target = Path.Combine(stage, "assets", file.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)); File.Move(file.Value, target);
        }
        // Only this export's newly created staging directory is removed.
        Directory.Delete(data, true);
        string Quote(string value) => Newtonsoft.Json.JsonConvert.ToString(value);
        string manifest = "id = " + Quote(id) + "\nname = " + Quote(name) + "\nversion = " + Quote(settings.fantasyVersion) + "\nauthor = " + Quote(settings.author ?? "") +
            "\ndescription = " + Quote(settings.description ?? "") + "\npriority = 0\nloader_min = \"2.0.0\"\n" +
            "prefix = " + Quote(id) + "\nfolder = " + Quote(id) + "\n";
        if (series != null) manifest += "series = " + Quote(series) + "\n";
        // Overlay assets alone do not opt a Mod into execution of Lua patches.
        // Declare both the bridge module and root whenever we emit menu code.
        string luaRoot = Path.Combine(stage, "assets", "lua");
        bool hasLua = Directory.Exists(luaRoot) && Directory.GetFiles(luaRoot, "*.lua", SearchOption.AllDirectories).Length > 0;
        if (Directory.Exists(Path.Combine(stage, "content")))
            manifest += "requires = [\"VRFW>=" + (Directory.Exists(Path.Combine(stage,"content","anims")) ? "0.4.10" : "0.2.4") + "\"]\noptional = " +
                (hasLua ? "[\"InazumaFantasy\", \"VictoryRoadDeluxe\", \"BetterQoL\", \"ClassicRecruitment\"]" : "[\"InazumaFantasy\", \"VictoryRoadDeluxe\"]") + "\n";
        if (hasLua)
            manifest += "loader_modules = [\"lua_bridge\"]\nlua_roots = [\"assets/lua\"]\n";
        File.WriteAllText(Path.Combine(stage, "mod.toml"), manifest, new UTF8Encoding(false));
    }

}
