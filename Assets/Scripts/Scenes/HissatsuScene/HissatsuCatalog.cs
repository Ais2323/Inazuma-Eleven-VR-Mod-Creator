using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using G4Composition;
using G4Runtime;

internal sealed class HissatsuCatalog
{
    internal sealed class Entry { internal uint Id; internal int Category,Affinity=-1; internal string Resource,Event,AlternateEvent,Label,AssignedModel,AssignedPath; internal HissatsuGameplaySettings Gameplay; }
    internal readonly List<Entry> Entries=new();
    // Keep unavailable IDs reserved for export, but only offer actual EV
    // scripts in the animation, clip and effect browsers.
    internal readonly List<Entry> PreviewEntries=new();
    internal HissatsuCatalog()
    {
        // MergeScene can be opened directly, before the start screen sets the dump root.
        if (string.IsNullOrWhiteSpace(DumpDataManager.CommonPath) && !DumpDataManager.ValidateSavedPath())
            throw new InvalidDataException("Cannot load the skill catalog. Check the game data folder: " + DumpDataManager.LastError);
        string root=DumpDataManager.CommonPath,folder=Path.Combine(root,"gamedata","skill");
        var events=Directory.GetFiles(Path.Combine(root,"event_cfg","evt"),"*.cfg.bin")
            .Select(p=>Path.GetFileName(p).Replace(".cfg.bin","")).ToDictionary(n=>G4TextureParser.Crc32(n),n=>n);
        var options=CharacterIdentityCatalog.Get().SkillOptions(UniformCatalog.Locale).Where(o=>o.Id!=0).ToDictionary(o=>o.Id);
        var names=options.ToDictionary(o=>o.Key,o=>System.Text.RegularExpressions.Regex.Replace(o.Value.Label,@"[\s·．]+[0-9A-Fa-f]{8}$",""));
        string path=CharacterIdentityCatalog.Find(folder,"skill_config_");
        var db=new AvatarRecipeParser.Rdbnp(File.ReadAllBytes(path),path);var list=db.GetList("m_skillInfoList");
        for(int i=0;i<list.Count;i++){
            int row=list.Row(i);uint id=db.U32(row+list.Field("skillID"));int category=db.Byte(row+list.Field("category"))-1;
            if(category<0||category>3)continue;
            string resource=db.String(row+list.Field("skillIDStr"));string ev=db.String(row+list.Field("eventIDName"));
            if(string.IsNullOrEmpty(ev))events.TryGetValue(db.U32(row+list.Field("eventID")),out ev);
            if(string.IsNullOrEmpty(ev))continue; // table placeholders have no preview event
            string alternate=db.String(row+list.Field("failEventIDName"));
            if(string.IsNullOrEmpty(alternate))events.TryGetValue(db.U32(row+list.Field("failEventID")),out alternate);
            // The native secondary event is shot-blocking for defenders and
            // the unsuccessful catch for keepers. Do not guess sibling names.
            if(category!=2&&category!=3||alternate==ev||string.IsNullOrEmpty(alternate)||!events.ContainsValue(alternate))alternate=null;
            Entries.Add(new Entry{Id=id,Category=category,Resource=resource,Event=ev,AlternateEvent=alternate,Label=names.TryGetValue(id,out string name)?name:resource,
                Gameplay=new HissatsuGameplaySettings{category=category,hasElement=true,element=db.Byte(row+list.Field("element")),effectFlags=db.U32(row+list.Field("skillEffectBitFlag")),
                    hasGrowth=true,growthType=db.Byte(row+list.Field("growthType")),hasFoulRate=true,foulRate=db.Byte(row+list.Field("foulRate")),
                    hasParticipants=true,participants=Math.Max(1,db.Byte(row+list.Field("partnerType"))),partner1=db.U32(row+list.Field("partner1")),partner2=db.U32(row+list.Field("partner2")),partner3=db.U32(row+list.Field("partner3")),
                    powerMin=db.Byte(row+list.Field("power_min"))|(db.Byte(row+list.Field("power_min")+1)<<8),
                    powerMax=db.Byte(row+list.Field("power_max"))|(db.Byte(row+list.Field("power_max")+1)<<8),
                    tp=db.Byte(row+list.Field("consumeTp")),cooldown=BitConverter.ToSingle(BitConverter.GetBytes(db.U32(row+list.Field("recastTime"))),0)}});
        }
        // AURA_CMD_INFO[12] is the native summon event, distinct from the
        // normal skill events and from the keshin's armed transformation.
        string auraPath=CharacterIdentityCatalog.Find(folder,"aura_skill_config_");
        var aura=CfgTable.Read(File.ReadAllBytes(auraPath),auraPath);
        string characterFolder=Path.Combine(root,"gamedata","character");
        var bases=CfgTable.Read(File.ReadAllBytes(CharacterIdentityCatalog.Find(characterFolder,"chara_base_")),"Summon character index");
        var models=CfgTable.Read(File.ReadAllBytes(CharacterIdentityCatalog.Find(characterFolder,"chara_model_")),"Summon model index");
        // Special techniques declare their aura actor as <ASSIGN>/INVARID.
        // The owning aura command supplies that character via [6] (technique)
        // and [7] (character), just as it does for the summon event.
        foreach(var entry in Entries){
            var candidates=aura.Rows.Where(r=>r.Name=="AURA_CMD_INFO"&&(r.Int(10)==0||r.Int(10)==3)&&r.UInt(6)==entry.Id)
                .Select(r=>bases.Rows.FirstOrDefault(b=>b.Name=="CHARA_BASE_INFO"&&b.UInt(0)==r.UInt(7)))
                .Where(b=>b!=null).ToArray();
            string eventDirectory=Path.Combine(root,"event",entry.Event.Split('_')[0],entry.Event);
            var actor=candidates.FirstOrDefault(b=>Directory.Exists(eventDirectory)&&Directory.GetFiles(eventDirectory,entry.Event+"_"+b.Text(1)+"_*.g4pk").Length>0)
                ??candidates.FirstOrDefault();
            var model=actor==null?null:models.Rows.FirstOrDefault(m=>m.Name=="CHARA_MODEL_INFO"&&m.UInt(0)==actor.UInt(6));
            if(model!=null){entry.AssignedModel=actor.Text(1);entry.AssignedPath="chr/"+model.Text(1);}
        }
        foreach(var row in aura.Rows.Where(r=>r.Name=="AURA_CMD_INFO"&&r.Int(10)==0)){
            events.TryGetValue(row.UInt(12),out string ev);uint id=row.UInt(0);
            if(string.IsNullOrEmpty(ev))continue;
            var actor=bases.Rows.FirstOrDefault(r=>r.Name=="CHARA_BASE_INFO"&&r.UInt(0)==row.UInt(7));
            var model=actor==null?null:models.Rows.FirstOrDefault(r=>r.Name=="CHARA_MODEL_INFO"&&r.UInt(0)==actor.UInt(6));
            Entries.Add(new Entry{Id=id,Category=4,Resource=row.Text(1),Event=ev,Label=names.TryGetValue(id,out string name)?name:row.Text(1),AssignedModel=actor?.Text(1),AssignedPath=model==null?null:"chr/"+model.Text(1)});
        }
        foreach(var entry in Entries)if(options.TryGetValue(entry.Id,out var option))entry.Affinity=option.Affinity;
        Entries.Sort((a,b)=>{int c=a.Category.CompareTo(b.Category);return c!=0?c:StringComparer.CurrentCultureIgnoreCase.Compare(a.Label,b.Label);});
        var available=new HashSet<string>(events.Values,StringComparer.OrdinalIgnoreCase);
        PreviewEntries.AddRange(Entries.Where(e=>available.Contains(e.Event)&&e.Event.StartsWith("ev",StringComparison.Ordinal)));
    }
}
