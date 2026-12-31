using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using UnityEngine;

[Serializable] public sealed class EffectTextureOverride {
 public string slot,extension,bytesBase64;public int width,height;public bool linear=true;
 internal void Validate(){if(string.IsNullOrEmpty(slot)||extension!=".png"&&extension!=".dds"||width<1||height<1||string.IsNullOrEmpty(bytesBase64))throw new InvalidDataException("Invalid effect texture override.");Convert.FromBase64String(bytesBase64);}
}
[Serializable] public sealed class EffectLayer {
    internal EffectLayer ShallowCopy()=>(EffectLayer)MemberwiseClone();
 // Editor assemblies are independent of the native EV resource-cache group.
 public bool assembly;public string assemblyId;public EffectFollow follow;
 public string followObject,followBone;public MotionKey assemblyReference=new(),attachmentReference=new();
 public string id,group,sourceEvent,actor,sourceResource,assignedModel,assignedPath;
 public string part,parentId;public bool partsExpanded;
 public bool materialOnly;public int materialFrame;
 // New animated assets retain internal animation, but their source assembly
 // translation is removed; the editor assembly supplies user placement.
 public bool localAnimation;public string animationAnchor;public UnityEngine.Vector3 animationOrigin;
 // Legacy static composites freeze every member at the same source pose and
 // retains its placement relative to the composite center (no source keys).
 public MotionKey materialPlacement;
 public bool fbxBoneLockInitialized;
 public bool fbxAnimatedRig;
 public int fbxResource;
 public string fbxName,fbxBase64;public bool IsFbx=>!string.IsNullOrEmpty(fbxBase64);
 public bool quad;public bool IsCustom=>quad||IsFbx;
 public bool animationBaked;public MotionTrack initialPlacement,nativePlacement;
 public List<MotionTimeEdit> timeEdits=new();
 public bool trimmedOut;
 public int sourceStart,sourceEnd,startFrame,endFrame;public bool ballAura;public int affinity=5;
 public List<EffectTextureOverride> textures=new();
 public bool colorsBaked;public List<EffectMaterialColor> colors=new();
 internal void MoveStart(int value,MotionObject obj){int delta=value-startFrame;startFrame=value;endFrame=Math.Max(value,checked(endFrame+delta));if(delta==0)return;void Shift(MotionTrack track){if(track==null||track.keys.Count==0)return;var boundary=track.Sample(value-delta);var old=track.keys;track.keys=new();foreach(var key in old)track.Put(Math.Max(0,key.frame+delta),key);track.Put(value,boundary);}foreach(var track in obj.tracks)Shift(track);Shift(initialPlacement);Shift(nativePlacement);foreach(var color in colors)Shift(color.track);}
 internal void Validate(){
  if(assembly){if(string.IsNullOrEmpty(id)||!string.IsNullOrEmpty(assemblyId)||startFrame<0||endFrame<startFrame||assemblyReference==null||attachmentReference==null||!Enum.IsDefined(typeof(EffectFollow),follow))throw new InvalidDataException("Invalid effect assembly.");return;}
  if(animationBaked&&(initialPlacement==null||initialPlacement.keys==null||initialPlacement.keys.Count==0))throw new InvalidDataException("Missing native animation reference.");
  if(string.IsNullOrEmpty(id)||startFrame<0||endFrame<startFrame||textures==null)throw new InvalidDataException("Invalid effect interval.");
  if(ballAura){if(affinity<1||affinity>5)throw new InvalidDataException("Invalid ball aura element.");}
  else if(quad){if(IsFbx||string.IsNullOrEmpty(group))throw new InvalidDataException("Invalid effect Quad.");}
  else if(IsFbx){if(Convert.FromBase64String(fbxBase64).Length>64*1024*1024||string.IsNullOrEmpty(group))throw new InvalidDataException("Invalid effect FBX.");}
  else if(string.IsNullOrEmpty(group)||string.IsNullOrEmpty(actor)||!System.Text.RegularExpressions.Regex.IsMatch(sourceEvent??"",@"^ev\d+_\d+(?:_\d+)?$")||sourceStart<0||sourceEnd<=sourceStart||EffectCatalog.IsMotionActor(actor))throw new InvalidDataException("Invalid native effect object.");
  if(colors==null||colors.Any(c=>c==null)||colors.Select(c=>c.material).Distinct().Count()!=colors.Count)throw new InvalidDataException("Invalid effect material colors.");foreach(var c in colors)c.Validate();
  foreach(var t in textures){if(t==null)throw new InvalidDataException("Missing effect texture.");t.Validate();}if(textures.Select(t=>t.slot).Distinct().Count()!=textures.Count)throw new InvalidDataException("Duplicate effect texture overrides.");
 }
}
[Serializable] public sealed class EffectMakerDocument {
    internal EffectMakerDocument ShallowCopy()=>(EffectMakerDocument)MemberwiseClone();
 public int version=1;public MotionMakerDocument motion;
 public void Validate(){if(version!=1||motion==null||!motion.effectWorkspace)throw new InvalidDataException("Invalid EffectMaker document.");motion.Validate();}
 public EffectMakerDocument Copy()=>MotionArchive.Copy(this);
 public static EffectMakerDocument Read(string path){var d=ImportedImageLibrary.Deserialize<EffectMakerDocument>(File.ReadAllText(path));if(d==null)throw new InvalidDataException("Empty effect file.");MotionCast.UpgradePartners(d.motion);d.Validate();return d;}
 public void Write(string path){Validate();File.WriteAllText(path,ImportedImageLibrary.Serialize(this),new UTF8Encoding(false));}
 internal static MotionMakerDocument WithMotion(MotionMakerDocument motion,MotionMakerDocument previous=null){
  if(motion.effectWorkspace)throw new InvalidDataException("Choose a motion file, not an effect workspace.");var d=motion.Copy();d.effectWorkspace=true;d.effects=new();
  if(previous!=null){var copy=previous.Copy();
   foreach(var edit in MotionTimeEdit.Changes(previous,motion))edit.Linked(copy);
   d.effects=copy.effects;d.audio=copy.audio;d.audioTechnique=copy.audioTechnique;d.audioInitialized=copy.audioInitialized;d.audioEdited=copy.audioEdited;d.objects.RemoveAll(o=>o.kind==MotionObjectKind.Audio);d.objects.AddRange(copy.objects.Where(o=>o.kind==MotionObjectKind.Effect||o.kind==MotionObjectKind.Audio));EffectAudioCatalog.RemapSpeakers(copy,d);
   foreach(var layer in d.effects.Where(e=>e.assembly&&e.follow!=EffectFollow.World||e.ballAura&&!string.IsNullOrEmpty(e.followObject))){
    var old=copy.objects.FirstOrDefault(o=>o.id==layer.followObject);
    var target=d.objects.FirstOrDefault(o=>o.id==layer.followObject);
    if(target==null&&old!=null){
     // A replacement motion can regenerate IDs. Keep the ordinal within
     // each role so a missing copy never silently attaches to the lead.
     bool SameRole(MotionObject o)=>o.kind==old.kind&&(old.kind!=MotionObjectKind.Character||o.role==old.role);
     int ordinal=copy.objects.TakeWhile(o=>o!=old).Count(SameRole);
     target=d.objects.Where(SameRole).Skip(ordinal).FirstOrDefault();
    }
    if(target==null||!string.IsNullOrEmpty(layer.followBone)&&!target.bones.Any(b=>b.name==layer.followBone))throw new InvalidDataException("New motion is missing an effect attachment target.");layer.followObject=target.id;}}EffectAudioCatalog.Initialize(d);return d;
 }
}

internal static class EffectCatalog {
 internal static bool IsMotionActor(string name)=>name?.StartsWith("c00",StringComparison.OrdinalIgnoreCase)==true||name?.StartsWith("b000001",StringComparison.OrdinalIgnoreCase)==true;
 internal static IEnumerable<(string actor,string resource)> Objects(HissatsuCatalog.Entry entry,HissatsuEvent ev)=>ev.Commands.Where(c=>c.Code==HissatsuEvent.Actor||c.Code==HissatsuEvent.Model)
  .Select(c=>(actor:Expand(c.Text(0),entry),resource:Expand(c.Text(1),entry))).Where(c=>!string.IsNullOrEmpty(c.actor)&&!IsMotionActor(c.actor)&&!c.actor.Contains("<")).GroupBy(c=>c.actor,StringComparer.OrdinalIgnoreCase).Select(g=>g.First());
 static string Expand(string text,HissatsuCatalog.Entry entry)=>text?.Replace("<TYPE>","01").Replace("<NO>","01").Replace("<VARIATION>","00").Replace("<ASSIGN>",entry.AssignedModel??"<ASSIGN>");
 internal static MotionObject Add(MotionMakerDocument d,HissatsuCatalog.Entry entry,HissatsuEvent ev,HissatsuEvent.Cut cut,string actor){
  var item=Objects(entry,ev).FirstOrDefault(o=>o.actor==actor);if(item.actor==null)throw new InvalidDataException("Effect is not declared by this technique.");
  var shared=d.effects.FirstOrDefault(e=>!e.ballAura&&e.startFrame==0&&e.sourceEvent==ev.Name&&e.sourceStart==cut.Start&&e.sourceEnd==cut.End&&e.assignedModel==entry.AssignedModel&&e.assignedPath==entry.AssignedPath&&!d.effects.Any(x=>x.group==e.group&&x.actor==actor));
  var o=new MotionObject{kind=MotionObjectKind.Effect,name=actor};o.Track().Put(0,new MotionKey());d.objects.Add(o);
  d.effects.Add(new EffectLayer{id=o.id,group=shared?.group??Guid.NewGuid().ToString("N"),sourceEvent=ev.Name,sourceStart=cut.Start,sourceEnd=cut.End,sourceResource=entry.Resource,assignedModel=entry.AssignedModel,assignedPath=entry.AssignedPath,actor=actor,startFrame=0,endFrame=d.lengthFrames});return o;
 }
 internal static MotionObject AddPart(MotionMakerDocument d,EffectLayer parent,string part,string label){
  var o=new MotionObject{kind=MotionObjectKind.Effect,name=label};o.Track().Put(0,new MotionKey());d.objects.Add(o);
  d.effects.Add(new EffectLayer{id=o.id,parentId=parent.id,part=part,group=parent.group,sourceEvent=parent.sourceEvent,sourceStart=parent.sourceStart,sourceEnd=parent.sourceEnd,sourceResource=parent.sourceResource,assignedModel=parent.assignedModel,assignedPath=parent.assignedPath,actor=parent.actor,startFrame=parent.startFrame,endFrame=parent.endFrame,partsExpanded=true});return o;
 }
 internal static MotionObject AddVisual(MotionMakerDocument d,HissatsuCatalog.Entry entry,HissatsuEvent ev,HissatsuEvent.Cut cut,string actor,string part,string label){
  if(string.IsNullOrEmpty(part)||!Objects(entry,ev).Any(o=>o.actor==actor))throw new InvalidDataException("Choose an internal EV visual object.");
  var shared=d.effects.FirstOrDefault(e=>!e.ballAura&&e.startFrame==0&&e.sourceEvent==ev.Name&&e.sourceStart==cut.Start&&e.sourceEnd==cut.End&&e.assignedModel==entry.AssignedModel&&e.assignedPath==entry.AssignedPath&&!d.effects.Any(x=>x.group==e.group&&(string.IsNullOrEmpty(x.part)||x.actor==actor&&x.part==part)));
  var o=new MotionObject{kind=MotionObjectKind.Effect,name=label??part};o.Track().Put(0,new MotionKey());d.objects.Add(o);
  d.effects.Add(new EffectLayer{id=o.id,part=part,partsExpanded=true,group=shared?.group??Guid.NewGuid().ToString("N"),sourceEvent=ev.Name,sourceStart=cut.Start,sourceEnd=cut.End,sourceResource=entry.Resource,assignedModel=entry.AssignedModel,assignedPath=entry.AssignedPath,actor=actor,startFrame=0,endFrame=d.lengthFrames});return o;
 }
 internal static MotionObject AddAura(MotionMakerDocument d,int affinity){if(affinity<1||affinity>5)throw new InvalidDataException("Invalid aura.");var o=new MotionObject{kind=MotionObjectKind.Effect,name="ball_aura_"+affinity.ToString("D2")};o.Track().Put(0,new MotionKey());d.objects.Add(o);d.effects.Add(new EffectLayer{id=o.id,ballAura=true,affinity=affinity,startFrame=0,endFrame=d.lengthFrames});return o;}
}
