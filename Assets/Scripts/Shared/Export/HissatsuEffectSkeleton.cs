using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using G4Composition;
using G4Runtime;

// A private effect contains one mesh. Keeping the whole source event rig in
// every such object multiplies hundreds of unrelated bones per added mesh.
internal static class HissatsuEffectSkeleton {
 internal sealed class Result { internal byte[] Skeleton, Metadata; }
 internal static Result Compact(byte[] skeleton,byte[] metadata,IEnumerable<uint> animated){
  var s=new G4ModelParser.Binary(skeleton,"Effect skeleton scope");
  if(s.U16(6)!=0x68)throw new InvalidDataException("Unsupported private effect skeleton layout.");
  var rig=G4Skeleton.Read(skeleton,"Effect skeleton scope","");
  var m=new G4ModelParser.Binary(metadata,"Effect skeleton mesh bindings");
  int count=rig.Names.Length,table=m.U16(4),meshCount=m.U16(0x20),bias=m.U16(10)*4;
  var keep=new HashSet<int>();
  void Keep(uint hash){
   if(!rig.ByHash.TryGetValue(hash,out int bone))throw new InvalidDataException("Effect references an absent skeleton node: "+hash.ToString("X8"));
   while(bone<count&&keep.Add(bone)){int parent=rig.Parents[bone];if(parent==bone)break;bone=parent;}
  }
  foreach(uint hash in animated)Keep(hash);
  uint Node(int index){if(index<0||index>=m.U16(0x24))throw new InvalidDataException("Invalid effect mesh node.");return m.U32(bias+m.U16(0x74)*4+index*4);}
  for(int i=0;i<meshCount;i++){
   int at=table+i*0x50;if(m.Int(at+8)==0)continue;
   Keep(Node(m.U16(at+0x38)));
   int n=(m.U16(at+0x3c)&0x100)!=0?m.U8(at+0x3c):0,start=m.U16(at+0x3a);
   for(int j=0;j<n;j++)Keep(Node(m.U16(bias+m.U16(0x82)*4+(start+j)*2)));
  }
  if(keep.Count==0)throw new InvalidDataException("Private effect has no skeleton bindings.");
  var ids=keep.OrderBy(i=>i).ToArray();var remap=ids.Select((old,index)=>(old,index)).ToDictionary(v=>v.old,v=>v.index);
  var byHash=ids.Select((old,index)=>(hash:rig.Hashes[old],index)).ToDictionary(v=>v.hash,v=>v.index);
  var md=(byte[])metadata.Clone();var palette=new List<ushort>();
  void Short(int at,int value)=>BitConverter.GetBytes(checked((ushort)value)).CopyTo(md,at);
  for(int i=0;i<meshCount;i++){
   int at=table+i*0x50;
   if(m.Int(at+8)==0){Short(at+0x38,0);Short(at+0x3a,0);Short(at+0x3c,m.U16(at+0x3c)&0xff00);continue;}
   Short(at+0x38,byHash[Node(m.U16(at+0x38))]);Short(at+0x3a,palette.Count);
   int n=(m.U16(at+0x3c)&0x100)!=0?m.U8(at+0x3c):0,start=m.U16(at+0x3a);
   for(int j=0;j<n;j++)palette.Add(checked((ushort)byHash[Node(m.U16(bias+m.U16(0x82)*4+(start+j)*2))]));
  }
  Short(0x24,ids.Length);
  md=G4CompositionWriter.ReplaceNativeSection(md,0x74,ids.SelectMany(i=>BitConverter.GetBytes(rig.Hashes[i])).ToArray());
  md=G4CompositionWriter.ReplaceNativeSection(md,0x82,palette.SelectMany(v=>BitConverter.GetBytes(v)).ToArray());
  using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
  writer.Write(skeleton,0,0x40);
  void Align(){while((stream.Position&3)!=0)writer.Write((byte)0);}
  void Pointer(int field){Align();long pos=stream.Position;stream.Position=field;writer.Write(checked((ushort)((pos-0x40)/4)));stream.Position=pos;}
  void Copy(int start,int stride){foreach(int i in ids)writer.Write(skeleton,start+i*stride,stride);}
  Copy(0x40,48);
  foreach(var entry in new[]{(0x24,48),(0x26,48),(0x28,4)}){Pointer(entry.Item1);Copy(0x40+s.U16(entry.Item1)*4,entry.Item2);}
  Pointer(0x2a);foreach(int i in ids)writer.Write(checked((ushort)(rig.Parents[i]<count?remap[rig.Parents[i]]:ids.Length)));
  Pointer(0x2c);foreach(int index in ids.Select((old,index)=>(old,index)).OrderBy(v=>rig.Hashes[v.old]).Select(v=>v.index))writer.Write(checked((ushort)index));
  Pointer(0x2e);Copy(0x40+s.U16(0x2e)*4,1);
  Pointer(0x30);Copy(0x40+s.U16(0x30)*4,4);
  Pointer(0x32);long names=stream.Position;writer.Write(new byte[ids.Length*2]);
  for(int i=0;i<ids.Length;i++){long pos=stream.Position;stream.Position=names+i*2;writer.Write(checked((ushort)(pos-names)));stream.Position=pos;writer.Write(Encoding.ASCII.GetBytes(rig.Names[ids[i]]));writer.Write((byte)0);}
  Align();var sk=stream.ToArray();BitConverter.GetBytes(checked((ushort)ids.Length)).CopyTo(sk,0x20);BitConverter.GetBytes(sk.Length-0x40).CopyTo(sk,12);
  foreach(int field in new[]{0x34,0x36,0x38}){
   if(s.U16(field)!=s.U16(0x28))throw new InvalidDataException("Unexpected effect skeleton auxiliary table.");
   BitConverter.GetBytes(BitConverter.ToUInt16(sk,0x28)).CopyTo(sk,field);
  }
  return new Result{Skeleton=sk,Metadata=md};
 }
}

// Skinning uses the native one-texture effect layout from ev60008301.
// Node zero carries the layer transform. FBX local poses start at node one.
internal static class HissatsuFbxSkin {
 internal const string Template="effect/event/ev60/ev60008301/ev60008301.g4pkm";
 internal static string Joint(int i)=>"fbx_joint_"+i.ToString("D4",System.Globalization.CultureInfo.InvariantCulture);

 internal static byte[] Skeleton(byte[] source,string root,MotionObject obj,Mesh mesh){
  var inverse=mesh.bindposes;
  int count=inverse.Length+1;
  if(count<2||count!=obj.bones.Count+1)throw new InvalidDataException("FBX skeleton does not match its bind poses.");
  var names=new[]{root}.Concat(Enumerable.Range(0,count-1).Select(Joint)).ToArray();
  var hashes=names.Select(G4TextureParser.Crc32).ToArray();
  var mirror=Matrix4x4.Scale(new Vector3(1,1,-1));
  using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
  w.Write(source,0,64);
  void Align(){while(stream.Position%4!=0)w.Write((byte)0);}
  void Mark(int at){Align();long pos=stream.Position;stream.Position=at;w.Write(checked((ushort)((pos-64)/4)));stream.Position=pos;}
  void Matrix(Matrix4x4 m){
   m=mirror*m*mirror;
   for(int r=0;r<3;r++)for(int c=0;c<4;c++)w.Write(m[r,c]);
  }
  Matrix(Matrix4x4.identity);foreach(var m in inverse)Matrix(m.inverse);
  Mark(0x24);Matrix(Matrix4x4.identity);foreach(var m in inverse)Matrix(m);
  Mark(0x26);
  for(int i=0;i<count;i++){
   var pose=i==0?new MotionKey():obj.bones[i-1].rest;
   var s=pose.scale;var q=pose.rotation;var p=pose.position;
   foreach(float value in new[]{s.x,s.y,s.z,0f,-q.x,-q.y,q.z,q.w,p.x,p.y,-p.z,1f})w.Write(value);
  }
  Mark(0x28);foreach(uint hash in hashes)w.Write(hash);
  Mark(0x2a);w.Write(checked((ushort)count));
  for(int i=0;i<count-1;i++){
   int parent=obj.bones[i].parent;
   if(parent< -1||parent>=i)throw new InvalidDataException("Invalid FBX parent for "+obj.bones[i].name);
   w.Write((ushort)(parent+1));
  }
  Mark(0x2c);foreach(int i in Enumerable.Range(0,count).OrderBy(i=>hashes[i]))w.Write((ushort)i);
  Mark(0x2e);for(int i=0;i<count;i++)w.Write((byte)1);
  Mark(0x30);w.Write(0f);foreach(var bone in obj.bones)w.Write(bone.rest.position.magnitude);
  Mark(0x32);long table=stream.Position;w.Write(new byte[count*2]);
  for(int i=0;i<count;i++){
   long pos=stream.Position;stream.Position=table+i*2;w.Write(checked((ushort)(pos-table)));stream.Position=pos;
   w.Write(Encoding.ASCII.GetBytes(names[i]));w.Write((byte)0);
  }
  Align();var bytes=stream.ToArray();
  BitConverter.GetBytes(bytes.Length-64).CopyTo(bytes,12);
  BitConverter.GetBytes((ushort)count).CopyTo(bytes,0x20);
  foreach(int field in new[]{0x34,0x36,0x38})Buffer.BlockCopy(bytes,0x28,bytes,field,2);
  return bytes;
 }

 internal static byte[] Geometry(ref byte[] metadata,Mesh mesh,G4Skeleton rig){
  var md=(byte[])metadata.Clone();var b=new G4ModelParser.Binary(md,"FBX skin");
  int at=b.U16(4),layout=b.U16(10)*4+b.U16(0x62)*4;
  if(b.U16(0x20)!=1||b.U8(at+0x42)!=0||b.U8(at+0x3e)!=40||b.U8(layout+1)!=6)
   throw new InvalidDataException("Unexpected skinned effect template.");
  // The donor renders before the event backdrop (layer 29) with depth
  // writes disabled. Draw this private model in the foreground effect pass.
  // Keep native alpha blending and depth testing against the players.
  int bias=b.U16(10)*4;
  int material=bias+b.U16(0x64)*4+b.U8(at+0x43)*16;
  md[material+8]=30;
  int states=bias+b.U16(0x6c)*4+b.U16(material+4)*2;
  bool depthWrite=false;
  for(int i=0;i<b.U8(material+11);i++){
   int state=states+i*2;
   if(b.U8(state)!=5)continue;
   md[state+1]=1;
   depthWrite=true;
  }
  if(!depthWrite)throw new InvalidDataException("Skinned effect template has no depth write state.");
  int elem=layout+8;
  foreach(var e in new[]{(1,0,3),(2,12,20),(5,20,16),(6,28,8),(8,32,12),(10,36,18)}){
   if(b.U8(elem)!=e.Item1||b.U8(elem+1)!=e.Item2||b.Int(elem+4)!=e.Item3)throw new InvalidDataException("Unsupported FBX effect vertex layout.");
   elem+=8;
  }
  var counts=mesh.GetBonesPerVertex();var weights=mesh.GetAllBoneWeights();
  var positions=mesh.vertices;var normals=mesh.normals;var uv=mesh.uv;
  var palette=new List<ushort>();var vertices=new Dictionary<(Vector3,Vector3,Vector2,ulong,uint),ushort>();
  var remap=new ushort[positions.Length];
  using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
  short Snorm(float f)=>(short)Mathf.RoundToInt(Mathf.Clamp(f,-1,1)*32767);
  int cursor=0;
  for(int i=0;i<positions.Length;i++){
   // Unity supplies the weights in descending order. Quantize cumulative
   // weights so every vertex sums to exactly 65535 after truncation.
   int n=Math.Min(4,(int)counts[i]);float sum=0;
   for(int j=0;j<n;j++)sum+=weights[cursor+j].weight;
   if(!float.IsFinite(sum)||sum<=0)throw new InvalidDataException("Missing FBX vertex weights.");
   float total=0;int previous=0;ulong packed=0;uint joints=0;
   for(int j=0;j<n;j++){
    var influence=weights[cursor+j];total+=influence.weight;
    int end=Mathf.RoundToInt(total/sum*65535);
    if(end==previous)continue;
    int bone=influence.boneIndex+1;
    if(bone<=0||bone>=rig.Names.Length)throw new InvalidDataException("Invalid FBX vertex joint.");
    int slot=palette.IndexOf((ushort)bone);
    if(slot<0){slot=palette.Count;if(slot>=255)throw new InvalidDataException("FBX effect exceeds 255 weighted joints.");palette.Add((ushort)bone);}
    packed|=(ulong)(end-previous)<<(16*j);joints|=(uint)slot<<(8*j);previous=end;
   }
   cursor+=counts[i];
   var p=positions[i];var normal=normals.Length==positions.Length?normals[i]:Vector3.back;var t=uv.Length==positions.Length?uv[i]:Vector2.zero;
   if(!float.IsFinite(p.sqrMagnitude)||!float.IsFinite(normal.sqrMagnitude)||!float.IsFinite(t.sqrMagnitude))throw new InvalidDataException("Invalid skinned FBX vertex.");
   var key=(p,normal,t,packed,joints);
   if(!vertices.TryGetValue(key,out ushort index)){
    if(vertices.Count>=65535)throw new InvalidDataException("FBX effect exceeds 65535 distinct vertices.");
    index=(ushort)vertices.Count;vertices.Add(key,index);
    w.Write(p.x);w.Write(p.y);w.Write(-p.z);
    w.Write(Snorm(normal.x));w.Write(Snorm(normal.y));w.Write(Snorm(-normal.z));w.Write((short)0);
    w.Write(packed);w.Write(joints);w.Write(uint.MaxValue);w.Write(Snorm(t.x));w.Write(Snorm(t.y));
   }
   remap[i]=index;
  }
  RawTexture.Pad(w,16);int vertexBytes=checked((int)stream.Length);
  var indices=mesh.triangles;
  for(int i=0;i<indices.Length;i+=3){w.Write(remap[indices[i]]);w.Write(remap[indices[i+2]]);w.Write(remap[indices[i+1]]);}
  RawTexture.Pad(w,16);
  void Int(int offset,int value)=>BitConverter.GetBytes(value).CopyTo(md,offset);
  void Short(int offset,int value)=>BitConverter.GetBytes(checked((ushort)value)).CopyTo(md,offset);
  Int(at,0);Int(at+4,0);Int(at+8,vertices.Count);Int(at+12,indices.Length);Int(at+0x30,indices.Length/3);
  Short(at+0x38,0);Short(at+0x3a,0);Short(at+0x3c,0x100|palette.Count);Short(0x24,rig.Names.Length);
  Int(0x50,vertexBytes);Int(0x54,indices.Length*2);Int(0x5c,vertexBytes);
  var min=mesh.bounds.min;var max=mesh.bounds.max;
  foreach(int offset in new[]{at+16,48}){
   int pos=offset;foreach(float f in new[]{min.x,min.y,-max.z,max.x,max.y,-min.z}){BitConverter.GetBytes(f).CopyTo(md,pos);pos+=4;}
  }
  md=G4CompositionWriter.ReplaceNativeSection(md,0x74,rig.Hashes.SelectMany(BitConverter.GetBytes).ToArray());
  metadata=G4CompositionWriter.ReplaceNativeSection(md,0x82,palette.SelectMany(BitConverter.GetBytes).ToArray());
  return stream.ToArray();
 }
}
