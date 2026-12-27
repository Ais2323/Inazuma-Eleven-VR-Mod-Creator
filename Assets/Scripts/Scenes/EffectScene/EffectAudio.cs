using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using G4Composition;

// Audio keys are discrete events. MotionTrack is only the shared marker/editing
// container; its interpolation and pose values are never used for audio.
// Zero preserves joint shouts for existing documents.
public enum TechniqueSpeakers { Together, Initiator, Partners }

[Serializable] public sealed class EffectAudioLayer {
 public TechniqueSpeakers techniqueSpeakers;
 public string id,bank="waza_stream",cue,speakerId;
 public bool shout,characterShout,enabled=true;
 public float volume=1,trimStart,trimEnd;
 // speakerId binds an editor character; nativeSeat preserves imported/legacy cues.
 public int nativeSeat=-1;
 // 0 retains the original/full cue; 1/2 select native _sp_0/_sp_1 cues.
 public int techniquePart;
 public MotionTrack events=new();
 internal void Validate(){
  if(!Enum.IsDefined(typeof(TechniqueSpeakers),techniqueSpeakers))throw new InvalidDataException("Invalid technique speakers.");
  if(characterShout&&!shout)throw new InvalidDataException("Character shout must use character voice playback.");
  if(techniquePart<0||techniquePart>2||techniquePart!=0&&(!shout||characterShout))throw new InvalidDataException("Invalid technique voice part.");
  if(string.IsNullOrEmpty(id)||events?.keys==null||!Finite(volume)||volume<0||volume>2||!Finite(trimStart)||!Finite(trimEnd)||trimStart<0||trimEnd<0||trimEnd>0&&trimEnd<=trimStart||nativeSeat< -1||nativeSeat>3)throw new InvalidDataException("Invalid audio settings.");
  if(!shout&&(!Safe(bank)||!Safe(cue))||shout&&!string.IsNullOrEmpty(cue)&&!Safe(cue))throw new InvalidDataException("Missing or invalid audio source.");
  int previous=-1;foreach(var key in events.keys){if(key==null||key.frame<0||key.frame<=previous)throw new InvalidDataException("Invalid audio trigger frames.");previous=key.frame;}
 }
 static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
 internal static bool Safe(string s)=>!string.IsNullOrEmpty(s)&&s.All(c=>char.IsLetterOrDigit(c)||c=='_');
}

internal static class EffectAudioCatalog {
 internal static readonly string[] CharacterShoutCues=NormalVoiceCategories.Keys.SelectMany(NormalVoiceCategories.Cues)
  .Concat(new[]{"sp020","sp021","sp030","sp040","sp100","sp110","armed","wmm","wmt"}).Distinct().ToArray();
 internal static bool IsCharacterVoice(string cue)=>EffectAudioLayer.Safe(cue)&&!cue.StartsWith("skill_",StringComparison.OrdinalIgnoreCase)&&
  !System.Text.RegularExpressions.Regex.IsMatch(cue,@"(?:^|_)(?:(?:[wr]h[sodk]|wa[sodk])\d{5}|[ka]\d{6}_inc)(?:_|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
 internal static string[] CharacterVoices(MotionMakerDocument doc){
  var cues=new HashSet<string>(CharacterShoutCues,StringComparer.Ordinal);var banks=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  for(int seat=0;seat<Math.Min(4,doc.objects.Count(o=>o.kind==MotionObjectKind.Character));seat++){
   var bank=VoiceBank(doc,seat);if(bank==null||!banks.Add(bank))continue;
   string acb=Path.ChangeExtension(bank,".acb");if(!File.Exists(acb))continue;foreach(var name in new VoiceCueBank(acb).AvailableCueNames()){
    string prefix=Path.GetFileNameWithoutExtension(bank)+"_";int separator=name.IndexOf('_');string cue=name.StartsWith(prefix,StringComparison.Ordinal)?name.Substring(prefix.Length):separator>=0?name.Substring(separator+1):name;
    if(IsCharacterVoice(cue))cues.Add(cue);
   }
  }
  foreach(var layer in doc.audio.Where(a=>a.characterShout&&!string.IsNullOrEmpty(a.cue)))if(IsCharacterVoice(layer.cue))cues.Add(layer.cue);
  return cues.Where(IsCharacterVoice).OrderBy(c=>c,StringComparer.Ordinal).ToArray();
 }
 internal sealed class Sound {internal int frame,kind,seat;internal string cue;}
 internal static List<Sound> Read(string eventName){
  var result=new List<Sound>();if(string.IsNullOrEmpty(eventName))return result;if(!System.Text.RegularExpressions.Regex.IsMatch(eventName,@"^ev\d+_\d+(?:_\d+)?$"))throw new InvalidDataException("Invalid audio event.");
  string path=Path.Combine(DumpDataManager.CommonPath,"event_cfg","snd",eventName+"_snd.cfg.bin");if(!File.Exists(path))return result;
  int frame=0;uint code=0;
  foreach(var row in CfgTable.Read(File.ReadAllBytes(path),path).Rows){
   if(row.Name=="EVENT_COMMAND_HEADER"){frame=(int)row.Int(0);code=row.UInt(1);continue;}
   if(row.Name!="EVENT_COMMAND_ARGS"||code!=0x3946657C||row.Values.Length<3)continue;
   int kind=(int)row.Int(1);if(kind!=0&&kind!=4)continue;string cue=row.Text(2);if(string.IsNullOrEmpty(cue))continue;
   int seat=0;foreach(var text in row.Values.OfType<string>()){var m=System.Text.RegularExpressions.Regex.Match(text,@"_s(\d\d)_");if(m.Success){seat=int.Parse(m.Groups[1].Value);break;}}
   if(seat<=3)result.Add(new Sound{frame=frame,kind=kind,cue=cue,seat=seat});
  }return result;
 }
 internal static void Initialize(MotionMakerDocument doc){
  doc.audio??=new();
  if(doc.audioInitialized){
   foreach(var layer in doc.audio.Where(a=>a!=null&&a.shout&&IsCharacterVoice(a.cue)))layer.characterShout=true;
   MergeNativeShouts(doc);
   return;
  }
  doc.audioInitialized=true;
  foreach(var sound in Read(doc.sourceEvent)){
   int at=sound.frame-doc.sourceStart;if(at>=doc.lengthFrames||sound.kind==4&&at<0)continue;
   bool technique=sound.kind==4&&!IsCharacterVoice(sound.cue);
   if(doc.skipLegacyDonorGrunts&&sound.kind==4&&!technique)continue;
   Add(doc,new EffectAudioLayer{shout=sound.kind==4,characterShout=sound.kind==4&&IsCharacterVoice(sound.cue),cue=technique?VoiceBase(sound.cue):sound.cue,techniquePart=technique?VoicePart(sound.cue):0,nativeSeat=sound.seat,trimStart=Math.Max(0,-at)/60f,trimEnd=sound.kind==0?Math.Max(0,doc.sourceEnd-sound.frame)/60f:0},Math.Max(0,at),sound.cue);
  }
  MergeNativeShouts(doc);
 }
 // The native file has one command per seat. The editor expands a single
 // technique marker to the selected roles, so duplicate seats mask edits.
 static void MergeNativeShouts(MotionMakerDocument doc){
  if(doc.audioEdited||string.IsNullOrEmpty(doc.sourceEvent))return;
  var seen=new HashSet<(int frame,string cue,int part)>();
  var redundant=new HashSet<string>();
  foreach(var layer in doc.audio){
   if(layer==null||!layer.enabled||!layer.shout||layer.characterShout||layer.nativeSeat<0||
      layer.techniqueSpeakers!=TechniqueSpeakers.Together||layer.events?.keys?.Count!=1||
      !string.IsNullOrEmpty(layer.speakerId)||string.IsNullOrEmpty(layer.id))continue;
   if(!seen.Add((layer.events.keys[0].frame,layer.cue,layer.techniquePart)))redundant.Add(layer.id);
  }
  if(redundant.Count==0)return;
  doc.audio.RemoveAll(a=>a!=null&&redundant.Contains(a.id));
  doc.objects.RemoveAll(o=>o.kind==MotionObjectKind.Audio&&redundant.Contains(o.id));
 }
 internal static MotionObject Add(MotionMakerDocument doc,EffectAudioLayer layer,int frame,string name){
  var obj=new MotionObject{kind=MotionObjectKind.Audio,name=name,tracks=new()};layer.id=obj.id;layer.events.Put(frame,new MotionKey());doc.objects.Add(obj);doc.audio.Add(layer);return obj;
 }
 internal static string BankPath(string bank)=>Path.Combine(DumpDataManager.CommonPath,"sound_asset",bank+".awb");
 internal static int VoicePart(string cue)=>cue?.EndsWith("_sp_0",StringComparison.Ordinal)==true?1:cue?.EndsWith("_sp_1",StringComparison.Ordinal)==true?2:0;
 internal static string VoiceBase(string cue)=>VoicePart(cue)>0?cue.Substring(0,cue.Length-5):cue;
 internal static string VoiceCue(EffectAudioLayer layer,MotionMakerDocument doc,string current=null){
  string cue=!string.IsNullOrEmpty(layer.cue)?layer.cue:layer.characterShout?"sp050":current??doc.audioTechnique??doc.sourceResource;
  if(!layer.shout||layer.characterShout)return cue;
  int part=layer.techniquePart>0?layer.techniquePart:VoicePart(cue);
  string target=string.IsNullOrEmpty(current)?doc.audioTechnique:current;
  if(!string.IsNullOrEmpty(target))cue=target;
  return part>0&&!string.IsNullOrEmpty(cue)?VoiceBase(cue)+"_sp_"+(part-1):cue;
 }
 internal static void RemapSpeakers(MotionMakerDocument previous,MotionMakerDocument next){
  var oldCast=MotionCast.Characters(previous);var newCast=MotionCast.Characters(next);
  foreach(var layer in next.audio.Where(a=>a.shout&&a.characterShout&&!string.IsNullOrEmpty(a.speakerId)&&!newCast.Any(p=>p.id==a.speakerId))){
   int seat=Array.FindIndex(oldCast,p=>p.id==layer.speakerId);var original=oldCast.ElementAtOrDefault(seat);var target=newCast.ElementAtOrDefault(seat);
   if(original==null||target==null||original.role!=target.role)throw new InvalidDataException("New motion is missing a selected voice player. Choose the voice player again before replacing the motion.");layer.speakerId=target.id;
  }
 }
 internal static MotionMakerDocument NativeTrack(MotionMakerDocument motion,int count,string ev,int start,int end,string resource){
  var doc=PreviewCast(count);
  if(motion!=null){
   doc.skipLegacyDonorGrunts=motion.skipLegacyDonorGrunts;
   doc.objects=MotionCast.Characters(motion).ToList();
   if(!string.IsNullOrEmpty(motion.sourceEvent)){
    ev=motion.sourceEvent;start=motion.sourceStart;end=motion.sourceEnd;resource=motion.sourceResource;
   }
  }
  doc.sourceEvent=ev;doc.sourceResource=resource;doc.sourceStart=start;doc.sourceEnd=end;
  doc.lengthFrames=motion?.lengthFrames??end-start;
  Initialize(doc);
  return doc;
 }
 static MotionMakerDocument PreviewCast(int count){
  var doc=MotionMakerDocument.New();
  for(int i=1;i<Math.Min(4,count);i++)doc.objects.Add(new MotionObject{kind=MotionObjectKind.Character,role=MotionCharacterRole.Partner,name="Partner "+i});
  return doc;
 }
 internal static int[] Speakers(EffectAudioLayer layer,MotionMakerDocument doc){
  var people=MotionCast.Characters(doc);
  if(layer.shout&&!layer.characterShout&&!IsCharacterVoice(layer.cue))
   return Enumerable.Range(0,Math.Min(4,people.Length)).Where(i=>people[i].role switch {
    MotionCharacterRole.Initiator=>layer.techniqueSpeakers!=TechniqueSpeakers.Partners,
    MotionCharacterRole.Partner=>layer.techniqueSpeakers!=TechniqueSpeakers.Initiator,
    _=>false
   }).ToArray();
  if(!string.IsNullOrEmpty(layer.speakerId)){int index=Array.FindIndex(people,p=>p.id==layer.speakerId);return index>=0&&index<4?new[]{index}:Array.Empty<int>();}
  if(layer.nativeSeat>=0)return new[]{layer.nativeSeat};return Enumerable.Range(0,Math.Min(4,people.Length)).ToArray();
 }
 internal static string VoiceBank(MotionMakerDocument doc,int seat){
  var people=MotionCast.Characters(doc);
  var actor=people.ElementAtOrDefault(seat);if(actor==null)return null;try{return VoicePreviewAudio.ResolveBank(DumpDataManager.CommonPath,actor.characterId,null);}catch(FileNotFoundException){return null;}
 }
}
