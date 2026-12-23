using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SFB;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class UniformMakerController
{
    public Button saveButton, loadButton;

    void InitializePersistence()
    {
        if (saveButton != null) { saveButton.interactable = false; saveButton.onClick.AddListener(OnClickSave); }
        if (loadButton != null) { loadButton.interactable = false; loadButton.onClick.AddListener(OnClickLoad); }
    }

    public void OnClickSave() => Loading.Perform(() => OnClickSaveCore(), "LoadingSave");

    void OnClickSaveCore()
    {
        if (catalog == null || selected < 0) return;
        string name = isNewUniform && uniformNameInput != null ? uniformNameInput.text : catalog.Entries[selected].Key;
        name = new string((name ?? "uniform").Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray());
        string path = StandaloneFileBrowser.SaveFilePanel("Save UniformMaker", "", name, "uniformmaker");
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!path.EndsWith(".uniformmaker", StringComparison.OrdinalIgnoreCase)) path += ".uniformmaker";
        try { CreateDocument().Write(path); AppLog.Result("UniformMaker saved: " + path); }
        catch (Exception error) { AppLog.Error("[UniformMaker] " + error.Message, this); }
    }

    public void OnClickLoad() => Loading.Perform(() => OnClickLoadCore(), "LoadingRead");

    void OnClickLoadCore()
    {
        var paths = StandaloneFileBrowser.OpenFilePanel("Load UniformMaker", "", "uniformmaker", false);
        if (paths == null || paths.Length == 0 || string.IsNullOrWhiteSpace(paths[0])) return;
        try { RestoreDocument(UniformMakerDocument.Read(paths[0])); AppLog.Result("UniformMaker loaded: " + paths[0]); }
        catch (Exception error) { AppLog.Error("[UniformMaker] " + error.Message, this); }
    }

    internal UniformMakerDocument CreateDocument()
    {
        UpdateNameColor();
        if (catalog == null || selected < 0) throw new InvalidOperationException("Select a uniform first.");
        var entry = catalog.Entries[selected];
        var doc = new UniformMakerDocument { targetUniformId = isNewUniform ? 0 : entry.Id, targetKey = entry.Key,
            shareAwayModels = shareAwayModels, isNewUniform = isNewUniform, templateUniformId = entry.Id, newUniformKey = newUniformKey,
            uniformName = uniformNames.Find(n => n.locale == nameLocale)?.name,
            names = uniformNames.Select(n => new UniformLocalizedName { locale = n.locale, name = n.name }).ToList(),
            iconPngBase64 = uploadedIcon == null ? null : Convert.ToBase64String(uploadedIcon),
            freeInShop = freeShopToggle != null && freeShopToggle.isOn,
            equipmentShoesConfigured = true, lockEquipmentShoes = lockEquipmentShoes,
            side = side, role = role, bodyType = bodyType, gender = gender, collar = collar, sleeve = sleeve, hem = hem,
            chestSize = chestSize, number = uniformNumber, skinColor = SelectedSkinColor };
        foreach (var pair in kitEdits.Where(p => p.Key.StartsWith(entry.Id + "/", StringComparison.Ordinal)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            string[] key = pair.Key.Split('/'); var edit = pair.Value;
            var variant = new UniformMakerVariant { side = int.Parse(key[1]), role = int.Parse(key[2]), bodyAttribute = key.Length > 3 ? int.Parse(key[3]) : -1,
                clothesModelId = edit.Clothes, armbandModelId = edit.Armband, gloveModelId = edit.Gloves, skinModelId = edit.Skin, numberModelId = edit.Number, nameModelId = edit.Name, hideName = edit.HideName, labelsConfigured = true,
                hasNameColor = edit.HasNameColor, nameColor = edit.NameColor,
                hideSkin = edit.HideSkin, hideNumber = edit.HideNumber, hideArmband = edit.HideArmband, hideGloves = edit.HideGloves,
                inheritPortraitCollar = edit.InheritPortraitCollar, inheritPortraitSleeve = edit.InheritPortraitSleeve,
                hideUpper = edit.HideUpper, hideLower = edit.HideLower,
                partFbx = edit.PartFbx.Select(p => new UniformMakerPartFbx { part = p.Key, model = p.Value.Clone() }).ToList(),
                accessoriesConfigured = true, fbx = edit.Fbx?.Clone() };
            foreach (var portraitKey in edit.Portraits.Keys.Union(edit.PortraitMasks.Keys)) {
                var setting = portraitKey.Split('/');
                edit.Portraits.TryGetValue(portraitKey, out var cloth);
                edit.PortraitMasks.TryGetValue(portraitKey, out var mask);
                variant.portraitIcons.Add(new UniformMakerPortrait { collar = int.Parse(setting[0]), sleeve = int.Parse(setting[1]), pngBase64 = cloth, maskPngBase64 = mask });
            }
            foreach (var texture in edit.Textures.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                string[] channel = texture.Key.Split('/'); var value = texture.Value;
                variant.textures.Add(new UniformMakerTexture { part = (UniformPartKind)Enum.Parse(typeof(UniformPartKind), channel[0]),
                    channel = int.Parse(channel[1]), originalName = value.OriginalName, fileName = Path.GetFileName(value.Path),
                    extension = Path.GetExtension(value.Path).ToLowerInvariant(), width = value.Width, height = value.Height,
                    sharedAcrossBodies = value.SharedAcrossBodies, mipCount = value.MipCount, bytesBase64 = value.SourceBase64 });
            }
            doc.variants.Add(variant);
        }
        doc.Validate(); return doc;
    }

    internal void RestoreDocument(UniformMakerDocument doc) => RestoreDocument(doc, false);

    void RestoreDocument(UniformMakerDocument doc, bool dataOnly)
    {
        doc.Validate(); shareAwayModels = doc.shareAwayModels;
        if (catalog == null) throw new InvalidOperationException("Uniform data is not loaded.");
        uint template = doc.isNewUniform ? doc.templateUniformId : doc.targetUniformId;
        int index = catalog.Entries.FindIndex(e => e.Id == template);
        if (index < 0) throw new InvalidDataException("The saved uniform is missing from this game data: " + doc.targetKey);
        var prepared = new Dictionary<string, KitEdit>();
        var texturePool = new Dictionary<string, TextureEdit>(StringComparer.Ordinal);
        try
        {
            foreach (var variant in doc.variants)
            {
                var edit = new KitEdit { Clothes = variant.clothesModelId, Armband = variant.armbandModelId, Gloves = variant.gloveModelId, Fbx = variant.fbx?.Clone() };
                edit.InheritPortraitCollar = variant.inheritPortraitCollar; edit.InheritPortraitSleeve = variant.inheritPortraitSleeve;
                edit.HideUpper = variant.hideUpper; edit.HideLower = variant.hideLower;
                foreach (var part in variant.partFbx) edit.PartFbx.Add(part.part, part.model.Clone());
                edit.Name = variant.NameModelId; edit.HideName = variant.IsHidden(UniformPartKind.Name);
                edit.HasNameColor = variant.hasNameColor; edit.NameColor = variant.nameColor;
                edit.Skin = variant.skinModelId; edit.Number = variant.numberModelId;
                edit.HideSkin = variant.IsHidden(UniformPartKind.Skin); edit.HideNumber = variant.IsHidden(UniformPartKind.Number);
                edit.HideArmband = variant.IsHidden(UniformPartKind.Armband); edit.HideGloves = variant.IsHidden(UniformPartKind.Gloves);
                prepared.Add(template + "/" + variant.side + "/" + variant.role + "/" + variant.bodyAttribute, edit);
                foreach (var portrait in variant.portraitIcons ?? new List<UniformMakerPortrait>()) {
                    string portraitKey = portrait.collar + "/" + portrait.sleeve;
                    if (!string.IsNullOrEmpty(portrait.pngBase64)) edit.Portraits.Add(portraitKey, portrait.pngBase64);
                    if (!string.IsNullOrEmpty(portrait.maskPngBase64)) edit.PortraitMasks.Add(portraitKey, portrait.maskPngBase64);
                }
                foreach (var saved in variant.textures)
                {
                    string identity = string.Join("|", saved.part, saved.channel, saved.originalName, saved.extension, saved.width, saved.height,
                        saved.mipCount, saved.sharedAcrossBodies, UniformMakerDocument.ContentDigest(saved.bytesBase64));
                    if (texturePool.TryGetValue(identity, out var shared)) {
                        edit.Textures.Add(TextureKey(saved.part, saved.channel, saved.originalName), shared.Copy()); continue;
                    }
                    var texture = new TextureEdit { SharedAcrossBodies = saved.sharedAcrossBodies, OriginalName = saved.originalName,
                        SourceBase64 = saved.bytesBase64, Width = saved.width, Height = saved.height, Linear = saved.channel != 0,
                        Path = saved.fileName, MipCount = saved.mipCount };
                    texturePool.Add(identity, texture); edit.Textures.Add(TextureKey(saved.part, saved.channel, saved.originalName), texture);
                }
            }
        }
        catch { foreach (var edit in prepared.Values) foreach (var texture in edit.Textures.Values) texture.Release(); throw; }
        CloseFbxBindings(); CloseModelSelect(); ClearPreview();
        DisposePartEditor();
        foreach (var pair in prepared) kitEdits.Add(pair.Key, pair.Value);
        selected = index; side = doc.side; role = doc.role; bodyType = doc.bodyType;
        lockEquipmentShoes = doc.equipmentShoesConfigured ? doc.lockEquipmentShoes : catalog.Entries[selected].LocksEquipmentShoes;
        gender = doc.gender == 0 ? (bodyType == 2 ? 2 : 1) : doc.gender;
        if (catalog.BodyForType(bodyType, gender) == null) bodyType = gender == 2 ? 2 : 1;
        isNewUniform = doc.isNewUniform; newUniformKey = doc.newUniformKey;
        if (dataOnly) return;
        RestoreUniformInfo(doc);
        if (freeShopToggle != null) freeShopToggle.SetIsOnWithoutNotify(doc.freeInShop);
        collar = doc.collar; sleeve = doc.sleeve; hem = doc.hem; chestSize = doc.chestSize; uniformNumber = doc.number;
        if (skinColor != null) skinColor.color = doc.skinColor;
        appliedSkinColor = doc.skinColor;
        selections.Clear(); NormalizeFashion(); LoadPreview(); RefreshButtons();
    }
}
