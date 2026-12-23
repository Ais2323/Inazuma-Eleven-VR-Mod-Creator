using System;using System.Collections.Generic;using System.Linq;using UnityEngine;
internal sealed partial class EffectRuntime {
 internal Matrix4x4 Attachment(EffectLayer group,float frame,MotionMakerDocument doc){
  if(group.follow==EffectFollow.World)return Matrix4x4.identity;
  var target=doc.objects.First(o=>o.id==group.followObject);var pose=target.Pose("",frame);var matrix=EffectAssemblies.Matrix(pose);
  if(group.follow==EffectFollow.Bone&&!string.IsNullOrEmpty(group.followBone)){
   int index=target.bones.FindIndex(b=>b.name==group.followBone);var chain=new Stack<int>();while(index>=0){chain.Push(index);index=target.bones[index].parent;}
   foreach(int bone in chain)matrix*=EffectAssemblies.Matrix(target.Pose(target.bones[bone].name,frame));
  }return matrix;
 }
 internal Matrix4x4 AssemblyDelta(EffectLayer group,float frame,MotionMakerDocument doc){var obj=doc.objects.First(o=>o.id==group.id);return Attachment(group,frame,doc)*EffectAssemblies.Matrix(group.attachmentReference).inverse*EffectAssemblies.Matrix(obj.Pose("",frame))*EffectAssemblies.Matrix(group.assemblyReference).inverse;}
 void EvaluateAssemblies(float frame,MotionMakerDocument doc,Dictionary<string,HissatsuActor> actors){
  foreach(var group in doc.effects.Where(e=>e.assembly)){
   var obj=doc.objects.First(o=>o.id==group.id);var follow=Attachment(group,frame,doc)*EffectAssemblies.Matrix(group.attachmentReference).inverse;var delta=AssemblyDelta(group,frame,doc);bases[group.id]=follow;worlds[group.id]=follow*EffectAssemblies.Matrix(obj.Pose("",frame));
   bool visible=obj.Pose("",frame).visible&&!group.trimmedOut&&frame>=group.startFrame&&frame<=group.endFrame;
   var members=EffectAssemblies.Members(doc,group.id).ToArray();var transforms=new Dictionary<Transform,Matrix4x4>();
   foreach(var member in members){if(roots.TryGetValue(member.id,out var t))transforms[t]=t.localToWorldMatrix;if(worlds.TryGetValue(member.id,out var world))worlds[member.id]=delta*world;if(bases.TryGetValue(member.id,out var basis))bases[member.id]=delta*basis;if(boneRoots.TryGetValue(member.id,out var root))boneRoots[member.id]=delta*root;if(boneWorlds.TryGetValue(member.id,out var bones))foreach(var name in bones.Keys.ToArray())bones[name]=delta*bones[name];}
   int Depth(Transform t){int n=0;while(t.parent!=null){n++;t=t.parent;}return n;}
   foreach(var pair in transforms.OrderBy(p=>Depth(p.Key))){var t=pair.Key;var m=delta*pair.Value;t.SetPositionAndRotation(m.GetColumn(3),m.rotation);var scale=m.lossyScale;var parentScale=t.parent==null?Vector3.one:t.parent.lossyScale;for(int a=0;a<3;a++)if(Mathf.Abs(parentScale[a])>1e-9f)scale[a]/=parentScale[a];t.localScale=scale;if(!visible)foreach(var renderer in t.GetComponentsInChildren<Renderer>())renderer.enabled=false;}
  }
 }
}
