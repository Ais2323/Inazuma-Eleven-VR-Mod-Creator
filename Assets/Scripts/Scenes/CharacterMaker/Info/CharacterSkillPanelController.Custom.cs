using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class CharacterSkillPanelController
{
    Button customFileButton;
    RectTransform customListContent;
    int voiceCustomCategory = -1;

    void RefreshCustomFileButton()
    {
        bool available = voiceChosen != null ? voiceCustomCategory >= 0 && voiceCustomCategory <= 3 :
            selection == Selection.Skill && category >= 0 && category <= 3;
        if (customFileButton == null) {
            // Reserve a row above the authored search/list/paging controls.
            var children = selectItems.transform.Cast<Transform>().ToArray();
            customListContent = new GameObject("SkillListContent", typeof(RectTransform)).GetComponent<RectTransform>();
            customListContent.SetParent(selectItems.transform, false);
            customListContent.anchorMin = Vector2.zero; customListContent.anchorMax = Vector2.one;
            customListContent.offsetMin = customListContent.offsetMax = Vector2.zero;
            foreach (var child in children) child.SetParent(customListContent, false);
            customFileButton = Instantiate(newCharacterSetting, selectItems.transform, false);
            customFileButton.name = "SelectCustomHissatsu";
            customFileButton.onClick = new Button.ButtonClickedEvent();
            customFileButton.onClick.AddListener(() => Loading.Perform(SelectCustomSkillFile, "LoadingRead"));
            foreach (var localizer in customFileButton.GetComponentsInChildren<LocalizationObject>(true)) {
                localizer.enabled = false; Destroy(localizer);
            }
            var rect = (RectTransform)customFileButton.transform;
            rect.anchorMin = new Vector2(0, 1); rect.anchorMax = Vector2.one; rect.pivot = new Vector2(.5f, 1);
            rect.offsetMin = new Vector2(5, -35); rect.offsetMax = new Vector2(-5, -5);
        }
        customFileButton.GetComponentInChildren<Text>(true).text = LocalizationManager.GetText("SelectCustomHissatsu");
        customFileButton.gameObject.SetActive(available);
        customListContent.offsetMax = new Vector2(0, available ? -40 : 0);
    }

    void SelectCustomSkillFile()
    {
        if (isCurrent?.Invoke() != true) { Close(); return; }
        var paths = SFB.StandaloneFileBrowser.OpenFilePanel(LocalizationManager.GetText("SelectCustomHissatsu"), "",
            new[] { new SFB.ExtensionFilter("HissatsuMaker", "hissatsumaker") }, false);
        if (paths == null || paths.Length == 0 || isCurrent?.Invoke() != true) return;
        var reference = CharacterCustomSkillReferences.FromFile(paths[0], catalog, locale);
        if (voiceChosen != null) {
            if (reference.category != voiceCustomCategory)
                throw new System.IO.InvalidDataException(LocalizationManager.GetText("CustomHissatsuCategoryMismatch"));
            var callback = voiceChosen;
            Close();
            callback(new G4Composition.CharacterIdentityCatalog.SkillOption {
                Id = reference.sourceSkillId, Resource = CharacterCustomSkillReferences.Cue(reference),
                Label = reference.Label(locale), Category = reference.category, Affinity = reference.affinity, Custom = reference
            });
        }
        else Commit(reference.sourceSkillId, null, custom: reference);
    }
}
