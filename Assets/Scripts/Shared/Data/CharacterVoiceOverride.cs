using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

[Serializable]
public sealed class CharacterVoiceOverride
{
    public string category;
    public int page;
    public uint skillId;
    public string skillResource;
    public CharacterCustomSkillReference customSkill;
    public bool muted;
    [NonSerialized] public bool exactCue;
    public List<CharacterVoiceFile> files = new List<CharacterVoiceFile>();
}

[Serializable]
public sealed class CharacterVoiceFile
{
    public string fileName, hcaBase64;
    public int techniquePart; // 0 complete/random take, 1..3 map to _sp_0.._sp_2
}

public static class CharacterVoiceParts
{
    public const int LastPart = 3;
    public static int CuePart(string cue) => cue?.EndsWith("_sp_0", StringComparison.Ordinal) == true ? 1 :
        cue?.EndsWith("_sp_1", StringComparison.Ordinal) == true ? 2 :
        cue?.EndsWith("_sp_2", StringComparison.Ordinal) == true ? 3 : 0;
    public static List<CharacterVoiceOverride> ForBank(IEnumerable<CharacterVoiceOverride> settings)
    {
        var result = new List<CharacterVoiceOverride>();
        foreach (var edit in settings ?? Array.Empty<CharacterVoiceOverride>()) {
            if (edit.files?.Any(f => f.techniquePart < 0 || f.techniquePart > LastPart) == true)
                throw new System.IO.InvalidDataException("Invalid character voice part: " + edit.category);
            if (edit.muted || edit.files?.Any(f => f.techniquePart > 0) != true) { result.Add(edit); continue; }
            if (edit.category?.StartsWith("cue:", StringComparison.Ordinal) != true)
                throw new System.IO.InvalidDataException("Only technique voices can have multiple parts.");
            foreach (var group in edit.files.GroupBy(f => f.techniquePart).OrderBy(g => g.Key))
                result.Add(new CharacterVoiceOverride {
                    category = edit.category + (group.Key == 0 ? "" : "_sp_" + (group.Key - 1)),
                    page = edit.page, skillId = edit.skillId, skillResource = edit.skillResource,
                    exactCue = true, files = group.ToList()
                });
        }
        return result;
    }
}

public static class NormalVoiceCategories
{
    static readonly HashSet<string> avatarCueNumbers = new HashSet<string>(
        Enumerable.Range(1, 17).Where(i => i != 7).Select(i => "gl" + (i * 10).ToString("D3"))
        .Concat(new[] { "gl510", "gl520", "sp010", "sp011", "sp015", "sp020", "sp021", "sp030", "sp040", "sp050", "sp051", "sp100", "sp110", "sp150",
            "bt020", "bt030", "bt040", "bt050", "bt060", "bt070", "bt080", "sh010", "sh011", "sh020", "pa010", "pa020", "pa030", "kp020", "kp030", "fr010", "wa010", "wa020" }), StringComparer.Ordinal);

    public static bool KeepInheritedCue(string suffix) => avatarCueNumbers.Contains(suffix) ||
        suffix == "armed" || suffix == "wmm" || suffix == "wmt" ||
        Regex.IsMatch(suffix, @"^(?:(?:a\d{6}_)?[wr]h[sodk]\d{5}|[ka]\d{6}_inc)(?:_sp_\d+|_\d+)?$");

    public static readonly string[] Keys = {
        "goal", "concede", "skillBegin1", "skillBegin2", "skillBegin3", "roar", "Damage",
        "FocusWin", "FocusLose", "FocusIn", "FocusTouch", "ShootBegin", "WallFail", "pass", "getPass",
        "KeeperPass", "KeeperSuccess", "KeeperFail"
    };

    public static string[] Cues(string category)
    {
        switch (category)
        {
            case "goal": return Enumerable.Range(1, 17).Where(i => i != 7).Select(i => "gl" + (i * 10).ToString("D3")).ToArray();
            case "concede": return new[] { "gl510", "gl520" };
            case "skillBegin1": return new[] { "sp010", "wa010", "wa020" };
            case "skillBegin2": return new[] { "sp011" };
            case "skillBegin3": return new[] { "sp015" };
            case "roar": return new[] { "sp050", "sp051" };
            case "Damage": return new[] { "sp150" };
            case "FocusWin": return new[] { "bt020", "bt060", "bt070", "bt080" };
            case "FocusLose": return new[] { "bt030" };
            case "FocusIn": return new[] { "bt040" };
            case "FocusTouch": return new[] { "bt050" };
            case "ShootBegin": return new[] { "sh010", "sh011", "sh012" };
            case "WallFail": return new[] { "sh020" };
            case "pass": return new[] { "pa010" };
            case "getPass": return new[] { "pa020", "fr010" };
            case "KeeperPass": return new[] { "pa030" };
            case "KeeperSuccess": return new[] { "kp020" };
            case "KeeperFail": return new[] { "kp030" };
            case "armed": return new[] { "armed" };
            case "wmm": return new[] { "wmm" };
            case "wmt": return new[] { "wmt" };
            default:
                if (category != null && category.StartsWith("cue:", StringComparison.Ordinal) &&
                    Regex.IsMatch(category.Substring(4), @"^(wh[sodk]\d{5}|[ka]\d{6}_inc|skill_[0-9a-f]{24})(?:_sp_[0-2])?$")) return new[] { category.Substring(4) };
                throw new ArgumentException("Unknown voice category: " + category);
        }
    }

    public static bool Matches(string category, string suffix)
    {
        var cues = Cues(category);
        if (cues.Contains(suffix)) return true;
        if (!category.StartsWith("cue:", StringComparison.Ordinal)) return false;
        string pattern = Regex.Escape(cues[0]);
        // Co-op / split-line variants and the same technique used while armed.
        return Regex.IsMatch(suffix, @"^(?:a\d{6}_)?" + pattern + @"(?:_sp_\d+|_\d+)?$");
    }
}
