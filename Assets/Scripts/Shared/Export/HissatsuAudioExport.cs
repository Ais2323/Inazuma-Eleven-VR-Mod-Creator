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
  return doc?.audioInitialized==true&&doc.audioEdited&&doc.audio?.Any(a=>a!=null&&a.shout&&!a.characterShout&&!EffectAudioCatalog.IsCharacterVoice(a.cue))==true;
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
 internal static IEnumerator Build(string root,string token,string eventId,string baseEvent,HissatsuClipSequence sequence,StringBuilder declarations,StringBuilder scripts,string techniqueCue=null,StringBuilder voiceOutput=null,int participants=1){
  var jobs=new List<Job>();var voices=new List<(int frame,int seat,string cue)>();float start=0;
  bool authoredShouts=HasAuthoredTechniqueShouts(sequence);
  foreach(var clip in sequence.clips){
   var doc=clip.hasEffects?clip.effects.motion:clip.IsAuthored?clip.authoredMotion:null;
   if(doc?.audioInitialized!=true)doc=EffectAudioCatalog.NativeTrack(doc,participants,clip.EventFor(baseEvent),clip.startFrame,clip.startFrame+(int)Math.Round(clip.Duration*60),clip.sourceResource);
   foreach(var layer in doc.audio.Where(a=>a.enabled))foreach(var key in layer.events.keys.Where(k=>k.frame>=0&&k.frame<clip.Duration*60)){
    if(authoredShouts&&!doc.audioEdited&&layer.shout&&!layer.characterShout&&!EffectAudioCatalog.IsCharacterVoice(layer.cue))continue;
    if(layer.shout){string cue=EffectAudioCatalog.VoiceCue(layer,doc,techniqueCue);if(!string.IsNullOrEmpty(cue)){foreach(int seat in EffectAudioCatalog.Speakers(layer,doc))voices.Add(((int)Math.Round(start*60)+key.frame,seat,cue));}}
    else jobs.Add(new Job{layer=layer,bank=EffectAudioCatalog.BankPath(layer.bank),cue=layer.cue,time=start+key.frame/60f,limit=clip.Duration-key.frame/60f});
   }start+=clip.Duration;
  }
  if(start>600)throw new InvalidDataException("Edited audio sequence exceeds ten minutes.");
  if(voiceOutput!=null)WriteVoices(voiceOutput,voices,baseEvent);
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
 static byte[] Mix(List<Job> jobs,float duration){
  const int rate=48000,channels=2;int frames=Math.Max(1,(int)Math.Ceiling(duration*rate));var mix=new float[checked(frames*channels)];
  var cache=new Dictionary<string,VoicePreviewAudio.Result>();
  foreach(var job in jobs){string key=job.bank+"|"+job.cue;if(!cache.TryGetValue(key,out var audio)){audio=EffectAudioSamples.Decode(job.bank,job.cue,CancellationToken.None)??throw new InvalidDataException("Audio cue not found: "+job.cue);if(cache.Count>=8)cache.Clear();cache[key]=audio;}
   var range=EffectAudioSamples.Range(job.layer,audio);int target=(int)Math.Round(job.time*rate);int count=Math.Min(frames-target,Math.Min((int)(job.limit*rate),(int)Math.Ceiling((range.end-range.start)*(double)rate/audio.SampleRate)));
   for(int f=0;f<count;f++){double source=range.start+f*(double)audio.SampleRate/rate;int a=Math.Min((int)source,range.end-1),b=Math.Min(a+1,range.end-1);float fraction=(float)(source-a);for(int c=0;c<channels;c++){int channel=Math.Min(c,audio.Channels-1);float sample=audio.Samples[a*audio.Channels+channel]*(1-fraction)+audio.Samples[b*audio.Channels+channel]*fraction;mix[(target+f)*channels+c]+=sample*job.layer.volume;}}
  }
  using var output=new MemoryStream();using var writer=new BinaryWriter(output);int bytes=checked(mix.Length*2);writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+bytes);writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)channels);writer.Write(rate);writer.Write(rate*channels*2);writer.Write((short)(channels*2));writer.Write((short)16);writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(bytes);foreach(float sample in mix)writer.Write((short)Math.Round(Math.Max(-1,Math.Min(1,sample))*32767));return output.ToArray();
 }
}
