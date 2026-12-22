using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using G4Composition;using G4Runtime;using UnityEngine;

// Batch independently animated effect meshes, not their transforms: each source
// retains a private bone namespace and all its original material/UV channels.
internal static class HissatsuEffectBatch {
 internal sealed class Input { internal string Stem;internal Dictionary<string,byte[]> Blocks;internal byte[] Geometry;internal CfgTable Setup; }
 internal sealed class Result { internal Dictionary<string,byte[]> Blocks;internal byte[] Geometry;internal CfgTable Setup; }
 static ushort U(byte[] b,int p)=>BitConverter.ToUInt16(b,p);
 static void Short(byte[] b,int p,int v)=>BitConverter.GetBytes(checked((ushort)v)).CopyTo(b,p);
 static void Int(byte[] b,int p,int v)=>BitConverter.GetBytes(v).CopyTo(b,p);
 static byte[] Pack(IEnumerable<uint> v)=>v.SelectMany(BitConverter.GetBytes).ToArray();
 static byte[] Shorts(IEnumerable<int> v)=>v.SelectMany(x=>BitConverter.GetBytes(checked((ushort)x))).ToArray();
 static byte[] Names(IEnumerable<string> v){var names=v.ToArray();using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write(new byte[names.Length*2]);for(int i=0;i<names.Length;i++){long p=s.Position;s.Position=i*2;w.Write(checked((ushort)p));s.Position=p;w.Write(Encoding.ASCII.GetBytes(names[i]));w.Write((byte)0);}return s.ToArray();}
 static bool Resource(CfgTable.Row r)=>r.Name=="SETUP_PARAM"&&r.Values.Length>1&&(r.Text(0)=="Skeleton"||r.Text(0)=="Anime"||r.Text(0)=="Texture");
 internal static string Signature(CfgTable setup)=>string.Join("\n",setup.Rows.Where(r=>r.Name!="OBJ_BGN"&&!Resource(r)).Select(r=>r.Name+":"+Newtonsoft.Json.JsonConvert.SerializeObject(r.Values)));
 internal static Input Load(string root,string stem){string path=Path.Combine(root,"data/common/effect/event/cm",stem,stem+".g4pkm");return new Input{Stem=stem,Blocks=G4AnimationBank.Package(File.ReadAllBytes(path),path),Geometry=File.ReadAllBytes(Path.ChangeExtension(path,".g4mg")),Setup=CfgTable.Read(File.ReadAllBytes(Path.Combine(root,"data/common/effect/cm",stem+".objbin")),stem)};}
 // Mesh batches have a new skeleton and namespace. The original object's
 // point lights share its parameter table and reference the old bone IDs.
 // Do not instantiate a second set of scene lights on every mesh batch.
 internal static void StripSourceLights(CfgTable setup){
  for(int i=setup.Rows.Count-1;i>=0;i--){
   var row=setup.Rows[i];
   if(row.Name!="PROP_INFO_BGN")continue;
   string type=row.Text(0);
   if(type!="CCustomParamRefBone"&&type!="CCustomPointLight")continue;
   int end=setup.Rows.FindIndex(i+1,r=>r.Name=="PROP_INFO_END");
   if(end<0)throw new InvalidDataException("Incomplete effect property: "+type);
   setup.Rows.RemoveRange(i,end-i+1);
  }
 }
 internal static Result Build(IReadOnlyList<Input> inputs,string stem){
  if(inputs.Count<1||inputs.Count>8)throw new InvalidDataException("Effect batch must contain 1..8 meshes.");
  if(inputs.Any(s=>Signature(s.Setup)!=Signature(inputs[0].Setup)))throw new InvalidDataException("Incompatible effect setup in batch.");
  var rigs=inputs.Select(s=>G4Skeleton.Read(s.Blocks["G4SK"],s.Stem,"")).ToArray();
  var boneNames=new List<string>{stem+"_root"};var boneMaps=new List<Dictionary<uint,uint>>();var boneOffsets=new List<int>();
  for(int i=0;i<inputs.Count;i++){
   boneOffsets.Add(boneNames.Count);var map=new Dictionary<uint,uint>();
   for(int j=0;j<rigs[i].Names.Length;j++){string name="p"+i+"_"+rigs[i].Names[j];boneNames.Add(name);map.Add(rigs[i].Hashes[j],G4TextureParser.Crc32(name));}boneMaps.Add(map);
  }
  var boneHashes=boneNames.Select(G4TextureParser.Crc32).ToArray();if(boneHashes.Distinct().Count()!=boneHashes.Length)throw new InvalidDataException("Effect batch bone hash collision.");
  var boneIds=boneHashes.Select((hash,index)=>(hash,index)).ToDictionary(v=>v.hash,v=>v.index);
  var meshes=new List<byte[]>();var meshNames=new List<string>();var materials=new List<byte[]>();var matNames=new List<string>();var layouts=new List<byte[]>();
  var colors=new List<byte>();var parameters=new List<byte>();var states=new List<byte>();var references=new List<byte>();var samplers=new List<byte>();var uv=new List<byte>();var uvExtra=new List<byte>();
  var textures=new List<uint>();var shaders=new List<uint>();var uvHashes=new List<uint>();var palette=new List<int>();
  var vertices=new List<byte[]>();var indices=new List<byte[]>();var tracks=new Dictionary<string,List<G4AnimationBank.Track>>();
  int frames=-1;Vector3 min=Vector3.positiveInfinity,max=Vector3.negativeInfinity;
  for(int input=0;input<inputs.Count;input++){
   var source=inputs[input];byte[] md=source.Blocks["G4MD"];var b=new G4ModelParser.Binary(md,source.Stem);int bias=b.U16(10)*4;
   if(b.U16(4)!=0xa0||bias!=0xa0||b.U16(6)!=0x68||b.U16(8)!=0||Enumerable.Range(0,10).Any(i=>b.U16(0x8c+i*2)!=0))throw new InvalidDataException("Unsupported effect mesh batch layout.");
   int Section(int field)=>bias+b.U16(field)*4;
   byte[] Slice(int at,int size){b.Range(at,size);return md.Skip(at).Take(size).ToArray();}
   var active=Enumerable.Range(0,b.U16(0x20)).Where(i=>b.Int(b.U16(4)+i*0x50+8)>0).ToArray();if(active.Length!=1)throw new InvalidDataException("Expected one active effect mesh.");
   int slot=active[0],at=b.U16(4)+slot*0x50,material=b.U8(at+0x43),record=Section(0x64)+material*16;
   string Name(int field,int id){int names=Section(field);return b.Text(names+b.U16(names+id*2));}
   meshNames.Add(Name(0x84,slot));matNames.Add(Name(0x86,material));
   for(int axis=0;axis<3;axis++){min[axis]=Math.Min(min[axis],b.F32(0x30+axis*4));max[axis]=Math.Max(max[axis],b.F32(0x3c+axis*4));}
   var mesh=Slice(at,0x50);int layout=b.U8(at+0x42),cursor=Section(0x62);for(int i=0;i<layout;i++)cursor+=8+b.U8(cursor+1)*8;
   var descriptor=Slice(cursor,8+b.U8(cursor+1)*8);
   // Each layout header references the shader whose vertex signature it
   // describes. The native loader indexes the shader-handle array with this
   // DWORD; the preview only reads the attributes. Rebase by shader identity,
   // independently of both the material index and the layout's own position.
   int sourceShader=BitConverter.ToInt32(descriptor,4);if(sourceShader<0||sourceShader>=b.U8(0x28))throw new InvalidDataException("Source effect layout shader is out of range.");
   uint layoutShader=b.U32(Section(0x78)+sourceShader*4);int layoutShaderId=shaders.IndexOf(layoutShader);if(layoutShaderId<0){layoutShaderId=shaders.Count;shaders.Add(layoutShader);}Int(descriptor,4,layoutShaderId);
   int layoutId=layouts.FindIndex(d=>d.SequenceEqual(descriptor));
   if(layoutId<0){layoutId=layouts.Count;layouts.Add(descriptor);}mesh[0x42]=checked((byte)layoutId);mesh[0x43]=checked((byte)materials.Count);
   uint Node(int node)=>b.U32(Section(0x74)+node*4);
   Short(mesh,0x38,boneIds[boneMaps[input][Node(b.U16(at+0x38))]]);Short(mesh,0x3a,palette.Count);
   int jointCount=(b.U16(at+0x3c)&0x100)!=0?b.U8(at+0x3c):0;
   for(int j=0;j<jointCount;j++)palette.Add(boneIds[boneMaps[input][Node(b.U16(Section(0x82)+(b.U16(at+0x3a)+j)*2))]]);
   int stride=b.U16(at+0x3e)&255;if(stride==0)stride=0x44;
   vertices.Add(source.Geometry.Skip(b.Int(at)).Take(checked(b.Int(at+8)*stride)).ToArray());indices.Add(source.Geometry.Skip(b.Int(0x5c)+b.Int(at+4)).Take(checked(b.Int(at+12)*2)).ToArray());meshes.Add(mesh);
   var mat=Slice(record,16);Short(mat,0,colors.Count/48);colors.AddRange(Slice(Section(0x66)+b.U16(record)*48,48));
   Short(mat,2,parameters.Count/16);parameters.AddRange(Slice(Section(0x6a)+b.U16(record+2)*16,b.U8(record+10)*16));
   Short(mat,4,states.Count/2);states.AddRange(Slice(Section(0x6c)+b.U16(record+4)*2,b.U8(record+11)*2));
   Short(mat,6,references.Count/6);Short(mat,14,uvHashes.Count);
   uint shader=b.U32(Section(0x78)+b.U8(record+9)*4);int shaderId=shaders.IndexOf(shader);if(shaderId<0){shaderId=shaders.Count;shaders.Add(shader);}mat[9]=checked((byte)shaderId);
   for(int j=0;j<b.U8(record+12);j++){
    int r=Section(0x68)+(b.U16(record+6)+j)*6;var reference=Slice(r,6);uint texture=b.U32(Section(0x76)+reference[0]*4);
    int textureId=textures.IndexOf(texture);if(textureId<0){textureId=textures.Count;textures.Add(texture);}reference[0]=checked((byte)textureId);
    Short(reference,4,samplers.Count/2);samplers.AddRange(Slice(Section(0x6e)+b.U16(r+4)*2,6));references.AddRange(reference);
    int sampler=b.U16(record+14)+j;uvHashes.Add(b.U32(Section(0x7a)+sampler*4));uv.AddRange(Slice(Section(0x88)+sampler*32,32));uvExtra.AddRange(Slice(Section(0x8a)+sampler*20,20));
   }
   materials.Add(mat);
   foreach(string kind in new[]{"G4MT","G4MA","G4VS","G4TP"}){
    if(!source.Blocks.TryGetValue(kind,out var bytes))continue;var bank=G4AnimationBank.Read(bytes,source.Stem+kind);
    if(bank.Clips.Count!=1||bank.Clips[0].Name!="c0100"||bank.Clips[0].Start!=0||bank.Clips[0].Fps!=60)throw new InvalidDataException("Incompatible effect batch animation.");
    var clip=bank.Clips[0];if(frames<0)frames=clip.End+1;if(frames!=clip.End+1)throw new InvalidDataException("Effect batch durations differ.");
    if(!tracks.TryGetValue(kind,out var list))tracks.Add(kind,list=new());
    foreach(var track in clip.Tracks){var copy=new G4AnimationBank.Track{Target=kind=="G4MT"?boneMaps[input][track.Target]:track.Target};copy.Curves.AddRange(track.Curves);list.Add(copy);}
   }
  }
  if(textures.Count>255||parameters.Count/16>255||uvHashes.Count>255||layouts.Count>255)throw new InvalidDataException("Effect batch exceeds native material limits.");
  byte[] geometry;int vertexSize,indexSize;
  using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){
   for(int i=0;i<meshes.Count;i++){Int(meshes[i],0,(int)s.Position);w.Write(vertices[i]);RawTexture.Pad(w,16);}vertexSize=(int)s.Position;
   for(int i=0;i<meshes.Count;i++){Int(meshes[i],4,(int)s.Position-vertexSize);w.Write(indices[i]);}indexSize=(int)s.Position-vertexSize;RawTexture.Pad(w,16);geometry=s.ToArray();
  }
  var header=inputs[0].Blocks["G4MD"].Take(0xa0).ToArray();Short(header,0x20,meshes.Count);Short(header,0x22,materials.Count);Short(header,0x24,boneNames.Count);
  header[0x26]=(byte)layouts.Count;header[0x27]=(byte)textures.Count;header[0x28]=(byte)shaders.Count;header[0x29]=(byte)(parameters.Count/16);Short(header,0x2a,uvHashes.Count);
  Int(header,0x50,vertexSize);Int(header,0x54,indexSize);Int(header,0x5c,vertexSize);
  for(int axis=0;axis<3;axis++){BitConverter.GetBytes(min[axis]).CopyTo(header,0x30+axis*4);BitConverter.GetBytes(max[axis]).CopyTo(header,0x3c+axis*4);}
  byte[] metadata;
  using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){
   w.Write(header);foreach(var mesh in meshes)w.Write(mesh);var sections=new Dictionary<int,int>();
   void Section(int field,IEnumerable<byte> data,int align=4){RawTexture.Pad(w,align);sections.Add(field,(int)s.Position);w.Write(data.ToArray());}
   Section(0x62,layouts.SelectMany(v=>v));Section(0x64,materials.SelectMany(v=>v),16);Section(0x66,colors);Section(0x68,references);Section(0x6a,parameters,16);
   Section(0x88,uv,16);Section(0x8a,uvExtra);Section(0x6c,states);Section(0x6e,samplers);
   var mh=meshNames.Select(G4TextureParser.Crc32).ToArray();var ah=matNames.Select(G4TextureParser.Crc32).ToArray();
   Section(0x70,Pack(mh));Section(0x72,Pack(ah));Section(0x74,Pack(boneHashes));Section(0x76,Pack(textures));Section(0x78,Pack(shaders));Section(0x7a,Pack(uvHashes));
   Section(0x7c,Shorts(Enumerable.Range(0,mh.Length).OrderBy(i=>mh[i])));Section(0x7e,Shorts(Enumerable.Range(0,ah.Length).OrderBy(i=>ah[i])));Section(0x80,Shorts(Enumerable.Range(0,uvHashes.Count).OrderBy(i=>uvHashes[i])));
   Section(0x82,Shorts(palette));Section(0x84,Names(meshNames));Section(0x86,Names(matNames));RawTexture.Pad(w,4);metadata=s.ToArray();Int(metadata,12,metadata.Length-0xa0);foreach(var p in sections)Short(metadata,p.Key,(p.Value-0xa0)/4);
  }
  var blocks=new Dictionary<string,byte[]>{{"G4SK",Skeleton(inputs,rigs,boneNames.ToArray(),boneHashes,boneOffsets)},{"G4MD",metadata}};
  foreach(var pair in tracks){if(pair.Value.Select(t=>t.Target).Distinct().Count()!=pair.Value.Count)throw new InvalidDataException("Effect batch animation target collision.");blocks.Add(pair.Key,HissatsuAnimationWriter.Bank(pair.Key,"c0100",frames,pair.Value));}
  var setup=CfgTable.Read(inputs[0].Setup.Write(),stem);StripSourceLights(setup);setup.Rows.RemoveAll(r=>r.Name=="SETUP_PARAM"&&r.Text(0)=="Texture");
  foreach(var row in setup.Rows){if(row.Name=="OBJ_BGN")row.Values[0]=stem;if(row.Name=="SETUP_PARAM"&&(row.Text(0)=="Skeleton"||row.Text(0)=="Anime"))row.Values[1]="common/effect/event/cm/"+stem+"/"+stem+".g4pkm";}
  var textureRows=inputs.SelectMany(s=>s.Setup.Rows).Where(r=>r.Name=="SETUP_PARAM"&&r.Text(0)=="Texture").GroupBy(r=>r.Text(1)).Select(g=>g.First().Clone()).ToArray();setup.Rows.InsertRange(setup.Rows.FindIndex(r=>r.Name=="SETUP_END"),textureRows);
  ValidateLayoutDirectory(metadata);
  if(G4ModelParser.Parse(metadata,geometry,stem).Parts.Count!=inputs.Count)throw new InvalidDataException("Effect batch mesh readback failed.");G4Skeleton.Read(blocks["G4SK"],stem,"");
  return new Result{Blocks=blocks,Geometry=geometry,Setup=setup};
 }
 internal static void ValidateLayoutDirectory(byte[] metadata){
  var b=new G4ModelParser.Binary(metadata,"Native effect layout directory");int cursor=b.U16(4)+b.U16(0x20)*0x50,count=b.U8(0x26);
  if(count==0||cursor!=b.U16(10)*4+b.U16(0x62)*4)throw new InvalidDataException("Invalid native effect layout directory.");
  for(int i=0;i<count;i++){b.Range(cursor,8);int shader=b.Int(cursor+4);if(shader<0||shader>=b.U8(0x28))throw new InvalidDataException("Native effect layout shader index is outside its shader table.");int size=8+b.U8(cursor+1)*8;b.Range(cursor,size);cursor+=size;}
  for(int i=0;i<b.U16(0x20);i++)if(b.U8(b.U16(4)+i*0x50+0x42)>=count)throw new InvalidDataException("Effect mesh layout index is outside its directory.");
 }
 static byte[] Skeleton(IReadOnlyList<Input> inputs,G4Skeleton[] rigs,string[] names,uint[] hashes,List<int> offsets){
  using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write(inputs[0].Blocks["G4SK"],0,0x40);
  void Pointer(int field){while((s.Position&3)!=0)w.Write((byte)0);long at=s.Position;s.Position=field;w.Write(checked((ushort)((at-0x40)/4)));s.Position=at;}
  void Mat(){foreach(float f in new[]{1f,0,0,0,0,1,0,0,0,0,1,0})w.Write(f);}
  void Copy(int field,int stride){for(int i=0;i<inputs.Count;i++){var bytes=inputs[i].Blocks["G4SK"];int at=field==0?0x40:0x40+U(bytes,field)*4;w.Write(bytes,at,rigs[i].Names.Length*stride);}}
  Mat();Copy(0,48);Pointer(0x24);Mat();Copy(0x24,48);Pointer(0x26);foreach(float f in new[]{1f,1,1,0,0,0,0,1,0,0,0,0})w.Write(f);Copy(0x26,48);
  Pointer(0x28);w.Write(Pack(hashes));Pointer(0x2a);w.Write(checked((ushort)names.Length));for(int i=0;i<inputs.Count;i++)for(int bone=0;bone<rigs[i].Parents.Length;bone++){int parent=rigs[i].Parents[bone];w.Write(checked((ushort)(parent<rigs[i].Names.Length&&parent!=bone?offsets[i]+parent:0)));}
  Pointer(0x2c);w.Write(Shorts(Enumerable.Range(0,hashes.Length).OrderBy(i=>hashes[i])));Pointer(0x2e);w.Write((byte)0);Copy(0x2e,1);Pointer(0x30);w.Write(-1f);Copy(0x30,4);Pointer(0x32);w.Write(Names(names));while((s.Position&3)!=0)w.Write((byte)0);
  var result=s.ToArray();Short(result,0x20,names.Length);Short(result,0x22,inputs.Aggregate(0,(flags,input)=>flags|U(input.Blocks["G4SK"],0x22)));Int(result,12,result.Length-0x40);foreach(int field in new[]{0x34,0x36,0x38})Short(result,field,U(result,0x28));return result;
 }
 internal static string Write(string root,string stem,IReadOnlyList<Input> inputs){
  var result=Build(inputs,stem);string directory=Path.Combine(root,"data/common/effect/event/cm",stem);Directory.CreateDirectory(directory);
  File.WriteAllBytes(Path.Combine(directory,stem+".g4pkm"),HissatsuAnimationWriter.Package(result.Blocks,stem));File.WriteAllBytes(Path.Combine(directory,stem+".g4mg"),result.Geometry);
  string objectPath="effect/cm/"+stem+".objbin";File.WriteAllBytes(Path.Combine(root,"data/common",objectPath),result.Setup.Write());
  // Every source stem belongs exclusively to this cut. Textures remain at
  // their private paths, referenced by the batch's combined texture setup.
  foreach(var input in inputs){string original=Path.Combine(root,"data/common/effect/event/cm",input.Stem,input.Stem);File.Delete(original+".g4pkm");File.Delete(original+".g4mg");File.Delete(Path.Combine(root,"data/common/effect/cm",input.Stem+".objbin"));}
  return objectPath;
 }
}
