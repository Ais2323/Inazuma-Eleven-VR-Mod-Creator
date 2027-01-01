using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

[Serializable]
public sealed class HissatsuMakerDocument
{
    internal HissatsuMakerDocument ShallowCopy()=>(HissatsuMakerDocument)MemberwiseClone();
    public int version=3;
    // Independent of the container version. Older v3 files also lack this field.
    public int audioRevision;
    public uint sourceSkillId;
    public string sourceResource;
    public bool isNew,alternateAnimation;
    public bool createdBlank;
    public bool sellInShop,freeInShop;
    public int shopPrice=1;
    public string newKey,voiceSource;
    public bool hasGameplaySettings;
    public HissatsuGameplaySettings gameplay=new();
    public List<HissatsuLocalizedInfo> info=new();
    public List<HissatsuClipSequence> sequences=new();
    internal static HissatsuMakerDocument Blank(HissatsuCatalog.Entry entry)
    {
        var doc=new HissatsuMakerDocument{
            sourceSkillId=entry.Id,sourceResource=entry.Resource,isNew=true,createdBlank=true,
            newKey=Guid.NewGuid().ToString("N"),audioRevision=1,
            info=HissatsuInfoCatalog.Read(entry).Select(i=>new HissatsuLocalizedInfo{locale=i.locale,name="",description=""}).ToList(),
            hasGameplaySettings=true,gameplay=entry.Gameplay.Copy()
        };
        doc.gameplay.hasParticipants=true;
        doc.gameplay.participants=1;
        doc.gameplay.partner1=doc.gameplay.partner2=doc.gameplay.partner3=0;
        doc.sequences.Add(new HissatsuClipSequence{eventName=entry.Event});
        if(!string.IsNullOrEmpty(entry.AlternateEvent))
            doc.sequences.Add(new HissatsuClipSequence{eventName=entry.AlternateEvent});
        doc.Validate();
        return doc;
    }
    internal HissatsuMakerDocument ForExport()
    {
        if(!isNew||!createdBlank)return this;
        var fallback=info.FirstOrDefault(i=>!string.IsNullOrWhiteSpace(i.name))
            ??throw new InvalidDataException("Enter a name for the new technique before export.");
        // Only fill missing languages on the export copy. Keep translation fields editable.
        var copy=(HissatsuMakerDocument)MemberwiseClone();
        copy.info=info.Select(i=>string.IsNullOrWhiteSpace(i.name)
            ?new HissatsuLocalizedInfo{locale=i.locale,name=fallback.name,description=string.IsNullOrWhiteSpace(i.description)?fallback.description:i.description,telopPng=i.telopPng,telopFontId=i.telopFontId}
            :i).ToList();
        return copy;
    }
    internal void Validate()
    {
        if((version!=1&&version!=2&&version!=3)||sourceSkillId==0||string.IsNullOrEmpty(sourceResource)||info==null||sequences==null)
            throw new InvalidDataException("Invalid HissatsuMaker document.");
        if(shopPrice<1)throw new InvalidDataException("Shop price must be at least 1; use the free option for a zero price.");
        if(hasGameplaySettings){if(gameplay==null)throw new InvalidDataException("Missing technique settings.");gameplay.Validate();}
        if(isNew&&string.IsNullOrWhiteSpace(newKey))throw new InvalidDataException("Missing new skill key.");
        if(info.Any(i=>i==null||string.IsNullOrEmpty(i.locale))||info.Select(i=>i.locale).Distinct().Count()!=info.Count)
            throw new InvalidDataException("Invalid or duplicate skill locales.");
        if(sequences.Any(s=>s==null||string.IsNullOrEmpty(s.eventName))||sequences.Select(s=>s.eventName).Distinct().Count()!=sequences.Count)
            throw new InvalidDataException("Invalid or duplicate event sequences.");
        foreach(var item in info)HissatsuTelop.ValidateImage(item.telopPng);
        foreach(var s in sequences)s.Validate();
    }
    internal static HissatsuMakerDocument Read(string path)
    {
        var doc=ImportedImageLibrary.Deserialize<HissatsuMakerDocument>(File.ReadAllText(path));
        if(doc==null)throw new InvalidDataException("Empty HissatsuMaker document.");
        if(doc.sequences!=null)foreach(var sequence in doc.sequences){
            if(sequence?.clips==null)continue;
            foreach(var clip in sequence.clips){
                MotionCast.UpgradePartners(clip?.authoredMotion);
                MotionCast.UpgradePartners(clip?.effects?.motion);
            }
        }
        doc.Validate();
        doc.UpgradeLegacyAudio();
        if(!string.IsNullOrEmpty(DumpDataManager.CommonPath))
            foreach(var clip in doc.sequences.SelectMany(s=>s.clips))
                EffectAudioCatalog.RestoreConditions(clip.AudioMotion);
        doc.Upgrade();
        return doc;
    }
    internal void UpgradeLegacyAudio()
    {
        if(audioRevision!=0||!isNew||!string.IsNullOrWhiteSpace(voiceSource))return;
        foreach(var sequence in sequences)
        {
            // Legacy mixed playlists borrowed an animation without saving an audio
            // track. Do not import the donor's player grunts over authored calls.
            if(!sequence.clips.Any(c=>{
                var m=c.hasEffects?c.effects.motion:c.IsAuthored?c.authoredMotion:null;
                return m?.audioInitialized==true&&m.audioEdited&&m.audio.Any(a=>
                    a!=null&&a.enabled&&a.shout&&!a.characterShout&&!EffectAudioCatalog.IsCharacterVoice(a.cue)
                    &&a.events.keys.Any(k=>k.frame>=0&&k.frame<m.lengthFrames));
            }))continue;
            foreach(var clip in sequence.clips)
            {
                if(!clip.IsAuthored||clip.hasEffects)continue;
                var motion=clip.authoredMotion;
                if(motion.audioInitialized||motion.audioEdited||motion.audio?.Count>0||
                   string.IsNullOrEmpty(motion.sourceEvent)||string.IsNullOrEmpty(motion.sourceResource)||
                   string.Equals(motion.sourceResource,sourceResource,StringComparison.OrdinalIgnoreCase))continue;
                motion.skipLegacyDonorGrunts=true;
            }
        }
    }
    internal void Upgrade(){version=3;if(audioRevision==0)audioRevision=1;foreach(var sequence in sequences)foreach(var clip in sequence.clips)if(string.IsNullOrEmpty(clip.instanceId))clip.instanceId=Guid.NewGuid().ToString("N");}
    internal void Write(string path){Validate();Upgrade();File.WriteAllText(path,ImportedImageLibrary.Serialize(this),new UTF8Encoding(false));}
}
[Serializable]
public sealed class HissatsuGameplaySettings
{
    public int category,powerMin,powerMax,tp;
    public bool hasElement;
    public int element;
    public bool hasGrowth,hasFoulRate,hasParticipants;
    public int growthType,foulRate,participants=1;
    public uint partner1,partner2,partner3;
    public uint effectFlags;
    public float cooldown;
    internal void Validate()
    {
        if(hasElement&&(element<0||element>5))throw new InvalidDataException("Invalid technique element.");
        if(hasGrowth&&(growthType<0||growthType>7)||hasFoulRate&&(foulRate<0||foulRate>100)||hasParticipants&&(participants<1||participants>4))throw new InvalidDataException("Invalid growth type, foul rate or participant count.");
        if(category<0||category>3||powerMin<0||powerMax<powerMin||powerMax>ushort.MaxValue||tp<0||tp>byte.MaxValue||float.IsNaN(cooldown)||float.IsInfinity(cooldown)||cooldown<0)
            throw new InvalidDataException("Invalid technique category, power, TP or cooldown.");
    }
    internal HissatsuGameplaySettings Copy()=>JsonUtility.FromJson<HissatsuGameplaySettings>(JsonUtility.ToJson(this));
}
[Serializable]
public sealed class HissatsuLocalizedInfo {
    public string locale,name,description;
    // The localized name supplies generated title text. PNG travels with the save file.
    public string telopPng;
    public string telopFontId;
}
[Serializable]
public sealed class HissatsuMotionClip
{
    internal HissatsuMotionClip ShallowCopy()=>(HissatsuMotionClip)MemberwiseClone();
    public bool hasEffects;
    public EffectMakerDocument effects;
    public MotionMakerDocument authoredMotion;
    public bool customMotion;
    public bool IsAuthored=>customMotion;
    public int sourceIndex,startFrame,endFrame;
    public string motion,instanceId,sourceEvent,sourceResource,assignedModel,assignedPath;
    public uint sourceSkillId;
    public bool neutralIncomingBall;
    internal string EventFor(string fallback)=>string.IsNullOrEmpty(sourceEvent)?fallback:sourceEvent;
    internal MotionMakerDocument AudioMotion=>hasEffects?effects.motion:IsAuthored?authoredMotion:null;
    internal int AudioStartFrame=>string.IsNullOrEmpty(AudioMotion?.sourceEvent)?startFrame:AudioMotion.sourceStart;
    // A blank motion borrows an event layout for export, but has no donor audio.
    internal string AudioEventFor(string fallback){
        var motionDoc=AudioMotion;
        return motionDoc==null?EventFor(fallback):
            string.IsNullOrEmpty(motionDoc.sourceEvent)?sourceEvent:motionDoc.sourceEvent;
    }
    internal HissatsuMotionClip Copy()=>MotionArchive.Copy(this);
    internal float Duration=>hasEffects?effects.motion.Duration:IsAuthored?authoredMotion.Duration:(endFrame-startFrame)/60f;
}
// A playlist references original event intervals. Reordering never rewrites
// absolute native commands, animations or attachments, including reused motions.
[Serializable]
public sealed class HissatsuClipSequence
{
    internal HissatsuClipSequence ShallowCopy()=>(HissatsuClipSequence)MemberwiseClone();
    public string eventName;
    public bool hasTelopTiming;
    public int telopStartFrame,telopEndFrame;
    public List<HissatsuMotionClip> clips=new();
    internal float Duration=>clips.Sum(c=>c.Duration);
    internal static HissatsuClipSequence From(HissatsuEvent ev)=>new() {
        eventName=ev.Name,clips=ev.Cuts.Select((c,i)=>new HissatsuMotionClip {instanceId=Guid.NewGuid().ToString("N"),sourceIndex=i,motion=c.Name,startFrame=c.Start,endFrame=c.End}).ToList()
    };
    internal void Validate()
    {
        if(clips==null||clips.Any(c=>c==null||!c.IsAuthored&&(c.sourceIndex<0||string.IsNullOrEmpty(c.motion)||c.endFrame<=c.startFrame||c.startFrame<0)))
            throw new InvalidDataException("Invalid motion playlist: "+eventName);
        foreach(var c in clips.Where(c=>c.IsAuthored)){if(c.authoredMotion==null)throw new InvalidDataException("Missing authored motion.");c.authoredMotion.Validate();}
        foreach(var c in clips.Where(c=>c.hasEffects)){if(c.effects==null)throw new InvalidDataException("Missing effect workspace.");c.effects.Validate();}
        var ids=clips.Where(c=>!string.IsNullOrEmpty(c.instanceId)).Select(c=>c.instanceId).ToArray();
        if(ids.Distinct().Count()!=ids.Length)throw new InvalidDataException("Duplicate motion instance: "+eventName);
        HissatsuTelopTiming.Validate(this);
    }
    internal void ValidateSource(HissatsuEvent ev)
    {
        Validate();if(eventName!=ev.Name)throw new InvalidDataException("Wrong playlist event.");
        var sources=new Dictionary<string,HissatsuEvent>{{ev.Name,ev}};
        foreach(var clip in clips){
            if(clip.IsAuthored)continue;
            string name=clip.EventFor(ev.Name);
            if(!sources.TryGetValue(name,out var source))sources[name]=source=HissatsuEvent.Read(name);
            if(clip.sourceIndex>=source.Cuts.Count)throw new InvalidDataException("Missing source motion: "+name);
            var cut=source.Cuts[clip.sourceIndex];
            if(clip.motion!=cut.Name||clip.startFrame!=cut.Start||clip.endFrame!=cut.End)
                throw new InvalidDataException("Motion source differs from this game data: "+name);
        }
    }
    internal float StartOf(int index)=>clips.Take(index).Sum(c=>c.Duration);
    internal int IndexAt(float time)
    {
        if(clips.Count==0)return -1;float remaining=Mathf.Clamp(time,0,Duration);
        for(int i=0;i<clips.Count;i++){if(remaining<clips[i].Duration||i==clips.Count-1)return i;remaining-=clips[i].Duration;}return -1;
    }
    internal float SourceTime(float time)
    {
        float remaining=Mathf.Clamp(time,0,Duration);
        for(int i=0;i<clips.Count;i++){
            var clip=clips[i];
            if(remaining<clip.Duration||i==clips.Count-1)
                return clip.startFrame/60f+Mathf.Clamp(remaining,0,Mathf.Max(0,clip.Duration-.00001f));
            remaining-=clip.Duration;
        }
        return 0;
    }
    internal int Move(int index,int delta)
    {
        int target=index+delta;if(index<0||index>=clips.Count||target<0||target>=clips.Count)return index;
        var clip=clips[index];clips.RemoveAt(index);clips.Insert(target,clip);return target;
    }
}
