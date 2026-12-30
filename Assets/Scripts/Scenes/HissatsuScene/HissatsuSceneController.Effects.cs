using System;using UnityEngine.UI;
public sealed partial class HissatsuSceneController {
 public Button editEffectsButton;
 public void EditSelectedEffects(){
  if(Sequence==null||selectedClip<0||selectedClip>=Sequence.clips.Count||Loading.IsRunning)return;playing=false;var owner=settings;var sequence=Sequence;var clip=sequence.clips[selectedClip];
  EffectEditorSession.Pending=clip.hasEffects?clip.effects.Copy():null;EffectEditorSession.Source=null;
  if(!clip.hasEffects){var source=clip.Copy();if(!source.IsAuthored){source.sourceEvent=source.EventFor(active.Event.Name);if(string.IsNullOrEmpty(clip.sourceEvent)){source.assignedModel=selected.AssignedModel;source.assignedPath=selected.AssignedPath;source.neutralIncomingBall=selected.Category==3||(selected.Category==2&&settings.alternateAnimation);}source.sourceSkillId=source.sourceSkillId==0?selected.Id:source.sourceSkillId;source.sourceResource=string.IsNullOrEmpty(source.sourceResource)?selected.Resource:source.sourceResource;}EffectEditorSession.Source=source;}
  EffectEditorSession.ReturnScene=gameObject.scene.name;EffectEditorSession.TechniqueCue=HissatsuFantasyExporter.PlaybackCue(settings);
  EffectEditorSession.VoiceRoster=EffectAudioCatalog.Roster(sequence,Gameplay?.participants??1);
  EffectEditorSession.Apply=value=>{
   if(settings!=owner||!settings.sequences.Contains(sequence)||!sequence.clips.Contains(clip)){AppLog.Warning("Effect target changed; import the saved effect file instead.");return;}
   value.Validate();
   var updated=value.Copy();
   ApplyTitleTiming(sequence,clip,updated.motion);
   clip.effects=updated;clip.hasEffects=true;
   if(authoredPreviews.TryGetValue(clip.instanceId,out var previous)){previous.Dispose();authoredPreviews.Remove(clip.instanceId);}pendingAuthoredSelection=clip.instanceId;
  };ScenePageCache.Open("EffectScene");
 }
}
