using System;using System.Collections.Generic;using System.IO;using System.Linq;using UnityEngine;

public enum EffectFollow { World, Ball, Bone, Camera }
internal static class EffectAssemblies {
 internal static Matrix4x4 Matrix(MotionKey p)=>Matrix4x4.TRS(p.position,p.rotation,p.scale);
 internal static MotionKey Key(Matrix4x4 m)=>new(){position=m.GetColumn(3),rotation=m.rotation,scale=m.lossyScale};
 internal static IEnumerable<EffectLayer> Members(MotionMakerDocument d,string id)=>d.effects.Where(e=>!e.assembly&&(e.assemblyId==id||!string.IsNullOrEmpty(e.parentId)&&d.effects.Any(p=>p.id==e.parentId&&p.assemblyId==id)));
 internal static void Validate(MotionMakerDocument d){
  foreach(var e in d.effects){if(e.ballAura&&!string.IsNullOrEmpty(e.followObject)&&!d.objects.Any(o=>o.id==e.followObject&&o.kind==MotionObjectKind.Ball))throw new InvalidDataException("Missing ball aura target.");if(!string.IsNullOrEmpty(e.assemblyId)&&!d.effects.Any(g=>g.assembly&&g.id==e.assemblyId))throw new InvalidDataException("Missing effect assembly.");if(e.assembly){var target=d.objects.FirstOrDefault(o=>o.id==e.followObject);if(e.follow!=EffectFollow.World&&(target==null||e.follow==EffectFollow.Ball&&target.kind!=MotionObjectKind.Ball||e.follow==EffectFollow.Bone&&(target.kind!=MotionObjectKind.Character||!string.IsNullOrEmpty(e.followBone)&&!target.bones.Any(b=>b.name==e.followBone))||e.follow==EffectFollow.Camera&&target.kind!=MotionObjectKind.Camera))throw new InvalidDataException("Missing effect attachment target.");}}
 }
 internal static EffectLayer Create(MotionMakerDocument d,IEnumerable<string> ids,string name,Vector3 pivot){
  var selected=ids.ToHashSet();var members=d.effects.Where(e=>selected.Contains(e.id)&&!e.assembly&&!e.ballAura).ToArray();if(members.Length==0)throw new InvalidOperationException("Select one or more visual effects.");
  // A native actor root and its internal visuals always move together.
  foreach(var child in members.Where(e=>!string.IsNullOrEmpty(e.parentId)))selected.Add(child.parentId);
  members=d.effects.Where(e=>selected.Contains(e.id)&&!e.assembly&&!e.ballAura).ToArray();
  var o=new MotionObject{kind=MotionObjectKind.Effect,name=name,lockBoneLength=false};var pose=new MotionKey{position=pivot};o.Track().Put(0,pose);d.objects.Add(o);
  var group=new EffectLayer{id=o.id,assembly=true,assemblyReference=pose.Copy(),startFrame=0,endFrame=d.lengthFrames};d.effects.Add(group);foreach(var e in members)e.assemblyId=group.id;return group;
 }
}
