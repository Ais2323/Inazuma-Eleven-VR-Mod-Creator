using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using G4Composition;
using G4Runtime;

// Audio keys are discrete events. MotionTrack is only the shared marker/editing
// container; its interpolation and pose values are never used for audio.
// Zero preserves joint shouts for existing documents.
public enum TechniqueSpeakers { Together, Initiator, Partners, NativeSeat }
public enum VoiceBranch { Always, Split, Full }

[Serializable] public sealed class EffectAudioLayer {
 public TechniqueSpeakers techniqueSpeakers;
 public VoiceBranch voiceBranch;
 public string voiceFlag;
 public string id,bank="waza_stream",cue,speakerId;
 public string externalFileName,externalPcm;
 public int externalRate,externalChannels;
 internal bool External=>bank==ExternalEffectSound.Bank;
 public bool shout,characterShout,enabled=true;
 public float volume=1,trimStart,trimEnd;
 // speakerId binds an editor character; nativeSeat preserves imported/legacy cues.
 public int nativeSeat=-1;
 // 0 retains the original/full cue, 1..3 map to _sp_0.._sp_2.
 public int techniquePart;
 public MotionTrack events=new();
 internal void Validate(){
  if(!Enum.IsDefined(typeof(TechniqueSpeakers),techniqueSpeakers))throw new InvalidDataException("Invalid technique speakers.");
  if(!Enum.IsDefined(typeof(VoiceBranch),voiceBranch)||voiceBranch!=VoiceBranch.Always&&
     (!shout||!Safe(voiceFlag)||!voiceFlag.EndsWith("_sp_voice",StringComparison.Ordinal)))
   throw new InvalidDataException("Invalid voice condition.");
  if(shout&&!characterShout&&techniqueSpeakers==TechniqueSpeakers.NativeSeat&&nativeSeat<0)
   throw new InvalidDataException("Missing voice player.");
  if(characterShout&&!shout)throw new InvalidDataException("Character shout must use character voice playback.");
  if(techniquePart<0||techniquePart>CharacterVoiceParts.LastPart||techniquePart!=0&&(!shout||characterShout))throw new InvalidDataException("Invalid technique voice part.");
  if(string.IsNullOrEmpty(id)||events?.keys==null||!Finite(volume)||volume<0||volume>2||!Finite(trimStart)||!Finite(trimEnd)||trimStart<0||trimEnd<0||trimEnd>0&&trimEnd<=trimStart||nativeSeat< -1||nativeSeat>3)throw new InvalidDataException("Invalid audio settings.");
  if(!shout&&(!Safe(bank)||!Safe(cue))||shout&&!string.IsNullOrEmpty(cue)&&!Safe(cue))throw new InvalidDataException("Missing or invalid audio source.");
  if(External)ExternalEffectSound.Validate(this);
  int previous=-1;foreach(var key in events.keys){if(key==null||key.frame<0||key.frame<=previous)throw new InvalidDataException("Invalid audio trigger frames.");previous=key.frame;}
 }
 static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
 internal static bool Safe(string s)=>!string.IsNullOrEmpty(s)&&s.All(c=>char.IsLetterOrDigit(c)||c=='_');
}

// A flag names an ordered set of allowed casts, not a test on a single audio bank.
internal static class TechniqueVoiceConditions {
 static string loadedPath;
 static DateTime stamp;
 static readonly Dictionary<uint,List<uint[]>> combinations=new();
 internal static string[] Flags {get;private set;}=Array.Empty<string>();
 internal static void Load(){
  var root=DumpDataManager.CommonPath;
  if(string.IsNullOrEmpty(root))return;
  if(loadedPath!=null&&Path.GetDirectoryName(loadedPath)==Path.Combine(root,"gamedata","skill")&&
     File.GetLastWriteTimeUtc(loadedPath)==stamp)return;
  var path=CharacterIdentityCatalog.Find(Path.Combine(root,"gamedata","skill"),"skill_config_");
  combinations.Clear();Flags=Array.Empty<string>();
  try{
   var db=new AvatarRecipeParser.Rdbnp(File.ReadAllBytes(path),path);
   var info=db.GetList("m_skillSpVoiceInfoList");
   var data=db.GetList("m_skillSpVoiceConditionList");
   var skills=db.GetList("m_skillInfoList");
   for(int i=0;i<info.Count;i++){
    int row=info.Row(i);uint range=db.U32(row+info.Field("cond"));
    int first=(int)(range&65535),count=(int)(range>>16);
    var casts=new List<uint[]>();
    for(int j=first;j<first+count;j++){
     int at=data.Row(j)+data.Field("charaId");
     casts.Add(Enumerable.Range(0,4).Select(k=>db.U32(at+4*k)).TakeWhile(id=>id!=0).ToArray());
    }
    combinations[db.U32(row+info.Field("id"))]=casts;
   }
   Flags=Enumerable.Range(0,skills.Count).Select(i=>db.String(skills.Row(i)+skills.Field("skillIDStr"))+"_sp_voice")
    .Distinct().Where(flag=>combinations.ContainsKey(G4TextureParser.Crc32(flag))).OrderBy(f=>f,StringComparer.Ordinal).ToArray();
  }catch(InvalidDataException e){AppLog.Warning("[Hissatsu audio] "+e.Message);}
  loadedPath=path;stamp=File.GetLastWriteTimeUtc(path);
 }
 internal static bool Allows(EffectAudioLayer layer,MotionMakerDocument doc){
  if(layer.voiceBranch==VoiceBranch.Always)return true;
  Load();
  var cast=EffectAudioCatalog.VoiceCast(doc).Where((o,i)=>i==0&&o.role==MotionCharacterRole.Initiator||o.role==MotionCharacterRole.Partner)
   .Select(o=>G4TextureParser.Crc32(o.characterId??"")).ToArray();
  bool split=combinations.TryGetValue(G4TextureParser.Crc32(layer.voiceFlag),out var casts)&&casts.Any(c=>c.SequenceEqual(cast));
  return split==(layer.voiceBranch==VoiceBranch.Split);
 }
}

internal static class EffectAudioCatalog {
 // MotionRuntime.Import removes invisible models. SND still addresses the
 // original event seats, even when the entire cut only shows the ball.
 internal static MotionObject[] VoiceCast(MotionMakerDocument doc)=>doc.voiceCast??MotionCast.Characters(doc);
 internal static MotionObject[] VoiceActors(MotionMakerDocument doc)=>MotionCast.Characters(doc).Where((o,i)=>i==0||o.role!=MotionCharacterRole.Initiator).ToArray();
 static int SourceSeat(MotionObject actor,int fallback){
  int at=actor.sourceActor?.IndexOf("_s0",StringComparison.Ordinal)??-1;
  if(at<0||at+4>=actor.sourceActor.Length||actor.sourceActor[at+4]!='_')return fallback;
  int seat=actor.sourceActor[at+3]-'0';
  return seat>=0&&seat<4?seat:fallback;
 }
 internal static MotionObject[] Roster(HissatsuClipSequence sequence,int participants){
  var seats=new MotionObject[Math.Max(1,Math.Min(4,participants))];
  if(sequence==null)return seats;
  foreach(var actors in sequence.clips.Select(c=>c.AudioMotion).Where(m=>m!=null)
    .Select(m=>VoiceActors(m)).OrderByDescending(a=>a.Length)){
   for(int i=0;i<actors.Length;i++){
    var actor=actors[i];int seat=SourceSeat(actor,i);
    if(seat>=seats.Length||actor.role!=MotionCharacterRole.Initiator&&actor.role!=MotionCharacterRole.Partner)continue;
    seats[seat]??=actor;
   }
  }
  return seats;
 }
 internal static void BindCast(MotionMakerDocument doc,MotionObject[] roster,bool previewOnly=false){
  doc.boundVoiceRoster=roster;
  var actors=MotionCast.Characters(doc);
  // Authored casts follow the GLB exporter, including manual changes of role.
  if(MotionCast.Clones(doc)>0||(string.IsNullOrEmpty(doc.sourceEvent)&&!doc.audio.Any(a=>a.shout&&a.voiceBranch!=VoiceBranch.Always))){
   doc.voiceCast=actors;
   return;
  }
  int count=Math.Max(actors.Length,roster?.Length??0);
  foreach(var a in doc.audio)
   if(a.shout&&a.voiceBranch!=VoiceBranch.Always&&a.nativeSeat<4)count=Math.Max(count,a.nativeSeat+1);
  var seats=new MotionObject[count];
  for(int i=0;i<actors.Length;i++){
   var actor=actors[i];int seat=SourceSeat(actor,i);
   if(seat>=seats.Length)Array.Resize(ref seats,seat+1);
   if(seats[seat]!=null){doc.voiceCast=actors;return;}
   if(!previewOnly||roster?.ElementAtOrDefault(seat)==null)seats[seat]=actor;
  }
  for(int i=0;i<seats.Length;i++){
   if(seats[i]!=null)continue;
   var reference=roster?.ElementAtOrDefault(i);
   seats[i]=new MotionObject{kind=MotionObjectKind.Character,id="voice-seat-"+i,name=reference?.name,
    role=i==0?MotionCharacterRole.Initiator:MotionCharacterRole.Partner,characterId=reference?.characterId??"c01000010"};
  }
  doc.voiceCast=seats;
 }
 internal static readonly string[] CharacterShoutCues=NormalVoiceCategories.Keys.SelectMany(NormalVoiceCategories.Cues)
  .Concat(new[]{"sp020","sp021","sp030","sp040","sp100","sp110","armed","wmm","wmt"}).Distinct().ToArray();
 internal static bool IsCharacterVoice(string cue)=>EffectAudioLayer.Safe(cue)&&!cue.StartsWith("skill_",StringComparison.OrdinalIgnoreCase)&&
  !System.Text.RegularExpressions.Regex.IsMatch(cue,@"(?:^|_)(?:(?:[wr]h[sodk]|wa[sodk])\d{5}|[ka]\d{6}_inc)(?:_|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
 internal static string[] CharacterVoices(MotionMakerDocument doc){
  var cues=new HashSet<string>(CharacterShoutCues,StringComparer.Ordinal);var banks=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  for(int seat=0;seat<Math.Min(4,VoiceCast(doc).Length);seat++){
   var bank=VoiceBank(doc,seat);if(bank==null||!banks.Add(bank))continue;
   string acb=Path.ChangeExtension(bank,".acb");if(!File.Exists(acb))continue;foreach(var name in new VoiceCueBank(acb).AvailableCueNames()){
    string prefix=Path.GetFileNameWithoutExtension(bank)+"_";int separator=name.IndexOf('_');string cue=name.StartsWith(prefix,StringComparison.Ordinal)?name.Substring(prefix.Length):separator>=0?name.Substring(separator+1):name;
    if(IsCharacterVoice(cue))cues.Add(cue);
   }
  }
  foreach(var layer in doc.audio.Where(a=>a.characterShout&&!string.IsNullOrEmpty(a.cue)))if(IsCharacterVoice(layer.cue))cues.Add(layer.cue);
  return cues.Where(IsCharacterVoice).OrderBy(c=>c,StringComparer.Ordinal).ToArray();
 }
 internal sealed class Sound {internal int frame,kind,seat;internal string cue,flag;internal VoiceBranch branch;}
 internal static List<Sound> Read(string eventName){
  var result=new List<Sound>();if(string.IsNullOrEmpty(eventName))return result;if(!System.Text.RegularExpressions.Regex.IsMatch(eventName,@"^ev\d+_\d+(?:_\d+)?$"))throw new InvalidDataException("Invalid audio event.");
  string path=Path.Combine(DumpDataManager.CommonPath,"event_cfg","snd",eventName+"_snd.cfg.bin");if(!File.Exists(path))return result;
  int frame=0;uint code=0;
  foreach(var row in CfgTable.Read(File.ReadAllBytes(path),path).Rows){
   if(row.Name=="EVENT_COMMAND_HEADER"){frame=(int)row.Int(0);code=row.UInt(1);continue;}
   if(row.Name!="EVENT_COMMAND_ARGS"||code!=0x3946657C||row.Values.Length<3)continue;
   int kind=(int)row.Int(1);if(kind!=0&&kind!=4)continue;string cue=row.Text(2);if(string.IsNullOrEmpty(cue))continue;
   int seat=0;foreach(var text in row.Values.OfType<string>()){var m=System.Text.RegularExpressions.Regex.Match(text,@"_s(\d\d)_");if(m.Success){seat=int.Parse(m.Groups[1].Value);break;}}
   var sound=new Sound{frame=frame,kind=kind,cue=cue,seat=seat};
   int last=row.Values.Length-1;
   if(kind==4&&row.Values[last-1] is string flag&&flag.EndsWith("_sp_voice",StringComparison.Ordinal)
      &&row.Values[last] is long value&&(value==0||value==1)){
    sound.flag=flag;sound.branch=value==0?VoiceBranch.Split:VoiceBranch.Full;
   }
   if(seat<=3)result.Add(sound);
  }return result;
 }
 internal static void Initialize(MotionMakerDocument doc){
  doc.audio??=new();
  if(doc.audioInitialized){
   foreach(var layer in doc.audio.Where(a=>a!=null&&a.shout&&IsCharacterVoice(a.cue)))layer.characterShout=true;
   RestoreConditions(doc);
   MergeNativeShouts(doc);
   return;
  }
  doc.audioInitialized=true;
  foreach(var sound in Read(doc.sourceEvent)){
   int at=sound.frame-doc.sourceStart;if(at>=doc.lengthFrames||sound.kind==4&&(at<0||doc.sourceEnd>doc.sourceStart&&sound.frame>=doc.sourceEnd))continue;
   bool technique=sound.kind==4&&!IsCharacterVoice(sound.cue);
   if(doc.skipLegacyDonorGrunts&&sound.kind==4&&!technique&&sound.branch==VoiceBranch.Always)continue;
   var layer=new EffectAudioLayer{shout=sound.kind==4,characterShout=sound.kind==4&&IsCharacterVoice(sound.cue),cue=technique?VoiceBase(sound.cue):sound.cue,techniquePart=technique?VoicePart(sound.cue):0,nativeSeat=sound.seat,trimStart=Math.Max(0,-at)/60f,trimEnd=sound.kind==0?Math.Max(0,doc.sourceEnd-sound.frame)/60f:0};
   ApplyCondition(layer,sound);
   Add(doc,layer,Math.Max(0,at),sound.cue);
  }
  MergeNativeShouts(doc);
 }
 static void ApplyCondition(EffectAudioLayer layer,Sound sound){
  if(sound.branch==VoiceBranch.Always)return;
  layer.voiceBranch=sound.branch;layer.voiceFlag=sound.flag;
  if(!layer.characterShout)layer.techniqueSpeakers=TechniqueSpeakers.NativeSeat;
 }
 // Only restore exact, untouched native markers from older saves.
 internal static void RestoreConditions(MotionMakerDocument doc){
  if(doc==null||doc.audioEdited||!doc.audioInitialized||string.IsNullOrEmpty(doc.sourceEvent)||
     doc.audio==null||!doc.audio.Any(a=>a?.shout==true&&a.nativeSeat>=0&&a.voiceBranch==VoiceBranch.Always&&string.IsNullOrEmpty(a.voiceFlag)))return;
  var sounds=Read(doc.sourceEvent);
  foreach(var a in doc.audio){
   if(a?.shout!=true||a.voiceBranch!=VoiceBranch.Always||!string.IsNullOrEmpty(a.voiceFlag)||a.nativeSeat<0||a.events?.keys?.Count!=1)continue;
   var source=sounds.FirstOrDefault(s=>s.kind==4&&s.branch!=VoiceBranch.Always&&s.seat==a.nativeSeat&&
    s.frame==doc.sourceStart+a.events.keys[0].frame&&VoiceBase(s.cue)==VoiceBase(a.cue)&&VoicePart(s.cue)==a.techniquePart);
   if(source!=null)ApplyCondition(a,source);
  }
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
 internal static string BankPath(string bank)=>bank==ExternalEffectSound.Bank?bank:Path.Combine(DumpDataManager.CommonPath,"sound_asset",bank+".awb");
 internal static int VoicePart(string cue)=>CharacterVoiceParts.CuePart(cue);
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
  var people=VoiceCast(doc);
  if(layer.shout&&!layer.characterShout&&layer.techniqueSpeakers==TechniqueSpeakers.NativeSeat)
   return layer.nativeSeat>=0&&layer.nativeSeat<people.Length?new[]{layer.nativeSeat}:Array.Empty<int>();
  if(layer.shout&&!layer.characterShout&&!IsCharacterVoice(layer.cue))
   return Enumerable.Range(0,Math.Min(4,people.Length)).Where(i=>people[i].role switch {
    MotionCharacterRole.Initiator=>i==0&&layer.techniqueSpeakers!=TechniqueSpeakers.Partners,
    MotionCharacterRole.Partner=>layer.techniqueSpeakers!=TechniqueSpeakers.Initiator,
    _=>false
   }).ToArray();
  if(!string.IsNullOrEmpty(layer.speakerId)){int index=Array.FindIndex(people,p=>p.id==layer.speakerId);return index>=0&&index<4?new[]{index}:Array.Empty<int>();}
  if(layer.nativeSeat>=0)return new[]{layer.nativeSeat};
  return Enumerable.Range(0,Math.Min(4,people.Length)).Where(i=>i==0||people[i].role!=MotionCharacterRole.Initiator).ToArray();
 }
 internal static string VoiceBank(MotionMakerDocument doc,int seat){
  var people=VoiceCast(doc);
  var actor=people.ElementAtOrDefault(seat);if(actor==null)return null;try{return VoicePreviewAudio.ResolveBank(DumpDataManager.CommonPath,actor.characterId,null);}catch(FileNotFoundException){return null;}
 }
}
