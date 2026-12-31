using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using G4Composition;

// Author the private event's entire SND list at framework build time. This is
// deliberately not a runtime file redirect: menu clones must see the same list.
internal static class HissatsuAudioExport {
 // VRFW rejects the entire event if voice_cues names a call absent from its cuts.
 // GLB cuts do not carry native voice commands. Rebuild their actual calls by frame.
 internal static bool HasTechniqueCalls(HissatsuClipSequence sequence,string native){
  return sequence.clips.Any(clip=>{
   var motion=clip.hasEffects?clip.effects.motion:clip.IsAuthored?clip.authoredMotion:null;
   int length=(int)Math.Round(clip.Duration*60);
   if(motion?.audioInitialized==true)
    return motion.audio.Any(a=>a.enabled&&a.shout&&!a.characterShout&&!EffectAudioCatalog.IsCharacterVoice(a.cue)
      &&a.events.keys.Any(k=>k.frame>=0&&k.frame<length));
   int start=clip.AudioStartFrame;
   return EffectAudioCatalog.Read(clip.AudioEventFor(native)).Any(s=>s.frame>=start&&s.frame<start+length
     &&s.kind==4&&!EffectAudioCatalog.IsCharacterVoice(s.cue));
  });
 }
 // Unedited cuts retain the native timing, including split calls. No audio bake required.
 internal static void RemapNativeVoices(StringBuilder output,string[] cues,string target){
  if(cues.Length==0)return;
  output.Append("voice_cues = { ").Append(string.Join(", ",cues.Select(cue=>
   Q(cue)+" = "+Q(target+cue.Substring(EffectAudioCatalog.VoiceBase(cue).Length))))).Append(" }\n");
 }

 // VRFW appends 'voices' to the cloned SND list. Remove only inherited technique
 // calls from private events. The requested calls already use PlaybackCue.
 static void AddVoiceFilter(List<string> filters,string eventId,string[] cues,string target,List<string> rules){
  var remove=cues.Where(cue=>EffectAudioCatalog.VoiceBase(cue)!=target).ToArray();
  if(remove.Length==0&&rules==null)return;
  var fields=remove.Select(c=>"["+Q(c)+"]=true").ToList();
  if(rules!=null)fields.Add("rules={"+string.Join(",",rules)+"}");
  filters.Add("["+Q(eventId)+"]={"+string.Join(",",fields)+"}");
 }
 internal const string VoiceFilter=@"
local info,warn=VRFW.logger('hissatsumaker_voices')
local function u32(b,p)
  local a,c,d,e=b:byte(p+1,p+4)
  assert(e,'truncated sound file')
  return a+256*c+65536*d+16777216*e
end
local function le(n)
  return string.char(n%256,math.floor(n/256)%256,math.floor(n/65536)%256,math.floor(n/16777216)%256)
end
local function filter(b,drop)
  local rows,pool=u32(b,0),u32(b,4)
  assert(pool+u32(b,8)<=#b and u32(b,16)==0xee85f6ad and rows==1+2*u32(b,24),'unexpected SND header')
  local pos,kept=28,{}
  local extra,offsets,added={}, {},0
  local size=u32(b,8)
  local function readstr(cell)
    local off=u32(b,cell)
    if off>=size then return '' end
    local last=b:find(string.char(0),pool+off+1,true)
    assert(last and last<=pool+size,'invalid SND string')
    return b:sub(pool+off+1,last-1)
  end
  local function flagOffset(flag)
    if offsets[flag] then return offsets[flag] end
    local text=flag..string.char(0)
    local offset=size+added
    extra[#extra+1]=text
    offsets[flag]=offset
    added=added+#text
    return offset
  end
  -- Only the private event has this plan. Match both prepare and play by
  -- cue, seat and time so different branches can share a frame.
  local index,ordered={},{}
  for _,rule in ipairs(drop.rules or {}) do
    local key=rule[1]..':'..rule[2]
    index[key]=index[key] or {}
    table.insert(index[key],rule)
  end
  local function row(hash)
    assert(pos+5<=pool and u32(b,pos)==hash,'unexpected SND row')
    local n=b:byte(pos+5)
    local cells=math.floor((pos+5+math.floor((n+3)/4)+3)/4)*4
    pos=cells+n*4
    assert(pos<=pool,'truncated SND row')
    return cells,n
  end
  for i=1,(rows-1)/2 do
    local first=pos
    local h,n=row(0x724243f8)
    assert(n>=2,'invalid command')
    local code=u32(b,h+4)
    local argStart=pos
    local args,count=row(0x2f2a5b39)
    local skip,replacement=false,nil
    local at=u32(b,h)
    if (code==0xba67e844 or code==0x3946657c) and count>=3 and u32(b,args+4)==4 then
      local cue=readstr(args+8)
      skip=drop[cue]
      if drop.rules then
        local prep=code==0xba67e844
        local short=count==(prep and 8 or 13)
        assert(short or count==(prep and 11 or 16),'unknown voice layout')
        local seat=readstr(args+(prep and 16 or 28)):match('_s(%d%d)_')
        local key=cue..':'..tostring(tonumber(seat))
        local handle=readstr(args)
        skip=true
        for _,rule in ipairs(index[key] or {}) do
          -- VRFW can pick a different preparation delay for common shouts.
          -- Bind the pair by its handle, then restore the requested play frame.
          if (prep and rule[3]==at) or (not prep and rule[7]==handle and rule[4]>=0) then
            local prefix=b:sub(first+1,pos-8)
            if short then
              -- Older templates omit the last three arguments. The extended
              -- header fits in the same aligned space in both row layouts.
              local types=prep and string.char(11,68,20,17) or string.char(16,132,25,85,68,255,255,255)
              prefix=b:sub(first+1,argStart+4)..types..b:sub(args+1,pos)..le(0)
            end
            replacement=prefix..le(flagOffset(rule[5]))..le(rule[6])
            if prep then
              rule[3],rule[7]=-1,handle
            else
              at,rule[4]=rule[4],-1
              replacement=replacement:sub(1,h-first)..le(at)..replacement:sub(h-first+5)
            end
            skip=false
            break
          end
        end
      end
    end
    if not skip then
      kept[#kept+1]=replacement or b:sub(first+1,pos)
      if drop.rules then ordered[#kept]={at,i,kept[#kept]} end
    end
  end
  for _,rule in ipairs(drop.rules or {}) do
    assert(rule[3]==-1 and rule[4]==-1,'unmatched voice command '..rule[1])
  end
  if #kept*2+1==rows and added==0 then return b end
  assert(pool-pos<16,'unexpected SND layout')
  if drop.rules then
    table.sort(ordered,function(a,b) return a[1]<b[1] or (a[1]==b[1] and a[2]<b[2]) end)
    for i,row in ipairs(ordered) do kept[i]=row[3] end
  end
  local data=table.concat(kept)
  local pad=string.rep(string.char(255),(-(28+#data))%16)
  local strings=b:sub(pool+1,pool+size)..table.concat(extra)
  local tail=math.ceil((pool+size)/16)*16
  return le(1+#kept*2)..le(28+#data+#pad)..le(#strings)..b:sub(13,24)..le(#kept)..data..pad..
    strings..string.rep(string.char(0),(-#strings)%16)..b:sub(tail+1)
end
local function install(name,drop)
  local path='data/common/event_cfg/snd/'..name..'_snd.cfg.bin'
  local original=assert(VRFW.files.game_read(path))
  local fixed=filter(original,drop)
  if fixed~=original then assert(VRFW.files.serve(path,fixed)) end
  info('checked technique voices: '..name)
end
for name,drop in pairs(events) do
  local ok,why=pcall(install,name,drop)
  if not ok then warn(name..': '..tostring(why)) end
end
";
 // `sound` resolves a complete source event: it requires both EVT and SND.
 // Keep that source distinct from the finished clone, which replaces its lists.
 internal static string SourceEvent(string eventId){if(!System.Text.RegularExpressions.Regex.IsMatch(eventId??"",@"^ev\d+_\d+$"))throw new InvalidDataException("Invalid private audio event.");return eventId+"_9";}
 sealed class Job {internal EffectAudioLayer layer;internal string bank,cue;internal float time,limit;}
 internal static bool Edited(HissatsuClipSequence sequence)=>sequence.clips.Any(c=>{
  var doc=c.hasEffects?c.effects.motion:c.IsAuthored?c.authoredMotion:null;
  // Retiming requires a new sound track but must not suppress shouts in other cuts.
  return doc?.audioEdited==true||doc?.timeEdits?.Count>0&&doc.audioInitialized;
 });
 internal static bool HasAuthoredTechniqueShouts(HissatsuClipSequence sequence)=>sequence.clips.Any(c=>{
  var doc=c.hasEffects?c.effects.motion:c.IsAuthored?c.authoredMotion:null;
  // Conditional markers are local to a cut. Editing the opening line must
  // not suppress a partner's response in another cut.
  return doc?.audioInitialized==true&&doc.audioEdited&&doc.audio?.Any(a=>a!=null&&a.shout&&a.voiceBranch==VoiceBranch.Always&&!a.characterShout&&!EffectAudioCatalog.IsCharacterVoice(a.cue))==true;
 });
 static string Q(string s)=>"\""+(s??"").Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
 internal static int VoiceLead(string baseEvent){
  string path=Path.Combine(DumpDataManager.CommonPath,"event_cfg","snd",baseEvent+"_snd.cfg.bin");var sounds=new List<(int frame,uint code,string name)>();int frame=0;uint code=0;
  foreach(var row in CfgTable.Read(File.ReadAllBytes(path),path).Rows){if(row.Name=="EVENT_COMMAND_HEADER"){frame=(int)row.Int(0);code=row.UInt(1);}else if(row.Name=="EVENT_COMMAND_ARGS"&&(code==0xBA67E844||code==0x3946657C)&&row.Values.Length>2&&row.Values[1] is long&&row.Int(1)==4)sounds.Add((frame,code,row.Text(0)));}
  var prepare=sounds.Where(s=>s.code==0xBA67E844).OrderBy(s=>s.name?.StartsWith("waza_vc",StringComparison.Ordinal)==true?0:1).FirstOrDefault();
  if(prepare.name==null)throw new InvalidDataException("No native character voice template: "+baseEvent);
  var play=sounds.FirstOrDefault(s=>s.code==0x3946657C&&s.name==prepare.name);if(play.name==null)throw new InvalidDataException("No native voice playback template: "+baseEvent);
  return Math.Max(0,play.frame-prepare.frame);
 }
 internal static void WriteVoices(StringBuilder output,IEnumerable<(int frame,int seat,string cue)> voices,string baseEvent){
  var entries=voices.Distinct().OrderBy(v=>v.frame).ToArray();if(entries.Length==0)return;int lead=VoiceLead(baseEvent);output.Append("voices = [\n");
  foreach(var voice in entries)output.Append("  { cue = ").Append(Q(voice.cue)).Append(", seat = ").Append(Q("s"+voice.seat.ToString("D2"))).Append(", frame = ").Append(Math.Max(0,voice.frame-lead)).Append(" },\n");output.Append("]\n");
 }
 internal static IEnumerator Build(string root,string token,string eventId,string baseEvent,HissatsuClipSequence sequence,StringBuilder declarations,StringBuilder scripts,string techniqueCue,StringBuilder voiceOutput,int participants,List<string> filters,string[] inherited,int ownSeats=0){
  var jobs=new List<Job>();var voices=new List<(int frame,int seat,string cue)>();float start=0;
  var branches=new Dictionary<(int frame,int seat,string cue),(string flag,int value)>();
  bool conditional=EffectAudioCatalog.Read(baseEvent).Any(s=>s.branch!=VoiceBranch.Always);
  bool authoredShouts=HasAuthoredTechniqueShouts(sequence);
  var roster=EffectAudioCatalog.Roster(sequence,participants);
  foreach(var clip in sequence.clips){
   var doc=clip.hasEffects?clip.effects.motion:clip.IsAuthored?clip.authoredMotion:null;
   if(doc?.audioInitialized!=true)doc=EffectAudioCatalog.NativeTrack(doc,participants,clip.AudioEventFor(sequence.eventName??baseEvent),clip.startFrame,clip.startFrame+(int)Math.Round(clip.Duration*60),clip.sourceResource);
   else EffectAudioCatalog.RestoreConditions(doc);
   EffectAudioCatalog.BindCast(doc,roster);
   conditional|=doc.audio.Any(a=>a.voiceBranch!=VoiceBranch.Always);
   int frames=(int)Math.Round(clip.Duration*60);
   foreach(var layer in doc.audio.Where(a=>a.enabled))foreach(var key in layer.events.keys.Where(k=>k.frame>=0&&k.frame<frames)){
    if(authoredShouts&&!doc.audioEdited&&layer.shout&&!layer.characterShout&&!EffectAudioCatalog.IsCharacterVoice(layer.cue))continue;
    if(layer.shout){
     string cue=EffectAudioCatalog.VoiceCue(layer,doc,techniqueCue);
     if(string.IsNullOrEmpty(cue))continue;
     foreach(int speaker in EffectAudioCatalog.Speakers(layer,doc)){
      int seat=speaker;
      // An expanded event reserves its maximum friendly cast before opponents.
      // Untouched native cues already contain their absolute seat number.
      if(ownSeats>0&&(clip.IsAuthored||clip.hasEffects)){
       var actor=EffectAudioCatalog.VoiceCast(doc).ElementAtOrDefault(speaker);
       if(actor!=null&&MotionCast.Enemy(actor.role)){
        int enemy=Array.IndexOf(MotionCast.Characters(doc).Where(o=>MotionCast.Enemy(o.role)).ToArray(),actor);
        if(enemy>=0)seat=ownSeats+enemy;
       }
      }
      var item=((int)Math.Round(start*60)+key.frame,seat,cue);
      var rule=(layer.voiceBranch==VoiceBranch.Always?"NONE":layer.voiceFlag,layer.voiceBranch==VoiceBranch.Full?1:0);
      if(branches.TryGetValue(item,out var existing)&&existing!=rule){
       if(existing.flag!=rule.Item1&&existing.flag!="NONE"&&rule.Item1!="NONE")
        throw new InvalidDataException("Conflicting voice conditions: "+cue+" at frame "+item.Item1);
       rule=("NONE",0);
      }
      branches[item]=rule;voices.Add(item);
     }
    }
    else jobs.Add(new Job{layer=layer,bank=EffectAudioCatalog.BankPath(layer.bank),cue=layer.cue,time=start+key.frame/60f,limit=clip.Duration-key.frame/60f});
   }start+=clip.Duration;
  }
  if(start>600)throw new InvalidDataException("Edited audio sequence exceeds ten minutes.");
  if(voiceOutput!=null)WriteVoices(voiceOutput,voices,baseEvent);
  List<string> rules=null;
  if(conditional){
   rules=new List<string>();
   int lead=voices.Count==0?0:VoiceLead(baseEvent);
   foreach(var pair in branches){
    int prepare=Math.Max(0,pair.Key.frame-lead);
    rules.Add("{"+Q(pair.Key.cue)+","+pair.Key.seat+","+prepare+","+pair.Key.frame+","+Q(pair.Value.flag)+","+pair.Value.value+"}");
   }
  }
  AddVoiceFilter(filters,eventId,inherited,techniqueCue,rules);
  string cueName="cm_"+token+"_audio",relative="assets/audio/"+token+".wav";float duration=start;
  var task=Task.Run(()=>Mix(jobs,duration));while(!task.IsCompleted)yield return null;if(task.IsFaulted)throw task.Exception.GetBaseException();
  string path=Path.Combine(root,relative);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,task.Result);
  declarations.Append("\n[[sfx]]\nadd = ").Append(Q(cueName)).Append("\nbank = \"waza_stream\"\nfile = ").Append(Q(relative)).Append('\n');
  // Publish a standalone source event. Its EVT declares the audio timeline;
  // its SND is already timed and is selected by the clone's `sound` option.
  string nativePath=Path.Combine(DumpDataManager.CommonPath,"event_cfg","snd",baseEvent+"_snd.cfg.bin");
  var table=CfgTable.Read(File.ReadAllBytes(nativePath),nativePath);
  var rows=new List<(int frame,uint code,int stage,object[] args)>();int frame=0,stage=0;uint code=0;
  foreach(var row in table.Rows){if(row.Name=="EVENT_COMMAND_HEADER"){frame=(int)row.Int(0);code=row.UInt(1);stage=(int)row.Int(2);}else if(row.Name=="EVENT_COMMAND_ARGS")rows.Add((frame,code,stage,row.Values));}
  var commands=new List<(int frame,string command,object[] args)>();
  // Keep the native list lifecycle, adjusting its ending to the new duration.
  foreach(var row in rows.Where(r=>r.code!=0xBA67E844&&r.code!=0x3946657C)){
   if(row.args.OfType<string>().Any(s=>s.StartsWith("waza_",StringComparison.OrdinalIgnoreCase)))continue;
   commands.Add((row.frame==0?0:(int)Math.Round(duration*60),"CMD_"+row.code.ToString("X8"),row.args));
  }
  void Sound(int at,int kind,string cue,int seat){
   foreach(uint soundCode in new[]{0xBA67E844u,0x3946657Cu}){
    var original=rows.FirstOrDefault(r=>r.code==soundCode&&r.args.Length>2&&Convert.ToInt32(r.args[1])==kind);
    if(original.args==null)throw new InvalidDataException("Sound template lacks a "+(kind==4?"character voice":"sound effect")+" command: "+baseEvent);
    var args=(object[])original.args.Clone();args[0]=kind==4?"waza_vc_"+(at*4+seat+1):"waza_se_0";args[2]=cue;
    if(kind==4)for(int i=0;i<args.Length;i++)if(args[i] is string text&&text.StartsWith("c00",StringComparison.Ordinal))args[i]="c00<TYPE><NO>_s"+seat.ToString("D2")+"_p<VARIATION>";
    int lead=kind==4?Math.Max(0,rows.First(r=>r.code==0x3946657C&&r.args.Length>2&&Convert.ToInt32(r.args[1])==4).frame-rows.First(r=>r.code==0xBA67E844&&r.args.Length>2&&Convert.ToInt32(r.args[1])==4).frame):0;
    commands.Add((soundCode==0xBA67E844?Math.Max(0,at-lead):at,soundCode==0xBA67E844?"SE_PLAY":"VOICE_PLAY",args));
   }
  }
  // `sound` imports only the SE track. Character voices must be declared on
  // the finished animation through `voices`, not hidden in this SND source.
  Sound(0,0,cueName,0);
  int eventFrames=sequence.clips.Sum(c=>(int)Math.Round(c.Duration*60));
  scripts.Append("\n[[script]]\nevent = ").Append(Q(SourceEvent(eventId)))
   .Append("\nlist = \"evt\"\ntemplate = false\ncommands = [\n  [0, \"CUT_DEFINE\", \"c0100\", 0, ").Append(eventFrames).Append("]\n]\n");
  scripts.Append("\n[[script]]\nevent = ").Append(Q(SourceEvent(eventId))).Append("\nlist = \"snd\"\ntemplate = false\ncommands = [\n");
  string Value(object value)=>value==null?Q(""):value is string text?Q(text):value is float||value is double?Convert.ToDouble(value).ToString("0.0########",CultureInfo.InvariantCulture):Convert.ToInt64(value).ToString(CultureInfo.InvariantCulture);
  foreach(var command in commands.OrderBy(c=>c.frame))scripts.Append("  [").Append(command.frame).Append(", ").Append(Q(command.command)).Append(command.args.Length==0?"":", "+string.Join(", ",command.args.Select(Value))).Append("],\n");scripts.Append("]\n");
 }
 internal static void WriteSilence(string root,string cue,int frames,StringBuilder declarations){
  string relative="assets/audio/"+cue+".wav";
  string path=Path.Combine(root,relative);
  Directory.CreateDirectory(Path.GetDirectoryName(path));
  int bytes=checked(frames*800*4); // 48 kHz, 60 fps, stereo PCM16
  using(var file=File.Create(path)){
   using var writer=new BinaryWriter(file);
   WriteWaveHeader(writer,bytes);
   file.SetLength(44L+bytes);
  }
  declarations.Append("\n[[sfx]]\nadd = ").Append(Q(cue)).Append("\nbank = \"waza_stream\"\nfile = ").Append(Q(relative)).Append('\n');
 }
 static void WriteWaveHeader(BinaryWriter writer,int bytes){
  writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(checked(36+bytes));writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
  writer.Write(16);writer.Write((short)1);writer.Write((short)2);writer.Write(48000);writer.Write(48000*4);
  writer.Write((short)4);writer.Write((short)16);writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(bytes);
 }
 static byte[] Mix(List<Job> jobs,float duration){
  const int rate=48000,channels=2;int frames=Math.Max(1,(int)Math.Ceiling(duration*rate));var mix=new float[checked(frames*channels)];
  var cache=new Dictionary<string,VoicePreviewAudio.Result>();
  foreach(var job in jobs){string key=job.bank+"|"+job.cue;if(!cache.TryGetValue(key,out var audio)){audio=EffectAudioSamples.Decode(job.bank,job.cue,CancellationToken.None,job.layer)??throw new InvalidDataException("Audio cue not found: "+job.cue);if(cache.Count>=8)cache.Clear();cache[key]=audio;}
   var range=EffectAudioSamples.Range(job.layer,audio);int target=(int)Math.Round(job.time*rate);int count=Math.Min(frames-target,Math.Min((int)(job.limit*rate),(int)Math.Ceiling((range.end-range.start)*(double)rate/audio.SampleRate)));
   for(int f=0;f<count;f++){double source=range.start+f*(double)audio.SampleRate/rate;int a=Math.Min((int)source,range.end-1),b=Math.Min(a+1,range.end-1);float fraction=(float)(source-a);for(int c=0;c<channels;c++){int channel=Math.Min(c,audio.Channels-1);float sample=audio.Samples[a*audio.Channels+channel]*(1-fraction)+audio.Samples[b*audio.Channels+channel]*fraction;mix[(target+f)*channels+c]+=sample*job.layer.volume;}}
  }
  using var output=new MemoryStream();using var writer=new BinaryWriter(output);WriteWaveHeader(writer,checked(mix.Length*2));foreach(float sample in mix)writer.Write((short)Math.Round(Math.Max(-1,Math.Min(1,sample))*32767));return output.ToArray();
 }
}
