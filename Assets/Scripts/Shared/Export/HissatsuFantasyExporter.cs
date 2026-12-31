using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using G4Runtime;
using G4Composition;

// Framework-native declarations: the anim engine copies each selected retail
// cut with its actors, camera, light, sound and effects when building the mod.
internal static class HissatsuFantasyExporter
{
    static string Q(string value)=>Newtonsoft.Json.JsonConvert.ToString(value??"");
    static string Token(string value)
    {
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","").Substring(0,24).ToLowerInvariant();
    }
    internal static string TechniqueVoiceCue(HissatsuMakerDocument doc)=>doc==null?null:doc.isNew?"skill_"+Token("new:"+doc.newKey):doc.sourceResource;
    // A voice alias must not change the skill ID used for manuals or character loadouts.
    internal static string PlaybackCue(HissatsuMakerDocument doc)=>string.IsNullOrWhiteSpace(doc?.voiceSource)?TechniqueVoiceCue(doc):doc.voiceSource;
    internal static int TeamSize(HissatsuEvent ev,int side)=>ev.Commands
        .Where(c=>c.Code==HissatsuEvent.Actor&&c.Number(2)==side&&c.Text(0)?.StartsWith("c00")==true)
        .Select(c=>(int)c.Number(4)+1).DefaultIfEmpty(0).Max();
    // VRFW reserves actor slots even when several actors share player 0.
    // Opponents use a separate table. Never include them in the own-seat floor.
    internal static int ExportSeats(HissatsuEvent template,int requested,string skill)
    {
        int native=template.Commands
            .Where(c=>c.Code==HissatsuEvent.Actor&&c.Number(2)==6&&c.Text(0)?.StartsWith("c00")==true)
            .Select(c=>System.Text.RegularExpressions.Regex.Match(c.Text(0),@"_s([0-9]{2})_"))
            .Where(m=>m.Success).Select(m=>m.Groups[1].Value).Distinct().Count();
        int seats=Math.Max(requested,native);
        if(seats>11)throw new InvalidDataException(skill+" / "+template.Name+" ("+seats+"/11) "+
            LocalizationManager.GetText("MotionExportSeatLimit","MotionScene"));
        return seats;
    }
    internal static int ParticipantCount(HissatsuEvent ev)
    {
        int own=TeamSize(ev,6);
        if(own>0)return own;
        int count=1;
        foreach(var command in ev.Commands.Where(c=>c.Code==HissatsuEvent.Actor)){
            string actor=command.Text(0)??"";
            if(!actor.StartsWith("c00",StringComparison.Ordinal))continue;
            var match=System.Text.RegularExpressions.Regex.Match(actor,@"_s0([0-3])_");
            if(match.Success)count=Math.Max(count,int.Parse(match.Groups[1].Value)+1);
        }
        return count;
    }
    static HashSet<int> CutSeats(HissatsuEvent ev,HissatsuEvent.Cut cut)
    {
        var seats=new HashSet<int>();
        foreach(var command in ev.Commands.Where(c=>c.Code==HissatsuEvent.Motion&&(c.Cut==cut.Name||c.Frame==cut.Start))){
            string actor=command.Text(0)??"";
            if(!actor.StartsWith("c00",StringComparison.Ordinal))continue;
            var match=System.Text.RegularExpressions.Regex.Match(actor,@"_s([0-9]{2})_");
            if(match.Success)seats.Add(int.Parse(match.Groups[1].Value));
        }
        return seats;
    }
    internal static int CutSeatCount(HissatsuEvent ev,HissatsuEvent.Cut cut)=>CutSeats(ev,cut).DefaultIfEmpty(-1).Max()+1;
    static HissatsuEvent.Cut NativeSlot(HissatsuEvent template,HissatsuEvent ev,HissatsuEvent.Cut cut)
    {
        var needed=CutSeats(ev,cut);
        return template.Cuts.Select(c=>(cut:c,seats:CutSeats(template,c)))
            .Where(x=>needed.IsSubsetOf(x.seats)).OrderBy(x=>x.seats.DefaultIfEmpty(-1).Max())
            .Select(x=>x.cut).FirstOrDefault();
    }
    // Retail EVT can contain many motion actors referencing one player. Keep
    // those declarations when an edited cut still uses the same seat layout.
    static bool MatchesCast(HissatsuEvent ev,MotionMakerDocument motion)
    {
        int own=0,enemy=0;
        var actors=MotionCast.Characters(motion);
        for(int i=0;i<actors.Length;i++){
            var role=actors[i].role;
            bool opponent=MotionCast.Enemy(role);
            int index=opponent?enemy++:role==MotionCharacterRole.Initiator?0:++own;
            string slot="_s"+i.ToString("D2")+"_";
            if(!ev.Commands.Any(c=>c.Code==HissatsuEvent.Actor&&c.Number(2)==(opponent?7:6)&&c.Number(4)==index
                &&c.Text(0)?.StartsWith("c00")==true&&c.Text(0).Contains(slot)))return false;
        }
        return true;
    }
    internal static string AuthoredSlot(HissatsuEvent template,string preferred,MotionMakerDocument motion,bool optional=false)
    {
        // A GLB supplies poses, but the native cut must actually play each actor.
        // A cut with only s01 is not a two-player cut.
        var seats=MotionCast.Characters(motion).Select((actor,index)=>(actor,index))
            .Where(pair=>pair.actor.Pose("",0).visible || pair.actor.tracks.Any(t=>t.bone=="" &&
                t.keys.Any(k=>k.frame<motion.lengthFrames && k.visible)))
            .Select(pair=>"_s"+pair.index.ToString("D2")+"_").ToArray();
        bool ball=motion.objects.Any(o=>o.kind==MotionObjectKind.Ball);
        bool Supports(string cut)
        {
            var actors=template.Commands.Where(c=>c.Code==HissatsuEvent.Motion && c.Text(1)==cut)
                .Select(c=>c.Text(0)??"").ToArray();
            return (!ball || actors.Any(a=>a.StartsWith("b000001",StringComparison.OrdinalIgnoreCase))) &&
                seats.All(seat=>actors.Any(a=>a.StartsWith("c00",StringComparison.OrdinalIgnoreCase) && a.Contains(seat)));
        }
        if(Supports(preferred))return preferred;
        var alternate=template.Cuts.LastOrDefault(c=>Supports(c.Name));
        if(alternate!=null)return alternate.Name;
        if(optional)return null;
        throw new InvalidDataException($"{template.Name} / {motion.name}: no native cut plays all required actors ({string.Join(", ",seats)}{(ball?" + ball":"")}).");
    }
    internal static void Export(IEnumerable<HissatsuMakerDocument> documents,string root,string modNamespace)
    { Drain(ExportSteps(documents,root,modNamespace)); }
    internal static void Drain(IEnumerator task){try{while(task.MoveNext())if(task.Current is IEnumerator child)Drain(child);}finally{(task as IDisposable)?.Dispose();}}
    internal static IEnumerator ExportSteps(IEnumerable<HissatsuMakerDocument> documents,string root,string modNamespace,string series = null)
    {
        var docs=documents?.ToArray()??Array.Empty<HissatsuMakerDocument>();if(docs.Length==0)yield break;
        int completed=0,total=Math.Max(1,docs.Sum(d=>d.sequences.Sum(s=>s.clips.Count)));
        var catalog=new HissatsuCatalog();var nativeIds=new HashSet<uint>(catalog.Entries.Select(e=>e.Id));
        var keys=new HashSet<string>(StringComparer.Ordinal);var replacements=new HashSet<uint>();var generated=new HashSet<uint>();
        var techniques=new StringBuilder("type = \"VRFW.Hissatsu\"\nschema = 3\n");
        var animations=new StringBuilder("type = \"VRFW.Animation\"\nschema = 2\nowner = \"match\"\n");
        var shop=new StringBuilder("type = \"VRFW.Shop\"\nschema = 2\n\n[[edit]]\ntarget = \"VictoryRoadDeluxe.Shop.Technique_Shop\"\nif_mod = \"VictoryRoadDeluxe\"\n");
        bool hasShop=false;
        var freeTechniques=new List<string>();
        var sounds=new StringBuilder("type = \"VRFW.Sound\"\nschema = 2\n");
        bool hasSounds=false;
        var audioScripts=new StringBuilder();
        var voiceFilters=new List<string>();
        var soundCues=new Dictionary<string,string>(StringComparer.Ordinal);
        var manualPins=new StringBuilder("type = \"VRFW.Framework.NumberPins\"\nschema = 1\nspace = \"item_catalog\"\n\n[numbers]\n");
        var pinRequests=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var doc in docs){
            doc.Validate();if(!doc.isNew)continue;
            string pinKey=FantasyManualCatalogNumbers.Key(modNamespace,"skill_"+Token("new:"+doc.newKey));
            if(pinRequests.ContainsKey(pinKey))throw new InvalidDataException("Duplicate new skill save: "+doc.newKey);
            pinRequests.Add(pinKey,FantasyManualCatalogNumbers.Seed(modNamespace,doc));
        }
        var manualNumbers=FantasyManualCatalogNumbers.Allocate(pinRequests,root);
        var nativeTracks=new HissatsuNativeTracks();
        var authored=new HissatsuAuthoredExport(root,modNamespace);var authoredEvents=new HashSet<string>(StringComparer.Ordinal);
        string SoundCue(string ev){
            if(string.IsNullOrEmpty(ev))return null;
            if(soundCues.TryGetValue(ev,out var cached))return cached;
            string path=Path.Combine(DumpDataManager.CommonPath,"event_cfg","snd",ev+"_snd.cfg.bin");
            var cues=File.Exists(path)?CfgTable.Read(File.ReadAllBytes(path),path).Rows
                .Where(r=>r.Name=="EVENT_COMMAND_ARGS"&&r.Values.Length>2&&r.Values[1] is long&&r.Int(1)==0)
                .Select(r=>r.Text(2)).Where(c=>c!=null&&c.EndsWith("_me",StringComparison.Ordinal)).Distinct().ToArray():Array.Empty<string>();
            if(cues.Length>1)throw new InvalidDataException("Multiple source sound tracks require explicit editing: "+ev);
            return soundCues[ev]=cues.FirstOrDefault();
        }
        foreach(var saved in docs){
            saved.Validate();
            var doc=saved.ForExport();
            var source=catalog.Entries.FirstOrDefault(e=>e.Id==doc.sourceSkillId&&e.Resource==doc.sourceResource)
                ??throw new InvalidDataException("Missing skill template: "+doc.sourceResource);
            if(source.Category<0||source.Category>3)throw new InvalidDataException("Export supports shoot, dribble, defense and keeper techniques; summon events are not technique rows: "+source.Resource);
            if(!string.IsNullOrWhiteSpace(doc.voiceSource)&&!catalog.Entries.Any(e=>e.Resource==doc.voiceSource))
                throw new InvalidDataException("Unknown technique voice source: "+doc.voiceSource);
            string token=Token(doc.isNew?"new:"+doc.newKey:"replace:"+source.Resource);
            if(!keys.Add(token)||!doc.isNew&&!replacements.Add(source.Id))throw new InvalidDataException("Duplicate skill save or replacement: "+source.Resource);
            string key="skill_"+token,qualified=modNamespace+"."+key;
            if(doc.isNew){
                // The framework's manual allocation key includes both its owner and
                // the qualified technique key, as reported by the number registry.
                string pinKey=FantasyManualCatalogNumbers.Key(modNamespace,key);
                manualPins.Append(Q(pinKey)).Append(" = ").Append(manualNumbers[pinKey]).Append('\n');
            }
            if(doc.isNew){uint id=G4TextureParser.Crc32Utf8(qualified);if(nativeIds.Contains(id)||!generated.Add(id))throw new InvalidDataException("Generated skill ID collision: "+qualified);}
            uint nameId=G4TextureParser.Crc32Utf8(qualified+"_name"),descId=G4TextureParser.Crc32Utf8(qualified+"_description");
            string telopId="cm_tl_"+Token(qualified).Substring(0,16),telopInfo=qualified+".telop";
            yield return HissatsuTelopExport.Write(root,doc,source.Resource,telopId,telopInfo,doc.hasGameplaySettings&&doc.gameplay.hasElement?doc.gameplay.element:source.Gameplay.element);
            if(!generated.Add(nameId)||!generated.Add(descId))throw new InvalidDataException("Generated skill text ID collision: "+qualified);
            foreach(var sequence in doc.sequences){
                if(sequence.eventName!=source.Event&&sequence.eventName!=source.AlternateEvent)throw new InvalidDataException("Playlist does not belong to skill: "+sequence.eventName);
                sequence.ValidateSource(HissatsuEvent.Read(sequence.eventName));
                foreach(var clip in sequence.clips.Where(c=>!c.IsAuthored&&!c.hasEffects&&!string.IsNullOrEmpty(c.sourceEvent))){
                    var owner=catalog.Entries.FirstOrDefault(e=>e.Id==clip.sourceSkillId&&e.Resource==clip.sourceResource);
                    if(owner==null||(clip.sourceEvent!=owner.Event&&clip.sourceEvent!=owner.AlternateEvent)||
                        (clip.assignedModel??"")!=(owner.AssignedModel??"")||(clip.assignedPath??"")!=(owner.AssignedPath??""))
                        throw new InvalidDataException("Invalid imported Motion source: "+clip.sourceResource);
                }
            }
            // Runtime file redirects may survive a restart. A changed authored
            // scene gets a new event resource identity; technique/manual IDs stay
            // stable, so an old served animation cannot mask its replacement.
            string sceneRevision=Token("native-authored-pose-v7-batch-layout-shader-bindings:"+Token(HissatsuNativeTracks.Runtime)+":"+UnityEngine.JsonUtility.ToJson(doc));
            int users=1;
            IEnumerator Event(string native,string suffix,Action<string> ready){
                var sequence=doc.sequences.FirstOrDefault(s=>s.eventName==native)??HissatsuClipSequence.From(HissatsuEvent.Read(native));
                if(sequence.clips.Count==0)throw new InvalidDataException(source.Resource+": cannot export an empty "+suffix+" animation.");
                string local="anim_"+token+"_"+suffix;
                // Plan on a private playlist. If a native cut cannot fit, sample
                // just that cut as a motion and recompute the complete cast.
                sequence=new HissatsuClipSequence{eventName=sequence.eventName,clips=sequence.clips.ToList(),
                    hasTelopTiming=sequence.hasTelopTiming,telopStartFrame=sequence.telopStartFrame,telopEndFrame=sequence.telopEndFrame};
                HissatsuEvent skeleton;
                int seats,clones,opponents,required;
                bool expanded;
                var nativeSlots=new Dictionary<int,string>();
                while(true){
                    skeleton=sequence.clips.Select(c=>HissatsuEvent.Read(c.EventFor(native))).Append(HissatsuEvent.Read(native))
                        .OrderByDescending(ParticipantCount).First();
                    var motions=sequence.clips.Where(c=>c.IsAuthored||c.hasEffects)
                        .Select(c=>c.hasEffects?c.effects.motion:c.authoredMotion).ToArray();
                    seats=motions.Select(MotionCast.Own).DefaultIfEmpty(1).Max();
                    clones=motions.Select(MotionCast.Clones).DefaultIfEmpty(0).Max();
                    opponents=motions.Select(m=>MotionCast.Characters(m).Count(o=>MotionCast.Enemy(o.role))).DefaultIfEmpty(0).Max();
                    int active=motions.Select(MotionCast.Users).DefaultIfEmpty(1).Max();
                    expanded=clones>0||seats>4||seats>ParticipantCount(skeleton)||opponents>0||motions.Any(m=>MotionCast.Characters(m).Any(o=>o.role==MotionCharacterRole.Performer));
                    var retail=sequence.clips.Where(c=>!c.IsAuthored&&!c.hasEffects)
                        .Select(c=>HissatsuEvent.Read(c.EventFor(native))).ToArray();
                    if(!expanded&&motions.Any(m=>AuthoredSlot(skeleton,m.sourceMotion,m,true)==null))expanded=true;
                    if(expanded&&retail.Length>0&&retail.All(e=>e.Name==retail[0].Name)&&
                       motions.All(m=>MatchesCast(retail[0],m)&&AuthoredSlot(retail[0],m.sourceMotion,m,true)!=null)){
                        skeleton=retail[0];
                        expanded=false;
                    }
                    if(expanded){
                        // Reserve all own seats before the appended opponents. The
                        // template must attach every source actor at frame zero.
                        seats=Math.Max(seats,retail.Select(ParticipantCount).DefaultIfEmpty(1).Max());
                        opponents=Math.Max(opponents,retail.Select(e=>TeamSize(e,7)).DefaultIfEmpty(0).Max());
                        seats+=clones;
                        skeleton=HissatsuEvent.Read(seats==1?"ev60_00030":seats==2?"ev60_00020":"ev60_00080");
                    }else seats=Math.Max(ParticipantCount(skeleton),seats);
                    required=Math.Max(active,retail.Select(ParticipantCount).DefaultIfEmpty(1).Max());
                    nativeSlots.Clear();
                    bool converted=false;
                    for(int i=0;i<sequence.clips.Count;i++){
                        var clip=sequence.clips[i];
                        if(clip.IsAuthored||clip.hasEffects||clip.EventFor(native)==skeleton.Name)continue;
                        var ev=HissatsuEvent.Read(clip.EventFor(native));
                        var slot=NativeSlot(skeleton,ev,ev.Cuts.Single(c=>c.Name==clip.motion));
                        if(slot!=null){nativeSlots[i]=slot.Name;continue;}
                        var sampled=clip.Copy();
                        if(string.IsNullOrEmpty(sampled.sourceEvent)){
                            sampled.sourceEvent=native;sampled.sourceSkillId=source.Id;sampled.sourceResource=source.Resource;
                            sampled.assignedModel=source.AssignedModel;sampled.assignedPath=source.AssignedPath;
                        }
                        var owner=new UnityEngine.GameObject("Mixed motion export");
                        try{
                            var cameraObject=new UnityEngine.GameObject("Sampling camera");
                            cameraObject.transform.SetParent(owner.transform,false);
                            var camera=cameraObject.AddComponent<UnityEngine.Camera>();camera.enabled=false;
                            yield return MotionRuntime.Import(sampled,owner.transform,camera,m=>sampled.authoredMotion=m,()=>false);
                        }finally{CharacterManager.DestroyRuntimeObject(owner);}
                        sampled.customMotion=true;
                        sequence.clips[i]=sampled;
                        converted=true;
                    }
                    if(!converted)break;
                }
                seats=ExportSeats(skeleton,seats,source.Resource);
                var inherited=sequence.clips.Select(c=>c.EventFor(native)).Append(skeleton.Name)
                    .Distinct().SelectMany(EffectAudioCatalog.Read)
                    .Where(s=>s.kind==4&&!EffectAudioCatalog.IsCharacterVoice(s.cue))
                    .Select(s=>s.cue).Distinct().OrderBy(c=>c,StringComparer.Ordinal).ToArray();
                bool editSound=HissatsuAudioExport.Edited(sequence)||!string.IsNullOrWhiteSpace(doc.voiceSource);
                bool nativeOnly=sequence.clips.All(c=>!c.IsAuthored&&!c.hasEffects&&c.EventFor(native)==skeleton.Name);
                if(doc.isNew&&!editSound&&!nativeOnly)
                    editSound=HissatsuAudioExport.HasTechniqueCalls(sequence,native);
                bool hasAuthored=editSound||sequence.clips.Any(c=>c.IsAuthored||c.hasEffects);string authoredId=null;if(hasAuthored){uint number=Convert.ToUInt32(Token(modNamespace+":"+local+":"+sceneRevision).Substring(0,8),16)%20000+80000;authoredId=skeleton.Name.Split('_')[0]+"_"+number.ToString("D5");if(File.Exists(Path.Combine(DumpDataManager.CommonPath,"event_cfg/evt",authoredId+".cfg.bin"))||!authoredEvents.Add(authoredId))throw new InvalidDataException("Authored event ID collision: "+authoredId);}
                animations.Append("\n[[event]]\nname = ").Append(Q(local)).Append("\nfrom = ").Append(Q(skeleton.Name)).Append('\n');
                animations.Append("telop = ").Append(Q(telopId)).Append('\n');
                HissatsuTelopTiming.Append(animations,sequence);
                if(authoredId!=null)animations.Append("id = ").Append(Q(authoredId)).Append('\n');
                users=Math.Max(users,required);
                if(expanded&&opponents>0)animations.Append("opponents = ").Append(opponents).Append('\n');
                animations.Append("seats = ").Append(seats).Append('\n');
                if(doc.isNew&&!editSound&&nativeOnly){
                    var retained=EffectAudioCatalog.Read(skeleton.Name)
                        .Where(s=>s.kind==4&&sequence.clips.Any(c=>c.startFrame<=s.frame&&s.frame<c.endFrame))
                        .Select(s=>s.cue);
                    HissatsuAudioExport.RemapNativeVoices(animations,inherited.Intersect(retained).ToArray(),PlaybackCue(doc));
                }
                var assigned=sequence.clips.Select(c=>c.assignedModel).Append(source.AssignedModel).Where(s=>!string.IsNullOrEmpty(s)).Distinct().OrderBy(s=>s,StringComparer.Ordinal).ToArray();
                if(assigned.Length>0)animations.Append("assigned = [").Append(string.Join(", ",assigned.Select(Q))).Append("]\n");
                var baseCue=editSound?null:sequence.clips.Select(c=>SoundCue(c.AudioEventFor(native))).FirstOrDefault(c=>c!=null);
                if(editSound){
                    if(authoredId==null)throw new InvalidDataException("Edited audio requires a private animation event.");
                    animations.Append("sound = ").Append(Q(HissatsuAudioExport.SourceEvent(authoredId))).Append('\n');
                    yield return HissatsuAudioExport.Build(root,Token(modNamespace+":"+local+":"+sceneRevision),authoredId,skeleton.Name,sequence,sounds,audioScripts,PlaybackCue(doc),animations,doc.hasGameplaySettings&&doc.gameplay.hasParticipants?doc.gameplay.participants:required,voiceFilters,inherited,expanded?seats:0);hasSounds=true;
                }else if(baseCue==null&&!nativeOnly){
                    // An omitted cue inherits the template. VRFW rejects silence-only segments.
                    string cue="cm_"+Token(modNamespace+":"+local)+"_me";
                    animations.Append("sound_cue = ").Append(Q(cue)).Append('\n');
                    HissatsuAudioExport.WriteSilence(root,cue,sequence.clips.Sum(c=>(int)Math.Round(c.Duration*60)),sounds);
                    hasSounds=true;
                }else if(baseCue!=null){
                    string cue="cm_"+Token(modNamespace+":"+local)+"_me";
                    animations.Append("sound_cue = ").Append(Q(cue)).Append('\n');
                    sounds.Append("\n[[sfx]]\nadd = ").Append(Q(cue)).Append("\nfrom = ").Append(Q(baseCue)).Append("\nbank = \"waza_stream\"\nsegments = [\n");
                    foreach(var clip in sequence.clips){
                        string sourceCue=SoundCue(clip.AudioEventFor(native));
                        int frames=(int)Math.Round(clip.Duration*60);
                        int start=clip.AudioStartFrame;
                        int available=string.IsNullOrEmpty(clip.AudioMotion?.sourceEvent)?frames:Math.Max(0,clip.AudioMotion.sourceEnd-start);
                        int count=sourceCue==null?0:Math.Min(frames,available);
                        if(count>0)sounds.Append("  { cue = ").Append(Q(sourceCue)).Append(", frames = [").Append(start).Append(", ").Append(start+count-1).Append("], bank = \"waza_stream\" },\n");
                        if(count<frames)sounds.Append("  { silence = ").Append(frames-count).Append(" },\n");
                    }
                    sounds.Append("]\n");hasSounds=true;
                }
                animations.Append("cuts = [\n");
                string authoredSlot=skeleton.Cuts.First().Name;
                int clipIndex=0;foreach(var clip in sequence.clips){
                    string outputCut="c"+((++clipIndex)*10).ToString("D4");
                    if(clip.IsAuthored||clip.hasEffects){
                        var doc=clip.hasEffects?clip.effects.motion:clip.authoredMotion;
                        if(System.Text.RegularExpressions.Regex.Replace(doc.sourceEvent??"",@"_\d$","")==System.Text.RegularExpressions.Regex.Replace(skeleton.Name,@"_\d$","")&&skeleton.Cuts.Any(c=>c.Name==doc.sourceMotion))authoredSlot=doc.sourceMotion;
                        string slot=expanded?skeleton.Cuts.First().Name:AuthoredSlot(skeleton,authoredSlot,doc);
                        string authoredCut=null;
                        yield return authored.CutSteps(token+"_"+suffix,local,authoredId,outputCut,clip,slot,value=>authoredCut=value,p=>Loading.UpdateProgress(35+(int)(55*(completed+p)/total)),skeleton,expanded?seats:0,opponents,clones);
                        animations.Append("  ").Append(authoredCut).Append(",\n");completed++;continue;
                    }
                    string from=clip.EventFor(native);var ev=HissatsuEvent.Read(from);
                    if(ev.Cuts.Count(c=>c.Name==clip.motion)!=1)throw new InvalidDataException("Ambiguous native Motion name: "+from+" / "+clip.motion);
                    var sourceCut=ev.Cuts.Single(c=>c.Name==clip.motion);
                    var nativeHide=new List<string>();
                    // Native cuts already contain their model/face/visibility setup.
                    // An identity seats map needlessly retargets their animation banks,
                    // including discrete G4VS channels. Keep those native cuts intact.
                    animations.Append("  { cut = ").Append(Q(clip.motion));
                    // Native clips retain their original effects, including incoming-ball aura.
                    if(from!=skeleton.Name){
                        int sourceSeats=CutSeatCount(ev,sourceCut);
                        animations.Append(", from = ").Append(Q(from)).Append(", slot = ").Append(Q(nativeSlots[clipIndex-1])).Append(", whole = true");
                        if(sourceSeats<seats)nativeHide.AddRange(Enumerable.Range(sourceSeats,seats-sourceSeats).Select(i=>"s"+i.ToString("D2")));
                    }
                    if(nativeHide.Count>0)animations.Append(", hide = [").Append(string.Join(", ",nativeHide.Distinct().Select(Q))).Append("]");
                    animations.Append(" },\n");completed++;
                    Loading.UpdateProgress(35+55*completed/total);yield return null;
                }
                animations.Append("]\n");
                nativeTracks.Add(root,Token(modNamespace+":"+local+":"+sceneRevision),doc.isNew?qualified:source.Resource,suffix=="normal"?"event_id_name":"fail_event_id_name",sequence,native,authored,local,expanded?seats:0,expanded?clones:0);
                ready(modNamespace+"."+local);
            }
            string normal=null,alternate=null;
            yield return Event(source.Event,"normal",value=>normal=value);
            if(!string.IsNullOrEmpty(source.AlternateEvent)){
                // Never pull the template's failure/block animation into a blank move.
                if(doc.isNew&&doc.createdBlank&&!doc.sequences.Any(s=>s.eventName==source.AlternateEvent&&s.clips.Count>0))
                    alternate=normal;
                else yield return Event(source.AlternateEvent,"alternate",value=>alternate=value);
            }
            techniques.Append(doc.isNew?"\n[[technique]]\nname = "+Q(key)+"\nbase = "+Q(source.Resource)+"\nmanual = true\n":"\n[[edit]]\ntarget = "+Q(source.Resource)+"\n");
            // Keep the persistent technique name: changing it would orphan owned manuals.
            if(series != null)techniques.Append("series = ").Append(Q(series)).Append("\n");
            else if(doc.isNew)techniques.Append("series = \"mod\"\n");
            if(doc.sellInShop&&doc.freeInShop)techniques.Append("shop_unlock = []\n");
            techniques.Append("users = ").Append(doc.hasGameplaySettings&&doc.gameplay.hasParticipants?doc.gameplay.participants:users).Append('\n');
            techniques.Append("event = ").Append(Q(normal)).Append('\n');
            if(alternate!=null)techniques.Append("fail_event = ").Append(Q(alternate)).Append('\n');
            if(doc.hasGameplaySettings){
                var gameplay=doc.gameplay;
                techniques.Append("power = { min = ").Append(gameplay.powerMin).Append(", max = ").Append(gameplay.powerMax).Append(" }\n")
                    .Append("tp = ").Append(gameplay.tp).Append('\n');
                void Flag(string name,uint mask)=>techniques.Append(name).Append(" = ").Append((gameplay.effectFlags&mask)!=0?"true":"false").Append('\n');
                Flag("catch",1);Flag("punch",2);Flag("long_shot",4);Flag("shoot_chain",8);Flag("counter",16);
            }
            if(doc.isNew)
                techniques.Append("name_text = 0x").Append(nameId.ToString("X8")).Append("\ndescription_text = 0x").Append(descId.ToString("X8")).Append('\n');
            var cells=new List<string>();
            cells.Add("telopInfoId = 0x"+G4TextureParser.Crc32Utf8(telopInfo).ToString("X8"));
            if(!doc.isNew){cells.Add("skillNameId = 0x"+nameId.ToString("X8"));cells.Add("skillDescId = 0x"+descId.ToString("X8"));}
            if(doc.hasGameplaySettings){cells.Add("category = "+(doc.gameplay.category+1));cells.Add("recastTime = "+doc.gameplay.cooldown.ToString("0.0########",System.Globalization.CultureInfo.InvariantCulture));}
            if(doc.hasGameplaySettings&&doc.gameplay.hasElement)cells.Add("element = "+doc.gameplay.element);
            if(doc.hasGameplaySettings&&doc.gameplay.hasGrowth){
                string[] growthTypes={"none","plus_x","plus_z","plus_y","infinity_a","infinity_s","infinity_z","go"};
                techniques.Append("growth_type = ").Append(Q(growthTypes[doc.gameplay.growthType])).Append('\n');
            }
            if(doc.hasGameplaySettings&&doc.gameplay.hasFoulRate)cells.Add("foulRate = "+doc.gameplay.foulRate);
            if(doc.hasGameplaySettings&&doc.gameplay.hasParticipants)cells.Add("partnerType = "+(doc.gameplay.participants==1?0:doc.gameplay.participants));
            if(doc.isNew||doc.hasGameplaySettings&&doc.gameplay.hasParticipants){
                var gameplay=doc.gameplay;
                cells.Add("partner1 = 0x"+(doc.isNew||gameplay.participants<2?0u:gameplay.partner1).ToString("X8"));
                cells.Add("partner2 = 0x"+(doc.isNew||gameplay.participants<3?0u:gameplay.partner2).ToString("X8"));
                cells.Add("partner3 = 0x"+(doc.isNew||gameplay.participants<4?0u:gameplay.partner3).ToString("X8"));
            }
            if(cells.Count>0)techniques.Append("cells = { ").Append(string.Join(", ",cells)).Append(" }\n");
            if(doc.sellInShop){
                hasShop=true;
                shop.Append("\n[[edit.sell]]\nitems = [").Append(Q(doc.isNew?qualified:source.Resource)).Append("]\n")
                    .Append("price = { \"VR.Currency.Passion_Points\" = ").Append(doc.freeInShop?0:doc.shopPrice).Append(" }\n");
                if(doc.freeInShop){shop.Append("unlock = []\n");freeTechniques.Add(doc.isNew?qualified:source.Resource);}
            }
            string table=doc.isNew?"technique":"edit";
            foreach(var info in doc.info.OrderBy(i=>i.locale,StringComparer.Ordinal)){
                techniques.Append("\n[").Append(table).Append(".text.").Append(Q(info.locale)).Append("]\nname = ").Append(Q(info.name))
                    .Append("\ndescription = ").Append(Q((info.description??"").Replace("\\n","\n"))).Append('\n');
            }
        }
        authored.Finish(animations);
        Loading.UpdateText("Deduplicate effect textures");yield return null;
        var pooledTextures=HissatsuTexturePool.Write(root,modNamespace);
        if(pooledTextures.Before>0)AppLog.Info("[Hissatsu] Effect textures: "+pooledTextures.Before+" -> "+pooledTextures.After+" containers; "+pooledTextures.BytesBefore+" -> "+pooledTextures.BytesAfter+" bytes.");
        if(audioScripts.Length>0)Write(root,"content/anims/hissatsumaker_audio.toml","type = \"VRFW.Animation\"\nschema = 2\nowner = \"match\"\n"+audioScripts);
        Write(root,"content/techniques/hissatsumaker.toml",techniques.ToString());
        Write(root,"content/anims/hissatsumaker.toml",animations.ToString());
        if(hasSounds)Write(root,"content/sounds/hissatsumaker.toml",sounds.ToString());
        if(hasShop)Write(root,"content/shops/hissatsumaker.toml",shop.ToString());
        if(manualNumbers.Count>0)Write(root,"Framework/NumberPins/hissatsumaker_manuals.toml",manualPins.ToString());
        nativeTracks.Write(root,modNamespace,voiceFilters);
        HissatsuShopUnlocks.Write(root,freeTechniques);
    }
    static void Write(string root,string relative,string text){string path=Path.Combine(root,relative);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,text.Replace("\r\n","\n").Replace("\r","\n"),new UTF8Encoding(false));}
}
