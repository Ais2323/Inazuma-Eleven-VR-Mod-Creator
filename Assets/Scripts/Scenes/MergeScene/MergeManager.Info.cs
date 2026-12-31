using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using G4Composition;
using SFB;
using UnityEngine;
using UnityEngine.UI;

public partial class MergeManager
{
    public InputField folderInput;
    public Button browseButton, saveButton;
    public ScrollRect infoScroll;

    ModInfoDocument info = new ModInfoDocument();
    string sourceFolder = "", infoPath;
    Dropdown language;
    Toggle force;
    RawImage preview, offPreview;
    Button offButton, resetOff;
    CancellationTokenSource translation;
    static readonly string[] locales = CharacterIdentityCatalog.Locales;
    static readonly string[] extensions = { "charamaker", "uniformmaker", "hissatsumaker", "infomaker" };
    static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    static bool IsInfo(string path) => Paths.Equals(Path.GetExtension(path), ".infomaker");
    string StartDirectory => Directory.Exists(sourceFolder) ? sourceFolder : SettingManager.GetExportDirectory("mergeSourceDirectory");
    string Locale => locales[language.value];
    bool Fantasy => info.exportType == ModExportType.InazumaFantasy;
    InputField Field(string key) => infoScroll.content.Find(key).GetComponent<InputField>();
    static string T(string key) => LocalizationManager.GetText(key, "MergeScene");

    Text catalogStatus;
    System.Threading.Tasks.Task<FantasyManualCatalogNumbers.Inspection> catalogScan;
    HissatsuMakerDocument[] catalogSkills = Array.Empty<HissatsuMakerDocument>();
    string catalogError, skillError;

    async void PrepareCatalog()
    {
        try {
            catalogScan = FantasyManualCatalogNumbers.InspectAsync();
            await catalogScan;
        } catch (Exception e) {
            catalogError = e.Message;
        }
        if (this && catalogStatus) CheckCatalogId();
    }

    void ShowCatalogStatus(string message, bool warning = false)
    {
        catalogStatus.text = message ?? "";
        catalogStatus.color = warning ? new Color(1f,.72f,.27f) : Color.white;
        catalogStatus.gameObject.SetActive(!string.IsNullOrEmpty(message));
        if (catalogStatus.gameObject.activeSelf) {
            LayoutRebuilder.ForceRebuildLayoutImmediate(infoScroll.content);
            catalogStatus.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                Mathf.Max(22, Mathf.Ceil(catalogStatus.preferredHeight) + 4));
        }
        Resize(infoScroll.content);
    }

    void CheckCatalogId()
    {
        bool automatic = string.IsNullOrWhiteSpace(info.manualCatalogId);
        if (!Fantasy || (automatic && (catalogSkills.Length == 0 || string.IsNullOrWhiteSpace(info.modName)))) {
            if (catalogStatus.gameObject.activeSelf) ShowCatalogStatus(null);
            return;
        }
        try {
            var ids = info.ValidateCatalogId();
            if (catalogError != null || skillError != null) {
                ShowCatalogStatus(catalogError ?? skillError, true);
                return;
            }
            if (catalogScan == null || !catalogScan.IsCompleted) {
                if (!catalogStatus.gameObject.activeSelf) ShowCatalogStatus(T("CatalogChecking"));
                return;
            }
            var result = catalogScan.GetAwaiter().GetResult();
            string status = result.Status(ModPrefix(info.modName.Trim()), ids, catalogSkills, out bool conflict);
            ShowCatalogStatus(status, conflict);
        } catch (Exception e) {
            ShowCatalogStatus(e.Message, true);
        }
    }

    void Start()
    {
        browseButton.onClick.AddListener(() => Loading.Perform(() => {
            var result = StandaloneFileBrowser.OpenFolderPanel(T("Browse"), StartDirectory, false);
            if (result?.Length > 0) LoadFolder(result[0]);
        }, "LoadingRead"));
        folderInput.onEndEdit.AddListener(path => {
            folderInput.SetTextWithoutNotify(sourceFolder);
            if (!string.IsNullOrWhiteSpace(path) && !Paths.Equals(path, sourceFolder))
                Loading.Perform(() => LoadFolder(path.Trim().Trim('"')), "LoadingRead");
        });
        saveButton.onClick.AddListener(() => Loading.Perform(SaveInfo, "LoadingSave"));
        var content = infoScroll.content;
        int index = content.Find("DescriptionLabel").GetSiblingIndex();
        var numberLabel = Instantiate(content.Find("AuthorLabel"), content);
        numberLabel.name = "CatalogIdLabel";
        numberLabel.SetSiblingIndex(index);
        LocalizationObject.BindText(numberLabel.GetComponent<Text>(), "CatalogId", "MergeScene");
        var number = Instantiate(Field("Author"), content);
        number.name = "CatalogId";
        number.transform.SetSiblingIndex(index + 1);
        number.contentType = InputField.ContentType.Standard;
        number.characterLimit = 0;
        catalogStatus = new GameObject("CatalogStatus", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        catalogStatus.transform.SetParent(content, false);
        catalogStatus.transform.SetSiblingIndex(index + 2);
        catalogStatus.font = number.textComponent.font;
        catalogStatus.fontSize = 16;
        catalogStatus.supportRichText = false;
        catalogStatus.raycastTarget = false;
        catalogStatus.gameObject.SetActive(false);
        number.onValueChanged.AddListener(value => {
            info.manualCatalogId = value;
            CheckCatalogId();
        });
        language = content.Find("Language").GetComponent<Dropdown>();
        language.ClearOptions();
        language.AddOptions(new List<string> { "Deutsch", "English", "Español", "Français", "Italiano", "日本語", "Português", "简体中文", "繁體中文" });
        language.SetValueWithoutNotify(LocalizationManager.NowLoc == "zh-tw" ? 8 : 1);
        language.onValueChanged.AddListener(_ => ShowName());
        force = content.Find("ForceSeries").GetComponent<Toggle>();
        var label = force.GetComponentInChildren<Text>();
        label.color = Color.black;
        label.resizeTextForBestFit = true;
        label.resizeTextMaxSize = 18;
        LocalizationObject.BindText(label, "ForceSeries", "MergeScene");
        force.onValueChanged.AddListener(v => info.forceSeries = v);
        content.Find("Translate").GetComponent<Button>().onClick.AddListener(Translate);
        var iconButton = content.Find("Icon").GetComponent<Button>();
        Button AddIconButton(string key, UnityEngine.Events.UnityAction action)
        {
            var button = Instantiate(iconButton, content);
            button.name = key;
            LocalizationObject.BindText(button.GetComponentInChildren<Text>(true), key, "MergeScene");
            LocalizationObject.Describe(button, key + "Description");
            button.onClick.AddListener(action);
            return button;
        }
        preview = new GameObject("Preview", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        preview.transform.SetParent(content, false);
        preview.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 96);
        preview.raycastTarget = false;
        preview.gameObject.AddComponent<LayoutElement>().preferredWidth = 144;
        preview.transform.SetSiblingIndex(iconButton.transform.GetSiblingIndex() + 1);
        offButton = AddIconButton("IconOff", () => Loading.Perform(() => ChooseIcon(true), "LoadingRead"));
        offButton.transform.SetSiblingIndex(preview.transform.GetSiblingIndex() + 1);
        offPreview = Instantiate(preview, content);
        offPreview.name = "OffPreview";
        offPreview.transform.SetSiblingIndex(offButton.transform.GetSiblingIndex() + 1);
        resetOff = AddIconButton("ResetIconOff", () => { info.iconOff = null; RefreshIcon(); });
        resetOff.transform.SetSiblingIndex(offPreview.transform.GetSiblingIndex() + 1);
        iconButton.onClick.AddListener(() => Loading.Perform(() => ChooseIcon(false), "LoadingRead"));
        content.GetComponent<VerticalLayoutGroup>().childForceExpandWidth = false;
        foreach (RectTransform child in content) {
            if (child == preview.transform || child == offPreview.transform) continue;
            (child.GetComponent<LayoutElement>() ?? child.gameObject.AddComponent<LayoutElement>()).flexibleWidth = 1;
        }
        Field("Description").lineType = InputField.LineType.MultiLineNewline;
        Field("Description").textComponent.alignment = TextAnchor.UpperLeft;
        foreach (var field in content.GetComponentsInChildren<InputField>(true)) {
            field.placeholder.gameObject.SetActive(false);
            field.placeholder = null;
        }
        modNameInput.onValueChanged.AddListener(v => { info.modName = v; CheckCatalogId(); });
        Field("Author").onValueChanged.AddListener(v => info.author = v);
        Field("Version").onValueChanged.AddListener(v => { if (Fantasy) info.fantasyVersion = v; else info.violaVersion = v; });
        Field("GameVersion").onValueChanged.AddListener(v => info.gameVersion = v);
        Field("ModLink").onValueChanged.AddListener(v => info.modLink = v);
        Field("Description").onValueChanged.AddListener(v => info.description = v);
        Field("SeriesName").onValueChanged.AddListener(v => info.seriesNames[Locale] = v);
        exportTypeDropdown.onValueChanged.AddListener(i => { info.exportType = (ModExportType)i; RefreshFormat(); });
        info.modName = modNameInput.text;
        info.exportType = (ModExportType)exportTypeDropdown.value;
        ApplyInfo(info, null);
        PrepareCatalog();
        ResizeList();
    }

    void RefreshFormat()
    {
        Field("Version").SetTextWithoutNotify(Fantasy ? info.fantasyVersion : info.violaVersion);
        foreach (string name in new[] { "ModLink", "ModLinkLabel", "GameVersion", "GameVersionLabel" })
            infoScroll.content.Find(name).gameObject.SetActive(!Fantasy);
        foreach (string name in new[] { "CatalogId", "CatalogIdLabel", "Description", "DescriptionLabel", "Language", "SeriesName", "SeriesNameLabel", "Translate", "Icon", "ForceSeries" })
            infoScroll.content.Find(name).gameObject.SetActive(Fantasy);
        UpdateIconLayout();
        CheckCatalogId();
        infoScroll.verticalNormalizedPosition = 1;
    }

    void UpdateIconLayout()
    {
        preview.gameObject.SetActive(Fantasy && preview.texture);
        offButton.gameObject.SetActive(Fantasy);
        offPreview.gameObject.SetActive(Fantasy && offPreview.texture);
        resetOff.gameObject.SetActive(Fantasy && info.iconOff != null);
        Resize(infoScroll.content);
    }

    static void Resize(RectTransform content)
    {
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, LayoutUtility.GetPreferredHeight(content));
    }

    void ResizeList()
    {
        Resize((RectTransform)SelectBarContentParent);
        try {
            catalogSkills = SelectBarContentParent.GetComponentsInChildren<SelectBarController>(true)
                .Select(row => row.path)
                .Where(p => string.Equals(Path.GetExtension(p), ".hissatsumaker", StringComparison.OrdinalIgnoreCase))
                .Select(FantasyManualCatalogNumbers.NewSkill).Where(s => s != null).ToArray();
            skillError = null;
        } catch (Exception e) {
            skillError = e.Message;
        }
        CheckCatalogId();
    }
    void ShowName() => Field("SeriesName").SetTextWithoutNotify(info.seriesNames.TryGetValue(Locale, out var v) ? v : "");

    void ApplyInfo(ModInfoDocument doc, string path)
    {
        info = doc;
        infoPath = path;
        modNameInput.SetTextWithoutNotify(doc.modName);
        exportTypeDropdown.SetValueWithoutNotify((int)doc.exportType);
        Field("Author").SetTextWithoutNotify(doc.author);
        Field("CatalogId").SetTextWithoutNotify(doc.manualCatalogId);
        Field("GameVersion").SetTextWithoutNotify(doc.gameVersion);
        Field("ModLink").SetTextWithoutNotify(doc.modLink);
        Field("Description").SetTextWithoutNotify(doc.description);
        force.SetIsOnWithoutNotify(doc.forceSeries);
        ShowName();
        RefreshIcon();
        RefreshFormat();
    }

    void ChooseIcon(bool inactive)
    {
        var files = StandaloneFileBrowser.OpenFilePanel(T(inactive ? "IconOff" : "Icon"), StartDirectory, "png", false);
        if (files == null || files.Length == 0 || string.IsNullOrEmpty(files[0])) return;
        var bytes = File.ReadAllBytes(files[0]);
        if (inactive) {
            var mask = ModInfoDocument.ConvertIcon(bytes, true);
            info.icon ??= ModInfoDocument.ConvertIcon(bytes, whiteMask: true);
            info.iconOff = mask;
        } else info.icon = ModInfoDocument.ConvertIcon(bytes);
        RefreshIcon();
    }

    void RefreshIcon()
    {
        void Show(RawImage target, byte[] bytes)
        {
            if (target.texture) Destroy(target.texture);
            target.texture = null;
            if (bytes == null) return;
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            image.LoadImage(bytes);
            target.texture = image;
        }
        Show(preview, info.icon);
        Show(offPreview, info.InactiveIcon());
        UpdateIconLayout();
    }

    void Translate()
    {
        var source = Field("SeriesName").text.Trim();
        if (source.Length == 0) { AppLog.Error(T("EnterSeries")); return; }
        var doc = info;
        string locale = Locale;
        var cancel = new CancellationTokenSource();
        translation = cancel;
        if (!Loading.RunTask(async () => {
            try {
                var result = await AutoTranslationService.TranslateAsync(new Dictionary<string,string> { ["name"] = source },
                    locale, locales, cancel.Token, message => Loading.UpdateText(message));
                if (!this || cancel.IsCancellationRequested || info != doc) return;
                foreach (var pair in result)
                    if (pair.Value.TryGetValue("name", out var name) && !string.IsNullOrWhiteSpace(name))
                        doc.seriesNames[pair.Key] = name;
                ShowName();
            } finally { translation = null; cancel.Dispose(); }
        }, "LoadingTranslate", () => translation?.Cancel())) { translation = null; cancel.Dispose(); }
    }

    void OnDestroy()
    {
        translation?.Cancel();
        if (preview && preview.texture) Destroy(preview.texture);
        if (offPreview && offPreview.texture) Destroy(offPreview.texture);
    }

    void OnClickOpenCore()
    {
        var paths = StandaloneFileBrowser.OpenFilePanel(T("Open"), StartDirectory,
            new[] { new ExtensionFilter("Maker saves", extensions) }, true);
        if (paths?.Length > 0) SelectFiles(paths, null);
    }

    void LoadFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return;
        folder = Path.GetFullPath(folder);
        SelectFiles(Directory.GetFiles(folder).OrderBy(p => p, Paths), folder);
    }

    void SelectFiles(IEnumerable<string> selected, string folder)
    {
        var files = selected.Where(p => !string.IsNullOrWhiteSpace(p) && extensions.Contains(Path.GetExtension(p).TrimStart('.'), Paths))
            .Select(Path.GetFullPath).Distinct(Paths).ToArray();
        var choices = files.Where(IsInfo).ToList();
        if (folder == null && infoPath != null && choices.Count > 0 && !choices.Contains(infoPath, Paths))
            choices.Insert(0, infoPath);
        if (choices.Count <= 1) { LoadFiles(files, folder, choices.FirstOrDefault()); return; }

        var modal = new GameObject("ChooseInfo", typeof(RectTransform), typeof(Image));
        modal.transform.SetParent(modNameInput.GetComponentInParent<Canvas>().rootCanvas.transform, false);
        var rect = (RectTransform)modal.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.sizeDelta = Vector2.zero;
        modal.GetComponent<Image>().color = new Color(0, 0, 0, .85f);
        var picker = Instantiate(exportTypeDropdown, rect, false);
        Place((RectTransform)picker.transform, 0, 30, 520);
        picker.ClearOptions();
        picker.captionText.resizeTextForBestFit = true;
        picker.itemText.resizeTextForBestFit = true;
        picker.AddOptions(choices.Select(p => Path.GetFileName(p) + "  (" + Path.GetDirectoryName(p) + ")").ToList());
        void ActionButton(string key, int x, Action action)
        {
            var button = Instantiate(saveButton, rect, false);
            Place((RectTransform)button.transform, x, -30, 250);
            LocalizationObject.BindText(button.GetComponentInChildren<Text>(), key, "MergeScene");
            button.onClick.AddListener(() => { Destroy(modal); action?.Invoke(); });
        }
        ActionButton("ChooseInfo", -132, () => { string choice = choices[picker.value]; Loading.Perform(() => LoadFiles(files, folder, choice), "LoadingRead"); });
        ActionButton("CancelInfo", 132, null);
    }

    static void Place(RectTransform rect, int x, int y, int width)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, 44);
    }

    void LoadFiles(string[] files, string folder, string chosen)
    {
        bool keep = chosen != null && Paths.Equals(chosen, infoPath);
        var next = chosen != null && !keep ? ModInfoDocument.Read(chosen) : null;
        if (folder != null) {
            sourceFolder = folder;
            folderInput.SetTextWithoutNotify(folder);
            SettingManager.RememberExportDirectory("mergeSourceDirectory", folder);
        }
        var existing = new HashSet<string>(Paths);
        foreach (var row in SelectBarContentParent.GetComponentsInChildren<SelectBarController>(true)) {
            if (IsInfo(row.path) ? !keep && (folder != null || chosen != null) : folder != null) {
                row.removed = null;
                row.OnClickClose();
            } else existing.Add(row.path);
        }
        if (next != null) ApplyInfo(next, chosen);
        else if (!keep && folder != null && infoPath != null) ApplyInfo(new ModInfoDocument { exportType = info.exportType }, null);
        foreach (string file in files)
            if ((!IsInfo(file) || Paths.Equals(file, chosen)) && existing.Add(file)) AddRow(file);
        ResizeList();
        if (folder != null) SelectBarContentParent.GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 1;
    }

    void AddRow(string path)
    {
        var row = Instantiate(SelectBarPrefab, SelectBarContentParent, false).GetComponent<SelectBarController>();
        row.SetPath(path);
        row.removed = () => {
            if (Paths.Equals(path, infoPath)) infoPath = null;
            ResizeList();
        };
    }

    void SaveInfo()
    {
        string path = infoPath;
        if (path == null) {
            string name = string.Concat((info.modName ?? "").Split(Path.GetInvalidFileNameChars())).Trim();
            path = StandaloneFileBrowser.SaveFilePanel(T("SaveInfo"), StartDirectory, name.Length > 0 ? name : "mod", "infomaker");
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!IsInfo(path)) path += ".infomaker";
            path = Path.GetFullPath(path);
        }
        info.Save(path);
        if (infoPath == null) {
            infoPath = path;
            AddRow(path);
            ResizeList();
        }
        AppLog.Result(T("SavedInfo") + " " + path);
    }
}
