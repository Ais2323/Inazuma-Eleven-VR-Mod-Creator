using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using G4Composition;
using SFB;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public sealed partial class MotionSceneController : MonoBehaviour {
 public Camera previewCamera;public RawImage view;public Transform modelParent,treeContent;public GameObject treeTemplate;
 public Text selectionText,timeText,keyText;public InputField nameInput,lengthInput,keyFrameInput,fovInput,nearInput,farInput;
 public InputField[] positionInputs,rotationInputs;public Dropdown roleDropdown;public Toggle boneLock,shotView;
 public Button newButton,saveButton,loadButton,backButton,saveApplyButton,addCharacterButton,addBallButton,deleteObjectButton,playButton,previousFrameButton,nextFrameButton,undoButton,redoButton,addKeyButton,deleteKeyButton,moveToolButton,rotateToolButton,appearanceButton,focusButton;
 public Slider timeSlider;public RectTransform keyArea;public GameObject keyTemplate;
 public GameObject characterPanel,confirmPanel;public InputField characterSearch;public Transform characterRows;public Button characterRowTemplate,characterPrevious,characterNext,characterClose,confirmYes,confirmNo;public Text characterPage;
 MotionMakerDocument doc;MotionRuntime runtime;string currentFile,saved;readonly Stack<string> undo=new(),redo=new();string editBefore;int ticket,frame,selectedKey=-1;bool playing,refreshing,rotate,dragEditing;
 string objectId,bone="";readonly HashSet<string> expanded=new();readonly List<GameObject> treeRows=new(),keyRows=new();
 readonly List<(string Id,string Label)> characters=new();readonly List<Button> characterButtons=new();List<(string Id,string Label)> characterFiltered;int characterPageIndex;Action confirmAction;
 RenderTexture texture;Vector3 freePosition=new(.75f,2,-6);Quaternion freeRotation=Quaternion.LookRotation(new Vector3(-.75f,-1,6));float lastFrame;
 internal MotionMakerDocument Document=>doc;internal int Frame=>frame;internal MotionObject Selected=>doc?.objects.FirstOrDefault(o=>o.id==objectId);
 static string T(string key)=>LocalizationManager.GetText(key,"MotionScene");
 static string Number(float v)=>v.ToString("0.####",CultureInfo.InvariantCulture);
 static bool Parse(string s,out float v)=>float.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&!float.IsNaN(v)&&!float.IsInfinity(v);
 // Unity keeps managed references to destroyed UI objects; ?. does not check Unity's null.
 bool TextFocus {
  get {
   var events=EventSystem.current;
   if(events==null)return false;
   var selected=events.currentSelectedGameObject;
   if(selected==null||!selected.activeInHierarchy)return false;
   var input=selected.GetComponent<InputField>();
   return input!=null&&input.isActiveAndEnabled&&input.isFocused;
  }
 }
 static void ClearSelectionWithin(Transform parent){
  var events=EventSystem.current;
  if(events==null||parent==null)return;
  var selected=events.currentSelectedGameObject;
  if(selected!=null&&selected.transform.IsChildOf(parent))events.SetSelectedGameObject(null);
 }
 IEnumerator Start(){
  Bind();if(!DumpDataManager.ValidateSavedPath()){AppLog.Error(DumpDataManager.LastError,this);yield break;}
  Effects=GetComponent<EffectSceneController>();yield return Loading.Track(InitializeScene(),"LoadingInitialize");
 }
 IEnumerator InitializeDocument(){
  if(Effects!=null){yield return InitializeEffects();yield break;}
  saveApplyButton.gameObject.SetActive(MotionEditorSession.Apply!=null);
  if(MotionEditorSession.Pending!=null){var p=MotionEditorSession.Pending;MotionEditorSession.Pending=null;yield return LoadDocument(p.Copy(),null);}
  else if(MotionEditorSession.Source!=null){var source=MotionEditorSession.Source;MotionEditorSession.Source=null;MotionMakerDocument imported=null;yield return MotionRuntime.Import(source,modelParent,previewCamera,d=>imported=d,()=>!isActiveAndEnabled);if(imported!=null)yield return LoadDocument(imported,null);}
  else yield return LoadDocument(MotionMakerDocument.New(),null);
 }
 [SerializeField] GameObject cameraSettings, characterSettings;
 void Bind(){
  InitializeExpressions();
  BindFbxActions();
  BindTimeEditor();
  treeTemplate.SetActive(false);keyTemplate.SetActive(false);characterRowTemplate.gameObject.SetActive(false);characterPanel.SetActive(false);confirmPanel.SetActive(false);
  newButton.onClick.AddListener(()=>Confirm(()=>{if(Effects!=null)Effects.New();else RunLoad(MotionMakerDocument.New(),null);}));
  saveButton.onClick.AddListener(()=>Save(false));loadButton.onClick.AddListener(()=>Confirm(Load));backButton.onClick.AddListener(()=>Confirm(Return));saveApplyButton.onClick.AddListener(()=>Save(true));
  saveApplyButton.gameObject.SetActive(MotionEditorSession.Apply!=null);
  addCharacterButton.onClick.AddListener(ChooseNewRole);addBallButton.onClick.AddListener(()=>AddObject(MotionObjectKind.Ball));deleteObjectButton.onClick.AddListener(DeleteObject);
  playButton.onClick.AddListener(()=>{if(doc==null)return;Effects?.StopAudioAudition();playing=!playing;if(playing&&frame>=doc.lengthFrames)frame=0;lastFrame=frame;if(playing)BeginAudioPlayback();else StopAudio();});
  previousFrameButton.onClick.AddListener(()=>SetFrame(frame-1));nextFrameButton.onClick.AddListener(()=>SetFrame(frame+1));
  timeSlider.wholeNumbers=true;timeSlider.onValueChanged.AddListener(v=>{if(!refreshing)SetFrame(Mathf.RoundToInt(v));});
  lengthInput.onEndEdit.AddListener(s=>{if(Effects!=null){RefreshInspector();return;}if(!Parse(s,out var seconds)||seconds<1f/60||seconds>int.MaxValue/60f){RefreshInspector();return;}Edit(()=>doc.lengthFrames=Math.Max(1,Mathf.RoundToInt(seconds*60)));});
  nameInput.onEndEdit.AddListener(s=>{if(Selected!=null&&bone=="")Edit(()=>Selected.name=s);});
  LocalizationObject.BindOptions(roleDropdown,"MotionScene",RoleKeys);
  roleDropdown.onValueChanged.AddListener(i=>{
   if(refreshing||Selected?.kind!=MotionObjectKind.Character)return;
   var role=(MotionCharacterRole)i;
   if(!RoleAvailable(role,Selected)){RefreshInspector();return;}
   BeginEdit();Selected.role=role;Loading.Run(()=>FinishObjectEdit());
  });
  boneLock.onValueChanged.AddListener(v=>{if(!refreshing&&Selected!=null)Edit(()=>{Selected.lockBoneLength=v;ResetAimTarget();});});
  shotView.onValueChanged.AddListener(_=>Evaluate());
  for(int i=0;i<3;i++){int axis=i;positionInputs[i].onEndEdit.AddListener(s=>Numeric(axis,s,false));rotationInputs[i].onEndEdit.AddListener(s=>Numeric(axis,s,true));}
  fovInput.onEndEdit.AddListener(s=>{if(Selected?.kind==MotionObjectKind.Camera&&Parse(s,out float v))Edit(()=>{var p=Selected.Pose("",frame);p.fov=Mathf.Clamp(v,1,179);Selected.Track().Put(frame,p);});});
  nearInput.onEndEdit.AddListener(s=>{if(Selected?.kind==MotionObjectKind.Camera&&Parse(s,out float v)&&v>0&&v<Selected.farClip)Edit(()=>Selected.nearClip=v);});
  farInput.onEndEdit.AddListener(s=>{if(Selected?.kind==MotionObjectKind.Camera&&Parse(s,out float v)&&v>Selected.nearClip)Edit(()=>Selected.farClip=v);});
  undoButton.onClick.AddListener(()=>History(undo,redo));redoButton.onClick.AddListener(()=>History(redo,undo));
  if(copyKeyButton!=null)copyKeyButton.onClick.AddListener(CopyKeyframe);if(pasteKeyButton!=null)pasteKeyButton.onClick.AddListener(PasteKeyframe);
  addKeyButton.onClick.AddListener(()=>{if(Selected!=null)Edit(()=>{MarkTimelineEdited();var track=TimelineTrack(true);track.Put(frame,Selected.kind==MotionObjectKind.Audio?new MotionKey():ExpressionTimelineActive?new MotionKey{expression=MotionExpressions.Value(track,frame)}:track.Sample(frame));});});
  deleteKeyButton.onClick.AddListener(DeleteSelectedKeys);
  keyFrameInput.onEndEdit.AddListener(s=>{if(Selected?.kind==MotionObjectKind.Audio){if(int.TryParse(s,out int at))SetAudioTriggerFrame(at);return;}if(Selected==null||selectedKey<0||!int.TryParse(s,out var f))return;var key=TimelineTrack(true).keys.FirstOrDefault(k=>k.frame==selectedKey);if(key!=null)Edit(()=>MoveKey(key,f));});
  moveToolButton.onClick.AddListener(()=>SetTransformTool(false));rotateToolButton.onClick.AddListener(()=>SetTransformTool(true));
  if(focusButton!=null){focusButton.interactable=false;focusButton.onClick.AddListener(FocusSelected);}
  appearanceButton.onClick.AddListener(OpenCharacters);characterSearch.onValueChanged.AddListener(_=>{characterPageIndex=0;RefreshCharacters();});characterPrevious.onClick.AddListener(()=>{characterPageIndex--;RefreshCharacters();});characterNext.onClick.AddListener(()=>{characterPageIndex++;RefreshCharacters();});characterClose.onClick.AddListener(()=>characterPanel.SetActive(false));
  confirmYes.onClick.AddListener(()=>{var action=confirmAction;confirmAction=null;confirmPanel.SetActive(false);action?.Invoke();});confirmNo.onClick.AddListener(()=>{confirmAction=null;confirmPanel.SetActive(false);});
 }
 void Confirm(Action action){if(doc!=null&&MotionArchive.Save(doc)!=saved){playing=false;confirmAction=action;confirmPanel.SetActive(true);confirmPanel.transform.SetAsLastSibling();}else action();}
 void Return(){if(Effects!=null){Effects.Return();return;}MotionEditorSession.Apply=null;MotionEditorSession.ReturnScene??="HissatsuScene";ScenePageCache.Open(MotionEditorSession.ReturnScene);}
 void RunLoad(MotionMakerDocument value,string file){if(!Loading.IsRunning)Loading.Run(()=>LoadDocument(value,file),()=>ticket++);}
 internal IEnumerator LoadDocument(MotionMakerDocument value,string file){
  StopAudio();
  if(value.effectWorkspace){if(!string.IsNullOrEmpty(EffectEditorSession.TechniqueCue))value.audioTechnique=EffectEditorSession.TechniqueCue;EffectAudioCatalog.Initialize(value);}value.Validate();int request=++ticket;playing=false;var pending=new MotionRuntime(value,modelParent,previewCamera);bool accepted=false;
  try{if(value.effectWorkspace)yield return PrepareAudio(value,()=>request!=ticket||!isActiveAndEnabled);yield return pending.Load(()=>request!=ticket||!isActiveAndEnabled);if(request!=ticket||!isActiveAndEnabled)yield break;
   runtime?.Dispose();runtime=pending;doc=value;currentFile=file;objectId=null;bone="";frame=0;selectedKey=-1;undo.Clear();redo.Clear();saved=MotionArchive.Save(doc);ClearKeyClipboard();accepted=true;RefreshAll();Canvas.ForceUpdateCanvases();UpdateTexture();previewCamera.enabled=!Application.isPlaying||Application.isFocused;
  }finally{if(!accepted)pending.Dispose();}
 }
 void Save(bool apply){if(doc==null||Loading.IsRunning)return;if(Effects!=null){Effects.Save(apply);return;}
  string name=string.IsNullOrWhiteSpace(doc.name)?"Motion":doc.name;string path=StandaloneFileBrowser.SaveFilePanel(T("MotionSave"),string.IsNullOrEmpty(currentFile)?"":Path.GetDirectoryName(currentFile),name,"motionmaker");if(string.IsNullOrWhiteSpace(path))return;
  if(!path.EndsWith(".motionmaker",StringComparison.OrdinalIgnoreCase))path+=".motionmaker";
  Loading.Perform(()=>{doc.name=Path.GetFileNameWithoutExtension(path);doc.Write(path);currentFile=path;saved=MotionArchive.Save(doc);AppLog.Result(T("MotionSaved")+" "+path);if(apply){MotionEditorSession.Apply?.Invoke(doc.Copy());Return();}},"LoadingSave");
 }
 void Load(){if(Effects!=null){Effects.Load();return;}var paths=StandaloneFileBrowser.OpenFilePanel(T("MotionLoad"),"","motionmaker",false);if(paths==null||paths.Length==0||string.IsNullOrWhiteSpace(paths[0]))return;Loading.Run(()=>ReadFile(paths[0]));}
 IEnumerator ReadFile(string path){Loading.UpdateText(T("MotionLoad"));yield return null;var d=MotionMakerDocument.Read(path);yield return LoadDocument(d,path);}
 internal void BeginEdit(){StopAudio();if(doc==null)return;playing=false;editBefore=MotionArchive.Save(doc);dragEditing=true;}
 internal void EndEdit(){if(!dragEditing)return;dragEditing=false;if(editBefore!=MotionArchive.Save(doc)){PushHistory(undo,editBefore);redo.Clear();}editBefore=null;RefreshAll();}
 void Edit(Action action){if(doc==null)return;BeginEdit();action();EndEdit();}
 static void PushHistory(Stack<string> stack,string value){stack.Push(value);long bytes=0;var kept=stack.TakeWhile((entry,index)=>{bytes+=entry.Length*2L;return index==0||index<32&&bytes<=64L*1024*1024;}).ToArray();stack.Clear();for(int i=kept.Length-1;i>=0;i--)stack.Push(kept[i]);}
 void History(Stack<string> from,Stack<string> to){if(doc==null||from.Count==0||Loading.IsRunning)return;PushHistory(to,MotionArchive.Save(doc));doc=MotionArchive.Load<MotionMakerDocument>(from.Pop());runtime.Document=doc;frame=Mathf.Min(frame,doc.lengthFrames);if(!doc.objects.Any(o=>o.id==objectId)){objectId=null;bone="";}Loading.Run(()=>RestoreHistory());}
 IEnumerator RestoreHistory(){yield return runtime.Synchronize(()=>!isActiveAndEnabled);RefreshAll();}
 static readonly string[] RoleKeys={"MotionInitiator","MotionPartner","MotionOpponent","MotionOpponentKeeper","MotionPerformer"};
 Dropdown addRoleDropdown;
 Transform lastRoleList;
 bool RoleAvailable(MotionCharacterRole role,MotionObject replacing){
  var others=MotionCast.Characters(doc).Where(o=>o!=replacing).Select(o=>o.role);
  if(role==MotionCharacterRole.OpponentKeeper&&others.Contains(role))return false;
  return MotionCast.Limit(others.Append(role))==null;
 }
 void ChooseNewRole(){
  if(doc==null||Loading.IsRunning)return;
  if(Effects!=null){Effects.OpenAdd();return;}
  if(addRoleDropdown==null){
   StartCoroutine(CreateRoleDropdown());
   return;
  }
  addRoleDropdown.SetValueWithoutNotify(RoleKeys.Length);
  addRoleDropdown.Show();
  UpdateRoleList(addRoleDropdown,null);
 }
 IEnumerator CreateRoleDropdown(){
   // Keep the existing Add button as the caption and open its menu on demand.
   addRoleDropdown=Instantiate(roleDropdown,addCharacterButton.transform,false);
   addRoleDropdown.name="AddCharacterRole";
   foreach(var loc in addRoleDropdown.GetComponentsInChildren<LocalizationObject>(true)){loc.enabled=false;CharacterManager.DestroyRuntimeObject(loc);}
   var rect=(RectTransform)addRoleDropdown.transform;
   rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
   rect.anchoredPosition=Vector2.zero;rect.sizeDelta=new Vector2(180,((RectTransform)addCharacterButton.transform).rect.height);
   foreach(var graphic in addRoleDropdown.GetComponentsInChildren<Graphic>(true))
    if(!graphic.transform.IsChildOf(addRoleDropdown.template))graphic.enabled=false;
   addRoleDropdown.onValueChanged=new Dropdown.DropdownEvent();
   LocalizationObject.BindOptions(addRoleDropdown,"MotionScene",RoleKeys.Append("MotionAddCharacter").ToArray());
   addRoleDropdown.onValueChanged.AddListener(i=>{
    if(i<RoleKeys.Length)AddObject(MotionObjectKind.Character,(MotionCharacterRole)i);
   });
   addRoleDropdown.gameObject.SetActive(true);
   // uGUI initializes its fade runner in Start, before the next frame.
   yield return null;
   if(addRoleDropdown!=null&&addRoleDropdown.isActiveAndEnabled)ChooseNewRole();
 }
 void UpdateRoleList(Dropdown dropdown,MotionObject replacing){
  if(dropdown==null||!dropdown.isActiveAndEnabled||doc==null)return;
  // uGUI builds fresh toggles on Show. Never cache availability across opens.
  var list=dropdown.template.parent.Find("Dropdown List");
  if(list==null||list==lastRoleList)return;
  lastRoleList=list;
  var rows=list.GetComponentsInChildren<Toggle>();
  Toggle previous=null;
  for(int i=0;i<rows.Length;i++){
   var row=rows[i];
   bool enabled=i<RoleKeys.Length&&RoleAvailable((MotionCharacterRole)i,replacing);
   row.interactable=enabled;
   if(!enabled){
    if(!row.TryGetComponent<CanvasGroup>(out var group))group=row.gameObject.AddComponent<CanvasGroup>();
    group.alpha=.4f;
    continue;
   }
   var nav=new UnityEngine.UI.Navigation{mode=UnityEngine.UI.Navigation.Mode.Explicit,selectOnUp=previous,selectOnLeft=previous};
   row.navigation=nav;
   if(previous!=null){
    var back=previous.navigation;back.selectOnDown=back.selectOnRight=row;previous.navigation=back;
   }else if(replacing==null)row.Select();
   previous=row;
  }
 }
 void AddObject(MotionObjectKind kind,MotionCharacterRole role=MotionCharacterRole.Initiator){
  if(doc==null||Loading.IsRunning)return;
  if(Effects!=null){Effects.OpenAdd();return;}
  if(kind==MotionObjectKind.Character&&!RoleAvailable(role,null))return;
  BeginEdit();var o=new MotionObject{kind=kind,name=kind==MotionObjectKind.Ball?T("MotionBall"):T("MotionCharacter"),role=role};o.Track().Put(0,new MotionKey{position=new Vector3(doc.objects.Count-1,0,0)});doc.objects.Add(o);objectId=o.id;bone="";Loading.Run(()=>FinishObjectEdit());}
 IEnumerator FinishObjectEdit(){bool ok=false;try{yield return runtime.Synchronize(()=>!isActiveAndEnabled);ok=true;}finally{if(!ok&&editBefore!=null){doc=MotionArchive.Load<MotionMakerDocument>(editBefore);runtime.Document=doc;if(!doc.objects.Any(o=>o.id==objectId)){objectId=null;bone="";}dragEditing=false;editBefore=null;foreach(var actor in runtime.Actors)actor.Value.Root.SetActive(doc.objects.Any(o=>o.id==actor.Key));RefreshAll();}}EndEdit();}
 void DeleteObject(){if(Effects!=null){DeleteEffectSelection();return;}var o=Selected;if(o==null||o.kind==MotionObjectKind.Camera)return;Edit(()=>{doc.objects.Remove(o);objectId=null;bone="";});foreach(var a in runtime.Actors)a.Value.Root.SetActive(doc.objects.Any(x=>x.id==a.Key));}
 internal void Select(string id,string joint=""){selectedKeys.Clear();rangeAnchor=null;if(doc==null||id!=null&&!CanSelect(doc.objects.FirstOrDefault(o=>o.id==id)))return;if(Effects?.colorTimelineToggle!=null)Effects.colorTimelineToggle.SetIsOnWithoutNotify(false);ResetAimTarget();objectId=id;bone=joint;expressionTimeline=0;if(Effects!=null&&joint==""&&doc.objects.FirstOrDefault(o=>o.id==id)?.bones.Count>0)expanded.Add(id);selectedKey=-1;playing=false;RefreshAll();}
 internal void SetFrame(int value){StopAudio();Effects?.StopAudioAudition();if(doc==null)return;playing=false;frame=Mathf.Clamp(value,0,doc.lengthFrames);lastFrame=frame;Evaluate();RefreshInspector();}
 void Numeric(int axis,string text,bool rotation){Effects?.LeaveColorTimeline();if(!TransformEditable||!Parse(text,out float v))return;var o=Selected;if(!rotation&&UsesAimControl){var target=Origin;target[axis]=v;Edit(()=>SetWorldPosition(o,bone,target));return;}bool locked=bone!=""&&o.lockBoneLength&&!Hip(o,bone);if(!rotation&&locked){RefreshInspector();return;}Edit(()=>{var p=o.Pose(bone,frame);if(rotation){var e=p.rotation.eulerAngles;e[axis]=v;p.rotation=Quaternion.Euler(e);}else if(bone!=""&&o.lockBoneLength&&Hip(o,bone)){var root=o.Pose("",frame);root.position[axis]=v;o.Track().Put(frame,root);return;}else p.position[axis]=v;o.Track(bone).Put(frame,p);});}
 static bool Hip(MotionObject o,string b){
  if(o.kind!=MotionObjectKind.Effect)return b=="c_c_1_0"||b.IndexOf("hip",StringComparison.OrdinalIgnoreCase)>=0;
  var name=b.Substring(b.LastIndexOf(':')+1);
  return name.Equals("Hip",StringComparison.OrdinalIgnoreCase)||name.Equals("Hips",StringComparison.OrdinalIgnoreCase)
   ||name.Equals("Pelvis",StringComparison.OrdinalIgnoreCase)||o.bones.Any(j=>j.name==b&&j.parent<0);
 }
 void RefreshAll(){if(doc==null)return;runtime.Document=doc;frame=Mathf.Clamp(frame,0,doc.lengthFrames);BuildTree();BuildKeys();Evaluate();RefreshInspector();}
 void BuildTree(){boneLabels.Clear();ClearSelectionWithin(treeContent);foreach(var row in treeRows){row.SetActive(false);CharacterManager.DestroyRuntimeObject(row);}treeRows.Clear();if(Effects!=null){foreach(var sound in doc.objects.Where(o=>o.kind==MotionObjectKind.Audio))TreeRow(sound,"",0);foreach(var ball in doc.objects.Where(o=>o.kind==MotionObjectKind.Ball))TreeRow(ball,"",0);foreach(var group in doc.effects.Where(e=>e.assembly)){TreeRow(doc.objects.First(o=>o.id==group.id),"",0);if(!collapsedEffectGroups.Contains(group.id))EffectTreeMembers(group.id,1);}EffectTreeMembers(null,0);return;}foreach(var o in doc.objects.Where(CanSelect)){TreeRow(o,"",0);if(expanded.Contains(o.id))for(int i=0;i<o.bones.Count;i++){int depth=1,at=o.bones[i].parent;var seen=new HashSet<int>();while(at>=0&&at<o.bones.Count&&seen.Add(at)){depth++;at=o.bones[at].parent;}TreeRow(o,o.bones[i].name,Math.Min(depth,8));}}}
 void EffectTreeMembers(string assembly,int depth){foreach(var parent in doc.effects.Where(e=>!e.assembly&&string.IsNullOrEmpty(e.parentId)&&string.Equals(e.assemblyId??"",assembly??"",StringComparison.Ordinal))){var o=doc.objects.First(x=>x.id==parent.id);TreeRow(o,"",depth);EffectBoneRows(o,depth+1);if(!collapsedEffectGroups.Contains(parent.id))foreach(var child in doc.effects.Where(e=>e.parentId==parent.id)){var part=doc.objects.First(x=>x.id==child.id);TreeRow(part,"",depth+1);EffectBoneRows(part,depth+2);}}}
 void EffectBoneRows(MotionObject o,int depth){if(!expanded.Contains(o.id))return;foreach(var bone in o.bones){int d=depth;int at=bone.parent;var seen=new HashSet<int>();while(at>=0&&at<o.bones.Count&&seen.Add(at)){d++;at=o.bones[at].parent;}TreeRow(o,bone.name,Math.Min(d,8));}}
 void TreeRow(MotionObject o,string joint,int depth){var row=Instantiate(treeTemplate,treeContent,false);row.SetActive(true);treeRows.Add(row);var select=row.transform.Find("Select").GetComponent<Button>();select.GetComponentInChildren<Text>().text=new string(' ',depth*2)+(joint==""?o.name:joint);select.interactable=objectId!=o.id||bone!=joint;select.onClick.AddListener(()=>Select(o.id,joint));RegisterBoneLabel(select,o,joint);var expand=row.transform.Find("Expand").GetComponent<Button>();expand.gameObject.SetActive(joint==""&&(o.bones.Count>0||HasEffectChildren(o)));expand.GetComponentInChildren<Text>().text=(Effects!=null&&HasEffectChildren(o)?!collapsedEffectGroups.Contains(o.id):expanded.Contains(o.id))?"−":"+";expand.onClick.AddListener(()=>{if(Effects!=null&&HasEffectChildren(o)){if(!collapsedEffectGroups.Add(o.id))collapsedEffectGroups.Remove(o.id);BuildTree();RefreshKeyIndicators();return;}if(!expanded.Add(o.id))expanded.Remove(o.id);BuildTree();RefreshKeyIndicators();});}
 string KeyBone {get{var o=Selected;if(o==null||rotate||bone==""||!o.lockBoneLength)return bone;if(Hip(o,bone))return "";int parent=AimParentIndex(o,bone);return parent>=0?o.bones[parent].name:bone;}}
 void BuildKeys(){ClearSelectionWithin(keyArea);foreach(var row in keyRows)CharacterManager.DestroyRuntimeObject(row);keyRows.Clear();if(Selected==null)return;var track=TimelineTrack();if(track==null)return;foreach(var key in track.keys.Where(k=>k.frame<=doc.lengthFrames)){var row=Instantiate(keyTemplate,keyArea,false);row.SetActive(true);keyRows.Add(row);var r=(RectTransform)row.transform;r.anchorMin=r.anchorMax=new Vector2(key.frame/(float)doc.lengthFrames,.5f);r.anchoredPosition=Vector2.zero;row.GetComponent<MotionKeyHandle>().Bind(this,key);}RefreshKeySelection();}
 internal void MoveKey(MotionKey key,int value)=>MoveSelectedKeys(key,value);
 internal void ChooseKey(MotionKey k){selectedKey=k.frame;SetFrame(k.frame);}
 internal void RefreshInspector(){
  if(doc==null)return;refreshing=true;var o=Selected;selectionText.text=o==null?T("MotionNoSelection"):o.name+(bone==""?"":" / "+bone);
  nameInput.SetTextWithoutNotify(o?.name??"");nameInput.interactable=o!=null&&bone==""&&(Effects==null||o.kind==MotionObjectKind.Effect||o.kind==MotionObjectKind.Audio);var p=o?.Pose(bone,frame)??new MotionKey();
  bool aiming=UsesAimControl;if(aiming)selectionText.text+=" / "+T("MotionAimTarget");
  var shownPosition=aiming?Origin:o!=null&&bone!=""&&o.lockBoneLength&&Hip(o,bone)?o.Pose("",frame).position:p.position;
  for(int i=0;i<3;i++){if(!positionInputs[i].isFocused)positionInputs[i].SetTextWithoutNotify(Number(shownPosition[i]));if(!rotationInputs[i].isFocused)rotationInputs[i].SetTextWithoutNotify(Number(p.rotation.eulerAngles[i]));positionInputs[i].interactable=TransformEditable&&(aiming||!(bone!=""&&o.lockBoneLength&&!Hip(o,bone)));rotationInputs[i].interactable=TransformEditable;}
  bool person=o?.kind==MotionObjectKind.Character,cam=o?.kind==MotionObjectKind.Camera;
  characterSettings.SetActive(person&&Effects==null);
  cameraSettings.SetActive(cam);
  if(fbxActions)fbxActions.SetActive(bone=="");
  boneLock.gameObject.SetActive(person);boneLock.SetIsOnWithoutNotify(o?.lockBoneLength??true);roleDropdown.SetValueWithoutNotify((int)(o?.role??0));appearanceButton.gameObject.SetActive(person&&bone=="");

  fovInput.SetTextWithoutNotify(Number(p.fov));nearInput.SetTextWithoutNotify(Number(o?.nearClip??.01f));farInput.SetTextWithoutNotify(Number(o?.farClip??5000));
  if(!lengthInput.isFocused)lengthInput.SetTextWithoutNotify(Number(doc.Duration));timeSlider.maxValue=doc.lengthFrames;timeSlider.SetValueWithoutNotify(frame);timeText.text=$"{frame} / {doc.lengthFrames} ({frame/60f:0.00} / {doc.Duration:0.00} s)";
  keyText.text=(ExpressionTimelineLabel??Effects?.ColorTimelineLabel??(KeyBone==""?(o?.name??""):KeyBone))+(selectedKeys.Count>0?" / "+T("MotionSelectedKeys")+selectedKeys.Count:"");keyFrameInput.SetTextWithoutNotify((selectedKey>=0?selectedKey:frame).ToString());
  RefreshExpressions();RefreshKeyIndicators();RefreshKeySelection();Effects?.RefreshInspector();
  if(focusButton!=null)focusButton.interactable=o!=null;
  undoButton.interactable=undo.Count>0;redoButton.interactable=redo.Count>0;deleteObjectButton.interactable=o!=null&&o.kind!=MotionObjectKind.Camera&&(Effects==null||o.kind==MotionObjectKind.Effect||o.kind==MotionObjectKind.Audio);addKeyButton.interactable=deleteKeyButton.interactable=o!=null&&(Effects==null||o.kind==MotionObjectKind.Effect||o.kind==MotionObjectKind.Audio);moveToolButton.interactable=rotate;rotateToolButton.interactable=!rotate;refreshing=false;
 }
 void OpenCharacters(){if(Selected?.kind!=MotionObjectKind.Character)return;if(characters.Count==0)characters.AddRange(CharacterIdentityCatalog.Get().MotionCharacters(UniformCatalog.Locale));characterPageIndex=0;characterSearch.SetTextWithoutNotify("");characterPanel.SetActive(true);characterPanel.transform.SetAsLastSibling();RefreshCharacters();}
 void RefreshCharacters(){if(!characterPanel.activeSelf)return;ClearSelectionWithin(characterRows);foreach(var button in characterButtons)CharacterManager.DestroyRuntimeObject(button.gameObject);characterButtons.Clear();string search=characterSearch.text.Trim();characterFiltered=characters.Where(c=>search.Length==0||c.Label.IndexOf(search,StringComparison.CurrentCultureIgnoreCase)>=0||c.Id.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0).ToList();int pages=Math.Max(1,(characterFiltered.Count+9)/10);characterPageIndex=Mathf.Clamp(characterPageIndex,0,pages-1);foreach(var option in characterFiltered.Skip(characterPageIndex*10).Take(10)){var button=Instantiate(characterRowTemplate,characterRows,false);button.gameObject.SetActive(true);characterButtons.Add(button);button.GetComponentInChildren<Text>().text=option.Label+" / "+option.Id;button.onClick.AddListener(()=>{if(Selected==null)return;BeginEdit();Selected.characterId=option.Id;
   if(Selected.role==MotionCharacterRole.Initiator)
    foreach(var actor in MotionCast.Characters(doc).Where(c=>c.role==MotionCharacterRole.Initiator))actor.characterId=option.Id;
   characterPanel.SetActive(false);Loading.Run(()=>FinishObjectEdit());});}characterPrevious.interactable=characterPageIndex>0;characterNext.interactable=characterPageIndex+1<pages;characterPage.text=$"{characterPageIndex+1} / {pages}";}
 void Evaluate(){if(runtime==null||doc==null)return;if(!shotView.isOn){previewCamera.transform.SetPositionAndRotation(freePosition,freeRotation);previewCamera.fieldOfView=35;previewCamera.nearClipPlane=.01f;previewCamera.farClipPlane=5000;}runtime.Evaluate(frame,shotView.isOn);DrawGizmos();}
 void Update(){
  if(doc==null||!Application.isFocused||Loading.IsRunning)return;UpdateTexture();
  if(fbxModal&&fbxModal.activeSelf){UpdateFbxPreview();return;}
  if(timePanel!=null&&timePanel.activeSelf){if(Keyboard.current?.escapeKey.wasPressedThisFrame==true)timePanel.SetActive(false);return;}
  if(Effects?.AssetPreviewOpen==true)return;
  if(playing){lastFrame+=Time.unscaledDeltaTime*60;frame=Mathf.Min(doc.lengthFrames,Mathf.FloorToInt(lastFrame));if(frame>=doc.lengthFrames)playing=false;Evaluate();if(!TextFocus)RefreshInspector();}
  Navigation();
  HandleShortcuts();
 }
 void HandleShortcuts(){
  if(Effects?.ModalOpen==true)return;
  if(!TextFocus&&!characterPanel.activeSelf&&!confirmPanel.activeSelf&&!dragEditing&&Keyboard.current!=null&&!(Mouse.current?.rightButton.isPressed??false)){var k=Keyboard.current;if((k.leftCtrlKey.isPressed||k.rightCtrlKey.isPressed)&&k.cKey.wasPressedThisFrame)CopyKeyframe();if((k.leftCtrlKey.isPressed||k.rightCtrlKey.isPressed)&&k.vKey.wasPressedThisFrame)PasteKeyframe();if(k.deleteKey.wasPressedThisFrame)DeleteSelectedKeys();if((k.leftCtrlKey.isPressed||k.rightCtrlKey.isPressed)&&k.aKey.wasPressedThisFrame)SelectAllKeys();if(k.escapeKey.wasPressedThisFrame)Select(null);if((k.leftCtrlKey.isPressed||k.rightCtrlKey.isPressed)&&k.zKey.wasPressedThisFrame)History(undo,redo);if((k.leftCtrlKey.isPressed||k.rightCtrlKey.isPressed)&&k.yKey.wasPressedThisFrame)History(redo,undo);if(Selected!=null){if(k.fKey.wasPressedThisFrame)FocusSelected();if(k.wKey.wasPressedThisFrame)SetTransformTool(false);if(k.eKey.wasPressedThisFrame)SetTransformTool(true);}}
 }
 void UpdateTexture(){if(view.rectTransform.rect.width<1||view.rectTransform.rect.height<1)return;int w=Mathf.Clamp(Mathf.RoundToInt(view.rectTransform.rect.width*view.GetComponentInParent<Canvas>().scaleFactor),16,2048),h=Mathf.Clamp(Mathf.RoundToInt(view.rectTransform.rect.height*view.GetComponentInParent<Canvas>().scaleFactor),16,2048);if(texture==null||texture.width!=w||texture.height!=h){if(texture!=null){texture.Release();Destroy(texture);}texture=new RenderTexture(w,h,24){name="Motion View"};texture.Create();previewCamera.targetTexture=texture;view.texture=texture;}previewCamera.aspect=(float)w/h;previewCamera.enabled=true;}
 void OnEnable(){if(Effects!=null){if(doc!=null&&(EffectEditorSession.Pending!=null||EffectEditorSession.Source!=null))StartCoroutine(Loading.Track(InitializeEffects(),"LoadingModel"));return;}if(doc!=null&&(MotionEditorSession.Pending!=null||MotionEditorSession.Source!=null))StartCoroutine(Loading.Track(InitializeDocument(),"LoadingModel"));}
 void OnApplicationFocus(bool focus){if(!focus){if(previewCamera!=null)previewCamera.enabled=false;playing=false;dragAxis=-1;if(dragEditing)EndEdit();viewportFocused=false;}else if(doc!=null){UpdateTexture();Evaluate();}}
 void OnDisable(){CloseFbxMotion(false);StopAudio();ClearSelectionWithin(transform);playing=false;dragAxis=-1;if(dragEditing&&runtime!=null)EndEdit();ticket++;if(previewCamera!=null)previewCamera.enabled=false;if(characterPanel!=null)characterPanel.SetActive(false);}
 void OnDestroy(){audioPlayback?.Dispose();Effects?.DisposeUi();stadium?.Dispose();runtime?.Dispose();if(texture!=null){texture.Release();Destroy(texture);}DisposeGizmos();}
}
public static class MotionEditorSession {internal static MotionMakerDocument Pending;internal static HissatsuMotionClip Source;internal static Action<MotionMakerDocument> Apply;internal static string ReturnScene;}
