using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public partial class CharacterVoiceController
{
    [SerializeField] GameObject voicePartPanel;
    [SerializeField] ScrollRect voicePartScroll;
    [SerializeField] Button voicePartUpload, voicePartClose;
    [SerializeField] RectTransform voicePartRow;
    [SerializeField] Text voicePartFile;
    [SerializeField] Dropdown voicePartChoice;
    static string VoicePartLabel(int part) => LocalizationManager.GetText(part switch {
        1 => "VoiceTakeUpper", 2 => "VoiceTakeLower", 3 => "VoiceTakeThird", _ => "VoiceTakeFull"
    });
    readonly List<RectTransform> voiceFileRows = new();

    void CloseVoicePartPanel()
    {
        if (!voicePartPanel) return;
        voicePartPanel.SetActive(false);
        voicePartUpload.onClick.RemoveAllListeners();
        foreach (var item in voiceFileRows)
            if (item)
            {
                item.gameObject.SetActive(false);
                CharacterManager.DestroyRuntimeObject(item.gameObject);
            }
        voiceFileRows.Clear();
    }

    void OpenVoicePartPanel(VoiceCategoryRow row)
    {
        CloseVoicePartPanel();
        var data = nowCharacterData;
        var saved = data.voiceOverrides?.Find(v => v.category == row.category);
        if (row.removed || saved?.files?.Count > 0 != true || !voicePartPanel) return;
        var content = voicePartScroll.content;
        float height = voicePartRow.rect.height;
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height * saved.files.Count);
        voicePartScroll.StopMovement();
        content.anchoredPosition = Vector2.zero;
        for (int i = 0; i < saved.files.Count; i++)
        {
            var file = saved.files[i];
            var item = Instantiate(voicePartRow, content, false);
            voiceFileRows.Add(item);
            item.anchoredPosition += Vector2.down * (i * height);
            item.Find(voicePartFile.name).GetComponent<Text>().text = file.fileName;
            var dropdown = item.Find(voicePartChoice.name).GetComponent<Dropdown>();
            LocalizationObject.BindOptions(dropdown, 4, VoicePartLabel);
            dropdown.SetValueWithoutNotify(file.techniquePart);
            dropdown.RefreshShownValue();
            dropdown.onValueChanged.AddListener(value => {
                if (row.removed || manager == null || !ReferenceEquals(data, nowCharacterData) || !data.voiceOverrides.Contains(saved)) {
                    CloseVoicePartPanel();
                    return;
                }
                file.techniquePart = value;
                RefreshVoiceFileLabels();
            });
            item.gameObject.SetActive(true);
        }
        voicePartUpload.onClick.AddListener(() => {
            CloseVoicePartPanel();
            if (!row.removed) Loading.TrackTask(() => SelectVoiceFilesAsyncCore(row), "LoadingAudio");
        });
        voicePartPanel.transform.SetAsLastSibling();
        voicePartPanel.SetActive(true);
    }
}
