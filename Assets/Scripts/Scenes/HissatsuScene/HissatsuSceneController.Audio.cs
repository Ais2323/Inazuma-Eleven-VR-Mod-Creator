using System.Collections.Generic;
using UnityEngine;

public sealed partial class HissatsuSceneController {
 EffectAudioPlayback audioPlayback;string audioEvent;
 MotionObject[] voiceRoster;
 HissatsuClipSequence rosterSequence;
 readonly Dictionary<(MotionMakerDocument,int,string,int,int,string),MotionMakerDocument> nativeAudio=new();
 MotionMakerDocument NativeAudio(string ev,int start,int end,string resource,MotionMakerDocument motion=null){
  int count=Gameplay?.participants??1;
  var key=(motion,count,ev,start,end,resource);
  if(nativeAudio.TryGetValue(key,out var cached))return cached;
  if(nativeAudio.Count>=128)nativeAudio.Clear();
  return nativeAudio[key]=EffectAudioCatalog.NativeTrack(motion,count,ev,start,end,resource);
 }
 IEnumerable<EffectAudioPlayback.Span> AudioSpans(){
  var sequence=Sequence;
  if(sequence==null){if(active!=null)yield return new EffectAudioPlayback.Span(NativeAudio(active.Event.Name,0,Mathf.RoundToInt(active.Duration*60),selected?.Resource),0,active.Duration);yield break;}
  bool authoredShouts=HissatsuAudioExport.HasAuthoredTechniqueShouts(sequence);
  int participants=Gameplay?.participants??1;
  if(rosterSequence!=sequence||voiceRoster==null||voiceRoster.Length!=participants){
   rosterSequence=sequence;voiceRoster=EffectAudioCatalog.Roster(sequence,participants);
  }
  float start=0;foreach(var clip in sequence.clips){
   var doc=clip.hasEffects?clip.effects.motion:clip.IsAuthored?clip.authoredMotion:null;
   if(doc==null||!doc.audioInitialized)doc=NativeAudio(clip.AudioEventFor(active.Event.Name),clip.startFrame,clip.startFrame+Mathf.RoundToInt(clip.Duration*60),selected?.Resource,doc);
   if(doc.voiceCast==null||doc.boundVoiceRoster!=voiceRoster)EffectAudioCatalog.BindCast(doc,voiceRoster,clip.AudioMotion==null);
   yield return new EffectAudioPlayback.Span(doc,start,clip.Duration,HissatsuFantasyExporter.PlaybackCue(settings)??selected?.Resource,!authoredShouts||doc.audioEdited);start+=clip.Duration;
  }
 }
 void LateUpdate(){
  if(active==null)return;audioPlayback??=new EffectAudioPlayback(gameObject);
  string identity=active.Event.Name+"|"+(settings?.newKey??"");if(identity!=audioEvent){audioPlayback.Stop();audioEvent=identity;}
  audioPlayback.Tick(AudioSpans(),position,playing&&focused&&!dragging&&!selectionLoading&&!Loading.IsRunning&&isActiveAndEnabled);
 }
 void StopAudio(){voiceRoster=null;rosterSequence=null;audioPlayback?.Stop();}
 void BeginAudioPlayback(){if(active==null)return;audioPlayback??=new EffectAudioPlayback(gameObject);audioEvent=active.Event.Name+"|"+(settings?.newKey??"");audioPlayback.Begin(position);}
 System.Collections.IEnumerator PrepareAudio(System.Func<bool> cancelled){audioPlayback??=new EffectAudioPlayback(gameObject);yield return audioPlayback.Prepare(AudioSpans(),cancelled);}
}
