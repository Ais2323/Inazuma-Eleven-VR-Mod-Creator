using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Share byte-identical buffer views without removing channels, resampling,
// dropping identity transforms, or changing accessor counts/frame timing.
internal static class HissatsuGlbBuffers {
 internal static byte[] Compact(byte[] source){
  if(source.Length<28||BitConverter.ToUInt32(source,0)!=0x46546c67||BitConverter.ToInt32(source,4)!=2||BitConverter.ToInt32(source,8)!=source.Length||BitConverter.ToUInt32(source,16)!=0x4e4f534a)throw new InvalidDataException("Invalid authored GLB.");
  int jsonLength=BitConverter.ToInt32(source,12),binary=checked(28+jsonLength);
  if(jsonLength<0||binary>source.Length||BitConverter.ToUInt32(source,binary-4)!=0x004e4942||BitConverter.ToInt32(source,binary-8)!=source.Length-binary)throw new InvalidDataException("Invalid authored GLB chunks.");
  using var reader=new JsonTextReader(new StringReader(Encoding.UTF8.GetString(source,20,jsonLength))){DateParseHandling=DateParseHandling.None};var json=JObject.Load(reader);
  if(!(json["buffers"] is JArray buffers)||buffers.Count!=1||buffers[0]["uri"]!=null||!(json["bufferViews"] is JArray views))throw new InvalidDataException("Expected one embedded authored GLB buffer.");
  int length=(int)buffers[0]["byteLength"];if(length<0||length>source.Length-binary)throw new InvalidDataException("GLB buffer outside binary chunk.");
  var entries=new Dictionary<string,(int source,int output,int length)>();using var data=new MemoryStream();using var sha=SHA256.Create();
  foreach(var view in views){
   int offset=(int?)view["byteOffset"]??0,count=(int)view["byteLength"];
   if((int)view["buffer"]!=0||offset<0||count<=0||offset+(long)count>length)throw new InvalidDataException("GLB buffer view outside buffer.");
   string hash=BitConverter.ToString(sha.ComputeHash(source,binary+offset,count));
   if(entries.TryGetValue(hash,out var previous)){
    if(count!=previous.length||!Enumerable.Range(0,count).All(i=>source[binary+offset+i]==source[binary+previous.source+i]))throw new InvalidDataException("GLB buffer digest collision.");
    view["byteOffset"]=previous.output;
   }else{
    while(data.Position%4!=0)data.WriteByte(0);int at=checked((int)data.Position);data.Write(source,binary+offset,count);entries.Add(hash,(offset,at,count));view["byteOffset"]=at;
   }
  }
  // Avoid rewriting files that have no storage savings.
  if(data.Length>=length)return source;
  buffers[0]["byteLength"]=data.Length;byte[] text=Encoding.UTF8.GetBytes(json.ToString(Formatting.None));int textSize=checked((text.Length+3)&~3),dataSize=checked(((int)data.Length+3)&~3);
  using var output=new MemoryStream();using var writer=new BinaryWriter(output);writer.Write(0x46546c67);writer.Write(2);writer.Write(checked(28+textSize+dataSize));writer.Write(textSize);writer.Write(0x4e4f534a);writer.Write(text);for(int i=text.Length;i<textSize;i++)writer.Write((byte)32);writer.Write(dataSize);writer.Write(0x004e4942);writer.Write(data.ToArray());for(int i=(int)data.Length;i<dataSize;i++)writer.Write((byte)0);return output.ToArray();
 }
}
