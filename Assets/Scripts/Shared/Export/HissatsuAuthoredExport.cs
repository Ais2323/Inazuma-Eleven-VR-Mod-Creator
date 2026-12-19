using System;using System.Collections;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using UnityEngine;

internal sealed class HissatsuAuthoredExport {
 readonly string root,ns;readonly StringBuilder cameras=new(),effects=new("type = \"VRFW.Effect\"\nschema = 1\n");
 internal HissatsuAuthoredExport(string root,string ns){this.root=root;this.ns=ns;}
 static string AssetName(string text){using var sha=System.Security.Cryptography.SHA256.Create();return "cm"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").Substring(0,24).ToLowerInvariant();}
 static string Q(string text)=>Newtonsoft.Json.JsonConvert.ToString(text);
 static void Drain(IEnumerator task){try{while(task.MoveNext())if(task.Current is IEnumerator child)Drain(child);}finally{(task as IDisposable)?.Dispose();}}
 internal string Cut(string token,string local,string nativeEvent,string outputCut,HissatsuMotionClip clip,string slot){
  var doc=(clip.hasEffects?clip.effects.motion:clip.authoredMotion).Copy();doc.Validate();
  if(doc.objects.Count(o=>o.kind==MotionObjectKind.Character)>4)throw new InvalidDataException("Authored export supports up to four character seats.");
  if(doc.lengthFrames>65535)throw new InvalidDataException("Authored clip exceeds the native 65535-frame limit.");
  if(doc.objects.Any(o=>o.kind==MotionObjectKind.Character&&(o.role==MotionCharacterRole.Opponent||o.role==MotionCharacterRole.OpponentKeeper)))throw new InvalidDataException("Authored opponent/keeper actor bindings are not supported by this export yet.");
  string key=G4Runtime.G4TextureParser.Crc32Utf8(ns).ToString("x8")+"_"+token+"_"+outputCut;string glb="assets/anims/"+key+".glb";string path=Path.Combine(root,glb);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,HissatsuMotionGlb.Encode(doc));
  cameras.Append("\n[[camera]]\nevent = ").Append(Q(ns+"."+local)).Append("\ncut = ").Append(Q(outputCut)).Append("\nglb = ").Append(Q(glb)).Append("\naction = \"camera\"\n");
  if(clip.hasEffects){
   var owner=new GameObject("Authored effect export");var cameraObject=new GameObject("Authored export camera");var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;var runtime=new MotionRuntime(doc,owner.transform,camera);
   try{Drain(runtime.Load(()=>false));int number=0;foreach(var layer in doc.effects){
     if(layer.ballAura)throw new InvalidDataException("Shared ball aura export is not supported yet.");
     if(string.IsNullOrEmpty(layer.part))continue;
     if(layer.part.StartsWith("particle:",StringComparison.Ordinal))throw new InvalidDataException("Particle emitter export is not supported yet: "+layer.actor+" / "+layer.part);
     string stem=AssetName(ns+"|"+key+"|"+(number++));Loading.UpdateText("Export effect "+outputCut+" / "+layer.part);HissatsuEffectAssets.Write(root,stem,layer,doc,runtime);
     effects.Append("\n[[event_effect]]\nevent = ").Append(Q(nativeEvent)).Append("\nobject = ").Append(Q("effect/event/cm/"+stem+"/"+stem+".objbin")).Append("\nactor = ").Append(Q(stem)).Append("\ncuts = [").Append(Q(outputCut)).Append("]\noffset = 0\nuntil_cut = ").Append(Q(outputCut)).Append("\nuntil_offset = ").Append(doc.lengthFrames).Append("\nclips = { ").Append(outputCut).Append(" = \"c0100\" }\n");
    }}finally{runtime.Dispose();CharacterManager.DestroyRuntimeObject(owner);CharacterManager.DestroyRuntimeObject(cameraObject);}
  }
  return "{ glb = "+Q(glb)+", action = \"motion\", slot = "+Q(slot)+", effects = false"+(doc.objects.Any(o=>o.kind==MotionObjectKind.Ball)?"":", hide = [\"b000001_s00_p<VARIATION>\"]")+" }";
 }
 internal void Finish(StringBuilder animations){animations.Append(cameras);if(effects.Length>30){string path=Path.Combine(root,"content/effects/hissatsumaker.toml");Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,effects.ToString(),new UTF8Encoding(false));}}
}
