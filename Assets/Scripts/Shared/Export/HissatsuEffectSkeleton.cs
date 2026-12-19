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
