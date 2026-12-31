using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

// Save one copy per imported image across every clip in a document. Runtime
// objects stay self-contained for copy/undo and moving clips between documents.
internal static class ImportedImageLibrary {
 static JObject Parse(string json){using var text=new StringReader(json);using var reader=new JsonTextReader(text){DateParseHandling=DateParseHandling.None,MaxDepth=256};return JObject.Load(reader);}
 static string Id(byte[] bytes){using var sha=SHA256.Create();return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
 internal static string Reuse(IEnumerable<string> existing,byte[] bytes){string value=Convert.ToBase64String(bytes);return existing.FirstOrDefault(s=>string.Equals(s,value,StringComparison.Ordinal))??value;}
 internal static string Reuse(MotionMakerDocument doc,byte[] bytes)=>Reuse(doc.effects.SelectMany(e=>e.textures).Select(t=>t.bytesBase64),bytes);
 internal static string Serialize(object document)=>Pack(MotionArchive.Save(document));
 internal static T Deserialize<T>(string json)=>MotionArchive.Load<T>(Unpack(json));
 internal static string Pack(string json){
  if(json.IndexOf("\"bytesBase64\"",StringComparison.Ordinal)<0&&json.IndexOf("\"telopPng\"",StringComparison.Ordinal)<0)return json;
  var root=Parse(json);var entries=new SortedDictionary<string,string>(StringComparer.Ordinal);
  foreach(var obj in root.DescendantsAndSelf().OfType<JObject>().ToArray()){
   string field=obj["slot"]!=null&&obj["extension"]!=null?"bytesBase64":obj["locale"]!=null?"telopPng":null;if(field==null)continue;
   string value=(string)obj[field];if(string.IsNullOrEmpty(value))continue;
   byte[] bytes=Convert.FromBase64String(value);string id=Id(bytes);entries[id]=Convert.ToBase64String(bytes);obj[field]="";obj[field=="telopPng"?"telopImageResource":"imageResource"]=id;
  }
  if(entries.Count>0)root["imageResources"]=new JObject{["version"]=1,["images"]=new JArray(entries.Select(p=>new JObject{["id"]=p.Key,["bytesBase64"]=p.Value}))};
  return root.ToString(Formatting.None);
 }
 internal static string Unpack(string json){
  if(json.IndexOf("\"imageResources\"",StringComparison.Ordinal)<0&&json.IndexOf("\"imageResource\"",StringComparison.Ordinal)<0&&json.IndexOf("\"telopImageResource\"",StringComparison.Ordinal)<0)return json;
  var root=Parse(json);var library=root["imageResources"] as JObject;
  if(library==null){if(root["imageResources"]!=null||root.Descendants().OfType<JProperty>().Any(p=>p.Name=="imageResource"||p.Name=="telopImageResource"))throw new InvalidDataException("Missing imported image library.");return json;}
  if((int?)library["version"]!=1||!(library["images"] is JArray images))throw new InvalidDataException("Unsupported imported image library.");
  var entries=new Dictionary<string,string>(StringComparer.Ordinal);
  foreach(var image in images){string id=(string)image["id"],value=(string)image["bytesBase64"];if(string.IsNullOrEmpty(id)||string.IsNullOrEmpty(value)||Id(Convert.FromBase64String(value))!=id||entries.ContainsKey(id))throw new InvalidDataException("Invalid imported image library entry.");entries.Add(id,value);}
  root.Remove("imageResources");
  foreach(var obj in root.DescendantsAndSelf().OfType<JObject>().ToArray())foreach(string reference in new[]{"imageResource","telopImageResource"}){
   string id=(string)obj[reference];if(string.IsNullOrEmpty(id))continue;if(!entries.TryGetValue(id,out string value))throw new InvalidDataException("Missing imported image: "+id);
   obj[reference=="imageResource"?"bytesBase64":"telopPng"]=value;obj.Remove(reference);
  }
  return root.ToString(Formatting.None);
 }
}
