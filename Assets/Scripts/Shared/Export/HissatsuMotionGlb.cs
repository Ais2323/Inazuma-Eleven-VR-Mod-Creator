using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using Newtonsoft.Json.Linq;using UnityEngine;

// VRFW.anim/2 consumes actor|bone channels and a separate camera action.
internal static class HissatsuMotionGlb {
 internal static byte[] BallVisibility(int frames,string cut){
  string path=Path.Combine(DumpDataManager.CommonPath,"chr/b000001/b000001.g4pkm");
  var blocks=G4Runtime.G4AnimationBank.Package(File.ReadAllBytes(path),path);
  var md=new G4Runtime.G4ModelParser.Binary(blocks["G4MD"],"Authored ball visibility");
  int bias=md.U16(10)*4,hashes=bias+md.U16(0x70)*4;
  var tracks=new List<G4Runtime.G4AnimationBank.Track>();
  for(int i=0;i<md.U16(0x20);i++){
   var track=new G4Runtime.G4AnimationBank.Track{Target=md.U32(hashes+i*4)};
   track.Curves.Add(new G4Runtime.G4AnimationBank.Curve{Type=15,Step=true,Frames=new ushort[]{0},Values=new[]{Vector4.one}});tracks.Add(track);
  }
  return HissatsuAnimationWriter.Bank("G4VS",cut,frames,tracks);
 }
 // The framework can omit identity GLB scale channels. Native playback retains
 // the previous cut's value for an omitted channel (the Q-defense opening sets
 // c_c_1_0/c_add_1_0 to 2). Keep a complete authored ball bank for runtime serving.
 internal static byte[] BallBank(MotionObject obj,int frames,string cut){
  string path=Path.Combine(DumpDataManager.CommonPath,"chr/b000001/b000001.g4pkm");
  var blocks=G4Runtime.G4AnimationBank.Package(File.ReadAllBytes(path),path);
  var rig=G4Composition.G4Skeleton.Read(blocks["G4SK"],path,"Authored ball export");
  var actor=new HissatsuActor("Ball export rest",rig,null,true);
  try{
   var rest=actor.RestLocalPose();var tracks=new List<G4Runtime.G4AnimationBank.Track>();
   for(int i=0;i<rig.Names.Length;i++){
    int bone=i;bool top=rig.Parents[i]>=rig.Names.Length||rig.Parents[i]==i;
    MotionKey Sample(int frame){
     var k=obj.bones.Any(b=>b.name==rig.Names[bone])?obj.Pose(rig.Names[bone],frame):rest[bone].Copy();
     if(top){var world=obj.Pose("",frame);var m=Matrix4x4.TRS(world.position,world.rotation,world.scale)*Matrix4x4.TRS(k.position,k.rotation,k.scale);k.position=m.GetColumn(3);k.rotation=m.rotation;k.scale=m.lossyScale;k.visible&=world.visible;}
     return k;
    }
    var samples=Enumerable.Range(0,frames).Select(Sample).ToArray();
    var track=new G4Runtime.G4AnimationBank.Track{Target=rig.Hashes[i]};
    for(int axis=0;axis<3;axis++){int a=axis;
     track.Curves.Add(HissatsuEffectAssets.Curve(1+a,frames,f=>new Vector4(samples[f].visible?samples[f].scale[a]:0,0,0,0)));
     track.Curves.Add(HissatsuEffectAssets.Curve(10+a,frames,f=>new Vector4(samples[f].position[a]*(a==2?-1:1),0,0,0)));
    }
    Quaternion previous=Quaternion.identity;var rotations=new Vector4[frames];
    for(int f=0;f<frames;f++){var r=samples[f].rotation;var q=new Quaternion(-r.x,-r.y,r.z,r.w).normalized;if(f>0&&Quaternion.Dot(previous,q)<0)q=new Quaternion(-q.x,-q.y,-q.z,-q.w);previous=q;rotations[f]=new Vector4(q.x,q.y,q.z,q.w);}
    track.Curves.Add(HissatsuEffectAssets.Curve(9,frames,f=>rotations[f]));tracks.Add(track);
   }
   return HissatsuAnimationWriter.Bank("G4MT",cut,frames,tracks);
  }finally{CharacterManager.DestroyRuntimeObject(actor.Root);}
 }
 internal static byte[] Encode(MotionMakerDocument doc){
  doc.Validate();var nodes=new JArray();var roots=new JArray();var views=new JArray();var accessors=new JArray();var channels=new JArray();var samplers=new JArray();var skins=new JArray();var cameraChannels=new JArray();var cameraSamplers=new JArray();using var bin=new MemoryStream();using var writer=new BinaryWriter(bin);
  int Data(float[] values,int components){while(bin.Position%4!=0)writer.Write((byte)0);int offset=(int)bin.Position;foreach(float value in values){if(float.IsNaN(value)||float.IsInfinity(value))throw new InvalidDataException("Non-finite motion sample.");writer.Write(value);}int view=views.Count;views.Add(new JObject{["buffer"]=0,["byteOffset"]=offset,["byteLength"]=values.Length*4});int id=accessors.Count;var a=new JObject{["bufferView"]=view,["componentType"]=5126,["count"]=values.Length/components,["type"]=components==1?"SCALAR":"VEC"+components};if(components==1){a["min"]=new JArray(values.Min());a["max"]=new JArray(values.Max());}accessors.Add(a);return id;}
  int time=Data(Enumerable.Range(0,doc.lengthFrames).Select(f=>f/60f).ToArray(),1);
  void Channel(int node,string path,float[] values,int size,bool camera=false){var ss=camera?cameraSamplers:samplers;var cs=camera?cameraChannels:channels;int at=ss.Count;ss.Add(new JObject{["input"]=time,["output"]=Data(values,size),["interpolation"]="LINEAR"});cs.Add(new JObject{["sampler"]=at,["target"]=new JObject{["node"]=node,["path"]=path}});}
  void Pose(int node,Func<int,MotionKey> sample,bool camera=false){var p=new List<float>();var q=new List<float>();var s=new List<float>();Quaternion previous=Quaternion.identity;for(int f=0;f<doc.lengthFrames;f++){var k=sample(f);p.AddRange(new[]{k.position.x,k.position.y,-k.position.z});var r=new Quaternion(-k.rotation.x,-k.rotation.y,k.rotation.z,k.rotation.w).normalized;if(f>0&&Quaternion.Dot(previous,r)<0)r=new Quaternion(-r.x,-r.y,-r.z,-r.w);previous=r;q.AddRange(new[]{r.x,r.y,r.z,r.w});s.AddRange(k.visible?new[]{k.scale.x,k.scale.y,k.scale.z}:new[]{0f,0f,0f});}Channel(node,"translation",p.ToArray(),3,camera);Channel(node,"rotation",q.ToArray(),4,camera);if(!camera)Channel(node,"scale",s.ToArray(),3);}
  // GLB channel names select the native body family. Emit every family so
  // the move also works when the actual player differs from the demo body.
  var restCache=new Dictionary<string,Dictionary<string,MotionKey>>();var rigs=new Dictionary<string,G4Composition.G4Skeleton>();
  Dictionary<string,MotionKey> Rest(string family){
   if(restCache.TryGetValue(family,out var found))return found;
   string path=Path.Combine(DumpDataManager.CommonPath,"chr",family,family+".g4sk");
   var rig=G4Composition.G4Skeleton.Read(File.ReadAllBytes(path),path,"Motion export body");
   rigs[family]=rig;var actor=new HissatsuActor("Export rest",rig,null,true);
   try{var pose=actor.RestLocalPose();return restCache[family]=rig.Names.Select((name,i)=>(name,pose:pose[i])).ToDictionary(v=>v.name,v=>v.pose);}finally{CharacterManager.DestroyRuntimeObject(actor.Root);}
  }
  void Actor(string actor,MotionObject obj,Dictionary<string,MotionKey> target=null){
   var bones=obj.bones;
   if(target!=null){var rig=rigs[actor.Split('_')[0]];bones=rig.Names.Select((name,i)=>new MotionBone{name=name,parent=rig.Parents[i]>=rig.Names.Length||rig.Parents[i]==i?-1:rig.Parents[i],rest=target[name]}).ToList();}
   int root=nodes.Count;nodes.Add(new JObject{["name"]=actor,["extras"]=new JObject{["actor"]=actor},["children"]=new JArray()});roots.Add(root);int start=nodes.Count;
   foreach(var bone in bones)nodes.Add(new JObject{["name"]=actor+"|"+bone.name,["extras"]=new JObject{["joint"]=bone.name},["children"]=new JArray()});
   skins.Add(new JObject{["name"]=actor,["skeleton"]=start,["joints"]=new JArray(Enumerable.Range(start,bones.Count))});
   for(int i=0;i<bones.Count;i++){
    var bone=bones[i];bool top=bone.parent<0||bone.parent>=bones.Count||bone.parent==i;
    ((JArray)nodes[top?root:start+bone.parent]["children"]).Add(start+i);
    MotionKey Local(MotionBone item,int f){
     var sourceBone=obj.bones.FirstOrDefault(b=>b.name==item.name);var k=sourceBone==null?item.rest.Copy():obj.Pose(item.name,f);
     if(target!=null&&target.TryGetValue(item.name,out var rest)){
      var original=sourceBone?.rest??item.rest;float ratio=original.position.magnitude>1e-6f?rest.position.magnitude/original.position.magnitude:1;
      k.position=rest.position+(k.position-original.position)*ratio;
      k.rotation=rest.rotation*Quaternion.Inverse(original.rotation)*k.rotation;
      for(int axis=0;axis<3;axis++)if(Mathf.Abs(original.scale[axis])>1e-6f)k.scale[axis]*=rest.scale[axis]/original.scale[axis];
     }return k;
    }
    Pose(start+i,f=>{
     var k=Local(bone,f);bool character=actor.StartsWith("c000",StringComparison.Ordinal);
     // Native character output/global bones remain scene anchors. The editor's
     // object placement is visual motion, not a new match-unit world position.
     // Put it on the pelvis branch, as native goalkeeper clips do, so playback
     // does not hand a 44m output transform back to the match after the cut-in.
     if(character&&bone.name!="c_c_1_0"||!character&&!top)return k;
     var world=obj.Pose("",f);var placement=Matrix4x4.TRS(world.position,world.rotation,world.scale);
     var basis=Matrix4x4.identity;
     if(character){var ancestors=new Stack<int>();int parent=bone.parent;while(parent>=0&&parent<bones.Count){ancestors.Push(parent);int next=bones[parent].parent;if(next==parent)break;parent=next;}foreach(int index in ancestors){var p=Local(bones[index],f);basis*=Matrix4x4.TRS(p.position,p.rotation,p.scale);}}
     var m=basis.inverse*placement*basis*Matrix4x4.TRS(k.position,k.rotation,k.scale);
     k.position=m.GetColumn(3);k.rotation=m.rotation;k.scale=m.lossyScale;k.visible&=world.visible;return k;
    });
   }
  }
  int partner=1;var used=new HashSet<string>();
  foreach(var sourceObject in doc.objects.Where(o=>o.kind==MotionObjectKind.Character||o.kind==MotionObjectKind.Ball)){
   // Filling a newly added object's native rig must not mutate the save or
   // alter the authored-scene fingerprint during export.
   var obj=sourceObject.bones.Count==0?JsonUtility.FromJson<MotionObject>(JsonUtility.ToJson(sourceObject)):sourceObject;
   bool ball=obj.kind==MotionObjectKind.Ball;string actor=ball?(string.IsNullOrEmpty(obj.sourceActor)?"b000001_s00_p00":obj.sourceActor):"c000101_s"+(obj.role==MotionCharacterRole.Initiator?0:partner++).ToString("D2")+"_p00";
   if(!used.Add(actor))throw new InvalidDataException("Duplicate native motion actor: "+actor);
   if(obj.bones.Count==0){var owner=new GameObject("Motion export rig");try{
    var native=ball?HissatsuActor.Resource("ball","chr/b000001/b000001.g4pkm",owner.transform,true):HissatsuActor.Demo("character",owner.transform,obj.characterId);
    var rest=native.RestLocalPose();for(int i=0;i<rest.Length;i++)obj.bones.Add(new MotionBone{name=native.Rig.Names[i],parent=native.Rig.Parents[i]>=rest.Length||native.Rig.Parents[i]==i?-1:native.Rig.Parents[i],rest=rest[i]});
   }finally{CharacterManager.DestroyRuntimeObject(owner);}}
   if(ball)Actor(actor,obj);else{
    var match=System.Text.RegularExpressions.Regex.Match(actor,@"^c000[1-4]01(_s\d{2}_p\d{2})$");
    if(!match.Success)throw new InvalidDataException("Unsupported character animation actor: "+actor);
    for(int family=1;family<=4;family++){string prefix="c000"+family+"01";Actor(prefix+match.Groups[1].Value,MotionBodyVariants.ForExport(obj,family),Rest(prefix));}
   }
  }
  // Authored poses and effect placements are already in world space. Neutralize
  // the template's animated point anchors to avoid applying their offset twice.
  var pointOwner=new GameObject("Export anchors");try{
   foreach(string name in new[]{"point_eff","point_s00","point_s90"}){
    string kind=name=="point_eff"?"point_eff":"point";
    var point=HissatsuActor.Resource(name,"event/ev_point/"+kind+"/"+kind+".g4sk",pointOwner.transform);var rest=point.RestLocalPose();
    var obj=new MotionObject();for(int i=0;i<rest.Length;i++)obj.bones.Add(new MotionBone{name=point.Rig.Names[i],parent=point.Rig.Parents[i]>=rest.Length||point.Rig.Parents[i]==i?-1:point.Rig.Parents[i],rest=rest[i]});Actor(name,obj);
   }
  }finally{CharacterManager.DestroyRuntimeObject(pointOwner);}
  var cameraObject=doc.objects.First(o=>o.kind==MotionObjectKind.Camera);int cameraNode=nodes.Count;nodes.Add(new JObject{["name"]="Camera",["camera"]=0});roots.Add(cameraNode);Pose(cameraNode,f=>cameraObject.Pose("",f),true);var fov=new JArray();for(int f=0;f<doc.lengthFrames;f++)fov.Add(new JArray(f/60f,cameraObject.Pose("",f).fov*Mathf.Deg2Rad));
  var json=new JObject{["asset"]=new JObject{["version"]="2.0",["generator"]="CharMaker"},["scene"]=0,["scenes"]=new JArray(new JObject{["nodes"]=roots}),["nodes"]=nodes,["skins"]=skins,["cameras"]=new JArray(new JObject{["type"]="perspective",["perspective"]=new JObject{["yfov"]=cameraObject.Pose("",0).fov*Mathf.Deg2Rad,["znear"]=cameraObject.nearClip,["zfar"]=cameraObject.farClip}}),["buffers"]=new JArray(new JObject{["byteLength"]=(int)bin.Length}),["bufferViews"]=views,["accessors"]=accessors,["animations"]=new JArray(new JObject{["name"]="motion",["extras"]=new JObject{["actors"]=new JArray(roots.Select(r=>(string)nodes[(int)r]["name"]).Where(n=>n!="Camera")),["flags"]=0,["fps"]=60,["start"]=0,["end"]=doc.lengthFrames-1},["channels"]=channels,["samplers"]=samplers},new JObject{["name"]="camera",["extras"]=new JObject{["fps"]=60,["start"]=0,["end"]=doc.lengthFrames-1,["fovKeys"]=fov},["channels"]=cameraChannels,["samplers"]=cameraSamplers})};
  byte[] text=Encoding.UTF8.GetBytes(json.ToString(Newtonsoft.Json.Formatting.None));int textSize=(text.Length+3)&~3,binSize=((int)bin.Length+3)&~3;using var output=new MemoryStream();using var glb=new BinaryWriter(output);glb.Write(0x46546c67);glb.Write(2);glb.Write(12+8+textSize+8+binSize);glb.Write(textSize);glb.Write(0x4e4f534a);glb.Write(text);for(int i=text.Length;i<textSize;i++)glb.Write((byte)32);glb.Write(binSize);glb.Write(0x004e4942);glb.Write(bin.ToArray());for(int i=(int)bin.Length;i<binSize;i++)glb.Write((byte)0);return output.ToArray();
 }
}
