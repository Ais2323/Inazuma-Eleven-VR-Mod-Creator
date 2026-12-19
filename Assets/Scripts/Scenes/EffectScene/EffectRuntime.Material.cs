using System;using System.Collections;using System.Linq;using UnityEngine;

internal sealed partial class EffectRuntime {
 // Capture a visible, non-degenerate source pose as the asset's rest state.
 // It is not an editable animation curve and does not follow source time.
 IEnumerator InitializeMaterial(MotionMakerDocument doc,EffectLayer layer,Group group,Func<bool> cancelled){
  var actor=group.Preview.MotionActors[layer.actor];var visual=actor.EffectVisuals.First(v=>v.Id==layer.part);
  if(!layer.animationBaked){
   int chosen=layer.materialPlacement!=null?layer.materialFrame:layer.sourceStart;float best=-1;
   for(int f=layer.sourceStart;layer.materialPlacement==null&&f<layer.sourceEnd;f++){
    if(cancelled())yield break;actor.ResetEffectVisuals();group.Preview.Evaluate(f/60f,null,false);
    float opacity=ColorSlots(layer).Select(s=>NativeColor(layer,s.index).a).DefaultIfEmpty(1).Max();
    float score=actor.Root.activeInHierarchy&&visual.Renderer.enabled&&visual.Renderer.bounds.size.sqrMagnitude>.000001f?opacity:-1;
    if(score>best){chosen=f;best=score;}if(score>.5f)break;if((f-layer.sourceStart)%8==0)yield return null;
   }
   layer.materialFrame=chosen;actor.ResetEffectVisuals();group.Preview.Evaluate(chosen/60f,null,false);
   var obj=doc.objects.First(o=>o.id==layer.id);obj.tracks.Clear();obj.bones.Clear();obj.lockBoneLength=false;
   if(layer.materialPlacement!=null)obj.Track().Put(0,layer.materialPlacement);
   var indices=visual.BoneIndices??Array.Empty<int>();var pose=actor.CaptureLocalPose();
   foreach(int index in indices){int parent=Array.IndexOf(indices,actor.Rig.Parents[index]);if(actor.Rig.Parents[index]==index)parent=-1;obj.bones.Add(new MotionBone{name=actor.Rig.Names[index],parent=parent,rest=pose[index]});}
   layer.nativePlacement=new MotionTrack();layer.nativePlacement.Put(0,MatrixKey(visual.Renderer.transform.localToWorldMatrix,true));
   layer.initialPlacement=new MotionTrack();layer.initialPlacement.Put(0,new MotionKey());layer.animationBaked=true;
  }else{actor.ResetEffectVisuals();group.Preview.Evaluate(layer.materialFrame/60f,null,false);}
  if(!layer.colorsBaked){layer.colors=ColorSlots(layer).Select(s=>new EffectMaterialColor{material=s.index,name=s.name,baseColor=new Color(NativeColor(layer,s.index).r,NativeColor(layer,s.index).g,NativeColor(layer,s.index).b,1),enabled=true}).ToList();layer.colorsBaked=true;}
 }
}
