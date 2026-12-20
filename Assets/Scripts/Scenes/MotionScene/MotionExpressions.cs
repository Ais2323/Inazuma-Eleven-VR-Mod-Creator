using System;using System.Collections.Generic;using System.IO;using System.Linq;using G4Runtime;using UnityEngine;

// Native eye/mouth material parameter 4 selects one of eight atlas cells.
internal static class MotionExpressions {
 internal static int Channel(string material)=>material.StartsWith("eye_",StringComparison.OrdinalIgnoreCase)?0:material.StartsWith("mouth_",StringComparison.OrdinalIgnoreCase)?1:-1;
 internal static int Value(MotionTrack track,float frame)=>track?.keys?.LastOrDefault(k=>k.frame<=frame)?.expression??0;
 internal static Vector4 Offset(int value)=>new Vector4((Mathf.Clamp(value,0,7)%4)*.25f,(Mathf.Clamp(value,0,7)/4)*.5f,0,0);
 internal static void Validate(MotionObject obj){foreach(var track in new[]{obj.faceExpressions,obj.mouthExpressions}){
  if(track?.keys==null)throw new InvalidDataException("Missing expression keys.");int previous=-1;foreach(var key in track.keys){if(key==null||key.frame<0||key.frame<=previous||key.expression<0||key.expression>7)throw new InvalidDataException("Expression keys must be ordered and use values 0–7.");previous=key.frame;}
  if(obj.kind!=MotionObjectKind.Character&&track.keys.Count>0)throw new InvalidDataException("Expressions require a character.");
 }}
 internal static byte[] Bank(MotionObject obj,int frames,string cut){
  var tracks=new List<G4AnimationBank.Track>();
  for(int channel=0;channel<2;channel++){
   var source=channel==0?obj.faceExpressions:obj.mouthExpressions;var keys=new List<MotionKey>{new MotionKey{frame=0,expression=Value(source,0)}};
   foreach(var key in source?.keys??new List<MotionKey>())if(key.frame>0&&key.frame<frames&&key.expression!=keys[keys.Count-1].expression)keys.Add(key);
   var track=new G4AnimationBank.Track{Target=G4TextureParser.Crc32(channel==0?"eye_10M":"mouth_10M")};
   track.Curves.Add(new G4AnimationBank.Curve{Type=32,Parameter=4,Step=true,ByteValues=true,Frames=keys.Select(k=>checked((ushort)k.frame)).ToArray(),Values=keys.Select(k=>new Vector4(k.expression,0,0,0)).ToArray()});tracks.Add(track);
  }
  return HissatsuAnimationWriter.Bank("G4MA",cut,frames,tracks);
 }
}
internal static class MotionCast {
 // The GLB exporter assigns the initiator s00, then the other objects s01…
 // in document order. Use exactly the same mapping for voice preview/export.
 internal static MotionObject[] Characters(MotionMakerDocument doc)=>doc.objects.Where(o=>o.kind==MotionObjectKind.Character).OrderBy(o=>o.role==MotionCharacterRole.Initiator?0:1).ToArray();
 internal static int Seat(MotionMakerDocument doc,MotionObject obj)=>Array.IndexOf(Characters(doc),obj);
}