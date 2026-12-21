using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using G4Runtime;using Newtonsoft.Json.Linq;using UnityEngine;

// Serve the complete authored local pose, including held identity scales. The
// framework's GLB importer can omit those and leave a slot's old pose channels.
internal static class HissatsuAuthoredActorBanks {
 internal static Dictionary<string,string> Write(byte[] glb,int frames,string cut,string root,string key,MotionMakerDocument doc){
  int jsonSize=BitConverter.ToInt32(glb,12),binary=28+jsonSize;
  var json=JObject.Parse(Encoding.UTF8.GetString(glb,20,jsonSize));var nodes=(JArray)json["nodes"];
  var action=json["animations"].First(a=>(string)a["name"]=="motion");
  var channels=action["channels"].ToDictionary(c=>((int)c["target"]["node"],(string)c["target"]["path"]),c=>c);
  float[] Values(int node,string path,int components){
   var channel=channels[(node,path)];var sampler=action["samplers"][(int)channel["sampler"]];var accessor=json["accessors"][(int)sampler["output"]];var view=json["bufferViews"][(int)accessor["bufferView"]];
   if((int)accessor["count"]!=frames)throw new InvalidDataException("Authored actor sample count differs from its cut.");
   int start=binary+(view.Value<int?>("byteOffset")??0);
   start+=accessor.Value<int?>("byteOffset")??0;var values=new float[frames*components];Buffer.BlockCopy(glb,start,values,0,values.Length*4);return values;
  }
  var result=new Dictionary<string,string>();
  foreach(var skin in json["skins"].Where(s=>((string)s["name"]).StartsWith("c000",StringComparison.Ordinal))){
   string actor=(string)skin["name"];var tracks=new List<G4AnimationBank.Track>();
   foreach(int node in skin["joints"].Select(j=>(int)j)){
    string name=(string)nodes[node]["name"],bone=name.Substring(name.IndexOf('|')+1);
    if(bone=="boundingBox")continue;
    var position=Values(node,"translation",3);var rotation=Values(node,"rotation",4);var scale=Values(node,"scale",3);var track=new G4AnimationBank.Track{Target=G4TextureParser.Crc32(bone)};
    G4AnimationBank.Curve Curve(int type,Func<int,Vector4> sample){
     var values=Enumerable.Range(0,frames).Select(sample).ToArray();bool held=values.All(v=>v.Equals(values[0]));
     return new G4AnimationBank.Curve{Type=type,Frames=held?new ushort[]{0}:Enumerable.Range(0,frames).Select(f=>(ushort)f).ToArray(),Values=held?new[]{values[0]}:values};
    }
    for(int axis=0;axis<3;axis++){int a=axis;track.Curves.Add(Curve(1+a,f=>new Vector4(scale[f*3+a],0,0,0)));track.Curves.Add(Curve(10+a,f=>new Vector4(position[f*3+a],0,0,0)));}
    track.Curves.Add(Curve(9,f=>new Vector4(rotation[f*4],rotation[f*4+1],rotation[f*4+2],rotation[f*4+3])));tracks.Add(track);
   }
   string relative="event/cm_authored_banks/"+key+"/"+actor+"_"+cut+".g4pk";var bank=HissatsuAnimationWriter.Bank("G4MT",cut,frames,tracks);
   var character=MotionCast.Characters(doc)[int.Parse(System.Text.RegularExpressions.Regex.Match(actor,@"_s(\d{2})_").Groups[1].Value)];int family=actor[4]-'0';
   string path=Path.Combine(root,"data/common",relative);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,HissatsuAnimationWriter.Package(new Dictionary<string,byte[]>{{"G4MT",bank},{"G4MA",MotionExpressions.Bank(MotionBodyVariants.ForExport(character,family),frames,cut)}},actor));result.Add(actor,"data/common/"+relative);
  }
  return result;
 }
}
