using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using G4Composition;
using UnityEngine;
using UnityEngine.UI;
public partial class CharacterInfoController
{
    public Transform skillsParent;
    readonly List<Button> skillButtons = new();
    readonly List<InputField> skillLevels = new();
    List<CharacterIdentityCatalog.SkillOption> skillChoices;
    public Dropdown techniqueDropdown;
    public CharacterSkillPanelController skillPanel;
    public Transform buildTypeButtonsParent;
    readonly List<Button> buildTypeButtons = new();
    string skillsLocale;
    bool skillsBound, skillsBindingAttempted;
    CharacterTechniqueSettings SelectedTechnique => Identity?.techniques?.FirstOrDefault(t => t.parameterId == Identity.techniqueParameterId);
    void InitializeSkills(bool dumpReady)
    {
        if (skillsBound || skillsBindingAttempted) return;
        skillsBindingAttempted = true;
        if (skillsParent == null || techniqueDropdown == null)
        {
            AppLog.Error("Skills UI is not bound: assign skillsParent and techniqueDropdown in the scene's CharacterInfoController.");
            return;
        }
        foreach (Transform child in skillsParent.Cast<Transform>().Where(t => int.TryParse(t.name, out _)).OrderBy(t => int.Parse(t.name)))
        {
            if (!int.TryParse(child.name, out int slot) || slot < 0 || slot >= 9) continue;
            var button = child.GetComponentInChildren<Button>(true); var level = child.GetComponentInChildren<InputField>(true);
            if (button == null || level == null) throw new InvalidOperationException("Skill row is missing its button or level: " + slot);
            // Scene rows are indexed 0..8; preserve six main and three alternate slots.
            button.onClick.AddListener(() => {
                var selected = SelectedTechnique;
                if (selected == null || skillPanel == null) return;
                skillPanel.Open(identityCatalog, AppLocale(), selected, slot, () => ReferenceEquals(selected, SelectedTechnique), RefreshSkills);
            });
            level.contentType = InputField.ContentType.IntegerNumber;
            level.onEndEdit.AddListener(text => {
                var selected = SelectedTechnique; if (selected == null) return;
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 1 && value <= 99)
                    selected.levels[slot] = value;
                RefreshSkills();
            });
            skillButtons.Add(button); skillLevels.Add(level);
        }
        if (skillButtons.Count != 9) throw new InvalidOperationException("Skills requires nine rows.");
        var selector = techniqueDropdown;
        selector.onValueChanged.AddListener(index => {
            if (Identity?.techniques != null && index >= 0 && index < Identity.techniques.Count) {
                Identity.techniqueParameterId = Identity.techniques[index].parameterId; RefreshSkills();
            }
        });
        if (buildTypeButtonsParent != null) {
            foreach (Transform child in buildTypeButtonsParent) {
                var button = child.GetComponent<Button>(); if (button == null) continue;
                int value = buildTypeButtons.Count;
                button.onClick.AddListener(() => {
                    var selected = SelectedTechnique;
                    if (selected == null || value > 5) return;
                    selected.buildType = value; selected.hasBuildType = true; RefreshSkills();
                });
                buildTypeButtons.Add(button);
            }
            if (buildTypeButtons.Count != 6) throw new InvalidOperationException("Build type requires six authored icon buttons.");
        }
        else AppLog.Error("Build type buttons are not bound in CharacterInfoController.");
        BindStats();
        skillsBound = true;
        if (dumpReady) try { identityCatalog = CharacterIdentityCatalog.Get(); SetSkillChoices(); }
            catch (Exception e) { AppLog.Warning("Skills: " + e.Message); }
        RefreshSkills();
    }
    readonly InputField[,] statInputs = new InputField[2, 8];
    readonly InputField[] fantasyInputs = new InputField[8];
    Transform fantasyHeader, staminaRow;
    int[] fantasyDefaults;
    bool showFantasy;
    Button resetStats;

    void OnEnable()
    {
        if (skillsBound && manager != null && manager.nowCharacterData != null) RefreshStats(SelectedTechnique);
    }

    static void StatColumn(Transform field, float left, float right)
    {
        var rect = (RectTransform)field;
        rect.anchorMin = new Vector2(left, 0);
        rect.anchorMax = new Vector2(right, 1);
    }

    void LayoutStats(bool visible)
    {
        showFantasy = visible;
        fantasyHeader.gameObject.SetActive(visible);
        staminaRow.gameObject.SetActive(visible);
        float first = visible ? 0.34f : 0.44f;
        float second = visible ? 0.55f : 0.72f;
        float end = visible ? 0.76f : 1f;
        var header = fantasyHeader.parent;
        StatColumn(header.Find("StatusMainHeader"), first, second);
        StatColumn(header.Find("StatusSubHeader"), second, end);
        for (int i = 0; i < 7; i++) {
            var row = statInputs[0, i].transform.parent;
            StatColumn(row.GetChild(0), 0, first);
            StatColumn(statInputs[0, i].transform, first, second);
            StatColumn(statInputs[1, i].transform, second, end);
            fantasyInputs[i].gameObject.SetActive(visible);
        }
        StatColumn(staminaRow.GetChild(0), 0, end);
        StatColumn(fantasyInputs[7].transform, end, 1);
    }
    int[] mainDefaults, subDefaults;
    CharacterTechniqueSettings displayedStats;

    void BindStats()
    {
        var group = skillsParent.Find("Status");
        if (group == null) return;
        var header = skillsParent.Find("StatusHeader");
        fantasyHeader = Instantiate(header.Find("StatusSubHeader"), header, false);
        fantasyHeader.name = "FantasyHeader";
        LocalizationObject.BindText(fantasyHeader.GetComponent<Text>(), "StatusFantasy", "CharacterMaker");
        StatColumn(fantasyHeader, 0.76f, 1);
        staminaRow = group.Find("stamina");
        resetStats = skillsParent.Find("ResetStats").GetComponent<Button>();
        resetStats.onClick.AddListener(() => {
            if (SelectedTechnique == null) return;
            SelectedTechnique.SeparateStats();
            if (showFantasy) {
                SelectedTechnique.fantasyStatMask = 0;
                SelectedTechnique.fantasyStatValues = new int[8];
                SelectedTechnique.fantasyStatBaseline = null;
            }
            SelectedTechnique.statMask = 0;
            SelectedTechnique.statValues = new int[8];
            RefreshStats(SelectedTechnique);
        });
        for (int i = 0; i < 8; i++) {
            var row = group.Find(CharacterIdentityCatalog.StatNames[i]);
            int index = i;
            var primary = row.Find("Main").GetComponent<InputField>();
            var fantasy = fantasyInputs[i] = i == 7 ? primary : Instantiate(primary, row, false);
            if (i != 7) fantasy.name = "Fantasy";
            StatColumn(fantasy.transform, 0.76f, 1);
            fantasy.onEndEdit.AddListener(text => {
                var card = SelectedTechnique;
                if (!showFantasy || card == null || !ReferenceEquals(card, displayedStats)) return;
                if (string.IsNullOrWhiteSpace(text)) card.SetFantasyStat(index, null, fantasyDefaults);
                else if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
                    card.SetFantasyStat(index, value, fantasyDefaults);
                RefreshStats(card);
            });
            if (i == 7) continue;
            for (int side = 0; side < 2; side++) {
                bool sub = side == 1;
                var field = row.Find(sub ? "Sub" : "Main").GetComponent<InputField>();
                statInputs[side, i] = field;
                field.onEndEdit.AddListener(text => {
                    var card = SelectedTechnique;
                    if (card == null || !ReferenceEquals(card, displayedStats)) return;
                    if (string.IsNullOrWhiteSpace(text))
                        card.SetStat(index, mainDefaults[index], mainDefaults[index]);
                    else if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) {
                        int delta = value - (sub ? subDefaults : mainDefaults)[index];
                        int main = mainDefaults[index] + delta;
                        if (main >= 0 && subDefaults[index] + delta >= 0)
                            card.SetStat(index, main, mainDefaults[index]);
                    }
                    RefreshStats(card);
                });
            }
        }
    }

    void RefreshStats(CharacterTechniqueSettings card)
    {
        if (resetStats == null) return;
        string folder = FantasyCharacterStats.Folder;
        bool visible = FantasyCharacterStats.Exists(folder);
        if (showFantasy != visible || staminaRow.gameObject.activeSelf != visible) LayoutStats(visible);
        displayedStats = card;
        bool valid = card != null && identityCatalog != null;
        if (valid) {
            bool isNew = string.IsNullOrWhiteSpace(nowCharacterData.id);
            mainDefaults = identityCatalog.StatDefaults(card.parameterId, Identity, isNew, false);
            subDefaults = identityCatalog.StatDefaults(card.parameterId, Identity, isNew, true);
        }
        fantasyDefaults = valid && visible
            ? FantasyCharacterStats.Lookup(folder, Identity.sourceId, card.rarity) ?? (card.fantasyStatBaseline?.Length == 8 ? card.fantasyStatBaseline : null)
            : null;
        resetStats.interactable = valid && ((card.statMask & 127) != 0 || (visible && card.FantasyMask != 0));
        for (int i = 0; i < 8; i++) {
            if (visible) {
                var fantasy = fantasyInputs[i];
                fantasy.interactable = valid;
                bool edited = valid && (card.FantasyMask & (1 << i)) != 0;
                int? value = edited ? card.FantasyValues[i] : fantasyDefaults?[i];
                fantasy.SetTextWithoutNotify(value?.ToString(CultureInfo.InvariantCulture) ?? "");
                fantasy.textComponent.color = edited ? new Color(0.02f, 0.38f, 0.72f) : Color.black;
            }
            if (i == 7) continue;
            for (int side = 0; side < 2; side++) {
                var field = statInputs[side, i];
                field.interactable = valid;
                if (!valid) { field.SetTextWithoutNotify(""); continue; }
                int value = card.Stat(i, mainDefaults[i]);
                if (side == 1) value += subDefaults[i] - mainDefaults[i];
                field.SetTextWithoutNotify(value.ToString(CultureInfo.InvariantCulture));
                field.textComponent.color = card.HasStat(i) ? new Color(0.02f, 0.38f, 0.72f) : Color.black;
            }
        }
    }

    void SetSkillChoices()
    {
        string locale = AppLocale();
        if (skillsLocale == locale && skillChoices != null) return;
        skillChoices = new List<CharacterIdentityCatalog.SkillOption>(identityCatalog.SkillOptions(locale)); skillsLocale = locale;
    }
    void RefreshSkills()
    {
        if (!skillsBound) { InitializeSkills(DumpDataManager.ValidateSavedPath()); return; }
        if (identityCatalog != null && skillChoices != null) SetSkillChoices();
        if (Identity != null && (Identity.techniques == null || Identity.techniques.Count == 0) && identityCatalog != null)
            Identity.techniques = identityCatalog.LoadTechniques(Identity.sourceId);
        if (Identity?.techniques != null && SelectedTechnique == null)
            Identity.techniqueParameterId = Identity.techniques.FirstOrDefault()?.parameterId ?? 0;
        if (techniqueDropdown != null) {
            techniqueDropdown.gameObject.SetActive(Identity?.techniques?.Count > 1);
            techniqueDropdown.ClearOptions();
            if (Identity?.techniques != null) techniqueDropdown.AddOptions(Identity.techniques.Select((t,i) =>
                LocalizationManager.GetText("TechniqueVariant") + " " + (i+1) + " · " + LocalizationManager.GetText("TechniqueRarity") + " " + t.rarity + " · " + t.parameterId.ToString("X8")).ToList());
            techniqueDropdown.SetValueWithoutNotify(Math.Max(0, Identity?.techniques?.FindIndex(t => t.parameterId == Identity.techniqueParameterId) ?? 0));
            techniqueDropdown.RefreshShownValue();
        }
        // Additive save fields: legacy saves inherit each native variant's own value.
        if (identityCatalog != null && Identity?.techniques != null && Identity.techniques.Any(t => !t.hasBuildType)) {
            var native = identityCatalog.LoadTechniques(Identity.sourceId);
            foreach (var variant in Identity.techniques.Where(t => !t.hasBuildType)) {
                var baseline = native.FirstOrDefault(t => t.parameterId == variant.parameterId);
                if (baseline == null) continue;
                variant.buildType = variant.originalBuildType = baseline.buildType; variant.hasBuildType = true;
            }
        }
        var selected = SelectedTechnique;
        RefreshStats(selected);
        SetSelectedButton(buildTypeButtons, selected?.hasBuildType == true ? selected.buildType : -1);
        if (selected == null || !selected.hasBuildType)
            foreach (var button in buildTypeButtons) button.interactable = false;
        for (int i = 0; i < skillButtons.Count; i++) {
            var button = skillButtons[i]; var level = skillLevels[i];
            bool valid = selected?.skills?.Length == 9 && selected.levels?.Length == 9 && skillChoices != null;
            button.interactable = valid; level.interactable = valid;
            var label = button.GetComponentInChildren<Text>(true);
            if (!valid) { if (label != null) label.text = LocalizationManager.GetText("SkillNone"); level.SetTextWithoutNotify(""); continue; }
            uint id = selected.skills[i]; int index = skillChoices.FindIndex(c => c.Id == id);
            if (index < 0) {
                skillChoices.Add(new CharacterIdentityCatalog.SkillOption { Id = id, Label = "0x" + id.ToString("X8") }); index = skillChoices.Count - 1;
            }
            var transformation = selected.transformations?.FirstOrDefault(t => t.slot == i);
            if (label != null) label.text = transformation == null ? skillChoices[index].Label : transformation.useExistingModel
                ? skillChoices[index].Label + " / " + (skillChoices.FirstOrDefault(c => c.Id == transformation.bindSkill)?.Label ?? "")
                : transformation.category == 5 ? identityCatalog.TransformationTitle(5, AppLocale(), transformation.characterName)
                : LocalizationManager.GetText("SkillModeChange") + " · " + transformation.ModeNameForLocale(AppLocale());
            var custom = selected.customSkills?.Find(s => s.slot == i)?.skill;
            if (label != null && custom != null) label.text = custom.Label(AppLocale()) + " *";
            level.SetTextWithoutNotify(selected.levels[i].ToString(CultureInfo.InvariantCulture));
        }
    }
}
