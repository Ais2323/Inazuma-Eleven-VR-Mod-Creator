using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using SFB;

public sealed partial class HissatsuSceneController {
 public Button importMotionButton,editMotionButton;
 readonly Dictionary<string,MotionRuntime> authoredPreviews=new();string pendingAuthoredSelection;
 IEnumerator EnsureAuthoredPreview(HissatsuMotionClip clip,int request){
  if(authoredPreviews.ContainsKey(clip.instanceId))yield break;
  var pending=new MotionRuntime((clip.hasEffects?clip.effects.motion:clip.authoredMotion).Copy(),modelParent,previewCamera,true);bool stored=false;
  try{yield return pending.Load(()=>request!=ticket||!isActiveAndEnabled);if(request!=ticket||!isActiveAndEnabled)yield break;pending.Root.SetActive(false);authoredPreviews.Add(clip.instanceId,pending);stored=true;}
  finally{if(!stored)pending.Dispose();}
 }
 public void ImportMotionFile(){if(settings==null||Sequence==null||Loading.IsRunning)return;var files=StandaloneFileBrowser.OpenFilePanel(LocalizationManager.GetText("MotionImport","MotionScene"),"","motionmaker",false);if(files==null||files.Length==0||string.IsNullOrWhiteSpace(files[0]))return;ImportMotionPath(files[0]);}
 internal void ImportMotionPath(string path){if(settings==null||Sequence==null||Loading.IsRunning||string.IsNullOrWhiteSpace(path))return;try{var motion=MotionMakerDocument.Read(path);Loading.Run(()=>AppendAuthoredMotion(motion));}catch(Exception e){AppLog.Exception(e,this);}}
 internal IEnumerator AppendAuthoredMotion(MotionMakerDocument value){
  if(Sequence==null)yield break;value.Validate();var sequence=Sequence;int request=ticket;
  var clip=new HissatsuMotionClip{instanceId=Guid.NewGuid().ToString("N"),motion=value.name,startFrame=0,endFrame=value.lengthFrames,customMotion=true,authoredMotion=value.Copy()};
  playing=false;selectionLoading=true;
  try{yield return EnsureAuthoredPreview(clip,request);if(request!=ticket||Sequence!=sequence)yield break;sequence.clips.Add(clip);BuildClipRows();SelectClip(sequence.clips.Count-1);progress.interactable=playButton.interactable=true;}
  finally{selectionLoading=false;}
 }
 public void OpenNewMotion()=>OpenMotionEditor(null);
 public void EditSelectedMotion(){if(Sequence==null||selectedClip<0||selectedClip>=Sequence.clips.Count)return;OpenMotionEditor(Sequence.clips[selectedClip]);}
 static void ApplyTitleTiming(HissatsuClipSequence sequence,HissatsuMotionClip source,MotionMakerDocument value){
  var original=source.hasEffects?source.effects.motion:source.authoredMotion;
  int offset=sequence.clips.TakeWhile(c=>c!=source).Sum(c=>Mathf.RoundToInt(c.Duration*60));
  foreach(var edit in MotionTimeEdit.Changes(original,value))edit.Title(sequence,offset);
 }
 void OpenMotionEditor(HissatsuMotionClip source){
  if(settings==null||Loading.IsRunning)return;playing=false;var owner=settings;var sequence=Sequence;if(sequence==null)return;
  MotionEditorSession.Pending=source?.hasEffects==true?EffectSceneController.BaseMotion(source.effects.motion):source?.IsAuthored==true?source.authoredMotion.Copy():(source==null?MotionMakerDocument.New():null);
  MotionEditorSession.Source=source!=null&&!source.IsAuthored&&!source.hasEffects?source.Copy():null;
  if(MotionEditorSession.Source!=null){MotionEditorSession.Source.sourceEvent=source.EventFor(active.Event.Name);if(string.IsNullOrEmpty(source.sourceEvent)){MotionEditorSession.Source.assignedModel=selected.AssignedModel;MotionEditorSession.Source.assignedPath=selected.AssignedPath;MotionEditorSession.Source.neutralIncomingBall=selected.Category==3||(selected.Category==2&&settings.alternateAnimation);}MotionEditorSession.Source.sourceSkillId=source.sourceSkillId==0?selected.Id:source.sourceSkillId;MotionEditorSession.Source.sourceResource=string.IsNullOrEmpty(source.sourceResource)?selected.Resource:source.sourceResource;}
  MotionEditorSession.ReturnScene=gameObject.scene.name;
  MotionEditorSession.Apply=value=>{
   if(settings!=owner||!settings.sequences.Contains(sequence)){AppLog.Warning("Motion target changed; the saved motion file can still be imported.");return;}
   var replacement=new HissatsuMotionClip{instanceId=source?.instanceId??Guid.NewGuid().ToString("N"),motion=value.name,startFrame=0,endFrame=value.lengthFrames,customMotion=true,authoredMotion=value.Copy()};
   if(source?.hasEffects==true){replacement.hasEffects=true;replacement.effects=new EffectMakerDocument{motion=EffectMakerDocument.WithMotion(value,source.effects.motion)};}
   int index=source==null?-1:sequence.clips.FindIndex(c=>c.instanceId==source.instanceId);
   if(source!=null&&index<0){AppLog.Warning("Motion target no longer exists; use the saved file to import it.");return;}
   if(index>=0)ApplyTitleTiming(sequence,source,value);
   if(index>=0)sequence.clips[index]=replacement;else sequence.clips.Add(replacement);
   if(authoredPreviews.TryGetValue(replacement.instanceId,out var previous)){previous.Dispose();authoredPreviews.Remove(replacement.instanceId);}
   pendingAuthoredSelection=replacement.instanceId;
  };
  ScenePageCache.Open("MotionScene");
 }
 IEnumerator CompleteMotionReturn(){
  while(Loading.IsRunning)yield return null;
  if(pendingAuthoredSelection==null||Sequence==null)yield break;
  string id=pendingAuthoredSelection;pendingAuthoredSelection=null;int request=ticket;
  Loading.Run(()=>Prepare());
  IEnumerator Prepare(){selectionLoading=true;try{yield return EnsureImportedPreviews(Sequence,request);BuildClipRows();int index=Sequence.clips.FindIndex(c=>c.instanceId==id);if(index>=0)SelectClip(index);}finally{selectionLoading=false;}}
 }
}
