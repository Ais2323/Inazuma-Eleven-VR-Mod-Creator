using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using G4Runtime;
using G4Composition;
using UnityEngine;

// Capture every exported mesh after the same evaluation of a frame. Evaluating
// the complete preview separately for each mesh made large cuts quadratic.
internal static class HissatsuEffectSampling {
 internal sealed class Samples {
  internal readonly Dictionary<uint,List<MotionKey>> Bones=new();
  internal readonly List<Color> Colors=new();
  internal readonly List<float> Gains=new();
  internal readonly List<Vector4[]> Parameters=new();
  internal Bounds Bounds;
  internal bool HaveBounds;
  internal readonly List<MotionKey> Emitter=new();
 }
 sealed class Context {
  internal EffectLayer Layer;internal MotionObject Object;internal Renderer Renderer;
  internal G4Skeleton Rig;internal string[] Names;internal HashSet<string> NameSet;
  internal int Material;internal Samples Samples;
 }
 static Context Prepare(EffectLayer layer,MotionMakerDocument doc,MotionRuntime runtime,HissatsuActor actor,int material){
  var obj=doc.objects.First(o=>o.id==layer.id);var rig=actor.Rig;
  var names=layer.IsCustom?new[]{rig.Names[0]}:obj.bones.Select(b=>b.name).ToArray();
  if(names.Length==0)names=new[]{rig.Names[0]};

  return new Context{Layer=layer,Object=obj,Renderer=runtime.EffectLayers.ExportRenderer(layer),Rig=rig,Names=names,NameSet=new HashSet<string>(names),Material=material,Samples=new Samples()};
 }
 static void Capture(Context c,MotionRuntime runtime,int frame){
  var layer=c.Layer;var render=c.Renderer;var result=c.Samples;var rig=c.Rig;var effects=runtime.EffectLayers;
  bool visible=c.Object.Pose("",frame).visible&&render.enabled&&render.gameObject.activeInHierarchy&&!layer.trimmedOut&&frame>=layer.startFrame&&frame<=layer.endFrame;
  if(render is ParticleSystemRenderer){
   var transform=render.transform;
   result.Emitter.Add(new MotionKey{visible=visible,position=transform.position,rotation=transform.rotation,scale=transform.lossyScale});
   return;
  }
  if(visible){if(!result.HaveBounds){result.Bounds=render.bounds;result.HaveBounds=true;}else result.Bounds.Encapsulate(render.bounds);}
  foreach(var name in c.Names){
   int at=rig.ByHash[G4TextureParser.Crc32(name)],parent=rig.Parents[at];
   var world=layer.IsCustom?render.transform.localToWorldMatrix:effects.World(layer.id,name);
   var parentName=parent<rig.Names.Length&&parent!=at?rig.Names[parent]:null;
   bool hasParent=!layer.IsCustom&&parentName!=null&&c.NameSet.Contains(parentName);
   var local=hasParent?effects.World(layer.id,parentName).inverse*world:world;
   // A hidden, zero-scaled parent has no inverse. Unity returns a zero matrix
   // for that inverse, and extracting its rotation/scale floods the Console
   // with ValidTRS assertions. Rotation is undefined at zero scale; keep the
   // collapsed scale and use a stable identity rotation until it becomes valid.
   var pose=local.ValidTRS()
    ?new MotionKey{position=local.GetColumn(3),rotation=local.rotation,scale=local.lossyScale}
    :new MotionKey{position=local.GetColumn(3),rotation=Quaternion.identity,scale=Vector3.zero};
   if(!hasParent&&!visible)pose.scale=Vector3.zero;
   uint hash=rig.Hashes[at];if(!result.Bones.TryGetValue(hash,out var list))result.Bones[hash]=list=new();list.Add(pose);
  }
  var materials=render.sharedMaterials;var displayed=materials[layer.IsCustom?0:c.Material<materials.Length?c.Material:0];
  var edited=layer.colors.FirstOrDefault(c=>c.enabled);
  var color=edited!=null&&edited.replaceColor?edited.Sample(frame):displayed.color;
  if(displayed.HasProperty("_ModelOpacity"))color.a*=displayed.GetFloat("_ModelOpacity");
  result.Colors.Add(color);result.Gains.Add(displayed.HasProperty("_Gain")?displayed.GetFloat("_Gain")-1:0);
  result.Parameters.Add(Enumerable.Range(0,8).Select(i=>displayed.HasProperty("_Param"+i)?displayed.GetVector("_Param"+i):Vector4.zero).ToArray());
 }
 internal static IEnumerator All(EffectLayer[] layers,MotionMakerDocument doc,MotionRuntime runtime,Dictionary<string,Samples> output,Action<float> progress=null){
  var templates=new Dictionary<string,HissatsuActor>();
  try{
   var contexts=new List<Context>();var materials=new Dictionary<string,Dictionary<int,int>>(StringComparer.OrdinalIgnoreCase);
   foreach(var layer in layers){
    HissatsuActor actor;
    if(layer.IsCustom){
     string path=HissatsuEffectAssets.Template(layer,runtime.EffectLayers.ExportRenderer(layer) is SkinnedMeshRenderer);
     if(!templates.TryGetValue(path,out actor))templates[path]=actor=HissatsuActor.Resource("Effect sampling template",path,runtime.Root.transform);
    }
    else actor=runtime.EffectLayers.ExportActor(layer);
    int material=0;
    if(!layer.IsCustom&&!layer.part.StartsWith("particle:",StringComparison.Ordinal)){
     if(!materials.TryGetValue(actor.ResourcePath,out var slots)){
      string path=actor.ResourcePath;var blocks=G4AnimationBank.Package(File.ReadAllBytes(path),path);
      byte[] geometry=blocks.TryGetValue("G4MG",out var embedded)?embedded:File.ReadAllBytes(Path.ChangeExtension(path,".g4mg"));
      slots=G4ModelParser.Parse(blocks["G4MD"],geometry,path).Parts.ToDictionary(p=>p.SourceMeshIndex,p=>p.Material);materials.Add(path,slots);
      yield return null;
     }
     int slot=int.Parse(runtime.EffectLayers.ExportVisual(layer).Label.Split('[').Last().TrimEnd(']'));material=slots[slot];
    }
    var context=Prepare(layer,doc,runtime,actor,material);contexts.Add(context);output.Add(layer.id,context.Samples);
   }
   for(int frame=0;frame<doc.lengthFrames;frame++){
    runtime.Evaluate(frame,true);foreach(var context in contexts)Capture(context,runtime,frame);
    progress?.Invoke((frame+1f)/doc.lengthFrames);
    if(frame%15==0||frame==doc.lengthFrames-1)Loading.UpdateText("Sample effects / frame "+(frame+1)+" / "+doc.lengthFrames+" ("+layers.Length+" meshes)");
    // Each evaluation can include native particles and skinned meshes; let the
    // overlay repaint and cancellation dispose the owning export every frame.
    yield return null;
   }
  }finally{foreach(var template in templates.Values)CharacterManager.DestroyRuntimeObject(template.Root);}
 }
}
