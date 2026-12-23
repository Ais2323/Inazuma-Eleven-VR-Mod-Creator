using System;using System.Collections;using System.Collections.Generic;using System.Linq;using UnityEngine;

internal sealed partial class EffectRuntime {
 sealed class ImportedAnimation {internal EffectLayer Layer;internal MotionObject Object;internal MotionTrack Placement=new(),Reference=new();internal readonly List<MotionBone> Bones=new();internal readonly List<MotionTrack> BoneTracks=new();internal int[] Indices=Array.Empty<int>();internal bool BakePose;internal readonly List<EffectMaterialColor> Colors=new();}
 static MotionKey MatrixKey(Matrix4x4 matrix,bool visible){var rotation=matrix.rotation;if(Quaternion.Dot(rotation,rotation)<.000001f)rotation=Quaternion.identity;return new MotionKey{position=matrix.GetColumn(3),rotation=rotation,scale=matrix.lossyScale,visible=visible};}
 Dictionary<string,HissatsuActor> Attachments(Group group,MotionMakerDocument doc,Dictionary<string,HissatsuActor> actors){
  var result=new Dictionary<string,HissatsuActor>(StringComparer.OrdinalIgnoreCase);var people=doc.objects.Where(o=>o.kind==MotionObjectKind.Character&&actors.ContainsKey(o.id)).ToArray();
  foreach(var name in group.Preview.MotionActors.Keys.Where(EffectCatalog.IsMotionActor)){var match=doc.objects.FirstOrDefault(o=>o.sourceActor==name&&actors.ContainsKey(o.id));if(match==null&&name.StartsWith("c00",StringComparison.OrdinalIgnoreCase)){var seat=System.Text.RegularExpressions.Regex.Match(name,@"_s0([0-3])_");int at=seat.Success?int.Parse(seat.Groups[1].Value):0;if(at<people.Length)match=people[at];}if(match==null&&name.StartsWith("b000001",StringComparison.OrdinalIgnoreCase))match=doc.objects.FirstOrDefault(o=>o.kind==MotionObjectKind.Ball&&actors.ContainsKey(o.id));if(match!=null)result[name]=actors[match.id];}return result;
 }
 static void ReferencePose(MotionMakerDocument doc,Dictionary<string,HissatsuActor> actors,int frame){foreach(var obj in doc.objects){if(!actors.TryGetValue(obj.id,out var actor))continue;var key=obj.Pose("",frame);actor.Root.transform.SetLocalPositionAndRotation(key.position,key.rotation);actor.Root.transform.localScale=key.scale;actor.Root.SetActive(key.visible);if(obj.kind==MotionObjectKind.Character)actor.ApplyMotionPose(obj,frame);else actor.Evaluate(null,0);}}
 IEnumerator BakeNativeAnimation(MotionMakerDocument doc,Dictionary<string,HissatsuActor> actors,Func<bool> cancelled){
  var pending=doc.effects.Where(e=>!e.assembly&&!e.ballAura&&!e.IsCustom&&(!e.animationBaked||!e.colorsBaked&&!string.IsNullOrEmpty(e.part))).GroupBy(e=>e.group).ToArray();if(pending.Length==0)yield break;
  Vector3 cameraPosition=camera.transform.position;Quaternion cameraRotation=camera.transform.rotation;float fov=camera.fieldOfView;
  try{foreach(var bundle in pending){if(cancelled())yield break;var group=groups[bundle.Key];var first=bundle.First();var imports=new List<ImportedAnimation>();
   if(first.materialOnly){foreach(var member in bundle)yield return InitializeMaterial(doc,member,group,cancelled);continue;}
   foreach(var layer in bundle){var actor=group.Preview.MotionActors[layer.actor];var item=new ImportedAnimation{Layer=layer,Object=doc.objects.First(o=>o.id==layer.id),BakePose=!layer.animationBaked};
    if(item.BakePose&&!string.IsNullOrEmpty(layer.part)){var visual=actor.EffectVisuals.First(v=>v.Id==layer.part);item.Indices=visual.BoneIndices??Array.Empty<int>();var rest=actor.RestLocalPose();foreach(int index in item.Indices){int nativeParent=actor.Rig.Parents[index];int parent=Array.IndexOf(item.Indices,nativeParent);if(nativeParent==index)parent=-1;item.Bones.Add(new MotionBone{name=actor.Rig.Names[index],parent=parent,rest=rest[index]});item.BoneTracks.Add(new MotionTrack{bone=actor.Rig.Names[index]});}}
    if(!layer.colorsBaked)foreach(var slot in ColorSlots(layer))item.Colors.Add(new EffectMaterialColor{material=slot.index,name=slot.name});
    imports.Add(item);
   }
   var external=first.localAnimation?null:Attachments(group,doc,actors);var cameraObject=doc.objects.First(o=>o.kind==MotionObjectKind.Camera);
   int bakeStart=first.localAnimation?first.startFrame:0,bakeEnd=first.localAnimation?checked(first.startFrame+first.sourceEnd-first.sourceStart-1):doc.lengthFrames;
   for(int frame=bakeStart;frame<=bakeEnd;frame++){
    if(cancelled())yield break;ReferencePose(doc,actors,frame);var cameraKey=cameraObject.Pose("",frame);camera.transform.SetPositionAndRotation(cameraKey.position,cameraKey.rotation);camera.fieldOfView=cameraKey.fov;
    foreach(var actor in group.Preview.MotionActors.Values)actor.ResetEffectVisuals();float source=first.sourceStart+Mathf.Clamp(MotionTimeEdit.OriginalFrame(first.timeEdits,frame-first.startFrame),0,first.sourceEnd-first.sourceStart-1);
    var nativeRoots=new Dictionary<string,Matrix4x4>();group.Preview.Evaluate(source/60f,external,false,(name,actor)=>{nativeRoots[name]=actor.Root.transform.localToWorldMatrix;var root=doc.effects.FirstOrDefault(e=>e.group==first.group&&e.actor==name&&string.IsNullOrEmpty(e.part));if(root!=null)Place(root,actor,frame,doc,false);});
    var localPoses=new Dictionary<string,MotionKey[]>();
    foreach(var item in imports){var layer=item.Layer;var actor=group.Preview.MotionActors[layer.actor];var offset=item.Object.Pose("",frame);bool visible=actor.Root.activeSelf&&offset.visible&&frame>=layer.startFrame&&frame<=layer.endFrame;Matrix4x4 matrix=actor.Root.transform.localToWorldMatrix;Matrix4x4 reference=nativeRoots[layer.actor];
     if(!string.IsNullOrEmpty(layer.part)){var visual=actor.EffectVisuals.First(v=>v.Id==layer.part);var pivot=visual.Particle==null?actor.EffectPivot(visual):Vector3.zero;reference=visual.Renderer.transform.localToWorldMatrix;matrix=reference*Matrix4x4.Translate(pivot)*Matrix4x4.TRS(offset.position,offset.rotation,offset.scale)*Matrix4x4.Translate(-pivot);visible=visible&&visual.Renderer.enabled&&visual.Renderer.gameObject.activeSelf;
      if(item.Indices.Length>0){if(!localPoses.TryGetValue(layer.actor,out var local))localPoses[layer.actor]=local=actor.CaptureLocalPose();for(int i=0;i<item.Indices.Length;i++)item.BoneTracks[i].Put(frame,local[item.Indices[i]]);}
     }
     foreach(var color in item.Colors)color.Put(frame,NativeColor(layer,color.material));
     if(layer.localAnimation){var anchor=actor.Root.transform.localToWorldMatrix*actor.Bone(layer.animationAnchor??"");Vector3 position=matrix.GetColumn(3);position-=(Vector3)anchor.GetColumn(3)+layer.animationOrigin;matrix.SetColumn(3,new Vector4(position.x,position.y,position.z,1));}
     item.Placement.Put(frame,MatrixKey(matrix,visible));item.Reference.Put(frame,MatrixKey(reference,visible));
    }
    Loading.UpdateText(LocalizationManager.GetText("EffectImportAnimation","EffectScene")+" "+first.sourceEvent+" / "+(frame-bakeStart)+" / "+(bakeEnd-bakeStart));Loading.UpdateProgress((frame-bakeStart)*100/Math.Max(1,bakeEnd-bakeStart));if(frame%4==0)yield return null;
   }
   foreach(var item in imports){if(item.BakePose){MotionRuntime.Reduce(item.Placement);MotionRuntime.Reduce(item.Reference);foreach(var track in item.BoneTracks)MotionRuntime.Reduce(track);item.Object.tracks=new List<MotionTrack>{item.Placement};item.Object.tracks.AddRange(item.BoneTracks);item.Object.bones=item.Bones;item.Object.lockBoneLength=false;item.Layer.initialPlacement=JsonUtility.FromJson<MotionTrack>(JsonUtility.ToJson(item.Placement));item.Layer.nativePlacement=item.Reference;item.Layer.animationBaked=true;}if(!item.Layer.colorsBaked){foreach(var color in item.Colors)MotionRuntime.Reduce(color.track);item.Layer.colors=item.Colors;item.Layer.colorsBaked=true;}}
  }}finally{camera.transform.SetPositionAndRotation(cameraPosition,cameraRotation);camera.fieldOfView=fov;}
 }
}
