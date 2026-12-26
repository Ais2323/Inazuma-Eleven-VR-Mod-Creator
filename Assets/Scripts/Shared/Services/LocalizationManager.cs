using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine.SceneManagement;

public static class LocalizationManager
{
    public static string NowLoc { get => _nowLoc; }

    public static string LocalizationPath = Path.Combine(SettingManager.DataDirectory, "Localization");
    private static string _nowLoc = SettingManager.Settings["language"];

    private static List<BaseUIController> allUIComponment = new List<BaseUIController>();

    private static JObject locTexts;

    static LocalizationManager()
    {
        SceneManager.activeSceneChanged += (_, __) => RefreshUI();
    }

    static JObject ReadLanguage(string language)
    {
        string path = Path.Combine(LocalizationPath, language + ".json");
        try
        {
            return JObject.Parse(File.ReadAllText(path));
        }
        catch (System.Exception e) when (e is IOException || e is System.UnauthorizedAccessException || e is JsonException)
        {
            Debug.LogWarning($"Cannot load localization {path}: {e.Message}");
            return null;
        }
    }

    public static void UpdateLoc(string nowLoc)
    {
        _nowLoc = nowLoc;
        locTexts = ReadLanguage(nowLoc) ?? (nowLoc == "en" ? null : ReadLanguage("en")) ?? new JObject();
        RefreshUI();
        SettingManager.UpdateInfo("language", _nowLoc);
    }

    public static void AddComponment(BaseUIController c) => allUIComponment.Add(c);

    // Static callers resolve against the active scene. UI objects can supply their
    // own scene so cached/additively loaded pages do not use another page's text.
    public static string GetText(string target) => GetText(target, SceneManager.GetActiveScene().name);

    public static string GetText(string target, string sceneName)
    {
        return TryGetText(target, sceneName, out string text) ? text : target;
    }

    // Optional UI text must not display a missing key as its fallback.
    public static bool TryGetText(string target, string sceneName, out string text)
    {
        text = null;
        if (string.IsNullOrWhiteSpace(target)) return false;
        if (locTexts == null) UpdateLoc(_nowLoc);
        if (!string.IsNullOrEmpty(sceneName) && TryText(locTexts[sceneName] as JObject, target, out text)) return true;
        if (TryText(locTexts["Common"] as JObject, target, out text)) return true;
        // Existing user-provided flat language files remain readable.
        return TryText(locTexts, target, out text);
    }

    static bool TryText(JObject section, string key, out string text)
    {
        JToken value = section?[key];
        text = value?.Type == JTokenType.String ? value.Value<string>() : null;
        return text != null;
    }

    static void RefreshUI()
    {
        if (locTexts == null) return;
        allUIComponment.RemoveAll(c => c == null);
        foreach (var component in allUIComponment.ToArray())
            if (component != null) component.UpdateLocalization();
    }
}
