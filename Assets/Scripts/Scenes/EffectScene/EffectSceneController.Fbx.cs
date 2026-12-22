using System;using System.IO;using System.Linq;using G4Composition;using G4Runtime;using UnityEngine;using UnityEngine.UI;using SFB;

public sealed partial class EffectSceneController {
 public Button importFbxButton;bool focusAdded;
 void SelectAdded(string id){AttachAddedToBall(id);editor.SetFrame(0);editor.Select(id);focusAdded=true;}
 void InitializeFbx(){if(importFbxButton!=null)importFbxButton.onClick.AddListener(()=>{if(Loading.IsRunning)return;var files=StandaloneFileBrowser.OpenFilePanel(T("EffectImportFbx"),"","fbx",false);if(files==null||files.Length==0||string.IsNullOrWhiteSpace(files[0]))return;try{ImportFbx(files[0]);}catch(Exception error){AppLog.Exception(error,this);}});}
 internal void ImportFbx(string path){if(new FileInfo(path).Length>64*1024*1024)throw new InvalidDataException("FBX exceeds 64 MB.");
  var bytes=File.ReadAllBytes(path);
  var data=UniformFbxReader.ReadEffectMotion(bytes,editor.Document.lengthFrames);
  if(data.Parts.Length==0)throw new InvalidDataException("FBX contains no mesh.");
  var obj=new MotionObject{kind=MotionObjectKind.Effect,name=Path.GetFileNameWithoutExtension(path),lockBoneLength=data.Parents!=null};
  obj.tracks.Clear();
  BakeFbxMotion(data,obj);
  var layer=new EffectLayer{fbxAnimatedRig=data.Samples!=null,id=obj.id,group=Guid.NewGuid().ToString("N"),part="fbx",fbxName=Path.GetFileName(path),fbxBase64=Convert.ToBase64String(bytes),materialOnly=true,partsExpanded=true,startFrame=0,endFrame=editor.Document.lengthFrames};
  addPanel.SetActive(false);
  editor.SynchronizeEffects(()=>{editor.Document.objects.Add(obj);
  editor.Document.effects.Add(layer);
  },()=>SelectAdded(obj.id));
  }
 // Only bake on import. Reloading must preserve edited and deleted keys.
 internal static void BakeFbxMotion(UniformFbxReader data,MotionObject obj){
  if(data.Samples==null)return;
  var bounds=new Bounds(data.Parts[0].Positions[0],Vector3.zero);
  foreach(var part in data.Parts)foreach(var v in part.Positions)bounds.Encapsulate(v);
  var bones=EffectRuntime.FbxBones(data,bounds.center,out _);
  obj.bones.AddRange(bones);
  var roots=Enumerable.Range(0,bones.Length).Where(i=>bones[i].parent<0).ToArray();
  // Independent top-level pieces retain relative motion.
  var reference=data.Samples[roots[0]];
  bool shared=roots.All(r=>data.Samples[r].All(k=>
   ((k.position-data.Samples[r][0].position)-(reference[k.frame].position-reference[0].position)).sqrMagnitude<1e-10f));
  var fixedPositions=new bool[bones.Length];
  foreach(int root in roots)fixedPositions[root]=shared;
  // Some rigs put locomotion on the hips below a static armature.
  if(roots.Length==1){
   int current=roots[0];
   while(true){
    var children=Enumerable.Range(0,bones.Length).Where(i=>bones[i].parent==current).ToArray();
    if(children.Length!=1)break;
    current=children[0];
    var name=UniformFbxReader.Canonical(bones[current].name);
    if(name=="hips"||name=="hip"||name=="pelvis"||name=="root"||name=="rootmotion")
     fixedPositions[current]=true;
   }
  }
  bool Same(MotionKey a,MotionKey b)=>(a.position-b.position).sqrMagnitude<1e-12f&&
   (a.scale-b.scale).sqrMagnitude<1e-12f&&
   Quaternion.Angle(a.rotation,b.rotation)<.001f;
  for(int i=0;i<bones.Length;i++){
   var samples=data.Samples[i];var bone=bones[i];
   foreach(var key in samples){
    if(fixedPositions[i])key.position=bone.rest.position;
    else if(bone.parent<0)key.position-=bounds.center;
   }
   if(samples.All(k=>Same(k,bone.rest)))continue;
   var track=obj.Track(bone.name);
   track.keys.Add(samples[0]);
   for(int f=1;f<samples.Length;f++){
    if(Same(samples[f],track.keys.Last()))continue;
    // Hold the last stationary frame before movement starts.
    if(track.keys.Last().frame<f-1)track.keys.Add(samples[f-1]);
    track.keys.Add(samples[f]);
   }
  }
 }
 static void TextureDimensions(byte[] bytes,string extension,out int width,out int height){if(extension==".dds"){var data=G4TextureParser.ParseDDS(bytes,"Effect FBX texture");width=data.Width;height=data.Height;return;}var texture=new Texture2D(2,2);try{if(!texture.LoadImage(bytes))throw new InvalidDataException("Cannot read PNG.");width=texture.width;height=texture.height;}finally{UniformTextureCodec.Release(texture);}}
}
