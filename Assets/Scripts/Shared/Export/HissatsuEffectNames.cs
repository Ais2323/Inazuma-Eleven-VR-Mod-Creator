using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using G4Composition;using G4Runtime;
internal static class HissatsuEffectNames {
 // Keep vertex brightness and opacity when replacing its hue.
 internal static byte[] NeutralVertexHue(byte[] md,byte[] geometry,int slot){
  var reader=new G4ModelParser.Binary(md,"Effect colors");
  int table=reader.U16(4),cursor=table+reader.U16(0x20)*0x50;
  int record=table+slot*0x50,chosen=reader.U8(record+0x42);
  for(int layout=0;layout<reader.U8(0x26);layout++){
   int count=reader.U8(cursor+1);
   if(layout==chosen)for(int i=0;i<count;i++){
    int attribute=cursor+8+i*8;if(reader.U8(attribute)!=8)continue;
    geometry=(byte[])geometry.Clone();int offset=reader.U16(attribute+1),stride=reader.U16(record+0x3e)&255;if(stride==0)stride=0x44;
    for(int vertex=0;vertex<reader.Int(record+8);vertex++){
     int colorAt=reader.Int(record)+vertex*stride+offset;
     byte brightness=Math.Max(geometry[colorAt],Math.Max(geometry[colorAt+1],geometry[colorAt+2]));
     for(int channel=0;channel<3;channel++)geometry[colorAt+channel]=brightness;
    }
    return geometry;
   }
   cursor+=8+count*8;
  }
  return geometry;
 }
 internal static byte[] Apply(byte[] md,string stem,out Dictionary<uint,string> textures,ISet<uint> available)=>Apply(md,stem,out textures,available,out _);
 internal static byte[] Apply(byte[] md,string stem,out Dictionary<uint,string> textures,ISet<uint> available,out Dictionary<uint,uint> uvTargets){
  md=(byte[])md.Clone();var b=new G4ModelParser.Binary(md,"Private effect names");int bias=b.U16(10)*4,textureTable=bias+b.U16(0x76)*4;
  // Containers load all their textures, including images unused by this mesh.
  // Namespace those as well, so an edited private container cannot publish a
  // texture under an original game's resource identity.
  var textureNames=available.OrderBy(h=>h).Select((h,i)=>(h,name:stem+"_T"+i)).ToDictionary(p=>p.h,p=>p.name);
  for(int i=0;i<b.U8(0x27);i++){uint old=b.U32(textureTable+i*4);if(textureNames.TryGetValue(old,out var name))BitConverter.GetBytes(G4TextureParser.Crc32(name)).CopyTo(md,textureTable+i*4);}textures=textureNames;
  // G4TP uses a separate sampler identity table, not the material or texture
  // name tables. Renaming those alone leaves native UV controllers shared.
  uvTargets=new Dictionary<uint,uint>();int uvTable=bias+b.U16(0x7a)*4;
  int uvCount=b.U16(0x2a);var uvHashes=new uint[uvCount];
  for(int i=0;i<uvCount;i++){
   int at=uvTable+i*4;uint old=b.U32(at);
   if(!uvTargets.TryGetValue(old,out uint renamed)){renamed=G4TextureParser.Crc32(stem+"_U"+uvTargets.Count);uvTargets.Add(old,renamed);}
   uvHashes[i]=renamed;BitConverter.GetBytes(renamed).CopyTo(md,at);
  }
  int lookup=bias+b.U16(0x80)*4,order=0;
  foreach(int i in Enumerable.Range(0,uvCount).OrderBy(i=>uvHashes[i]))BitConverter.GetBytes(checked((ushort)i)).CopyTo(md,lookup+(order++)*2);
  byte[] Names(string[] names){using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write(new byte[names.Length*2]);for(int i=0;i<names.Length;i++){int at=(int)s.Position;s.Position=i*2;w.Write(checked((ushort)at));s.Position=at;w.Write(Encoding.ASCII.GetBytes(names[i]));w.Write((byte)0);}return s.ToArray();}
  byte[] Hashes(IEnumerable<uint> hashes){using var s=new MemoryStream();using var w=new BinaryWriter(s);foreach(uint h in hashes)w.Write(h);return s.ToArray();}
  for(int type=0;type<2;type++){b=new G4ModelParser.Binary(md,"Private effect names");int count=b.U16(type==0?0x20:0x22);var names=Enumerable.Range(0,count).Select(i=>stem+(type==0?"_G":"_M")+i).ToArray();var hashes=names.Select(G4TextureParser.Crc32).ToArray();md=G4CompositionWriter.ReplaceNativeSection(md,type==0?0x70:0x72,Hashes(hashes));md=G4CompositionWriter.ReplaceNativeSection(md,type==0?0x84:0x86,Names(names));using var indices=new MemoryStream();using var iw=new BinaryWriter(indices);foreach(int index in Enumerable.Range(0,count).OrderBy(i=>hashes[i]))iw.Write((ushort)index);md=G4CompositionWriter.ReplaceNativeSection(md,type==0?0x7c:0x7e,indices.ToArray());}
  // The native renderer visits palette descriptors even for empty mesh slots.
  // The preview only checks weighted vertices, which missed an aliased palette
  // table overwritten by mesh names. Validate every descriptor before export.
  b=new G4ModelParser.Binary(md,"Private effect palettes");bias=b.U16(10)*4;
  int palette=bias+b.U16(0x82)*4,limit=md.Length;
  for(int field=0x62;field<=0x8a;field+=2){int at=bias+b.U16(field)*4;if(b.U16(field)!=0&&at>palette)limit=Math.Min(limit,at);}
  for(int i=0;i<b.U16(0x20);i++){
   int record=b.U16(4)+i*0x50,count=(b.U16(record+0x3c)&0x100)!=0?b.U8(record+0x3c):0;
   int first=palette+b.U16(record+0x3a)*2;
   if(count>0&&(palette==bias+b.U16(0x84)*4||first+count*2>limit))throw new InvalidDataException("Effect mesh palette overlaps another native section: "+stem+" / "+i);
   for(int j=0;j<count;j++)if(b.U16(first+j*2)>=b.U16(0x24))throw new InvalidDataException("Effect mesh palette joint is out of range: "+stem+" / "+i);
  }
  return md;
 }
}
