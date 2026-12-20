using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using G4Runtime;

internal static class HissatsuAnimationWriter {
 internal static byte[] Bank(string magic,string name,int frames,IReadOnlyList<G4AnimationBank.Track> tracks){
  if(frames<1||frames>65535||tracks.Count>65535)throw new InvalidDataException("Animation exceeds native frame/track limits.");
  using var stream=new MemoryStream();using var w=new BinaryWriter(stream);w.Write(new byte[0x50]);
  void Align(int n){while(stream.Position%n!=0)w.Write((byte)0);}void U16(int at,int value){if(value<0||value>65535)throw new InvalidDataException("Animation section exceeds native offsets.");long pos=stream.Position;stream.Position=at;w.Write((ushort)value);stream.Position=pos;}void U32(int at,int value){long pos=stream.Position;stream.Position=at;w.Write(value);stream.Position=pos;}
  var curves=tracks.SelectMany(t=>t.Curves).ToArray();Align(16);int infos=(int)stream.Position;int first=0;for(int i=0;i<tracks.Count;i++){if(tracks[i].Curves.Count>255)throw new InvalidDataException("Too many curves.");w.Write((ushort)i);w.Write((ushort)(first&65535));w.Write((byte)tracks[i].Curves.Count);w.Write((byte)(first>>16));w.Write((ushort)0);first+=tracks[i].Curves.Count;}
  Align(16);int channels=(int)stream.Position;w.Write(new byte[curves.Length*20]);Align(4);int scales=(int)stream.Position;w.Write(1f);int hashes=(int)stream.Position;w.Write(G4TextureParser.Crc32(name));int targets=(int)stream.Position;foreach(var t in tracks)w.Write(t.Target);
  // Native clip lookup and the name-offset table are separate sections. The
  // runtime reader's old name scan could find text even when the game's name
  // section pointers were zero, masking an invalid native animation bank.
  int lookup=(int)stream.Position;w.Write((ushort)0);Align(16);int names=(int)stream.Position;w.Write((ushort)4);w.Write((ushort)0);w.Write(Encoding.ASCII.GetBytes(name));w.Write((byte)0);
  Align(64);int keys=(int)stream.Position;var keyOffsets=new int[curves.Length];for(int i=0;i<curves.Length;i++){keyOffsets[i]=((int)stream.Position-keys)/2;foreach(var key in curves[i].Frames)w.Write(key);}
  Align(64);int values=(int)stream.Position;var valueOffsets=new int[curves.Length];for(int i=0;i<curves.Length;i++){valueOffsets[i]=(int)stream.Position-values;int n=curves[i].Type==9?4:1;foreach(var v in curves[i].Values)for(int j=0;j<n;j++){if(curves[i].ByteValues)w.Write(checked((sbyte)v[j]));else w.Write(v[j]);}}
  long end=stream.Position;
  for(int i=0;i<curves.Length;i++){var c=curves[i];if(c.Frames.Length!=c.Values.Length||c.Frames.Length==0)throw new InvalidDataException("Invalid animation curve.");stream.Position=channels+i*20;w.Write((byte)c.Type);w.Write((byte)1);w.Write((byte)(c.Step?0:1));w.Write((byte)(c.ByteValues?1:4));w.Write((byte)(c.Type==9?4:1));w.Write((byte)(c.ByteValues?1:c.Type==9?16:4));w.Write((byte)0);w.Write((byte)c.Parameter);w.Write(keyOffsets[i]);w.Write(valueOffsets[i]);w.Write(c.Frames.Length);}
  stream.Position=0;w.Write(Encoding.ASCII.GetBytes(magic));U16(4,0x40);U16(6,0x68);U16(10,0x10);U32(12,(int)end-0x40);U16(0x20,1);U16(0x22,tracks.Count);U16(0x24,(infos-64)/16);U16(0x26,(channels-64)/16);U16(0x28,(scales-64)/4);U16(0x2a,(hashes-64)/4);U16(0x2c,(targets-64)/4);U16(0x2e,(lookup-64)/4);U16(0x30,(keys-64)/64);U16(0x32,(values-64)/64);U16(0x34,(names-64)/16);U16(0x38,(names-64)/16);stream.Position=0x36;w.Write((byte)2);U16(0x40,0);U16(0x42,frames-1);U16(0x44,0);U16(0x46,tracks.Count);stream.Position=0x48;w.Write((byte)0);w.Write((byte)60);w.Write((byte)0);stream.Position=end;var bytes=stream.ToArray();var read=G4AnimationBank.Read(bytes,"Exported "+magic);if(read.Clips.Count!=1||read.Clips[0].Tracks.Count!=tracks.Count)throw new InvalidDataException("Native animation readback failed.");return bytes;
 }
 internal static byte[] Package(IReadOnlyDictionary<string,byte[]> blocks,string stem){
  if(blocks.Count==0||blocks.Count>65535)throw new InvalidDataException("Invalid G4PK entry count.");
  using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
  const int table=0x40;int count=blocks.Count;
  string[] names=blocks.Keys.Select(kind=>stem+"."+kind.ToLowerInvariant()).ToArray();
  uint[] hashes=names.Select(G4TextureParser.Crc32).ToArray();
  writer.Write(new byte[table+count*8]);int hashTable=(int)stream.Position;
  foreach(uint hash in hashes)writer.Write(hash);
  int lookup=(int)stream.Position;foreach(int index in Enumerable.Range(0,count).OrderBy(i=>hashes[i]))writer.Write((ushort)index);
  while(stream.Position%4!=0)writer.Write((byte)0);
  int nameTable=(int)stream.Position;writer.Write(new byte[count*2]);
  while(stream.Position%4!=0)writer.Write((byte)0);
  for(int i=0;i<count;i++){
   long at=stream.Position;stream.Position=nameTable+i*2;writer.Write(checked((ushort)(at-nameTable)));stream.Position=at;
   writer.Write(Encoding.ASCII.GetBytes(names[i]));writer.Write((byte)0);
  }
  int iBlock=0;foreach(var block in blocks){
   while(stream.Position%64!=0)writer.Write((byte)0);int at=(int)stream.Position;writer.Write(block.Value);long end=stream.Position;
   stream.Position=table+iBlock*4;writer.Write((at-table)/4);stream.Position=table+(count+iBlock)*4;writer.Write(block.Value.Length);stream.Position=end;iBlock++;
  }
  int length=(int)stream.Length;stream.Position=0;writer.Write(Encoding.ASCII.GetBytes("G4PK"));writer.Write((ushort)table);writer.Write((ushort)0x64);
  stream.Position=10;writer.Write((ushort)(table/4));writer.Write(length-table);
  stream.Position=0x20;writer.Write((ushort)count);writer.Write((ushort)0);writer.Write((ushort)count);
  writer.Write(checked((ushort)((hashTable-table)/4)));writer.Write(checked((ushort)((lookup-table)/4)));writer.Write(checked((ushort)((nameTable-table)/4)));
  return stream.ToArray();
 }
}
