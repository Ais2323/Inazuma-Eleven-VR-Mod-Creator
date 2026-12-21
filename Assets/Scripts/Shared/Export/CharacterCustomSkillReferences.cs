using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using G4Composition;
using G4Runtime;
using UnityEngine;

internal static class CharacterCustomSkillReferences
{
    internal static CharacterCustomSkillReference FromFile(string path, CharacterIdentityCatalog catalog, string locale)
    {
        var doc = HissatsuMakerDocument.Read(path);
        var source = catalog.SkillOptions(locale).SingleOrDefault(o => o.Id == doc.sourceSkillId && o.Resource == doc.sourceResource);
        if (source == null || source.Category < 0 || source.Category > 3)
            throw new InvalidDataException("Invalid custom technique template: " + doc.sourceResource);
        return new CharacterCustomSkillReference {
            isNew = doc.isNew, newKey = doc.newKey, sourceSkillId = doc.sourceSkillId, sourceResource = doc.sourceResource,
            fileName = Path.GetFileName(path), category = doc.hasGameplaySettings ? doc.gameplay.category : source.Category,
            affinity = doc.hasGameplaySettings && doc.gameplay.hasElement ? doc.gameplay.element : source.Affinity,
            names = doc.info.Select(n => new CharacterModeName { locale = n.locale, name = n.name }).ToList()
        };
    }

    internal static string Cue(CharacterCustomSkillReference reference) => HissatsuFantasyExporter.TechniqueVoiceCue(
        new HissatsuMakerDocument { isNew = reference.isNew, newKey = reference.newKey, sourceResource = reference.sourceResource });

    // Clone first: namespace-dependent IDs must never be saved back into the editor.
    internal static CharacterMakerDocument[] Resolve(IEnumerable<CharacterMakerDocument> characters,
        IEnumerable<HissatsuMakerDocument> techniques, string modNamespace)
    {
        var moves = techniques?.ToArray() ?? Array.Empty<HissatsuMakerDocument>();
        HissatsuMakerDocument Target(CharacterCustomSkillReference reference)
        {
            if (reference == null || reference.isNew && string.IsNullOrWhiteSpace(reference.newKey) ||
                !reference.isNew && (reference.sourceSkillId == 0 || string.IsNullOrWhiteSpace(reference.sourceResource)))
                throw new InvalidDataException("Invalid custom technique reference.");
            var matches = moves.Where(m => m.isNew == reference.isNew && (m.isNew ? m.newKey == reference.newKey :
                m.sourceSkillId == reference.sourceSkillId && m.sourceResource == reference.sourceResource)).ToArray();
            if (matches.Length != 1) throw new InvalidDataException("請在打包清單加入且只加入一份自訂必殺技檔 / Include exactly one HissatsuMaker save: " + reference.Label("zh_hant"));
            if (string.IsNullOrWhiteSpace(modNamespace)) throw new InvalidDataException("Custom techniques require Inazuma Fantasy export.");
            return matches[0];
        }
        uint Id(HissatsuMakerDocument move) => move.isNew
            ? G4TextureParser.Crc32Utf8(modNamespace + "." + HissatsuFantasyExporter.TechniqueVoiceCue(move)) : move.sourceSkillId;
        return (characters ?? Array.Empty<CharacterMakerDocument>()).Select(original => {
            var doc = JsonUtility.FromJson<CharacterMakerDocument>(JsonUtility.ToJson(original));
            foreach (var variant in doc.identity?.techniques ?? new List<CharacterTechniqueSettings>()) {
                var slots = variant.customSkills ?? new List<CharacterCustomSkillSlot>();
                if (slots.Any(s => s == null || s.slot < 0 || s.slot >= 9) || slots.GroupBy(s => s.slot).Any(g => g.Count() > 1))
                    throw new InvalidDataException("Invalid or duplicate custom technique slots.");
                foreach (var slot in slots) {
                    if (variant.skills?.Length != 9 || variant.transformations?.Any(t => t.slot == slot.slot) == true)
                        throw new InvalidDataException("Custom technique slot conflicts with a transformation.");
                    variant.skills[slot.slot] = Id(Target(slot.skill));
                }
                variant.customSkills?.Clear();
            }
            foreach (var voice in doc.voiceOverrides ?? new List<CharacterVoiceOverride>()) {
                if (voice.customSkill == null || voice.customSkill.IsEmpty) continue;
                var move = Target(voice.customSkill);
                voice.skillId = Id(move);
                voice.skillResource = HissatsuFantasyExporter.TechniqueVoiceCue(move);
                voice.category = "cue:" + voice.skillResource;
                voice.customSkill = null;
            }
            return doc;
        }).ToArray();
    }
}
