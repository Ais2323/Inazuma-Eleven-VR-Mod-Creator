using UnityEngine;
using System.Linq;

public sealed partial class MotionSceneController {
 EffectAudioPlayback audioPlayback;
 void BeginAudioPlayback(){if(doc?.effectWorkspace!=true)return;audioPlayback??=new EffectAudioPlayback(gameObject);audioPlayback.Begin(frame/60f);}
 internal int AudioTriggerFrame=>TimelineTrack()?.keys.FirstOrDefault(k=>k.frame==selectedKey)?.frame??TimelineTrack()?.keys.FirstOrDefault()?.frame??frame;
 internal void SetAudioTriggerFrame(int value){
  if(Selected?.kind!=MotionObjectKind.Audio||Loading.IsRunning)return;value=Mathf.Clamp(value,0,doc.lengthFrames-1);
  int keep=doc.audio.Any(a=>a.id==Selected.id&&a.shout&&!a.characterShout)?value:frame;
  Edit(()=>{MarkTimelineEdited();var track=TimelineTrack(true);var key=track.keys.FirstOrDefault(k=>k.frame==selectedKey)??track.keys.FirstOrDefault();if(key==null){track.Put(value,new MotionKey());selectedKey=value;}else MoveSelectedKeys(key,value);frame=keep;});
 }
 System.Collections.IEnumerator PrepareAudio(MotionMakerDocument value,System.Func<bool> cancelled){
  EffectAudioCatalog.BindCast(value,EffectEditorSession.VoiceRoster);
  audioPlayback??=new EffectAudioPlayback(gameObject);yield return audioPlayback.Prepare(new[]{new EffectAudioPlayback.Span(value,0,value.Duration)},cancelled);
 }
 void LateUpdate(){
  if(Effects==null){UpdateRoleList(roleDropdown,Selected);UpdateRoleList(addRoleDropdown,null);}
  if(doc==null||!doc.effectWorkspace)return;
  if(doc.voiceCast==null)EffectAudioCatalog.BindCast(doc,EffectEditorSession.VoiceRoster);
  audioPlayback??=new EffectAudioPlayback(gameObject);
  audioPlayback.Tick(new[]{new EffectAudioPlayback.Span(doc,0,doc.Duration+1f/60)},frame/60f,playing&&isActiveAndEnabled&&Application.isFocused&&!Loading.IsRunning&&Effects?.ModalOpen!=true);
 }
 void StopAudio()=>audioPlayback?.Stop();
}
