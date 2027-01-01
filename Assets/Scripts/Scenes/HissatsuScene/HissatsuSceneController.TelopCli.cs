using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class HissatsuSceneController
{
    [SerializeField] GameObject cliPanel;
    [SerializeField] Dropdown cliFont;
    [SerializeField] Toggle cliOverwrite;
    [SerializeField] Button cliGenerate, cliSingle;
    (string id, string label)[] cliFonts = Array.Empty<(string, string)>();
    CancellationTokenSource telopCancellation;

    void InitializeCliTitles()
    {
        cliSingle.onClick.AddListener(() => GenerateCliTitles(true));
        cliGenerate.onClick.AddListener(() => GenerateCliTitles(false));
        cliFont.onValueChanged.AddListener(index => {
            if (CurrentInfo != null && index >= 0 && index <= cliFonts.Length)
                CurrentInfo.telopFontId = index == 0 ? null : cliFonts[index - 1].id;
        });
    }

    void RefreshCliFonts()
    {
        if (!cliFont) return;
        string root = TelopMakerCli.Folder;
        cliFonts = Array.Empty<(string, string)>();
        try {
            if (TelopMakerCli.Available(root)) cliFonts = TelopMakerCli.Fonts(root);
        } catch (Exception error) { Debug.LogWarning(error.Message); }
        cliPanel.SetActive(cliFonts.Length > 0);
        cliFont.ClearOptions();
        cliFont.options.Add(new Dropdown.OptionData());
        foreach (var font in cliFonts) cliFont.options.Add(new Dropdown.OptionData(font.label));
        RefreshCliSelection();
    }

    void RefreshCliSelection()
    {
        string id = CurrentInfo?.telopFontId;
        cliFont.interactable = cliSingle.interactable = CurrentInfo != null;
        cliFont.options[0].text = TelopLabel("HissatsuCliAuto");
        if (cliFont.options.Count > cliFonts.Length + 1) cliFont.options.RemoveAt(cliFonts.Length + 1);
        int index = Array.FindIndex(cliFonts, f => f.id == id) + 1;
        if (index == 0 && !string.IsNullOrEmpty(id)) {
            index = cliFont.options.Count;
            cliFont.options.Add(new Dropdown.OptionData(TelopLabel("HissatsuCliFontMissing") + " " + id));
        }
        cliFont.SetValueWithoutNotify(index);
        cliFont.RefreshShownValue();
    }
    internal static bool HasVisibleInk(byte[] bytes)
    {
        HissatsuTelop.ValidatePng(bytes);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try {
            return texture.LoadImage(bytes) && texture.GetPixels32().Any(pixel => pixel.a > 8);
        } finally { HissatsuTelop.Release(texture); }
    }

    void GenerateCliTitles(bool currentOnly)
    {
        if (settings == null || Loading.IsRunning || telopCancellation != null) return;
        var owner = settings;
        var targets = owner.info.Where(i => (!currentOnly || i == CurrentInfo) && !string.IsNullOrWhiteSpace(i.name)
            && (cliOverwrite.isOn || string.IsNullOrEmpty(i.telopPng))).ToArray();
        if (targets.Length == 0) { AppLog.Warning(TelopLabel("HissatsuCliEmpty")); return; }
        string root = TelopMakerCli.Folder;
        string preset = TelopMakerCli.Automatic(root, TelopElement);
        if (!TelopMakerCli.Available(root) || !File.Exists(preset)) {
            RefreshCliFonts();
            AppLog.Warning(LocalizationManager.GetText("InvalidTelopMaker", "SettingScene"));
            return;
        }
        var missingFonts = targets.Where(i => !string.IsNullOrEmpty(i.telopFontId)
            && !cliFonts.Any(f => f.id == i.telopFontId)).ToArray();
        if (missingFonts.Length > 0) {
            AppLog.Warning(TelopLabel("HissatsuCliFontMissing") + " " +
                string.Join(", ", missingFonts.Select(i => i.locale + " · " + i.telopFontId)));
            targets = targets.Except(missingFonts).ToArray();
            if (targets.Length == 0) return;
        }
        var jobs = targets.Select(i => (i.locale, i.name, i.telopFontId)).ToArray();
        Loading.RunTask(async () => {
            if (!this || !isActiveAndEnabled || settings != owner) return;
            using var cancel = telopCancellation = new CancellationTokenSource();
            var token = cancel.Token;
            try {
                var progress = new Progress<int>(p => { if (!token.IsCancellationRequested && telopCancellation == cancel) Loading.UpdateProgress(p); });
                var result = await Task.Run(() => TelopMakerCli.Render(root, preset, jobs, token, progress), token);
                if (!this || token.IsCancellationRequested || settings != owner) return;
                var missing = new System.Collections.Generic.HashSet<string>();
                foreach (var key in result.checks.Values.SelectMany(keys => keys).Distinct()) {
                    if (token.IsCancellationRequested) return;
                    try {
                        if (!result.glyphs.TryGetValue(key, out var png) || !HasVisibleInk(png)) missing.Add(key);
                    } catch (InvalidDataException) { missing.Add(key); }
                    await Task.Yield();
                }
                if (!this || token.IsCancellationRequested || settings != owner) return;
                foreach (var target in targets) {
                    if (!result.images.TryGetValue(target.locale, out var bytes)) continue;
                    try {
                        string skipped = string.Concat(result.checks[target.locale].Where(missing.Contains).Select(key => key.Last()));
                        if (skipped.Length > 0)
                            throw new InvalidDataException(TelopLabel("HissatsuCliMissing") + " " + skipped);
                        if (!HasVisibleInk(bytes))
                            throw new InvalidDataException(TelopLabel("HissatsuCliInvalid"));
                        target.telopPng = ImportedImageLibrary.Reuse(owner.info.Select(i => i.telopPng), bytes);
                    } catch (Exception e) { result.errors.Add(target.locale + " · " + e.Message); }
                }
                RefreshTelop();
                if (result.errors.Count != 0) AppLog.Warning(TelopLabel("HissatsuCliError") + "\n" + string.Join("\n", result.errors));
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {}
            catch (Exception e) {
                if (this && !token.IsCancellationRequested) AppLog.Error(TelopLabel("HissatsuCliError") + "\n" + e.Message, this);
            } finally {
                telopCancellation = null;
            }
        }, "LoadingTelopCli", () => telopCancellation?.Cancel());
    }
}
