using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public partial class CharacterVoiceController
{
    GameObject voicePartPanel;
    static string VoicePartLabel(int part) => LocalizationManager.GetText(part switch {
        1 => "VoiceTakeUpper", 2 => "VoiceTakeLower", 3 => "VoiceTakeThird", _ => "VoiceTakeFull"
    });
    void CloseVoicePartPanel()
    {
        if (voicePartPanel == null) return;
        voicePartPanel.SetActive(false); CharacterManager.DestroyRuntimeObject(voicePartPanel); voicePartPanel = null;
    }
    static void VoicePartRect(RectTransform rect, float left, float right, float top, float height)
    {
        rect.anchorMin = new Vector2(left, 1); rect.anchorMax = new Vector2(right, 1); rect.pivot = new Vector2(.5f, 1);
        rect.offsetMin = new Vector2(6, -top - height); rect.offsetMax = new Vector2(-6, -top);
    }
    static void VoicePartLocalizers(GameObject root)
    {
        foreach (var localizer in root.GetComponentsInChildren<LocalizationObject>(true)) { localizer.enabled = false; Destroy(localizer); }
    }
    void OpenVoicePartPanel(VoiceCategoryRow row)
    {
        CloseVoicePartPanel();
        var data = nowCharacterData;
        var saved = data.voiceOverrides?.Find(v => v.category == row.category);
        if (row.removed || saved?.files?.Count > 0 != true || voicePanel == null) return;
        var root = voicePartPanel = new GameObject("VoiceParts", typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)root.transform; rect.SetParent(voicePanel.transform, false);
        rect.anchorMin = new Vector2(.06f, .08f); rect.anchorMax = new Vector2(.94f, .92f); rect.offsetMin = rect.offsetMax = Vector2.zero;
        root.GetComponent<Image>().color = new Color(.12f, .12f, .12f, 1);
        Text Label(string text, Transform parent) {
            var label = Instantiate(row.fileNames, parent, false); VoicePartLocalizers(label.gameObject);
            label.text = text; label.fontSize = 16; label.alignment = TextAnchor.MiddleLeft;
            label.horizontalOverflow = HorizontalWrapMode.Wrap; label.verticalOverflow = VerticalWrapMode.Truncate;
            return label;
        }
        var title = Label(LocalizationManager.GetText("VoiceTakeParts"), rect); VoicePartRect(title.rectTransform, 0, 1, 4, 34);
        var viewport = new GameObject("Files", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
        var view = (RectTransform)viewport.transform; view.SetParent(rect, false); view.anchorMin = Vector2.zero; view.anchorMax = Vector2.one;
        view.offsetMin = new Vector2(6, 50); view.offsetMax = new Vector2(-6, -44); viewport.GetComponent<Image>().color = new Color(.18f, .18f, .18f, 1);
        var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>(); content.SetParent(view, false);
        content.anchorMin = new Vector2(0, 1); content.anchorMax = Vector2.one; content.pivot = new Vector2(.5f, 1);
        content.sizeDelta = new Vector2(0, saved.files.Count * 42); content.anchoredPosition = Vector2.zero;
        var scroll = viewport.GetComponent<ScrollRect>(); scroll.viewport = view; scroll.content = content; scroll.horizontal = false; scroll.scrollSensitivity = 24;
        for (int i = 0; i < saved.files.Count; i++) {
            var file = saved.files[i]; var label = Label(file.fileName, content); VoicePartRect(label.rectTransform, 0, .58f, i * 42, 36);
            var dropdown = Instantiate(manager.infoPage.techniqueDropdown, content, false); VoicePartLocalizers(dropdown.gameObject);
            dropdown.name = "VoicePart"; dropdown.onValueChanged = new Dropdown.DropdownEvent(); dropdown.ClearOptions();
            dropdown.AddOptions(new List<string> { VoicePartLabel(0), VoicePartLabel(1), VoicePartLabel(2), VoicePartLabel(3) });
            dropdown.SetValueWithoutNotify(file.techniquePart); dropdown.RefreshShownValue();
            dropdown.onValueChanged.AddListener(value => {
                if (row.removed || manager == null || !ReferenceEquals(data, nowCharacterData) || !data.voiceOverrides.Contains(saved)) { CloseVoicePartPanel(); return; }
                file.techniquePart = value; RefreshVoiceFileLabels();
            });
            VoicePartRect((RectTransform)dropdown.transform, .58f, 1, i * 42, 36); dropdown.gameObject.SetActive(true);
        }
        Button Footer(string label, float left, float right, UnityEngine.Events.UnityAction action) {
            var button = Instantiate(row.selectVoiceButton, rect, false); VoicePartLocalizers(button.gameObject);
            button.onClick = new Button.ButtonClickedEvent(); button.onClick.AddListener(action);
            button.GetComponentInChildren<Text>(true).text = label;
            var r = (RectTransform)button.transform; r.anchorMin = new Vector2(left, 0); r.anchorMax = new Vector2(right, 0);
            r.offsetMin = new Vector2(6, 8); r.offsetMax = new Vector2(-6, 42); button.gameObject.SetActive(true); return button;
        }
        Footer(LocalizationManager.GetText("VoiceUploadAudio"), 0, .5f, () => {
            CloseVoicePartPanel(); if (!row.removed) Loading.TrackTask(() => SelectVoiceFilesAsyncCore(row), "LoadingAudio");
        });
        Footer(LocalizationManager.GetText("Close"), .5f, 1, CloseVoicePartPanel);
        root.transform.SetAsLastSibling();
    }
}
