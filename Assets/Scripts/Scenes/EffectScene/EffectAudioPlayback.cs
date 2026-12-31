using System;
using System.Collections.Generic;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using G4Composition;
using UnityEngine;

internal static class EffectAudioSamples {
 internal static VoicePreviewAudio.Result Decode(string bank,string cue,CancellationToken token,EffectAudioLayer layer=null){
  if(layer?.External==true)return ExternalEffectSound.Decode(layer,token);
  if(string.IsNullOrEmpty(bank)||string.IsNullOrEmpty(cue)||!File.Exists(bank))return null;
  var cues=new VoiceCueBank(Path.ChangeExtension(bank,".acb"));
  var clips=cues.ExactCue(cue);if(clips.Count==0)clips=cues.Cues(new[]{cue});
  if(clips.Count==0&&EffectAudioCatalog.VoicePart(cue)==0)clips=cues.Group(cue);
  if(clips.Count==0)return null;
  return VoicePreviewAudio.DecodeWave(bank,clips[0].WaveId,token);
 }
 internal static VoicePreviewAudio.Result Decode(EffectAudioLayer layer,MotionMakerDocument doc,CancellationToken token){
  var speakers=layer.shout?EffectAudioCatalog.Speakers(layer,doc):new[]{-1};if(speakers.Length==0)return null;
  string bank=layer.shout?EffectAudioCatalog.VoiceBank(doc,speakers[0]):EffectAudioCatalog.BankPath(layer.bank);
  return Decode(bank,layer.shout?EffectAudioCatalog.VoiceCue(layer,doc):layer.cue,token,layer);
 }
 internal static (int start,int end) Range(EffectAudioLayer layer,VoicePreviewAudio.Result audio){
  int frames=audio.Samples.Length/audio.Channels;
  int start=Math.Min(frames,(int)(layer.trimStart*audio.SampleRate));
  int end=layer.trimEnd<=0?frames:Math.Min(frames,(int)(layer.trimEnd*audio.SampleRate));return(start,Math.Max(start,end));
 }
}

// Explicit playback only: export/static pose evaluation must never emit sound.
internal sealed class EffectAudioPlayback:IDisposable {
 internal readonly struct Span {
  internal readonly MotionMakerDocument doc;internal readonly float start,duration;internal readonly string technique;internal readonly bool includeTechniqueShouts;
  internal Span(MotionMakerDocument doc,float start,float duration,string technique=null,bool includeTechniqueShouts=true){this.doc=doc;this.start=start;this.duration=duration;this.technique=technique;this.includeTechniqueShouts=includeTechniqueShouts;}
 }
 readonly GameObject owner;readonly List<(AudioSource source,AudioClip clip)> active=new();
 readonly Dictionary<string,VoicePreviewAudio.Result> cache=new();readonly HashSet<string> missing=new();
 CancellationTokenSource cancellation=new();bool wasPlaying,disposed;float previous;int generation;AudioListener listener;
 internal EffectAudioPlayback(GameObject owner){this.owner=owner;}
 internal void Begin(float seconds){Stop();previous=seconds-.0001f;wasPlaying=true;}
 internal static IEnumerable<MotionKey> Due(MotionTrack events,float from,float to){int first=(int)Math.Floor(from+.00001),last=(int)Math.Floor(to+.00001);return events.keys.Where(k=>k.frame>first&&k.frame<=last);}
 internal IEnumerator Prepare(IEnumerable<Span> spans,Func<bool> cancelled){
  foreach(var span in spans)foreach(var layer in span.doc.audio.Where(a=>a.enabled)){
   if(!span.includeTechniqueShouts&&layer.shout&&!layer.characterShout&&!EffectAudioCatalog.IsCharacterVoice(layer.cue))continue;
   if(!TechniqueVoiceConditions.Allows(layer,span.doc))continue;
   var speakers=layer.shout?EffectAudioCatalog.Speakers(layer,span.doc):new[]{-1};
   foreach(int seat in speakers){
    if(cancelled())yield break;string bank=null,cue=layer.shout?EffectAudioCatalog.VoiceCue(layer,span.doc,span.technique):layer.cue;
    try{bank=layer.shout?EffectAudioCatalog.VoiceBank(span.doc,seat):EffectAudioCatalog.BankPath(layer.bank);}catch(Exception e){AppLog.Warning("[Hissatsu audio] "+e.Message);}
    if(bank==null)continue;string key=bank+"|"+cue;if(cache.ContainsKey(key)||missing.Contains(key))continue;
    var token=cancellation.Token;var task=Task.Run(()=>EffectAudioSamples.Decode(bank,cue,token,layer),token);
    while(!task.IsCompleted){if(cancelled())yield break;yield return null;}
    if(task.IsCanceled)yield break;if(task.IsFaulted){AppLog.Warning("[Hissatsu audio] "+task.Exception.GetBaseException().Message);continue;}
    if(task.Result==null){missing.Add(key);continue;}if(cache.Count>=16)cache.Clear();cache[key]=task.Result;
   }
  }
 }
 internal void Tick(IEnumerable<Span> spans,float seconds,bool playing){
  Cleanup();if(!playing){if(wasPlaying)Stop();return;}
  bool start=!wasPlaying||seconds<previous;float from=start?seconds-.0001f:previous;wasPlaying=true;previous=seconds;
  var timeline=spans.ToArray();float end=timeline.Select(s=>s.start+s.duration).DefaultIfEmpty(seconds).Max();
  var heard=new HashSet<(int frame,int seat,string cue)>();
  foreach(var span in timeline){if(span.doc==null)continue;foreach(var layer in span.doc.audio??new List<EffectAudioLayer>()){
   if(!layer.enabled||!span.includeTechniqueShouts&&layer.shout&&!layer.characterShout&&!EffectAudioCatalog.IsCharacterVoice(layer.cue))continue;
   foreach(var key in Due(layer.events,(from-span.start)*60,(seconds-span.start)*60)){float at=span.start+key.frame/60f;if(key.frame>span.doc.lengthFrames||key.frame/60f>=span.duration)continue;
    if(!TechniqueVoiceConditions.Allows(layer,span.doc))continue;
    if(layer.shout&&!layer.characterShout){
     foreach(int seat in EffectAudioCatalog.Speakers(layer,span.doc))
      if(heard.Add((Mathf.RoundToInt(at*60),seat,EffectAudioCatalog.VoiceCue(layer,span.doc,span.technique))))
       Play(layer,span.doc,Math.Max(0,seconds-at),Math.Max(0,end-seconds),seat,span.technique);
     continue;
    }
    PlayCast(layer,span.doc,Math.Max(0,seconds-at),Math.Max(0,(layer.shout?end:span.start+span.duration)-seconds),span.technique);
   }
  }}
 }
 internal void Audition(EffectAudioLayer layer,MotionMakerDocument doc){Stop();PlayCast(layer,doc,0,float.MaxValue);}
 void PlayCast(EffectAudioLayer layer,MotionMakerDocument doc,float offset,float duration,string technique=null){
  if(layer.shout){foreach(int seat in EffectAudioCatalog.Speakers(layer,doc))Play(layer,doc,offset,duration,seat,technique);}
  else Play(layer,doc,offset,duration,layer.nativeSeat,technique);
 }
 async void Play(EffectAudioLayer layer,MotionMakerDocument doc,float offset,float duration,int seat,string technique){
  int version=generation;var token=cancellation.Token;float requested=Time.realtimeSinceStartup;
  try{
   // Resolve Unity/editor data before entering the worker thread.
   string bank=layer.shout?EffectAudioCatalog.VoiceBank(doc,seat):EffectAudioCatalog.BankPath(layer.bank);
   string cue=layer.shout?EffectAudioCatalog.VoiceCue(layer,doc,technique):layer.cue;
   if(string.IsNullOrEmpty(bank))return;
   string key=bank+"|"+cue;if(missing.Contains(key))return;
   if(!cache.TryGetValue(key,out var data)){
    data=await Task.Run(()=>EffectAudioSamples.Decode(bank,cue,token,layer),token);
    if(disposed||version!=generation||owner==null)return;
    if(data==null){missing.Add(key);AppLog.Info("[Hissatsu audio] No matching cue; skipped: "+cue);return;}
    if(cache.Count>=16)cache.Clear();cache[key]=data;
   }
   if(disposed||version!=generation||owner==null)return;
   float elapsed=duration==float.MaxValue?0:Time.realtimeSinceStartup-requested;
   var range=EffectAudioSamples.Range(layer,data);int start=range.start+(int)((offset+elapsed)*data.SampleRate);
   if(start>=range.end)return;float remaining=duration-elapsed;if(remaining<=0)return;int count=(int)Math.Min(range.end-start,(double)remaining*data.SampleRate);if(count<1)return;var samples=new float[count*data.Channels];for(int i=0;i<samples.Length;i++)samples[i]=data.Samples[start*data.Channels+i]*layer.volume;
   if(listener==null&&!UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Any(l=>l.isActiveAndEnabled))listener=owner.AddComponent<AudioListener>();
   var clip=AudioClip.Create(cue,count,data.Channels,data.SampleRate,false);clip.SetData(samples,0);
   var source=owner.AddComponent<AudioSource>();source.playOnAwake=false;source.spatialBlend=0;source.volume=1;source.clip=clip;active.Add((source,clip));source.Play();
  }catch(OperationCanceledException){}catch(Exception e){if(!disposed&&version==generation)AppLog.Warning("[Hissatsu audio] "+e.Message);}
 }
 void Cleanup(){for(int i=active.Count-1;i>=0;i--){var item=active[i];if(item.source!=null&&item.source.isPlaying)continue;if(item.source!=null)CharacterManager.DestroyRuntimeObject(item.source);if(item.clip!=null)CharacterManager.DestroyRuntimeObject(item.clip);active.RemoveAt(i);}}
 internal void Stop(){generation++;cancellation.Cancel();cancellation.Dispose();cancellation=new();wasPlaying=false;foreach(var item in active){if(item.source!=null){item.source.Stop();CharacterManager.DestroyRuntimeObject(item.source);}if(item.clip!=null)CharacterManager.DestroyRuntimeObject(item.clip);}active.Clear();}
 public void Dispose(){if(disposed)return;Stop();disposed=true;cancellation.Dispose();cache.Clear();if(listener!=null)CharacterManager.DestroyRuntimeObject(listener);}
}
