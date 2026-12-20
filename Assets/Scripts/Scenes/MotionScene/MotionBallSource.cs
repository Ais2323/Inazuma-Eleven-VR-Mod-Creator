using System;
using System.IO;
using System.Linq;
using G4Composition;
using G4Runtime;

// Recover local ball animation omitted by older imports. Explicit bone edits win.
internal static class MotionBallSource {
 internal static bool Needed(MotionMakerDocument doc,MotionObject ball)=>ball.kind==MotionObjectKind.Ball&&ball.bones.Count==0&&!ball.tracks.Any(t=>!string.IsNullOrEmpty(t.bone))&&!string.IsNullOrEmpty(ball.sourceActor)&&!string.IsNullOrEmpty(doc.sourceEvent)&&!string.IsNullOrEmpty(doc.sourceMotion);
 internal static G4AnimationBank.Clip Read(MotionMakerDocument doc,MotionObject ball){
  var ev=HissatsuEvent.Read(doc.sourceEvent);var cut=ev.Cuts.Single(c=>c.Name==doc.sourceMotion);
  string Expand(string s)=>s?.Replace("<TYPE>","01").Replace("<NO>","01").Replace("<VARIATION>","00").Replace("<ASSIGN>",doc.assignedModel??"<ASSIGN>");
  var command=ev.Commands.Where(c=>c.Code==HissatsuEvent.Motion&&Expand(c.Text(0))==ball.sourceActor&&(c.Cut==cut.Name||c.Frame==cut.Start)).OrderBy(c=>c.Frame==cut.Start?1:0).LastOrDefault();
  string name=command?.Text(1)??cut.Name;
  string Resolve(string p)=>HissatsuEvent.Resolve(Expand(p).Replace("<CHARA>",ball.sourceActor).Replace("<CUT>",name));
  string reference=command?.Text(5);if(string.IsNullOrEmpty(reference)||reference=="NONE")reference=Path.Combine(ev.Directory,ev.Name+"_<CHARA>_<CUT>.g4pk");string path=Resolve(reference);
  if(!File.Exists(path)){var load=ev.Commands.LastOrDefault(c=>c.Code==0xD552FA5D&&Expand(c.Text(0))==ball.sourceActor&&c.Text(3)==cut.Name);if(load!=null)path=Resolve(load.Text(1));}
  if(!File.Exists(path))throw new FileNotFoundException("Missing imported ball motion: "+doc.sourceEvent+" / "+cut.Name,path);
  var blocks=G4AnimationBank.Package(File.ReadAllBytes(path),path);if(!blocks.TryGetValue("G4MT",out var bytes))throw new InvalidDataException("Imported ball has no motion bank: "+path);
  return G4AnimationBank.Read(bytes,path).Find(name)??throw new InvalidDataException("Missing imported ball clip: "+path+" / "+name);
 }
 internal static void Capture(MotionMakerDocument doc,MotionObject ball,HissatsuActor actor){
  if(!Needed(doc,ball))return;var clip=Read(doc,ball);var cut=HissatsuEvent.Read(doc.sourceEvent).Cuts.Single(c=>c.Name==doc.sourceMotion);var rest=actor.RestLocalPose();
  for(int i=0;i<rest.Length;i++)ball.bones.Add(new MotionBone{name=actor.Rig.Names[i],parent=actor.Rig.Parents[i]>=rest.Length||actor.Rig.Parents[i]==i?-1:actor.Rig.Parents[i],rest=rest[i]});
  for(int frame=0;frame<=doc.lengthFrames;frame++){
   float seconds=(doc.sourceStart+Math.Min(frame,Math.Max(0,doc.sourceEnd-doc.sourceStart-1))-cut.Start)/60f;actor.Evaluate(clip,seconds);var pose=actor.CaptureLocalPose();for(int i=0;i<pose.Length;i++)ball.Track(actor.Rig.Names[i]).Put(frame,pose[i]);
  }
  foreach(var track in ball.tracks.Where(t=>!string.IsNullOrEmpty(t.bone)))MotionRuntime.Reduce(track);
 }
 internal static void Restore(MotionMakerDocument doc){
  foreach(var ball in doc.objects.Where(o=>Needed(doc,o)).ToArray()){
   string path=Path.Combine(DumpDataManager.CommonPath,"chr/b000001/b000001.g4pkm");var blocks=G4AnimationBank.Package(File.ReadAllBytes(path),path);var rig=G4Skeleton.Read(blocks["G4SK"],path,"Imported ball motion");var actor=new HissatsuActor("Imported ball motion",rig,null,true);
   try{Capture(doc,ball,actor);}finally{CharacterManager.DestroyRuntimeObject(actor.Root);}
  }
 }
}
