using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using G4Composition;
using G4Runtime;

// Only image storage is shared. Material, sampler/UV and animation identities
// remain private to each effect, including differently animated copies.
internal static class HissatsuTexturePool {
 internal sealed class Stats { internal int Before,After;internal long BytesBefore,BytesAfter; }
 sealed class Image { internal RawTexture Texture;internal byte[] Container;internal string Path; }
 static string Digest(byte[] bytes){using var sha=SHA256.Create();return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
 internal static string Signature(RawTexture texture){
  var descriptor=(byte[])texture.Descriptor.Clone();
  // These are storage offsets and byte counts, not image interpretation.
  Array.Clear(descriptor,4,8);
  return Digest(descriptor.Concat(texture.Dds).ToArray());
 }
 internal static Stats Write(string root,string modNamespace){
  root=Path.GetFullPath(root);string directory=Path.GetFullPath(Path.Combine(root,"data/dx11/effect/event/cm"));var stats=new Stats();if(!Directory.Exists(directory))return stats;
  var files=Directory.GetFiles(directory,"*.g4tx",SearchOption.AllDirectories).Select(Path.GetFullPath).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
  var images=new Dictionary<string,Image>(StringComparer.Ordinal);var names=new Dictionary<uint,Image>();var hashes=new Dictionary<uint,string>();
  foreach(string path in files){
   var container=File.ReadAllBytes(path);stats.BytesBefore+=container.Length;stats.Before++;
   foreach(var texture in RawTexture.Read(container,path)){
    string signature=Signature(texture);
    if(!images.TryGetValue(signature,out var image)){
     string name="cmt_"+Digest(Encoding.UTF8.GetBytes(modNamespace+"|"+signature)).Substring(0,32);uint hash=G4TextureParser.Crc32(name);
     if(hashes.TryGetValue(hash,out var other)&&other!=signature)throw new InvalidDataException("Shared effect texture hash collision.");hashes[hash]=signature;
     image=new Image{Texture=new RawTexture{Name=name,Hash=hash,Descriptor=(byte[])texture.Descriptor.Clone(),Dds=texture.Dds},Container=container,Path="effect/event/cm/textures/"+name+".g4tx"};images.Add(signature,image);
    }
    if(names.TryGetValue(texture.Hash,out var previous)&&previous!=image)throw new InvalidDataException("One effect texture identity has different images.");names[texture.Hash]=image;
   }
  }
  if(files.Length==0)return stats;
  // Prepare and validate all rewrites before removing any original container.
  var pending=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
  foreach(var image in images.Values){var bytes=RawTexture.WriteNativeLayout(image.Container,image.Container,new[]{image.Texture});pending.Add(Path.GetFullPath(Path.Combine(root,"data/dx11",image.Path)),bytes);stats.After++;stats.BytesAfter+=bytes.Length;}
  string models=Path.Combine(root,"data/common/effect/event/cm");
  foreach(string path in Directory.Exists(models)?Directory.GetFiles(models,"*.g4pkm",SearchOption.AllDirectories):Array.Empty<string>()){
   var blocks=G4AnimationBank.Package(File.ReadAllBytes(path),path);if(!blocks.TryGetValue("G4MD",out var md))continue;
   var reader=new G4ModelParser.Binary(md,path);int table=reader.U16(10)*4+reader.U16(0x76)*4;
   for(int i=0;i<reader.U8(0x27);i++){int at=table+i*4;if(names.TryGetValue(reader.U32(at),out var image))BitConverter.GetBytes(image.Texture.Hash).CopyTo(md,at);}
   blocks["G4MD"]=md;pending.Add(path,HissatsuAnimationWriter.Package(blocks,Path.GetFileNameWithoutExtension(path)));
  }
  string objects=Path.Combine(root,"data/common/effect/cm");
  foreach(string path in Directory.Exists(objects)?Directory.GetFiles(objects,"*.objbin",SearchOption.AllDirectories):Array.Empty<string>()){
   var setup=CfgTable.Read(File.ReadAllBytes(path),path);var old=setup.Rows.Where(r=>r.Name=="SETUP_PARAM"&&r.Values.Length>1&&r.Text(0)=="Texture").ToArray();var replacements=new List<CfgTable.Row>();var used=new HashSet<string>(StringComparer.Ordinal);
   foreach(var row in old){
    string relative=row.Text(1).Replace("#/","").Replace('\\','/');string source=Path.GetFullPath(Path.Combine(root,"data/dx11",relative));
    if(!files.Contains(source,StringComparer.OrdinalIgnoreCase))continue;
    foreach(var texture in RawTexture.Read(File.ReadAllBytes(source),source)){
     var image=names[texture.Hash];if(!used.Add(image.Path))continue;var copy=row.Clone();copy.Values[1]="#/"+image.Path;replacements.Add(copy);
    }
    setup.Rows.Remove(row);
   }
   int end=setup.Rows.FindIndex(r=>r.Name=="SETUP_END");if(end<0)throw new InvalidDataException("Effect setup has no SETUP_END.");setup.Rows.InsertRange(end,replacements);pending.Add(path,setup.Write());
  }
  foreach(var file in pending){Directory.CreateDirectory(Path.GetDirectoryName(file.Key));File.WriteAllBytes(file.Key,file.Value);}
  foreach(string file in files)if(!pending.ContainsKey(file))File.Delete(file);
  return stats;
 }
}
