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
 // Serialized enum values are independent of event seat order.
 internal static bool Enemy(MotionCharacterRole role)=>role==MotionCharacterRole.Opponent||role==MotionCharacterRole.OpponentKeeper;
 internal static int Rank(MotionCharacterRole role)=>role switch {
  MotionCharacterRole.Initiator=>0, MotionCharacterRole.Partner=>1, MotionCharacterRole.Performer=>2, _=>3
 };
 internal static MotionObject[] Characters(MotionMakerDocument doc){
  // Each copy keeps its own motion seat. Real teammates precede copies for audio.
  var people=doc.objects.Where(o=>o.kind==MotionObjectKind.Character).ToArray();
  var lead=people.FirstOrDefault(o=>o.role==MotionCharacterRole.Initiator);
  return people.OrderBy(o=>o.role==MotionCharacterRole.Initiator&&o!=lead?3:o.role==MotionCharacterRole.OpponentKeeper?4:Enemy(o.role)?5:Rank(o.role)).ToArray();
 }
 internal static int Clones(MotionMakerDocument doc)=>Math.Max(0,Characters(doc).Count(o=>o.role==MotionCharacterRole.Initiator)-1);
 internal static int Own(MotionMakerDocument doc)=>Characters(doc).Count(o=>!Enemy(o.role))-Clones(doc);
 internal static int Users(MotionMakerDocument doc)=>Characters(doc).Count(o=>Rank(o.role)<2)-Clones(doc);
 internal static string Limit(IEnumerable<MotionCharacterRole> roles){
  // Reserve one initiator even while the last one is being replaced.
  int users=1,own=1,opponents=0;
  foreach(var role in roles){
   if(role==MotionCharacterRole.Initiator)continue;
   if(Enemy(role))opponents++;
   else {own++;if(Rank(role)<2)users++;}
  }
  if(users>4)return "MotionUserLimit";
  if(own>11)return "MotionTeamLimit";
  return opponents>11?"MotionOpponentLimit":null;
 }
 // Older motion files could store more partners than the gameplay limit.
 // Keep their seat order and only convert overflow on file import.
 internal static void UpgradePartners(MotionMakerDocument doc){
  if(doc?.objects==null)return;
  foreach(var o in doc.objects.Where(o=>o!=null&&o.kind==MotionObjectKind.Character&&o.role==MotionCharacterRole.Partner).Skip(3))
   o.role=MotionCharacterRole.Performer;
 }
 internal static void ValidateRoles(MotionMakerDocument doc){
  var error=Limit(Characters(doc).Select(o=>o.role));
  if(error!=null)throw new InvalidDataException(LocalizationManager.GetText(error,"MotionScene"));
 }
 internal static IEnumerable<string> Anchors(MotionMakerDocument doc){
  yield return "point_eff";yield return "point_s00";yield return "point_s90";
  if(Characters(doc).Any(o=>o.role==MotionCharacterRole.Performer||Enemy(o.role))||Own(doc)>3){
   yield return "point_s01";yield return "point_s02";yield return "point_s03";
  }
 }
 internal static int Seat(MotionMakerDocument doc,MotionObject obj)=>Array.IndexOf(Characters(doc),obj);
}