using System;
using System.Collections.Generic;
using UnityEngine;

// Keep the baseline so unchanged fields (including per-variant positions) survive export.
[Serializable]
public sealed class CharacterIdentitySettings
{
    public string sourceId;
    public int gender, originalGender, affinity, originalAffinity, position, originalPosition, subPosition, originalSubPosition;
    public uint academicYear, originalAcademicYear, sourceSeries, originalSourceSeries, team, originalTeam;
    public bool useModSeries;
    public uint techniqueParameterId;
    public List<CharacterTechniqueSettings> techniques;
    public List<CharacterLocalizedIdentity> locales = new();
    public CharacterIdentitySettings Clone() => JsonUtility.FromJson<CharacterIdentitySettings>(JsonUtility.ToJson(this));
}

[Serializable]
public sealed class CharacterLocalizedIdentity
{
    public string locale, fullName, shortName, shirtName, description, japaneseName;
    public string originalFullName, originalShortName, originalShirtName, originalDescription;
}

[Serializable]
public sealed class CharacterTechniqueSettings
{
    public uint parameterId;
    public int rarity, affinity;
    // Native order: agility precedes intelligence. Stamina is Fantasy-only.
    public int statMask;
    public int[] statValues = new int[8];
    public bool separateFantasyStats;
    public int fantasyStatMask;
    public int[] fantasyStatValues;
    public int[] fantasyStatBaseline;
    // Older documents used one set of explicit edits for both targets.
    public int FantasyMask => separateFantasyStats ? fantasyStatMask : statMask;
    public int[] FantasyValues => separateFantasyStats ? fantasyStatValues : statValues;

    public void SeparateStats()
    {
        if (separateFantasyStats) return;
        fantasyStatMask = statMask;
        fantasyStatValues = new int[8];
        if (statValues != null) Array.Copy(statValues, fantasyStatValues, Math.Min(8, statValues.Length));
        statMask &= 127;
        separateFantasyStats = true;
    }

    public void SetFantasyStat(int index, int? value, int[] defaults)
    {
        SeparateStats();
        if (fantasyStatValues == null || fantasyStatValues.Length != 8) Array.Resize(ref fantasyStatValues, 8);
        bool changed = value.HasValue && value != defaults?[index];
        fantasyStatValues[index] = changed ? value.Value : 0;
        if (changed) fantasyStatMask |= 1 << index;
        else fantasyStatMask &= ~(1 << index);
        if (fantasyStatMask == 0) fantasyStatBaseline = null;
        else if (defaults != null) fantasyStatBaseline = (int[])defaults.Clone();
    }

    public bool HasStat(int index) => (statMask & (1 << index)) != 0;
    public int Stat(int index, int inherited) => HasStat(index) ? statValues[index] : inherited;
    public void SetStat(int index, int value, int inherited)
    {
        if (index < 7) SeparateStats();
        if (statValues == null || statValues.Length != 8) Array.Resize(ref statValues, 8);
        statValues[index] = value == inherited ? 0 : value;
        if (value == inherited) statMask &= ~(1 << index);
        else statMask |= 1 << index;
    }
    public bool hasBuildType;
    public int buildType, originalBuildType;
    public uint[] skills, originalSkills;
    public int[] levels, originalLevels;
    public List<CharacterSkillTransformation> transformations = new();
    public List<CharacterCustomSkillSlot> customSkills = new();
}

[Serializable]
public sealed class CharacterCustomSkillSlot
{
    public int slot;
    public CharacterCustomSkillReference skill;
}

// A lightweight dependency, like a transformation character reference. The
// HissatsuMaker document itself is selected separately in the packaging screen.
[Serializable]
public sealed class CharacterCustomSkillReference
{
    public bool isNew;
    public string newKey, sourceResource, fileName;
    public uint sourceSkillId;
    public int category, affinity;
    public List<CharacterModeName> names = new();
    // JsonUtility serializes null inline classes as default-valued objects.
    // This is an absent optional voice binding, not a broken dependency.
    public bool IsEmpty => !isNew && sourceSkillId == 0 && category == 0 && affinity == 0 &&
        string.IsNullOrEmpty(newKey) && string.IsNullOrEmpty(sourceResource) && string.IsNullOrEmpty(fileName) &&
        (names == null || names.Count == 0);
    public string Label(string locale) => names?.Find(n => n.locale == locale && !string.IsNullOrWhiteSpace(n.name))?.name
        ?? names?.Find(n => !string.IsNullOrWhiteSpace(n.name))?.name ?? fileName ?? sourceResource;
}

[Serializable]
public sealed class CharacterSkillTransformation
{
    public int slot, category;
    public bool useExistingModel;
    public uint auraId, bindSkill;
    public string characterKey, characterId, characterName, modeName;
    public List<CharacterModeName> modeNames = new();
    public string DisplayName => category == 8 && !string.IsNullOrWhiteSpace(modeName) ? modeName : characterName;
    public string ModeNameForLocale(string locale, string fallback = null)
    {
        var entry = modeNames?.Find(n => n.locale == locale);
        return category != 8 ? characterName : !string.IsNullOrWhiteSpace(entry?.name) ? entry.name :
            !string.IsNullOrWhiteSpace(entry?.defaultName) ? entry.defaultName :
            !string.IsNullOrWhiteSpace(modeName) ? modeName : fallback ?? characterName;
    }
    public void SetModeName(string locale, string value)
    {
        modeNames ??= new List<CharacterModeName>();
        var entry = modeNames.Find(n => n.locale == locale);
        if (entry == null) { entry = new CharacterModeName { locale = locale, defaultName = ModeNameForLocale(locale) }; modeNames.Add(entry); }
        entry.name = string.IsNullOrWhiteSpace(value) ? entry.defaultName : value;
    }
}

[Serializable]
public sealed class CharacterModeName
{
    public string locale, name, defaultName;
}
