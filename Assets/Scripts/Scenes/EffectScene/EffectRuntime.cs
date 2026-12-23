using System;using System.Collections;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.RegularExpressions;using UnityEngine;

internal sealed partial class EffectRuntime:IDisposable {
 internal sealed class TextureSlot {internal string Id;internal Texture Original;internal readonly List<(Renderer renderer,int index,Material material,string property)> Targets=new();internal Texture Current {get{if(Targets.Count==0)return Original;var t=Targets[0];var block=new MaterialPropertyBlock();t.renderer.GetPropertyBlock(block,t.index);return block.GetTexture(t.property)??t.material.GetTexture(t.property);}}}
 sealed class Group {internal HissatsuPreview Preview;internal Dictionary<string,List<TextureSlot>> Slots=new();}
 HissatsuEvent motionEvent;HissatsuBallStatus motionBallStatus;string motionBallKey;
 readonly Transform parent;readonly Camera camera;readonly Dictionary<string,Group> groups=new();readonly Dictionary<string,Transform> roots=new();readonly Dictionary<string,Matrix4x4> bases=new();readonly Dictionary<string,Texture2D> replacements=new();readonly Dictionary<int,HissatsuBallStatus> auras=new();readonly Dictionary<string,Matrix4x4> worlds=new();readonly Dictionary<ParticleSystem,ParticleSystem.Particle[]> particleBuffers=new();readonly Dictionary<string,Dictionary<string,Matrix4x4>> boneWorlds=new();readonly Dictionary<string,Matrix4x4> boneRoots=new();
 internal EffectRuntime(Transform parent,Camera camera){this.parent=parent;this.camera=camera;}
 internal IEnumerator Synchronize(MotionMakerDocument doc,Func<bool> cancelled,Dictionary<string,HissatsuActor> actors){
  string statusKey=doc.sourceEvent+"|"+doc.assignedModel+"|"+doc.neutralIncomingBall;if(motionBallKey!=statusKey){motionBallKey=statusKey;motionEvent=string.IsNullOrEmpty(doc.sourceEvent)?null:HissatsuEvent.Read(doc.sourceEvent);motionBallStatus=motionEvent==null?null:new HissatsuBallStatus(motionEvent,v=>v?.Replace("<TYPE>","01").Replace("<NO>","01").Replace("<VARIATION>","00").Replace("<ASSIGN>",doc.assignedModel??"<ASSIGN>"),doc.neutralIncomingBall);}
  RestoreColorMaterials();roots.Clear();bases.Clear();worlds.Clear();foreach(var group in groups.Values){group.Preview.Root.SetActive(false);foreach(var actor in group.Preview.MotionActors.Values)foreach(var renderer in actor.Root.GetComponentsInChildren<Renderer>(true))for(int i=0;i<renderer.sharedMaterials.Length;i++)renderer.SetPropertyBlock(null,i);}
  foreach(var layer in doc.effects.Where(e=>!e.assembly&&!e.ballAura&&!e.IsCustom).ToArray()){
   if(cancelled())yield break;
   if(!groups.TryGetValue(layer.group,out var group)){
    var preview=new HissatsuPreview(HissatsuEvent.Read(layer.sourceEvent),parent,camera,layer.assignedModel,layer.assignedPath);bool accepted=false;
    try{yield return preview.Load(cancelled);if(cancelled())yield break;groups[layer.group]=group=new Group{Preview=preview};accepted=true;}finally{if(!accepted)preview.Dispose();}
   }
   if(!group.Preview.MotionActors.TryGetValue(layer.actor,out var actor))throw new InvalidDataException("Effect object could not load: "+layer.actor);
   if(string.IsNullOrEmpty(layer.part)&&!layer.partsExpanded){
    foreach(var visual in actor.EffectVisuals)EffectCatalog.AddPart(doc,layer,visual.Id,visual.Label);layer.partsExpanded=true;
   }
   roots[layer.id]=actor.Root.transform;
  }
  foreach(var layer in doc.effects.Where(e=>!e.assembly&&!e.ballAura&&!e.IsCustom).OrderBy(e=>string.IsNullOrEmpty(e.part)?0:1)){
   var group=groups[layer.group];var actor=group.Preview.MotionActors[layer.actor];var visual=string.IsNullOrEmpty(layer.part)?null:actor.EffectVisuals.FirstOrDefault(v=>v.Id==layer.part)??throw new InvalidDataException("Missing EV effect part: "+layer.part);
   roots[layer.id]=visual==null?actor.Root.transform:visual.Renderer.transform;string slotKey=layer.actor+"|"+layer.part;
   if(!group.Slots.TryGetValue(slotKey,out var slots))group.Slots[slotKey]=slots=TextureSlots(visual==null?actor.Root.GetComponentsInChildren<Renderer>(true):new[]{visual.Renderer});
   var inherited=string.IsNullOrEmpty(layer.parentId)?Enumerable.Empty<EffectTextureOverride>():doc.effects.First(e=>e.id==layer.parentId).textures.Where(t=>slots.Any(slot=>slot.Id==t.slot));
   foreach(var patch in inherited.Concat(layer.textures)){var slot=slots.FirstOrDefault(t=>t.Id==patch.slot)??throw new InvalidDataException("Effect texture slot is missing: "+patch.slot);string key=patch.slot+"|"+patch.bytesBase64;
    if(!replacements.TryGetValue(key,out var texture)){texture=UniformTextureCodec.Decode(Convert.FromBase64String(patch.bytesBase64),patch.extension,patch.width,patch.height,patch.linear);texture.name=slot.Original.name;replacements[key]=texture;}
    foreach(var target in slot.Targets){var block=new MaterialPropertyBlock();target.renderer.GetPropertyBlock(block,target.index);block.SetTexture(target.property,texture);target.renderer.SetPropertyBlock(block,target.index);}
   }
  }

  yield return SynchronizeFbx(doc,cancelled);
  yield return BakeNativeAnimation(doc,actors,cancelled);
 }
 static List<TextureSlot> TextureSlots(IEnumerable<Renderer> renderers){
  var slots=new Dictionary<string,TextureSlot>();
  foreach(var renderer in renderers)for(int index=0;index<renderer.sharedMaterials.Length;index++){var material=renderer.sharedMaterials[index];if(material==null)continue;foreach(var property in material.GetTexturePropertyNames()){
   var texture=material.GetTexture(property);if(texture==null||texture==Texture2D.whiteTexture||texture==Texture2D.blackTexture)continue;string id=texture.name+"|"+texture.width+"x"+texture.height;
   if(!slots.TryGetValue(id,out var slot))slots[id]=slot=new TextureSlot{Id=id,Original=texture};slot.Targets.Add((renderer,index,material,property));
  }}return slots.Values.ToList();
 }
 internal IReadOnlyList<TextureSlot> Textures(EffectLayer layer)=>layer.IsCustom&&customs.TryGetValue(layer.id,out var custom)?custom.Slots:!layer.ballAura&&groups.TryGetValue(layer.group,out var group)&&group.Slots.TryGetValue(layer.actor+"|"+layer.part,out var slots)?slots:Array.Empty<TextureSlot>();
 internal bool SceneVisible(float frame,MotionMakerDocument doc)=>motionEvent==null||motionEvent.SceneVisibleAt(doc.SourceFrame(frame)/60f);
 internal Matrix4x4 World(string id,string bone="")=>!string.IsNullOrEmpty(bone)&&boneWorlds.TryGetValue(id,out var bones)&&bones.TryGetValue(bone,out var joint)?joint:worlds.TryGetValue(id,out var world)?world:roots.TryGetValue(id,out var root)?root.localToWorldMatrix:Matrix4x4.identity;
 internal Matrix4x4 TransformWorld(string id)=>roots.TryGetValue(id,out var root)?root.localToWorldMatrix:World(id);
 internal GameObject Root(string id)=>roots.TryGetValue(id,out var root)?root.gameObject:null;
 internal Matrix4x4 BoneRoot(string id)=>boneRoots.TryGetValue(id,out var matrix)?matrix:World(id);
 internal Matrix4x4 Base(string id)=>bases.TryGetValue(id,out var matrix)?matrix:Matrix4x4.identity;
 internal void Evaluate(float frame,MotionMakerDocument doc,Dictionary<string,HissatsuActor> actors){
  foreach(var group in groups.Values)group.Preview.Root.SetActive(false);
  var balls=doc.objects.Where(o=>o.kind==MotionObjectKind.Ball&&actors.ContainsKey(o.id)).Select((o,index)=>(name:string.IsNullOrEmpty(o.sourceActor)?"b000001_"+index:o.sourceActor,actor:actors[o.id])).ToDictionary(o=>o.name,o=>o.actor);foreach(var ball in balls.Values)ball.BallStatus(Vector4.one,new Vector4(1,1,1,0),10);motionBallStatus?.Apply(doc.SourceFrame(frame)/60f,balls);
  foreach(var bundle in doc.effects.Where(e=>!e.assembly&&!e.ballAura&&!e.IsCustom).GroupBy(e=>e.group)){
   if(!groups.TryGetValue(bundle.Key,out var group))continue;var first=bundle.First();group.Preview.Root.SetActive(true);
   var external=new Dictionary<string,HissatsuActor>(StringComparer.OrdinalIgnoreCase);var people=doc.objects.Where(o=>o.kind==MotionObjectKind.Character&&actors.ContainsKey(o.id)).ToArray();
   foreach(var native in group.Preview.MotionActors.Keys.Where(EffectCatalog.IsMotionActor)){
    var match=doc.objects.FirstOrDefault(o=>o.sourceActor==native&&actors.ContainsKey(o.id));var seat=Regex.Match(native,@"_s0([0-3])_");
    if(match==null&&native.StartsWith("c00",StringComparison.OrdinalIgnoreCase)){int at=seat.Success?int.Parse(seat.Groups[1].Value):0;if(at<people.Length)match=people[at];}
    if(match==null&&native.StartsWith("b000001",StringComparison.OrdinalIgnoreCase))match=doc.objects.FirstOrDefault(o=>o.kind==MotionObjectKind.Ball&&actors.ContainsKey(o.id));
    if(match!=null)external[native]=actors[match.id];
   }
   // A bundle is sampled once per source time. Layers added with different
   // starts use separate bundles so their native curves remain independent.
   foreach(var actor in group.Preview.MotionActors.Values)actor.ResetEffectVisuals();
   float source=first.materialOnly?first.materialFrame:first.sourceStart+Mathf.Clamp(MotionTimeEdit.OriginalFrame(first.timeEdits,frame-first.startFrame),0,first.sourceEnd-first.sourceStart-1);group.Preview.Evaluate(source/60f,first.materialOnly||first.localAnimation?null:external,false,(name,actor)=>{var layer=bundle.FirstOrDefault(e=>e.actor==name&&string.IsNullOrEmpty(e.part));if(layer!=null)Place(layer,actor,frame,doc);else {var child=bundle.FirstOrDefault(e=>e.actor==name&&!string.IsNullOrEmpty(e.parentId));var inherited=child==null?null:doc.effects.FirstOrDefault(e=>e.id==child.parentId);if(inherited!=null)Place(inherited,actor,frame,doc,false);}});
   foreach(var pair in group.Preview.MotionActors){
    if(!bundle.Any(e=>e.actor==pair.Key)){pair.Value.Root.SetActive(false);continue;}
    if(!bundle.Any(e=>e.actor==pair.Key&&string.IsNullOrEmpty(e.part)))pair.Value.Root.SetActive(bundle.Any(e=>e.actor==pair.Key&&e.animationBaked&&doc.objects.First(o=>o.id==e.id).Pose("",frame).visible&&frame>=e.startFrame&&frame<=e.endFrame)||pair.Value.Root.activeSelf);
    foreach(var visual in pair.Value.EffectVisuals){var layer=bundle.FirstOrDefault(e=>e.actor==pair.Key&&e.part==visual.Id);if(layer==null){visual.Renderer.enabled=false;continue;}PlacePart(layer,visual,pair.Value,frame,doc);ApplyColors(layer,frame);}
   }

  }
  EvaluateFbx(frame,doc);
  EvaluateAssemblies(frame,doc,actors);
  foreach(var layer in doc.effects.Where(e=>e.ballAura)){
   var selectedBalls=string.IsNullOrEmpty(layer.followObject)?balls:doc.objects.Where(o=>o.id==layer.followObject&&actors.ContainsKey(o.id)).ToDictionary(o=>string.IsNullOrEmpty(o.sourceActor)?"b000001_"+o.id:o.sourceActor,o=>actors[o.id]);if(selectedBalls.Count==0)continue;roots[layer.id]=selectedBalls.Values.First().Root.transform;bases[layer.id]=roots[layer.id].localToWorldMatrix;
   if(layer.trimmedOut||frame<layer.startFrame||frame>layer.endFrame||!doc.objects.First(o=>o.id==layer.id).Pose("",frame).visible)continue;
   if(!auras.TryGetValue(layer.affinity,out var aura))auras[layer.affinity]=aura=new HissatsuBallStatus(new HissatsuEvent(),s=>s,incomingStatus:"ball_aura_"+layer.affinity.ToString("D2"));aura.Apply(MotionTimeEdit.OriginalFrame(layer.timeEdits,frame-layer.startFrame)/60f,selectedBalls);
  }
 }
 // Offsets are applied before dependent attachments and native particle sampling.
 // This keeps child effect rigs and world-space particles on the edited object.
 void Place(EffectLayer layer,HissatsuActor actor,float frame,MotionMakerDocument doc,bool remember=true){
  var transform=actor.Root.transform;var basis=transform.localToWorldMatrix;var obj=doc.objects.First(o=>o.id==layer.id);var pose=obj.Pose("",frame);var reference=(layer.nativePlacement??layer.initialPlacement)?.Sample(frame);var anchor=layer.animationBaked?basis*Matrix4x4.TRS(reference.position,reference.rotation,reference.scale).inverse:basis;if(remember)bases[layer.id]=anchor;var matrix=anchor*Matrix4x4.TRS(pose.position,pose.rotation,pose.scale);
  transform.SetPositionAndRotation(matrix.GetColumn(3),matrix.rotation);var scale=matrix.lossyScale;var parentScale=transform.parent==null?Vector3.one:transform.parent.lossyScale;for(int axis=0;axis<3;axis++)if(Mathf.Abs(parentScale[axis])>1e-9f)scale[axis]/=parentScale[axis];transform.localScale=scale;
  actor.Root.SetActive((layer.animationBaked||actor.Root.activeSelf)&&pose.visible&&!layer.trimmedOut&&frame>=layer.startFrame&&frame<=layer.endFrame);
 }
 void PlacePart(EffectLayer layer,HissatsuActor.EffectVisual visual,HissatsuActor actor,float frame,MotionMakerDocument doc){
  var transform=visual.Renderer.transform;var original=transform.localToWorldMatrix;Vector3 pivot=visual.Particle==null?actor.EffectPivot(visual):Vector3.zero;
  var basis=layer.animationBaked?original:original*Matrix4x4.Translate(pivot);var obj=doc.objects.First(o=>o.id==layer.id);var pose=obj.Pose("",frame);var desired=Matrix4x4.TRS(pose.position,pose.rotation,pose.scale);var reference=(layer.nativePlacement??layer.initialPlacement)?.Sample(frame);var anchor=layer.animationBaked?basis*Matrix4x4.TRS(reference.position,reference.rotation,reference.scale).inverse:basis;var placed=anchor*desired;bases[layer.id]=anchor;
  Dictionary<string,Matrix4x4> editedBones=null;if(layer.animationBaked&&obj.bones.Count>0)editedBones=actor.ApplyEffectBones(visual,obj,frame,camera);worlds[layer.id]=placed;
  var matrix=layer.animationBaked?placed:placed*Matrix4x4.Translate(-pivot);if(layer.materialOnly&&visual.Particle==null){var mesh=HissatsuActor.EffectMesh(visual.Renderer);var center=mesh!=null?mesh.bounds.center:Vector3.zero;matrix=placed*Matrix4x4.Translate(-center);}transform.SetPositionAndRotation(matrix.GetColumn(3),matrix.rotation);var scale=matrix.lossyScale;var parentScale=transform.parent==null?Vector3.one:transform.parent.lossyScale;for(int axis=0;axis<3;axis++)if(Mathf.Abs(parentScale[axis])>1e-9f)scale[axis]/=parentScale[axis];transform.localScale=scale;if(layer.animationBaked){var filter=visual.Particle==null?visual.Renderer.GetComponent<MeshFilter>():null;var center=filter!=null&&filter.sharedMesh!=null?filter.sharedMesh.bounds.center:Vector3.zero;worlds[layer.id]=matrix*Matrix4x4.Translate(center);}
  if(editedBones!=null){if(!boneWorlds.TryGetValue(layer.id,out var output))boneWorlds[layer.id]=output=new();var delta=matrix*original.inverse;boneRoots[layer.id]=delta*actor.Root.transform.localToWorldMatrix;foreach(var pair in editedBones)output[pair.Key]=delta*actor.Root.transform.localToWorldMatrix*pair.Value;}
  visual.Renderer.enabled=(layer.animationBaked||visual.Renderer.enabled)&&pose.visible&&!layer.trimmedOut&&frame>=layer.startFrame&&frame<=layer.endFrame;
  if(visual.Particle!=null){visual.Renderer.enabled=pose.visible&&!layer.trimmedOut&&frame>=layer.startFrame&&frame<=layer.endFrame;if(visual.Particle.main.simulationSpace==ParticleSystemSimulationSpace.World){var ps=visual.Particle;int capacity=Math.Max(1,ps.particleCount);if(!particleBuffers.TryGetValue(ps,out var buffer)||buffer.Length<capacity)particleBuffers[ps]=buffer=new ParticleSystem.Particle[capacity];int count=ps.GetParticles(buffer);var delta=matrix*original.inverse;for(int i=0;i<count;i++){buffer[i].position=delta.MultiplyPoint3x4(buffer[i].position);buffer[i].velocity=delta.MultiplyVector(buffer[i].velocity);}ps.SetParticles(buffer,count);}}
 }
 public void Dispose(){DisposeColors();DisposeFbx();foreach(var g in groups.Values)g.Preview.Dispose();foreach(var texture in replacements.Values)UniformTextureCodec.Release(texture);groups.Clear();roots.Clear();replacements.Clear();}
}
