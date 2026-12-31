using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal sealed class MotionRuntime : IDisposable {
 internal readonly GameObject Root;internal MotionMakerDocument Document;internal readonly Dictionary<string,HissatsuActor> Actors=new();
 readonly Dictionary<string,string> appearances=new();readonly Camera camera;readonly bool effects;HissatsuPreview context;bool disposed;
 internal EffectRuntime EffectLayers;
 internal MotionRuntime(MotionMakerDocument doc,Transform parent,Camera camera,bool effects=false){Document=doc;this.camera=camera;this.effects=effects;Root=new GameObject("Motion_"+doc.name);Root.transform.SetParent(parent,false);}
 internal IEnumerator Load(Func<bool> cancelled){
  if(effects&&!Document.effectWorkspace&&!string.IsNullOrEmpty(Document.sourceEvent)){
   context=new HissatsuPreview(HissatsuEvent.Read(Document.sourceEvent),Root.transform,camera,Document.assignedModel,Document.assignedPath,Document.neutralIncomingBall);
   yield return context.Load(cancelled);if(cancelled())yield break;context.Root.SetActive(true);
  }
  yield return Synchronize(cancelled);if(!cancelled())Evaluate(0);
 }
 internal IEnumerator Synchronize(Func<bool> cancelled){
  var lead=MotionCast.Characters(Document).FirstOrDefault(c=>c.role==MotionCharacterRole.Initiator);
  foreach(var pair in Actors)pair.Value.Root.SetActive(Document.objects.Any(o=>o.id==pair.Key));
  foreach(var o in Document.objects.Where(o=>o.kind==MotionObjectKind.Character||o.kind==MotionObjectKind.Ball)){
   if(cancelled())yield break;
   var model=o.kind==MotionObjectKind.Character&&o.role==MotionCharacterRole.Initiator?lead:o;
   string appearance=o.kind==MotionObjectKind.Character?model.characterId+"|"+o.bodyFamily:"ball";
   Actors.TryGetValue(o.id,out var actor);
   if(actor==null||appearances[o.id]!=appearance){
    var replacement=o.kind==MotionObjectKind.Character?HissatsuActor.Demo(o.id,Root.transform,model.characterId,o.bodyFamily):HissatsuActor.Resource(o.id,"chr/b000001/b000001.g4pkm",Root.transform,true);
    if(o.kind==MotionObjectKind.Character&&o.bones.Any(b=>!replacement.Rig.Names.Contains(b.name))){CharacterManager.DestroyRuntimeObject(replacement.Root);throw new InvalidOperationException("Incompatible motion skeleton: "+o.name);}
    if(actor!=null){actor.Root.SetActive(false);CharacterManager.DestroyRuntimeObject(actor.Root);}
    actor=replacement;Actors[o.id]=actor;appearances[o.id]=appearance;
   }
   if(o.bones.Count==0&&o.kind==MotionObjectKind.Character){
    var rest=actor.RestLocalPose();for(int i=0;i<rest.Length;i++)o.bones.Add(new MotionBone{name=actor.Rig.Names[i],parent=actor.Rig.Parents[i]>=rest.Length||actor.Rig.Parents[i]==i?-1:actor.Rig.Parents[i],rest=rest[i]});
   }
   if(o.kind==MotionObjectKind.Character&&o.bones.Any(b=>!actor.Rig.Names.Contains(b.name)))throw new InvalidOperationException("Incompatible motion skeleton: "+o.name);
   MotionBallSource.Capture(Document,o,actor);actor.Root.SetActive(true);Loading.UpdateText(o.name);yield return null;
  }
  if(Document.effectWorkspace){EffectLayers??=new EffectRuntime(Root.transform,camera);yield return EffectLayers.Synchronize(Document,cancelled,Actors);}
 }
 internal void Evaluate(float frame,bool applyCamera=true){
  frame=Mathf.Clamp(frame,0,Document.lengthFrames);
  if(context!=null){float time=Document.SourceFrame(frame)/60f;context.Evaluate(time,applyCamera:applyCamera);context.HideMotionActors();}
  foreach(var o in Document.objects){var key=o.Pose("",frame);
   if(o.kind==MotionObjectKind.Camera){if(!applyCamera)continue;camera.transform.SetPositionAndRotation(key.position,key.rotation);camera.fieldOfView=Mathf.Clamp(key.fov,1,179);camera.nearClipPlane=o.nearClip;camera.farClipPlane=o.farClip;continue;}
   if(!Actors.TryGetValue(o.id,out var actor))continue;
   actor.Root.SetActive(key.visible);
   actor.Root.transform.SetLocalPositionAndRotation(key.position,key.rotation);actor.Root.transform.localScale=key.scale;
   if(o.kind==MotionObjectKind.Character||o.bones.Count>0)actor.ApplyMotionPose(o,frame,key.visible);else actor.Evaluate(null,0);
   if(o.kind==MotionObjectKind.Character){actor.SetExpression(0,MotionExpressions.Value(o.faceExpressions,frame));actor.SetExpression(1,MotionExpressions.Value(o.mouthExpressions,frame));}
   if(key.visible)actor.ApplyBillboards(camera);
  }
  EffectLayers?.Evaluate(frame,Document,Actors);
 }
 internal Matrix4x4 World(MotionObject o,string bone,float frame){
  if(o.kind==MotionObjectKind.Camera){var p=o.Pose("",frame);return Matrix4x4.TRS(p.position,p.rotation,p.scale);}
  if(o.kind==MotionObjectKind.Effect)return EffectLayers?.World(o.id,bone)??Matrix4x4.identity;
  if(!Actors.TryGetValue(o.id,out var actor))return Matrix4x4.identity;
  return actor.Root.transform.localToWorldMatrix*(string.IsNullOrEmpty(bone)?Matrix4x4.identity:actor.Bone(bone));
 }
 internal bool SceneVisible(float frame)=>EffectLayers!=null?EffectLayers.SceneVisible(frame,Document):context==null||context.Event.SceneVisibleAt(Document.SourceFrame(frame)/60f);
 public void Dispose(){if(disposed)return;disposed=true;EffectLayers?.Dispose();context?.Dispose();if(Root!=null){Root.SetActive(false);CharacterManager.DestroyRuntimeObject(Root);}Actors.Clear();appearances.Clear();}
 internal static IEnumerator Import(HissatsuMotionClip source,Transform parent,Camera camera,Action<MotionMakerDocument> ready,Func<bool> cancelled){
  var ev=HissatsuEvent.Read(source.sourceEvent);var p=new HissatsuPreview(ev,parent,camera,source.assignedModel,source.assignedPath,source.neutralIncomingBall);
  try{
   yield return p.Load(cancelled);if(cancelled())yield break;
   var d=new MotionMakerDocument{name=source.motion,lengthFrames=source.endFrame-source.startFrame,sourceEvent=source.sourceEvent,sourceMotion=source.motion,sourceStart=source.startFrame,sourceEnd=source.endFrame,sourceSkillId=source.sourceSkillId,sourceResource=source.sourceResource,assignedModel=source.assignedModel,assignedPath=source.assignedPath,neutralIncomingBall=source.neutralIncomingBall};
   var cam=new MotionObject{kind=MotionObjectKind.Camera,name="Camera"};d.objects.Add(cam);
   p.Evaluate(source.startFrame/60f);
   var mapped=new List<(HissatsuActor actor,MotionObject obj)>();int person=0;
   foreach(var pair in p.MotionActors){
    bool character=pair.Key.StartsWith("c00",StringComparison.OrdinalIgnoreCase),ball=pair.Key.StartsWith("b000001",StringComparison.OrdinalIgnoreCase);
    if(!character&&!ball)continue;
    var o=new MotionObject{name=character?"Character "+(++person):"Ball",kind=character?MotionObjectKind.Character:MotionObjectKind.Ball,sourceActor=pair.Key,role=person==1?MotionCharacterRole.Initiator:MotionCharacterRole.Partner};
    {var rest=pair.Value.RestLocalPose();for(int i=0;i<rest.Length;i++){string bone=pair.Value.Rig.Names[i];o.bones.Add(new MotionBone{name=bone,parent=pair.Value.Rig.Parents[i]>=rest.Length||pair.Value.Rig.Parents[i]==i?-1:pair.Value.Rig.Parents[i],rest=rest[i]});o.tracks.Add(new MotionTrack{bone=bone});}}
    d.objects.Add(o);mapped.Add((pair.Value,o));
   }
   for(int f=0;f<=d.lengthFrames;f++){
    if(cancelled())yield break;
    p.Evaluate((source.startFrame+Mathf.Min(f,d.lengthFrames-1))/60f);
    cam.Track().Put(f,new MotionKey{position=camera.transform.position,rotation=camera.transform.rotation,fov=camera.fieldOfView});
    foreach(var a in mapped){
     var t=a.actor.Root.transform;a.obj.Track().Put(f,new MotionKey{visible=a.actor.Root.activeSelf,position=t.localPosition,rotation=t.localRotation,scale=t.localScale});
     if(a.obj.kind==MotionObjectKind.Character){
      void Capture(MotionTrack track,int value){if(track.keys.Count==0||track.keys.Last().expression!=value)track.Put(f,new MotionKey{expression=value});}Capture(a.obj.faceExpressions,a.actor.FaceExpression);Capture(a.obj.mouthExpressions,a.actor.MouthExpression);
      }
     var pose=a.actor.CaptureLocalPose();for(int b=0;b<pose.Length;b++)a.obj.Track(a.actor.Rig.Names[b]).Put(f,pose[b]);
    }
    Loading.UpdateProgress(f*100/Math.Max(1,d.lengthFrames));if(f%4==0)yield return null;
   }
   // A cut can show only the ball or an effect. Keep one real actor with
   // its hidden keys so role validation and later editing still work.
   var declarations=ev.Commands.Where(c=>c.Code==HissatsuEvent.Actor&&c.Text(0)!=null)
    .GroupBy(c=>p.Expand(c.Text(0))).ToDictionary(g=>g.Key,g=>g.First());
   HissatsuEvent.Command Declaration(MotionObject o)=>o.sourceActor!=null&&declarations.TryGetValue(o.sourceActor,out var row)?row:null;
   var people=d.objects.Where(o=>o.kind==MotionObjectKind.Character)
    .OrderBy(o=>Declaration(o)?.Number(2)==7?1:0).ThenBy(o=>Declaration(o)?.Number(4)??0).ToArray();
   var lead=people.FirstOrDefault();
   // Preserve earlier slots when only a later teammate or opponent is on camera.
   var retained=new HashSet<MotionObject>();
   if(lead!=null)retained.Add(lead);
   foreach(var side in people.GroupBy(o=>Declaration(o)?.Number(2)==7)){
    var slots=side.ToArray();
    int last=Array.FindLastIndex(slots,o=>o.Track().keys.Any(k=>k.visible));
    for(int i=0;i<=last;i++)retained.Add(slots[i]);
   }
   d.objects.RemoveAll(o=>!retained.Contains(o)&&o.kind!=MotionObjectKind.Camera&&!o.Track().keys.Any(k=>k.visible));
   int own=0;
   bool assignedDirectOpponent=false;
   foreach(var o in people.Where(o=>d.objects.Contains(o))){
    var declaration=Declaration(o);
    if(declaration?.Number(2)==7&&o!=lead){
     bool direct=!assignedDirectOpponent&&declaration.Number(4)==0;
     o.role=direct?MotionCharacterRole.OpponentKeeper:MotionCharacterRole.Opponent;
     assignedDirectOpponent|=direct;
     continue;
    }
    if(declaration?.Number(2)==6&&declaration.Number(4)==0){o.role=MotionCharacterRole.Initiator;own=1;continue;}
    o.role=own==0?MotionCharacterRole.Initiator:own<4?MotionCharacterRole.Partner:MotionCharacterRole.Performer;
    own++;
   }
   foreach(var t in d.objects.SelectMany(o=>o.tracks))Reduce(t);
   d.Validate();ready(d);
  }finally{p.Dispose();}
 }
 static float RotationError(Quaternion a,Quaternion b){var d=Quaternion.Inverse(a)*b;return 2*Mathf.Atan2(new Vector3(d.x,d.y,d.z).magnitude,Mathf.Abs(d.w))*Mathf.Rad2Deg;}
 internal static void Reduce(MotionTrack t){
  if(t.keys.Count<3)return;var keep=new HashSet<int>{0,t.keys.Count-1};
  void Split(int a,int b){if(b-a<2)return;float worst=1;int index=-1;for(int i=a+1;i<b;i++){
   var sample=MotionKey.Blend(t.keys[a],t.keys[b],Mathf.InverseLerp(t.keys[a].frame,t.keys[b].frame,t.keys[i].frame));var k=t.keys[i];
   float error=Mathf.Max(sample.visible==k.visible?0:100000,Vector3.Distance(sample.position,k.position)/.0001f,RotationError(sample.rotation,k.rotation)/.002f,Vector3.Distance(sample.scale,k.scale)/.0001f,Mathf.Abs(sample.fov-k.fov)/.001f);
   if(error>worst){worst=error;index=i;}}
   if(index>=0){keep.Add(index);Split(a,index);Split(index,b);}
  }
  Split(0,t.keys.Count-1);t.keys=t.keys.Where((k,i)=>keep.Contains(i)).ToList();
 }
}
