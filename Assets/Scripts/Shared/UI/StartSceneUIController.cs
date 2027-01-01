using G4Composition;
using UnityEngine;
using UnityEngine.UI;
using SFB;
using System.IO;

public class StartSceneUIController : BaseUIController
{
    public InputField dirInputField;
    public Button LoadDumpBtn;
    public Text DirPlaceholderText;
    public Text BrowseText;
    public Text LoadDump;
    public string endSceneName;

    public string path = "";
    public bool fantasyMods, telopMaker;
    string FolderHint => telopMaker ? "TelopMakerHint" : fantasyMods ? "FantasyModsHint" : "dirPlaceholder";

    void Awake()
    {
        if (fantasyMods || telopMaker) {
            path = telopMaker ? TelopMakerCli.Folder : FantasyCharacterStats.Folder;
            dirInputField.SetTextWithoutNotify(path);
            dirInputField.onEndEdit.AddListener(SaveOptionalPath);
            return;
        }
        dirInputField.text = SettingManager.Settings["path"];
        path = dirInputField.text;
        if (LoadDumpBtn) LoadDumpBtn.interactable = !string.IsNullOrWhiteSpace(path);
        if (endSceneName != "")
        {
            if (DumpDataManager.ValidateSavedPath()) ScenePageCache.Open(endSceneName);
        }
        
    }

    void SaveOptionalPath(string input)
    {
        string folder = input.Trim().Trim('"');
        if (telopMaker) {
            if (folder.Length > 0 && !TelopMakerCli.Available(folder)) {
                dirInputField.SetTextWithoutNotify(path = TelopMakerCli.Folder);
                AppLog.Warning(LocalizationManager.GetText("InvalidTelopMaker", "SettingScene"));
                return;
            }
            dirInputField.SetTextWithoutNotify(path = folder);
            SettingManager.UpdateInfo(TelopMakerCli.PathKey, folder);
            return;
        }
        if (folder.Length > 0 && !FantasyCharacterStats.Exists(folder)) {
            dirInputField.SetTextWithoutNotify(path = FantasyCharacterStats.Folder);
            AppLog.Warning(LocalizationManager.GetText("InvalidFantasyMods", "SettingScene"));
            return;
        }
        dirInputField.SetTextWithoutNotify(path = folder);
        SettingManager.UpdateInfo(FantasyCharacterStats.PathKey, folder);
        FantasyCharacterStats.Invalidate();
    }

    public override void UpdateLocalization()
    {
        DirPlaceholderText.text = LocalizationManager.GetText(FolderHint);
        BrowseText.text = LocalizationManager.GetText("browse");
        if (LoadDump) LoadDump.text = LocalizationManager.GetText("loadDump");
    }

    public void OnChangePath(string _)
    {
        path = dirInputField.text;
        if (LoadDumpBtn) LoadDumpBtn.interactable = path != "";
    }

    public void OnClickBrowse()
    {
        // 異步或同步開啟
        string[] paths = StandaloneFileBrowser.OpenFolderPanel(LocalizationManager.GetText(FolderHint), path, false);

        if (paths == null || paths.Length == 0) return;
        if (fantasyMods || telopMaker) SaveOptionalPath(paths[0]);
        else dirInputField.text = paths[0];
    }

    public void OnClickLoadDump() => Loading.Perform(() => OnClickLoadDumpCore(), "LoadingDump");

    void OnClickLoadDumpCore()
    {
        if (Directory.Exists(path) == false) return;
        // 更新load Dump路徑
        bool isSuccess = DumpDataManager.UpdateRootPath(path);
        dirInputField.text = SettingManager.Settings["path"];
        
        if (isSuccess == false)
        {
            AppLog.Warning("Dump Path is invalid");
            return;
        }
        if (endSceneName != "")
        {
            ScenePageCache.Open(endSceneName);
        }
    }
}
