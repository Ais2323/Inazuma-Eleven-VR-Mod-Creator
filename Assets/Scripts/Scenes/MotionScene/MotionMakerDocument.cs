using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

public enum MotionObjectKind { Camera, Character, Ball, Effect, Audio }
// OpponentKeeper is the legacy serialized name for the direct opponent (enemy index 0).
public enum MotionCharacterRole { Initiator, Partner, Opponent, OpponentKeeper, Performer }
[Serializable] public sealed class MotionKey {
 public bool visible=true; public int frame,expression; public Vector3 position,scale=Vector3.one; public Quaternion rotation=Quaternion.identity; public float fov=50;
 public MotionKey Copy()=>(MotionKey)MemberwiseClone();
 public static MotionKey Blend(MotionKey a,MotionKey b,float t)=>new(){visible=t<1?a.visible:b.visible,expression=t<1?a.expression:b.expression,position=Vector3.LerpUnclamped(a.position,b.position,t),rotation=Quaternion.Slerp(a.rotation,b.rotation,t),scale=Vector3.LerpUnclamped(a.scale,b.scale,t),fov=Mathf.LerpUnclamped(a.fov,b.fov,t)};
}
[Serializable] public sealed class MotionTrack {
 public int keyResource;
 public string bone=""; public List<MotionKey> keys=new();
 public MotionKey Sample(float frame){
  if(keys.Count==0)return new MotionKey(); if(frame<=keys[0].frame)return keys[0].Copy();
  int lo=0,hi=keys.Count-1;while(lo+1<hi){int m=(lo+hi)/2;if(keys[m].frame<=frame)lo=m;else hi=m;}
  if(frame>=keys[hi].frame)return keys[hi].Copy();
  return MotionKey.Blend(keys[lo],keys[hi],Mathf.InverseLerp(keys[lo].frame,keys[hi].frame,frame));
 }
 public void Put(int frame,MotionKey value){value=value.Copy();value.frame=frame;int i=keys.FindIndex(k=>k.frame>=frame);if(i<0)keys.Add(value);else if(keys[i].frame==frame)keys[i]=value;else keys.Insert(i,value);}
}
[Serializable] public sealed class MotionBone { public string name;public int parent;public MotionKey rest=new(); }
[Serializable] public sealed class MotionObject {
    internal MotionObject ShallowCopy()=>(MotionObject)MemberwiseClone();
 public string id=Guid.NewGuid().ToString("N"),name,characterId="c01000010",sourceActor;
 public float nearClip=.01f,farClip=5000;
 public MotionObjectKind kind;public MotionCharacterRole role;public bool lockBoneLength=true;
 public MotionTrack faceExpressions=new(),mouthExpressions=new();
 public int bodyFamily=1;public List<MotionBodyPose> bodyVariants=new();
 public List<MotionBone> bones=new();public List<MotionTrack> tracks=new(){new MotionTrack()};
 public MotionTrack Track(string bone=""){var t=tracks.FirstOrDefault(x=>x.bone==bone);if(t==null){t=new MotionTrack{bone=bone};tracks.Add(t);}return t;}
 public MotionKey Pose(string bone,float frame){var t=tracks.FirstOrDefault(x=>x.bone==bone);return t!=null&&t.keys.Count>0?t.Sample(frame):bones.FirstOrDefault(b=>b.name==bone)?.rest.Copy()??new MotionKey();}
}
[Serializable] public sealed class MotionMakerDocument {
    internal MotionMakerDocument ShallowCopy()=>(MotionMakerDocument)MemberwiseClone();
 public int version=1,fps=60,lengthFrames=300;public string name="Motion";
 public List<MotionObject> objects=new();
 public bool effectWorkspace;public List<EffectLayer> effects=new();
 public bool audioInitialized,audioEdited;public List<EffectAudioLayer> audio=new();
 public bool skipLegacyDonorGrunts;
 public string audioTechnique;
 [NonSerialized] internal MotionObject[] voiceCast,boundVoiceRoster;
 public List<MotionTimeEdit> timeEdits=new();
 internal float SourceFrame(float frame)=>sourceStart+Mathf.Clamp(MotionTimeEdit.OriginalFrame(timeEdits,frame),0,Mathf.Max(0,sourceEnd-sourceStart-1));
 public string sourceEvent,sourceMotion,assignedModel,assignedPath,sourceResource;public uint sourceSkillId;public int sourceStart,sourceEnd;public bool neutralIncomingBall;
 public float Duration=>lengthFrames/(float)fps;
 public MotionMakerDocument Copy()=>MotionArchive.Copy(this);
 public static MotionMakerDocument New(){var d=new MotionMakerDocument();var cam=new MotionObject{kind=MotionObjectKind.Camera,name="Camera"};cam.Track().Put(0,new MotionKey{position=new Vector3(0,1.5f,-4),rotation=Quaternion.identity});d.objects.Add(cam);var actor=new MotionObject{kind=MotionObjectKind.Character,name="Character",role=MotionCharacterRole.Initiator};actor.Track().Put(0,new MotionKey());d.objects.Add(actor);return d;}
 static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
 static bool ValidPose(MotionKey k)=>k!=null&&new[]{k.position.x,k.position.y,k.position.z,k.rotation.x,k.rotation.y,k.rotation.z,k.rotation.w,k.scale.x,k.scale.y,k.scale.z,k.fov}.All(Finite)&&Quaternion.Dot(k.rotation,k.rotation)>.000001f;
 public void Validate(){
  if(version!=1||fps!=60||lengthFrames<1||objects==null||objects.Any(o=>o==null)||objects.Count(o=>o.kind==MotionObjectKind.Camera)!=1)throw new InvalidDataException("Invalid MotionMaker document or camera count.");
  timeEdits??=new();audio??=new();if(audio.Any(a=>a==null)||audio.Select(a=>a.id).Distinct().Count()!=audio.Count||!objects.Where(o=>o!=null&&o.kind==MotionObjectKind.Audio).Select(o=>o.id).OrderBy(s=>s).SequenceEqual(audio.Select(a=>a.id).OrderBy(s=>s)))throw new InvalidDataException("Audio object/layer mismatch.");foreach(var a in audio)a.Validate();
  if(!string.IsNullOrEmpty(sourceEvent)&&(sourceStart<0||sourceEnd<=sourceStart))throw new InvalidDataException("Invalid source motion interval.");
  if(objects.Select(o=>o.id).Any(string.IsNullOrWhiteSpace)||objects.Select(o=>o.id).Distinct().Count()!=objects.Count)throw new InvalidDataException("Duplicate motion object IDs.");
  if(effectWorkspace){if(effects==null||effects.Any(e=>e==null)||effects.Select(e=>e.id).Distinct().Count()!=effects.Count)throw new InvalidDataException("Invalid effect layers.");foreach(var e in effects){e.Validate();if(!string.IsNullOrEmpty(e.parentId)&&!effects.Any(parent=>parent.id==e.parentId&&string.IsNullOrEmpty(parent.part)&&parent.actor==e.actor))throw new InvalidDataException("Missing effect parent.");}if(!objects.Where(o=>o.kind==MotionObjectKind.Effect).Select(o=>o.id).OrderBy(s=>s).SequenceEqual(effects.Select(e=>e.id).OrderBy(s=>s)))throw new InvalidDataException("Effect object/layer mismatch.");EffectAssemblies.Validate(this);foreach(var group in effects.Where(e=>!e.ballAura&&!e.assembly).GroupBy(e=>e.group))if(group.Select(e=>e.sourceEvent+"|"+e.assignedModel+"|"+e.assignedPath+"|"+e.sourceStart+"|"+e.sourceEnd+"|"+e.startFrame).Distinct().Count()!=1||group.Select(e=>e.actor+"|"+e.part).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=group.Count())throw new InvalidDataException("Invalid shared effect group.");}
  else if(objects.Any(o=>o.kind==MotionObjectKind.Effect)||effects?.Count>0)throw new InvalidDataException("Effects require an effect workspace.");
  if(objects.Count(o=>o.kind==MotionObjectKind.Character&&o.role==MotionCharacterRole.Initiator)==0||objects.Count(o=>o.kind==MotionObjectKind.Character&&o.role==MotionCharacterRole.OpponentKeeper)>1)throw new InvalidDataException("Motion needs at least one initiator and at most one direct opponent.");
  MotionCast.ValidateRoles(this);
  foreach(var o in objects){
   MotionBodyVariants.Validate(o);
   o.faceExpressions??=new();o.mouthExpressions??=new();MotionExpressions.Validate(o);
   if(!Enum.IsDefined(typeof(MotionObjectKind),o.kind)||!Enum.IsDefined(typeof(MotionCharacterRole),o.role)||o.bones==null||o.tracks==null||o.bones.Any(b=>b==null||string.IsNullOrEmpty(b.name)||b.rest==null)||o.bones.Select(b=>b.name).Distinct().Count()!=o.bones.Count)throw new InvalidDataException("Invalid motion skeleton.");
   if(o.kind==MotionObjectKind.Camera&&(!Finite(o.nearClip)||!Finite(o.farClip)||o.nearClip<=0||o.farClip<=o.nearClip))throw new InvalidDataException("Invalid camera clipping planes.");
   if(o.bones.Any(b=>b.parent < -1||b.parent>=o.bones.Count||!ValidPose(b.rest)))throw new InvalidDataException("Invalid rest pose or parent.");
   for(int i=0;i<o.bones.Count;i++){var seen=new HashSet<int>();int at=i;while(at>=0&&at<o.bones.Count){if(!seen.Add(at))throw new InvalidDataException("Cyclic motion skeleton.");at=o.bones[at].parent;}}
   if(o.tracks.Any(t=>t==null||t.keys==null)||o.tracks.Select(t=>t.bone).Distinct().Count()!=o.tracks.Count)throw new InvalidDataException("Duplicate motion tracks.");
   foreach(var t in o.tracks){if(t.bone!=""&&!o.bones.Any(b=>b.name==t.bone))throw new InvalidDataException("Unknown motion bone: "+t.bone);int previous=-1;foreach(var k in t.keys){if(k==null||k.frame<=previous||!ValidPose(k))throw new InvalidDataException("Invalid motion key.");previous=k.frame;}}
  }
 }
 public static MotionMakerDocument Read(string path){var d=ImportedImageLibrary.Deserialize<MotionMakerDocument>(File.ReadAllText(path));if(d==null)throw new InvalidDataException("Empty motion file.");MotionCast.UpgradePartners(d);d.Validate();return d;}
 public void Write(string path){Validate();File.WriteAllText(path,ImportedImageLibrary.Serialize(this),new UTF8Encoding(false));}
}

