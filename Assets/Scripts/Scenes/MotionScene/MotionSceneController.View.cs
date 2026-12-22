using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public sealed partial class MotionSceneController {
 readonly List<LineRenderer> lines=new();Material lineMaterial;int lineCount;int dragAxis=-1;Plane dragPlane;Vector3 dragStart,dragOrigin,dragDirection;Quaternion dragRotation;bool viewportFocused;
 readonly Color[] axisColors={new(1,.25f,.25f),new(.25f,1,.25f),new(.3f,.55f,1)};
 bool ViewPoint(Vector2 screen,out Vector2 uv){var canvas=view.GetComponentInParent<Canvas>();var eventCam=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(view.rectTransform,screen,eventCam,out var local)){uv=default;return false;}var r=view.rectTransform.rect;uv=new Vector2((local.x-r.xMin)/r.width,(local.y-r.yMin)/r.height);return uv.x>=0&&uv.x<=1&&uv.y>=0&&uv.y<=1;}
 Vector2 ScreenPoint(Vector3 world){var p=previewCamera.WorldToViewportPoint(world);var r=view.rectTransform.rect;var local=new Vector3(r.xMin+p.x*r.width,r.yMin+p.y*r.height);var canvas=view.GetComponentInParent<Canvas>();return RectTransformUtility.WorldToScreenPoint(canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera,view.rectTransform.TransformPoint(local));}
 // The look-at handle is independent from the bone endpoint, which stays on its fixed-radius arc.
 MotionObject aimObject;string aimBone;int aimFrame;bool aimActive,aimBaselineActive;
 Vector3 aimTarget,aimPivot,aimDirection;Quaternion aimParentRotation;string aimParentBone;
 int ControlBone(MotionObject o,int index){
  if(o.kind==MotionObjectKind.Effect||index<0||index>=o.bones.Count)return index;
  string name=o.bones[index].name;int marker=name.IndexOf("_wgt_",StringComparison.Ordinal);
  if(marker<0)return index;
  string control=name.Substring(0,marker);int mapped=o.bones.FindIndex(b=>b.name==control);
  return mapped>=0?mapped:index;
 }
 int AimParentIndex(MotionObject o,string joint){
  if(runtime==null||o==null)return -1;
  int selected=o.bones.FindIndex(b=>b.name==joint);if(selected<0)return -1;
  int control=ControlBone(o,selected),parent=ControlBone(o,o.bones[control].parent);
  Vector3 endpoint=runtime.World(o,joint,frame).GetColumn(3);var seen=new HashSet<int>();
  while(parent>=0&&parent<o.bones.Count&&seen.Add(parent)){
   Vector3 pivot=runtime.World(o,o.bones[parent].name,frame).GetColumn(3);
   if((endpoint-pivot).sqrMagnitude>1e-10f)return parent;
   parent=ControlBone(o,o.bones[parent].parent);
  }
  return -1;
 }
 bool IsFbxBone(MotionObject o,string joint)=>o?.kind==MotionObjectKind.Effect&&!string.IsNullOrEmpty(joint)&&doc.effects.Any(l=>l.id==o.id&&l.IsFbx);
 bool UsesAimControl=>(Selected?.kind==MotionObjectKind.Character||IsFbxBone(Selected,bone))&&bone!=""&&Selected.lockBoneLength&&!Hip(Selected,bone)&&!rotate&&AimParentIndex(Selected,bone)>=0;
 void ResetAimTarget(){aimActive=false;aimBaselineActive=false;aimObject=null;}
 void EnsureAimTarget(MotionObject o,string joint){
  if(aimActive&&ReferenceEquals(aimObject,o)&&aimBone==joint&&aimFrame==frame)return;
  aimObject=o;aimBone=joint;aimFrame=frame;aimTarget=runtime.World(o,joint,frame).GetColumn(3);aimActive=true;aimBaselineActive=false;
 }
 Vector3 Origin {get{
  if(Selected==null)return Vector3.zero;
  if(UsesAimControl){EnsureAimTarget(Selected,bone);return aimTarget;}
  aimActive=false;return runtime.World(Selected,bone,frame).GetColumn(3);
 }}
 void BeginAimDrag(){
  aimBaselineActive=false;if(!UsesAimControl)return;EnsureAimTarget(Selected,bone);
  aimParentBone=Selected.bones[AimParentIndex(Selected,bone)].name;
  var pivot=runtime.World(Selected,aimParentBone,frame);aimPivot=pivot.GetColumn(3);aimParentRotation=IsFbxBone(Selected,bone)?Selected.Pose(aimParentBone,frame).rotation:pivot.rotation;
  aimDirection=(Vector3)runtime.World(Selected,bone,frame).GetColumn(3)-aimPivot;aimBaselineActive=true;
 }
 void SetTransformTool(bool rotation){rotate=rotation;ResetAimTarget();BuildKeys();Evaluate();RefreshInspector();}
 float HandleSize=>Mathf.Max(.15f,Vector3.Distance(previewCamera.transform.position,Origin)*.13f);
 Vector2 rotationPointer,rotationTangent;
 float rotationRadius;
 Quaternion localDragRotation;
 static Vector3 LocalAxis(int axis)=>axis==0?Vector3.right:axis==1?Vector3.up:Vector3.forward;
 void StartJointRotation(Vector2 pointer){
  localDragRotation=Selected.Pose(bone,frame).rotation;
  rotationPointer=pointer;
  // Use the projected tangent for edge-on rings where ray hits are unstable.
  rotationTangent=Vector2.zero;
  var viewDirection=(dragOrigin-previewCamera.transform.position).normalized;
  if(Mathf.Abs(Vector3.Dot(viewDirection,dragDirection))>.25f)return;
  var axis=Vector3.Cross(dragDirection,viewDirection).normalized;
  var radius=ScreenPoint(dragOrigin+axis*HandleSize)-ScreenPoint(dragOrigin);
  rotationRadius=Mathf.Max(24f,radius.magnitude);
  rotationTangent=-radius.normalized;
 }
 Vector3 Axis(int axis){var v=axis==0?Vector3.right:axis==1?Vector3.up:Vector3.forward;return bone==""||UsesAimControl?v:runtime.World(Selected,bone,frame).rotation*v;}
 void Line(Vector3 a,Vector3 b,Color color,float width=.008f){
  if(lineMaterial==null){var shader=Resources.Load<Shader>("MotionGizmo");lineMaterial=new Material(shader!=null?shader:Shader.Find("Sprites/Default"));}
  if(lineCount>=lines.Count){var go=new GameObject("Motion handle");go.transform.SetParent(modelParent,false);var l=go.AddComponent<LineRenderer>();l.useWorldSpace=true;l.positionCount=2;l.sharedMaterial=lineMaterial;l.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;l.receiveShadows=false;lines.Add(l);}
  var line=lines[lineCount++];line.gameObject.SetActive(true);line.startWidth=line.endWidth=width;line.startColor=line.endColor=color;line.SetPosition(0,a);line.SetPosition(1,b);
 }
 void Marker(Vector3 p,float size,Color color){Line(p-Vector3.right*size,p+Vector3.right*size,color);Line(p-Vector3.up*size,p+Vector3.up*size,color);Line(p-Vector3.forward*size,p+Vector3.forward*size,color);}
 void DrawGizmos(){
  lineCount=0;
  if(doc!=null&&!shotView.isOn){
   if(StadiumRoot==null)for(int i=-5;i<=5;i++){Line(new Vector3(i,0,-5),new Vector3(i,0,5),new Color(.4f,.4f,.4f,.3f),.002f);Line(new Vector3(-5,0,i),new Vector3(5,0,i),new Color(.4f,.4f,.4f,.3f),.002f);}
   foreach(var o in doc.objects.Where(CanSelect)){
    if((o.kind==MotionObjectKind.Character&&runtime.Actors.ContainsKey(o.id)||o.kind==MotionObjectKind.Effect)&&o.bones.Count>0){
     if(o.id==objectId)for(int i=0;i<o.bones.Count;i++){var b=o.bones[i];Vector3 p=runtime.World(o,b.name,frame).GetColumn(3);if(b.parent>=0&&b.parent<o.bones.Count)Line(p,runtime.World(o,o.bones[b.parent].name,frame).GetColumn(3),BoneMarkerColor(o,b.name),.005f);Marker(p,.018f,BoneMarkerColor(o,b.name));}
    }
    if(o.kind==MotionObjectKind.Effect&&o.id==objectId)Marker(runtime.World(o,"",frame).GetColumn(3),.08f,Color.yellow);
    if(o.kind==MotionObjectKind.Camera){var p=o.Pose("",frame);Marker(p.position,.1f,Color.yellow);float h=Mathf.Tan(p.fov*Mathf.Deg2Rad*.5f)*.5f,w=h*previewCamera.aspect;Vector3[] corners={new(-w,-h,.5f),new(w,-h,.5f),new(w,h,.5f),new(-w,h,.5f)};for(int i=0;i<4;i++){var a=p.position+p.rotation*corners[i];var b=p.position+p.rotation*corners[(i+1)%4];Line(p.position,a,Color.yellow,.004f);Line(a,b,Color.yellow,.004f);}}
   }
   if(UsesAimControl){
    Vector3 endpoint=runtime.World(Selected,bone,frame).GetColumn(3);var target=Origin;
    Marker(target,HandleSize*.055f,new Color(1,.65f,.1f));
    if((target-endpoint).sqrMagnitude>1e-8f)Line(endpoint,target,new Color(1,.8f,.2f,.8f),.003f);
   }
   if(TransformEditable)for(int a=0;a<3;a++){
    var direction=Axis(a);float s=HandleSize;
    if(!rotate){Line(Origin,Origin+direction*s,axisColors[a],s*.025f);Marker(Origin+direction*s,s*.045f,axisColors[a]);}
    else{var basis=Vector3.Cross(direction,Mathf.Abs(Vector3.Dot(direction,Vector3.up))>.9f?Vector3.right:Vector3.up).normalized;var second=Vector3.Cross(direction,basis);for(int j=0;j<48;j++){float x=j*Mathf.PI*2/48,y=(j+1)*Mathf.PI*2/48;Line(Origin+(basis*Mathf.Cos(x)+second*Mathf.Sin(x))*s,Origin+(basis*Mathf.Cos(y)+second*Mathf.Sin(y))*s,axisColors[a],s*.02f);}}
   }
  }
  for(int i=lineCount;i<lines.Count;i++)lines[i].gameObject.SetActive(false);
 }
 static float SegmentDistance(Vector2 p,Vector2 a,Vector2 b){var d=b-a;float t=d.sqrMagnitude<.01f?0:Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude);return Vector2.Distance(p,a+d*t);}
 int PickAxis(Vector2 pointer){if(!TransformEditable)return -1;float best=12;int pick=-1;for(int a=0;a<3;a++){
  if(!rotate){float distance=SegmentDistance(pointer,ScreenPoint(Origin+Axis(a)*HandleSize*.15f),ScreenPoint(Origin+Axis(a)*HandleSize));if(distance<best){best=distance;pick=a;}}
  else{var direction=Axis(a);var basis=Vector3.Cross(direction,Mathf.Abs(Vector3.Dot(direction,Vector3.up))>.9f?Vector3.right:Vector3.up).normalized;var second=Vector3.Cross(direction,basis);for(int j=0;j<48;j++){float x=j*Mathf.PI*2/48,y=(j+1)*Mathf.PI*2/48;float d=SegmentDistance(pointer,ScreenPoint(Origin+(basis*Mathf.Cos(x)+second*Mathf.Sin(x))*HandleSize),ScreenPoint(Origin+(basis*Mathf.Cos(y)+second*Mathf.Sin(y))*HandleSize));if(d<best){best=d;pick=a;}}}
 }return pick;}
 internal void PointerDown(PointerEventData e){
  if(doc==null||Effects?.ModalOpen==true||Loading.IsRunning||characterPanel.activeSelf||confirmPanel.activeSelf||!ViewPoint(e.position,out var uv))return;viewportFocused=true;
  if(e.button==PointerEventData.InputButton.Right){
   UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
   if(shotView.isOn){freePosition=previewCamera.transform.position;freeRotation=previewCamera.transform.rotation;shotView.SetIsOnWithoutNotify(false);Evaluate();}
   return;
  }
  if(e.button!=PointerEventData.InputButton.Left||shotView.isOn)return;
  var ray=previewCamera.ViewportPointToRay(uv);dragAxis=UsesAimControl&&Vector2.Distance(e.position,ScreenPoint(Origin))<10?3:PickAxis(e.position);
  if(dragAxis>=0){Effects?.LeaveColorTimeline();BeginEdit();dragOrigin=Origin;dragRotation=runtime.World(Selected,bone,frame).rotation;dragDirection=dragAxis==3?Vector3.zero:Axis(dragAxis);BeginAimDrag();if(rotate&&IsFbxBone(Selected,bone))StartJointRotation(e.position);var normal=dragAxis==3?previewCamera.transform.forward:rotate?dragDirection:Vector3.Cross(dragDirection,Vector3.Cross(previewCamera.transform.forward,dragDirection)).normalized;if(normal.sqrMagnitude<.001f)normal=previewCamera.transform.up;dragPlane=new Plane(normal,dragOrigin);if(dragPlane.Raycast(ray,out var distance))dragStart=ray.GetPoint(distance);else dragStart=dragOrigin;return;}
  float best=14;MotionObject chosen=null;string joint="";
  foreach(var o in doc.objects.Where(CanSelect)){
   if((o.kind==MotionObjectKind.Character||o.kind==MotionObjectKind.Effect)&&o.id==objectId)foreach(var b in o.bones){var p=(Vector3)runtime.World(o,b.name,frame).GetColumn(3);if(previewCamera.WorldToViewportPoint(p).z<=0)continue;float d=Vector2.Distance(e.position,ScreenPoint(p));if(d<best){best=d;chosen=o;joint=b.name;}}
  }
  if(chosen==null){float nearest=float.PositiveInfinity;foreach(var o in doc.objects.Where(CanPick)){
   if(o.kind==MotionObjectKind.Camera){if(Vector2.Distance(e.position,ScreenPoint(o.Pose("",frame).position))<14){chosen=o;joint="";break;}continue;}
   var root=ObjectRoot(o);if(root==null)continue;var renderers=root.GetComponentsInChildren<Renderer>().Where(r=>r.enabled&&r.gameObject.activeInHierarchy).ToArray();if(renderers.Length==0)continue;var bounds=renderers[0].bounds;foreach(var renderer in renderers.Skip(1))bounds.Encapsulate(renderer.bounds);if(bounds.IntersectRay(ray,out float distance)&&distance<nearest){nearest=distance;chosen=o;joint="";}
  }}
  if(Effects!=null&&chosen!=null&&joint==""&&chosen.id!=Selected?.id){var layer=doc.effects.FirstOrDefault(e=>e.id==chosen.id);var group=doc.effects.FirstOrDefault(e=>e.assembly&&(e.id==layer?.assemblyId||!string.IsNullOrEmpty(layer?.parentId)&&doc.effects.Any(p=>p.id==layer.parentId&&p.assemblyId==e.id)));if(group!=null)chosen=doc.objects.First(o=>o.id==group.id);}
  Select(chosen?.id,joint);
 }
 internal void PointerDrag(PointerEventData e){
  if(e.button!=PointerEventData.InputButton.Left||dragAxis<0||!dragEditing||Selected==null)return;
  if(rotate&&IsFbxBone(Selected,bone)&&rotationTangent!=Vector2.zero){
   RotateJoint(Vector2.Dot(e.position-rotationPointer,rotationTangent)*Mathf.Rad2Deg/rotationRadius);
   Evaluate();RefreshInspector();return;
  }
  ViewPoint(e.position,out var uv);var ray=previewCamera.ViewportPointToRay(uv);if(!dragPlane.Raycast(ray,out var distance))return;var hit=ray.GetPoint(distance);
  if(rotate){var a=dragStart-dragOrigin;var b=hit-dragOrigin;if(a.sqrMagnitude<1e-8f||b.sqrMagnitude<1e-8f)return;float angle=Vector3.SignedAngle(a,b,dragDirection);if(IsFbxBone(Selected,bone))RotateJoint(angle);else SetWorldRotation(Selected,bone,Quaternion.AngleAxis(angle,dragDirection)*dragRotation);}
  else SetWorldPosition(Selected,bone,dragAxis==3?dragOrigin+hit-dragStart:dragOrigin+dragDirection*Vector3.Dot(hit-dragStart,dragDirection));
  Evaluate();RefreshInspector();
 }
 void RotateJoint(float angle){
  var pose=Selected.Pose(bone,frame);
  pose.rotation=localDragRotation*Quaternion.AngleAxis(angle,LocalAxis(dragAxis));
  Selected.Track(bone).Put(frame,pose);
 }
 internal void PointerUp(PointerEventData e){if(e.button==PointerEventData.InputButton.Left&&dragAxis>=0){dragAxis=-1;aimBaselineActive=false;EndEdit();}}
 Matrix4x4 ParentWorld(MotionObject o,string joint){int i=o.bones.FindIndex(b=>b.name==joint);if(i<0)return Matrix4x4.identity;int parent=o.bones[i].parent;return parent>=0&&parent<o.bones.Count?runtime.World(o,o.bones[parent].name,frame):o.kind==MotionObjectKind.Effect?runtime.EffectLayers.BoneRoot(o.id):runtime.World(o,"",frame);}
 void SetWorldRotation(MotionObject o,string joint,Quaternion value){var p=o.Pose(joint,frame);if(joint==""&&o.kind==MotionObjectKind.Effect&&doc.effects.First(e=>e.id==o.id).animationBaked){var root=runtime.EffectLayers.TransformWorld(o.id);Vector3 pivot=runtime.World(o,"",frame).GetColumn(3);Vector3 offset=pivot-(Vector3)root.GetColumn(3);p.position=runtime.EffectLayers.Base(o.id).inverse.MultiplyPoint3x4(pivot-value*Quaternion.Inverse(root.rotation)*offset);}p.rotation=joint==""?(o.kind==MotionObjectKind.Effect?Quaternion.Inverse(runtime.EffectLayers.Base(o.id).rotation)*value:value):Quaternion.Inverse(ParentWorld(o,joint).rotation)*value;o.Track(joint).Put(frame,p);}
 internal void SetWorldPosition(MotionObject o,string joint,Vector3 target){
  var p=o.Pose(joint,frame);
  if(joint==""){if(o.kind==MotionObjectKind.Effect&&doc.effects.First(e=>e.id==o.id).animationBaked)target+=(Vector3)runtime.EffectLayers.TransformWorld(o.id).GetColumn(3)-(Vector3)runtime.World(o,"",frame).GetColumn(3);p.position=o.kind==MotionObjectKind.Effect?runtime.EffectLayers.Base(o.id).inverse.MultiplyPoint3x4(target):target;o.Track().Put(frame,p);return;}
  var current=(Vector3)runtime.World(o,joint,frame).GetColumn(3);
  if(o.lockBoneLength&&Hip(o,joint)){var root=o.Pose("",frame);root.position+=o.kind==MotionObjectKind.Effect?runtime.EffectLayers.Base(o.id).inverse.MultiplyVector(target-current):target-current;o.Track().Put(frame,root);return;}
  if(o.lockBoneLength){
   int parent=AimParentIndex(o,joint);if(parent<0)return;EnsureAimTarget(o,joint);aimTarget=target;
   string parentName=o.bones[parent].name;var matrix=runtime.World(o,parentName,frame);
   bool baseline=aimBaselineActive&&dragEditing&&ReferenceEquals(aimObject,o)&&aimBone==joint&&aimFrame==frame&&aimParentBone==parentName;
   Vector3 center=baseline?aimPivot:(Vector3)matrix.GetColumn(3),a=baseline?aimDirection:current-center,b=target-center;
   if(a.sqrMagnitude<1e-9f||b.sqrMagnitude<1e-9f)return;
   if(IsFbxBone(o,joint)){
    // Solve in local space before ancestor scale.
    var inverse=ParentWorld(o,parentName).inverse;
    a=inverse.MultiplyVector(a);b=inverse.MultiplyVector(b);
    if(a.sqrMagnitude<1e-14f||b.sqrMagnitude<1e-14f)return;
    var pose=o.Pose(parentName,frame);
    pose.rotation=Quaternion.FromToRotation(a/a.magnitude,b/b.magnitude)*(baseline?aimParentRotation:pose.rotation);
    o.Track(parentName).Put(frame,pose);
   }else SetWorldRotation(o,parentName,Quaternion.FromToRotation(a,b)*(baseline?aimParentRotation:matrix.rotation));
  }
  else{p.position=ParentWorld(o,joint).inverse.MultiplyPoint3x4(target);o.Track(joint).Put(frame,p);}
 }
 void Navigation(){
  if(Effects?.ModalOpen==true||TextFocus||dragEditing||shotView.isOn||playing||characterPanel.activeSelf||confirmPanel.activeSelf||!viewportFocused||Mouse.current==null||Keyboard.current==null||Selected!=null&&!Mouse.current.rightButton.isPressed||!ViewPoint(Mouse.current.position.ReadValue(),out _))return;
  var k=Keyboard.current;float x=(k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0),z=(k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0),y=(k.eKey.isPressed?1:0)-(k.qKey.isPressed?1:0);float speed=k.leftShiftKey.isPressed?6:2;
  freePosition+=(freeRotation*new Vector3(x,0,z)+Vector3.up*y)*Time.unscaledDeltaTime*speed;
  if(Mouse.current.rightButton.isPressed){var delta=Mouse.current.delta.ReadValue();var e=freeRotation.eulerAngles;freeRotation=Quaternion.Euler(e.x-delta.y*.15f,e.y+delta.x*.15f,0);}
  if(x!=0||y!=0||z!=0||Mouse.current.rightButton.isPressed)Evaluate();
 }
 void DisposeGizmos(){foreach(var line in lines)if(line!=null)CharacterManager.DestroyRuntimeObject(line.gameObject);if(lineMaterial!=null)Destroy(lineMaterial);lines.Clear();}
}
