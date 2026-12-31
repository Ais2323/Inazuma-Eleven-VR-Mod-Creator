using System;using System.Collections;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using UnityEngine;

internal sealed class HissatsuAuthoredExport {
 readonly string root,ns;readonly StringBuilder cameras=new(),effects=new("type = \"VRFW.Effect\"\nschema = 1\n");
 readonly Dictionary<(string local,string cut),Dictionary<string,Dictionary<string,byte[]>>> actorBanks=new();
 readonly Dictionary<string,int> effectActors=new(StringComparer.Ordinal);
 internal Dictionary<string,Dictionary<string,byte[]>> TakeActorBanks(string local,string cut){
  var banks=actorBanks[(local,cut)];
  actorBanks.Remove((local,cut));
  return banks;
 }
 internal HissatsuAuthoredExport(string root,string ns){this.root=root;this.ns=ns;}
 static string AssetName(string text){using var sha=System.Security.Cryptography.SHA256.Create();return "cm"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").Substring(0,24).ToLowerInvariant();}
 static string Q(string text)=>Newtonsoft.Json.JsonConvert.ToString(text);
 static void Drain(IEnumerator task){try{while(task.MoveNext())if(task.Current is IEnumerator child)Drain(child);}finally{(task as IDisposable)?.Dispose();}}
 internal string Cut(string token,string local,string nativeEvent,string outputCut,HissatsuMotionClip clip,string slot){string result=null;Drain(CutSteps(token,local,nativeEvent,outputCut,clip,slot,value=>result=value));return result;}
 // Work on an export copy. Opponent 0 must have the same slot in every
 // cut, including those with fewer teammates than the event maximum.
 internal static void PrepareCast(MotionMakerDocument doc,int ownSeats,int clones=0){
  MotionBallSource.Restore(doc);
  if(ownSeats==0)return;
  foreach(var ball in doc.objects.Where(o=>o.kind==MotionObjectKind.Ball))ball.sourceActor="b000001_s00_p00";
  bool enemy=MotionCast.Characters(doc).Any(o=>MotionCast.Enemy(o.role));
  int copies=MotionCast.Clones(doc);
  if(!enemy&&copies==0)return;
  // Keep the copy range fixed across cuts with different numbers of players.
  int missing=ownSeats-clones-MotionCast.Own(doc);
  for(int i=0;i<missing+(enemy?clones-copies:0);i++){
   var extra=new MotionObject{kind=MotionObjectKind.Character,role=i<missing?MotionCharacterRole.Performer:MotionCharacterRole.Initiator};
   extra.Track().Put(0,new MotionKey{visible=false});doc.objects.Add(extra);
  }
 }
 internal static string SeatOptions(MotionMakerDocument doc,int ownSeats,int opponents){
  int count=MotionCast.Characters(doc).Length;
  int original=Math.Min(3,ownSeats);
  var options="";
  var hide=new List<string>();
  if(!doc.objects.Any(o=>o.kind==MotionObjectKind.Ball))hide.Add(Q("b000001_s00_p<VARIATION>"));
  if(ownSeats>0){
   var copies=Enumerable.Range(original,Math.Max(0,count-original))
    .Select(i=>"s"+i.ToString("D2")+" = "+Q("s"+(original-1).ToString("D2")));
   if(count>original)options+=", copies = { "+string.Join(", ",copies)+" }";
   for(int i=count;i<ownSeats+opponents;i++)hide.Add(Q("s"+i.ToString("D2")));
  }
  return options+(hide.Count==0?"":", hide = ["+string.Join(", ",hide)+"]");
 }
 internal IEnumerator CutSteps(string token,string local,string nativeEvent,string outputCut,HissatsuMotionClip clip,string slot,Action<string> ready,Action<float> progress=null,HissatsuEvent template=null,int ownSeats=0,int opponents=0,int clones=0){
  Loading.UpdateText("Load export clip "+outputCut);yield return null;
  var doc=(clip.hasEffects?clip.effects.motion:clip.authoredMotion).Copy();
  PrepareCast(doc,ownSeats,clones);doc.Validate();
  if(doc.lengthFrames>65535)throw new InvalidDataException("Authored clip exceeds the native 65535-frame limit.");
  string key=G4Runtime.G4TextureParser.Crc32Utf8(ns).ToString("x8")+"_"+token+"_"+outputCut;string glb="assets/anims/"+key+".glb";string path=Path.Combine(root,glb);Directory.CreateDirectory(Path.GetDirectoryName(path));var glbBytes=HissatsuGlbBuffers.Compact(HissatsuMotionGlb.Encode(doc));File.WriteAllBytes(path,glbBytes);
  actorBanks.Add((local,outputCut),HissatsuAuthoredActorBanks.Build(glbBytes,doc.lengthFrames,outputCut,doc));
  // Menu previews clone the framework-built event before runtime file serving.
  // Apply the same authored-character visibility policy at build time, so both
  // paths see the repair. Pose scale still controls authored hidden characters.
  var sourceCut=template?.Cuts.FirstOrDefault(c=>c.Name==slot);
  var commands=template?.Commands.Where(c=>c.EffectList&&sourceCut!=null&&c.Frame>=sourceCut.Start&&c.Frame<sourceCut.End).ToArray()??Array.Empty<HissatsuEvent.Command>();
  foreach(var character in doc.objects.Where(o=>o.kind==MotionObjectKind.Character)){
   int seat=MotionCast.Seat(doc,character);
   string actor="c00<TYPE><NO>_s"+seat.ToString("D2")+"_p<VARIATION>";
   if(commands.Any(c=>c.Code==0xAFE3804D&&c.Args.Length==2&&c.Text(0)==actor&&c.Number(1)==0))
    effects.Append("\n[[event_command]]\nevent = ").Append(Q(nativeEvent)).Append("\nlist = \"eff\"\ncommand = \"CMD_AFE3804D\"\ncuts = [").Append(Q(outputCut)).Append("]\nargs = [").Append(Q(actor)).Append(", 0]\nset = [").Append(Q(actor)).Append(", 1]\n");
   if(commands.Any(c=>c.Code==0xC3FB5CC5&&c.Args.Length==3&&c.Text(0)==actor&&c.Text(1)=="body_aura_the_boyon"&&c.Number(2)==0))
    effects.Append("\n[[event_command]]\nevent = ").Append(Q(nativeEvent)).Append("\nlist = \"eff\"\ncommand = \"CMD_C3FB5CC5\"\ncuts = [").Append(Q(outputCut)).Append("]\nargs = [").Append(Q(actor)).Append(", \"body_aura_the_boyon\", 0]\nset = [").Append(Q(actor)).Append(", \"body_aura_the_boyon\", 1]\n");
  }
  cameras.Append("\n[[camera]]\nevent = ").Append(Q(ns+"."+local)).Append("\ncut = ").Append(Q(outputCut)).Append("\nglb = ").Append(Q(glb)).Append("\naction = \"camera\"\n");
  if(clip.hasEffects){
   var owner=new GameObject("Authored effect export");var cameraObject=new GameObject("Authored export camera");var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;var runtime=new MotionRuntime(doc,owner.transform,camera);
   try{yield return runtime.Load(()=>false);
    var layers=doc.effects.Where(l=>!string.IsNullOrEmpty(l.part)).ToArray();
    if(doc.effects.Any(l=>l.ballAura))throw new InvalidDataException("Shared ball aura export is not supported yet.");
    void Register(string objectPath,int start,int end){
     int actorIndex=effectActors.TryGetValue(nativeEvent,out int next)?next:0;
     if(actorIndex>65535)throw new InvalidDataException("Too many effect actors in one event.");
     effectActors[nativeEvent]=actorIndex+1;string actorName="cm"+actorIndex.ToString("x4");
     effects.Append("\n[[event_effect]]\nevent = ").Append(Q(nativeEvent)).Append("\nobject = ").Append(Q(objectPath)).Append("\nactor = ").Append(Q(actorName)).Append("\ncuts = [").Append(Q(outputCut)).Append("]\noffset = ").Append(start).Append("\nuntil_cut = ").Append(Q(outputCut)).Append("\nuntil_offset = ").Append(end).Append("\nclips = { ").Append(outputCut).Append(" = \"c0100\" }\n");
    }
    var sampled=new Dictionary<string,HissatsuEffectSampling.Samples>();
    if(layers.Length>0)yield return HissatsuEffectSampling.All(layers,doc,runtime,sampled,p=>progress?.Invoke(p*.65f));
    var batchInputs=new List<HissatsuEffectBatch.Input>();
    int number=0;foreach(var layer in layers){
     string stem=AssetName(ns+"|"+key+"|"+(number++));Loading.UpdateText("Export effect "+outputCut+" / "+number+" / "+layers.Length+" / "+layer.part);yield return null;
     // The framework indexes event objects under effect/, even when a file
     // outside that subtree is present in the general game-file overlay.
     string objectPath="effect/cm/"+stem+".objbin";
     if(layer.part.StartsWith("particle:",StringComparison.Ordinal)){
      var poses=sampled[layer.id].Emitter;
      if(poses.Count!=doc.lengthFrames)throw new InvalidDataException("Missing particle samples: "+layer.part);
      for(int f=0;f<poses.Count;){
       if(!poses[f].visible){f++;continue;}
       int start=f;
       while(f<poses.Count&&poses[f].visible)f++;
       string instance=AssetName(stem+"|emitter|"+start);
       string file=HissatsuEffectAssets.WriteEmitter(root,instance,layer,doc,runtime,poses);
       Register(file,start,f);
      }
     }else if(sampled[layer.id].HaveBounds){
      // A source event can contain meshes exclusive to later cuts. Only
      // allocate a game actor for meshes visible on at least one sample.
      HissatsuEffectAssets.Write(root,stem,layer,doc,runtime,sampled[layer.id],objectPath);
      batchInputs.Add(HissatsuEffectBatch.Load(root,stem));
     }
     sampled.Remove(layer.id);
     progress?.Invoke(.65f+.35f*number/layers.Length);
     yield return null;
    }
    int batchNumber=0;
    for(int first=0;first<batchInputs.Count;){
     var batch=new List<HissatsuEffectBatch.Input>();string signature=HissatsuEffectBatch.Signature(batchInputs[first].Setup);
     while(first<batchInputs.Count&&batch.Count<8&&HissatsuEffectBatch.Signature(batchInputs[first].Setup)==signature)batch.Add(batchInputs[first++]);
     string stem=AssetName(ns+"|"+key+"|batch|"+(batchNumber++));
     string objectPath=HissatsuEffectBatch.Write(root,stem,batch);
     Register(objectPath,0,doc.lengthFrames);
     yield return null;
    }}finally{runtime.Dispose();CharacterManager.DestroyRuntimeObject(owner);CharacterManager.DestroyRuntimeObject(cameraObject);}
  }
  ready("{ glb = "+Q(glb)+", action = \"motion\", slot = "+Q(slot)+", effects = false"+SeatOptions(doc,ownSeats,opponents)+" }");
 }
 internal void Finish(StringBuilder animations){animations.Append(cameras);if(effects.Length>30){string path=Path.Combine(root,"content/effects/hissatsumaker.toml");Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,effects.ToString(),new UTF8Encoding(false));}}
}
