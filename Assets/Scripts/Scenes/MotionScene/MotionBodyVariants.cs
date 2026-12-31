using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using G4Composition;
using UnityEngine;

[Serializable] public sealed class MotionBodyPose {
    internal MotionBodyPose ShallowCopy()=>(MotionBodyPose)MemberwiseClone();
 public int family;
 public List<MotionBone> bones=new();public List<MotionTrack> tracks=new();
 public MotionTrack faceExpressions=new(),mouthExpressions=new();
}

internal static class MotionBodyVariants {
 static MotionBodyPose Copy(MotionBodyPose p)=>JsonUtility.FromJson<MotionBodyPose>(JsonUtility.ToJson(p));
 static MotionBodyPose Capture(MotionObject obj)=>Copy(new MotionBodyPose{family=obj.bodyFamily,bones=obj.bones,tracks=obj.tracks,faceExpressions=obj.faceExpressions,mouthExpressions=obj.mouthExpressions});
 static MotionObject Project(MotionObject obj,MotionBodyPose p)=>new(){id=obj.id,name=obj.name,characterId=obj.characterId,sourceActor=obj.sourceActor,kind=obj.kind,role=obj.role,lockBoneLength=obj.lockBoneLength,bodyFamily=p.family,bones=p.bones,tracks=p.tracks,faceExpressions=p.faceExpressions,mouthExpressions=p.mouthExpressions};
 // Unedited families continue to derive from the base, never from whichever
 // variant happened to be selected when the file was saved.
 internal static MotionObject ForExport(MotionObject obj,int family){
  if(obj.bodyFamily==family)return obj;
  var exact=obj.bodyVariants.FirstOrDefault(p=>p.family==family);if(exact!=null)return Project(obj,exact);
  var basis=obj.bodyVariants.FirstOrDefault(p=>p.family==1);return basis!=null?Project(obj,basis):obj;
 }
 internal static CfgTable.Row Body(int family){
  if(family<1||family>4)throw new ArgumentOutOfRangeException(nameof(family));
  var catalog=new UniformCatalog();string name="c000"+family+"01";
  for(int gender=1;gender<=2;gender++)for(int type=1;type<=8;type++){
   var body=catalog.BodyForType(type,gender);if(body!=null&&Path.GetFileNameWithoutExtension(body.Text(1).Replace('\\','/'))==name)return body;
  }
  throw new InvalidDataException("Missing preview body family: "+name);
 }
 internal static List<MotionBone> Rest(int family){
  string name="c000"+family+"01",path=Path.Combine(DumpDataManager.CommonPath,"chr",name,name+".g4sk");
  var rig=G4Skeleton.Read(File.ReadAllBytes(path),path,"Motion body variant");var actor=new HissatsuActor("Motion body rest",rig,null,true);
  try{var rest=actor.RestLocalPose();return rig.Names.Select((n,i)=>new MotionBone{name=n,parent=rig.Parents[i]>=rest.Length||rig.Parents[i]==i?-1:rig.Parents[i],rest=rest[i]}).ToList();}finally{CharacterManager.DestroyRuntimeObject(actor.Root);}
 }
 internal static MotionKey Retarget(MotionKey key,MotionKey original,MotionKey rest){
  var p=key.Copy();float ratio=original.position.magnitude>1e-6f?rest.position.magnitude/original.position.magnitude:1;
  p.position=rest.position+(p.position-original.position)*ratio;p.rotation=rest.rotation*Quaternion.Inverse(original.rotation)*p.rotation;
  for(int axis=0;axis<3;axis++)if(Mathf.Abs(original.scale[axis])>1e-6f)p.scale[axis]*=rest.scale[axis]/original.scale[axis];return p;
 }
 internal static void Switch(MotionObject obj,int family){
  if(obj.kind!=MotionObjectKind.Character||family<1||family>4)throw new InvalidDataException("Invalid motion body variant.");if(family==obj.bodyFamily)return;
  var current=Capture(obj);var stored=obj.bodyVariants.FirstOrDefault(p=>p.family==family);MotionBodyPose next;
  if(stored!=null)next=Copy(stored);
  else{
   var source=ForExport(obj,1);next=Copy(new MotionBodyPose{family=family,bones=Rest(family),tracks=source.tracks.Where(t=>t.bone=="").ToList(),faceExpressions=source.faceExpressions,mouthExpressions=source.mouthExpressions});
   foreach(var bone in next.bones){var original=source.bones.FirstOrDefault(b=>b.name==bone.name);var track=source.tracks.FirstOrDefault(t=>t.bone==bone.name);if(original==null||track==null)continue;next.tracks.Add(new MotionTrack{bone=bone.name,keys=track.keys.Select(k=>Retarget(k,original.rest,bone.rest)).ToList()});}
  }
  var variants=obj.bodyVariants.Where(p=>p.family!=family&&p.family!=obj.bodyFamily).ToList();variants.Add(current);
  obj.bones=next.bones;obj.tracks=next.tracks;obj.faceExpressions=next.faceExpressions;obj.mouthExpressions=next.mouthExpressions;obj.bodyFamily=family;obj.bodyVariants=variants;
 }
 internal static void Validate(MotionObject obj){
  if(obj.bodyFamily==0)obj.bodyFamily=1; // Saves made before body variants.
  obj.bodyVariants??=new();if(obj.bodyFamily<1||obj.bodyFamily>4||obj.bodyVariants.Any(p=>p==null||p.family<1||p.family>4||p.family==obj.bodyFamily)||obj.bodyVariants.Select(p=>p.family).Distinct().Count()!=obj.bodyVariants.Count||obj.kind!=MotionObjectKind.Character&&obj.bodyVariants.Count>0)throw new InvalidDataException("Invalid or duplicate motion body variants.");
  foreach(var variant in obj.bodyVariants){var item=Project(obj,variant);item.role=MotionCharacterRole.Initiator;new MotionMakerDocument{objects=new(){new MotionObject{kind=MotionObjectKind.Camera},item}}.Validate();}
 }
}
