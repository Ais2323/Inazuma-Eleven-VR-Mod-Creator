using System;using System.Collections;using System.Collections.Generic;using System.IO;using System.Linq;using G4Composition;using SFB;using UnityEngine;using UnityEngine.UI;

public sealed partial class EffectSceneController:BaseUIController {
 public MotionSceneController editor;
 public GameObject addPanel;public Button selectSkillButton,commonButton,closeAddButton;
 public HissatsuSkillPicker skillPicker;public Dropdown cutDropdown;
 public Transform candidates,textureContent;public Button candidateTemplate;public GameObject textureTemplate;
 public Text sourceText;public InputField startInput,endInput;public InputField[] scaleInputs;public Toggle visibleToggle;
 HissatsuCatalog catalog;HissatsuCatalog.Entry source;readonly List<(HissatsuEvent ev,HissatsuEvent.Cut cut)> cuts=new();readonly List<GameObject> candidateRows=new(),textureRows=new();string file,textureSignature;bool refreshing,initialized;
 static string T(string key)=>LocalizationManager.GetText(key,"EffectScene");
 internal bool ModalOpen=>assembliesPanel!=null&&assembliesPanel.activeSelf||colorPicker!=null&&colorPicker.gameObject.activeSelf||addPanel!=null&&addPanel.activeSelf||skillPicker!=null&&skillPicker.gameObject.activeSelf;
 EffectLayer Selected=>editor.Document?.effects.FirstOrDefault(e=>e.id==editor.Selected?.id);
 void Awake(){editor??=GetComponent<MotionSceneController>();editor.Effects=this;}
 internal IEnumerator Initialize(){
  if(!initialized){initialized=true;InitializeColors();InitializeAudio();InitializeFbx();InitializeQuad();InitializeAssemblies();InitializeAssetBrowser();addPanel.SetActive(false);skillPicker.Close();candidateTemplate.gameObject.SetActive(false);textureTemplate.SetActive(false);
   editor.addBallButton.onClick.RemoveAllListeners();editor.addBallButton.onClick.AddListener(ChooseMotion);editor.deleteObjectButton.onClick.RemoveAllListeners();editor.deleteObjectButton.onClick.AddListener(editor.DeleteEffectSelection);
   selectSkillButton.onClick.AddListener(OpenSkills);commonButton.onClick.AddListener(ShowCommon);closeAddButton.onClick.AddListener(()=>{CloseAssetPreview();addPanel.SetActive(false);});cutDropdown.onValueChanged.AddListener(_=>ShowCandidates());
   startInput.onEndEdit.AddListener(s=>SetInterval(s,true));endInput.onEndEdit.AddListener(s=>SetInterval(s,false));
   for(int i=0;i<3;i++){int axis=i;scaleInputs[i].onEndEdit.AddListener(s=>{if(refreshing||Selected==null||Selected.ballAura||LockedFbxJoint)return;if(!float.TryParse(s,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float value)||float.IsNaN(value)||float.IsInfinity(value)){RefreshInspector();return;}LeaveColorTimeline();editor.ChangeEffects(()=>{var pose=editor.Selected.Pose(editor.SelectedBone,editor.Frame);pose.scale[axis]=value;editor.Selected.Track(editor.SelectedBone).Put(editor.Frame,pose);});});}
   visibleToggle.onValueChanged.AddListener(on=>{if(!refreshing&&Selected!=null){LeaveColorTimeline();editor.ChangeEffects(()=>{var pose=editor.Selected.Pose(editor.SelectedBone,editor.Frame);pose.visible=on;editor.Selected.Track(editor.SelectedBone).Put(editor.Frame,pose);});}});
   Loading.UpdateText(T("EffectCatalogLoading"));yield return null;catalog=new HissatsuCatalog();
  }
  editor.saveApplyButton.gameObject.SetActive(EffectEditorSession.Apply!=null);
  bool openingClip=EffectEditorSession.Pending!=null||EffectEditorSession.Source!=null;
  if(EffectEditorSession.Pending!=null){var value=EffectEditorSession.Pending.Copy();EffectEditorSession.Pending=null;yield return editor.LoadDocument(value.motion,null);}
  else if(EffectEditorSession.Source!=null){var native=EffectEditorSession.Source;EffectEditorSession.Source=null;MotionMakerDocument motion=null;
   if(native.IsAuthored)motion=native.authoredMotion.Copy();else yield return MotionRuntime.Import(native,editor.modelParent,editor.previewCamera,d=>motion=d,()=>!isActiveAndEnabled);
   if(motion==null)yield break;var doc=EffectMakerDocument.WithMotion(motion);
   if(!string.IsNullOrEmpty(motion.sourceEvent)){var entry=catalog.Entries.FirstOrDefault(e=>e.Id==motion.sourceSkillId&&e.Resource==motion.sourceResource);if(entry!=null){var ev=HissatsuEvent.Read(motion.sourceEvent);var cut=ev.Cuts.FirstOrDefault(c=>c.Name==motion.sourceMotion);if(cut!=null)foreach(var item in EffectCatalog.Objects(entry,ev))EffectCatalog.Add(doc,entry,ev,cut,item.actor);}}
   yield return editor.LoadDocument(doc,null);
  }else if(editor.Document==null)yield return editor.LoadDocument(EffectMakerDocument.WithMotion(MotionMakerDocument.New()),null);
  if(openingClip && editor.Document!=null){
   var first=editor.Document.audio.Where(a=>a.enabled && a.shout && !a.characterShout)
    .SelectMany(a=>a.events.keys.Select(k=>(a.id,key:k)))
    .Where(k=>k.key.frame>=0 && k.key.frame<editor.Document.lengthFrames).OrderBy(k=>k.key.frame).FirstOrDefault();
   if(first.id!=null){editor.Select(first.id);editor.ChooseKey(first.key);}
  }
  RefreshInspector();
 }
 internal void New(){var motion=BaseMotion(editor.Document);editor.LoadEffects(EffectMakerDocument.WithMotion(motion));file=null;}
 internal static MotionMakerDocument BaseMotion(MotionMakerDocument doc){var d=doc.Copy();d.objects.RemoveAll(o=>o.kind==MotionObjectKind.Effect||o.kind==MotionObjectKind.Audio);d.effects.Clear();d.audio.Clear();d.audioInitialized=d.audioEdited=false;d.effectWorkspace=false;return d;}
 internal void Return(){EffectEditorSession.Apply=null;EffectEditorSession.TechniqueCue=null;EffectEditorSession.VoiceRoster=null;ScenePageCache.Open(EffectEditorSession.ReturnScene??"HissatsuScene");}
 internal void Save(bool apply){var path=StandaloneFileBrowser.SaveFilePanel(T("EffectSave"),string.IsNullOrEmpty(file)?"":Path.GetDirectoryName(file),Path.GetFileNameWithoutExtension(file??"Effects"),"effectmaker");if(string.IsNullOrWhiteSpace(path))return;
  Loading.Perform(()=>{if(!path.EndsWith(".effectmaker",StringComparison.OrdinalIgnoreCase))path+=".effectmaker";var d=new EffectMakerDocument{motion=editor.Document.Copy()};d.Write(path);file=path;editor.MarkEffectsSaved();AppLog.Result(T("EffectSaved")+" "+path);if(apply){EffectEditorSession.Apply?.Invoke(d);Return();}},"LoadingSave");
 }
 internal void Load(){var paths=StandaloneFileBrowser.OpenFilePanel(T("EffectLoad"),"","effectmaker",false);if(paths==null||paths.Length==0||string.IsNullOrWhiteSpace(paths[0]))return;try{var d=EffectMakerDocument.Read(paths[0]);file=paths[0];editor.LoadEffects(d.motion);}catch(Exception e){AppLog.Exception(e,this);}}
 void ChooseMotion(){if(Loading.IsRunning)return;var paths=StandaloneFileBrowser.OpenFilePanel(T("EffectChooseMotion"),"","motionmaker",false);if(paths==null||paths.Length==0||string.IsNullOrWhiteSpace(paths[0]))return;
  try{var d=EffectMakerDocument.WithMotion(MotionMakerDocument.Read(paths[0]),editor.Document);editor.LoadEffects(d);AppLog.Info(T("EffectMotionChanged")+" "+paths[0]);}catch(Exception e){AppLog.Exception(e,this);}
 }
 internal void OpenAdd(){SetAudioBrowser(false);if(editor.Document==null||Loading.IsRunning)return;RememberBallTarget();addPanel.SetActive(true);addPanel.transform.SetAsLastSibling();ShowCandidates();}
 void OpenSkills(){if(catalog==null)return;skillPicker.Open(catalog.PreviewEntries,source?.Category??0,source,()=>isActiveAndEnabled&&addPanel.activeSelf,entry=>{source=entry;cuts.Clear();foreach(var name in new[]{entry.Event,entry.AlternateEvent}.Where(n=>!string.IsNullOrEmpty(n))){var ev=HissatsuEvent.Read(name);foreach(var cut in ev.Cuts)cuts.Add((ev,cut));}cutDropdown.ClearOptions();cutDropdown.AddOptions(cuts.Select(c=>c.ev.Name+" / "+c.cut.Name).ToList());cutDropdown.SetValueWithoutNotify(0);ShowCandidates();});}
 void ClearCandidates(){foreach(var row in candidateRows){row.SetActive(false);CharacterManager.DestroyRuntimeObject(row);}candidateRows.Clear();}
 void Candidate(string label,Action action){var b=Instantiate(candidateTemplate,candidates,false);b.gameObject.SetActive(true);b.GetComponentInChildren<Text>(true).text=label;b.onClick.AddListener(()=>{if(!Loading.IsRunning)action();});candidateRows.Add(b.gameObject);}
 internal void AddNative(HissatsuCatalog.Entry entry,HissatsuEvent ev,HissatsuEvent.Cut cut,string actor,string part=null,string label=null){string id=null;addPanel.SetActive(false);editor.SynchronizeEffects(()=>{id=string.IsNullOrEmpty(part)?EffectCatalog.Add(editor.Document,entry,ev,cut,actor).id:EffectCatalog.AddVisual(editor.Document,entry,ev,cut,actor,part,label).id;var layer=editor.Document.effects.First(e=>e.id==id);layer.materialOnly=!string.IsNullOrEmpty(part);layer.group=Guid.NewGuid().ToString("N");},()=>SelectAdded(id));}
 void ShowCommon(){CloseAssetPreview();ResetAssetSelection();ClearCandidates();cutDropdown.interactable=false;string[] keys={"EffectAuraWind","EffectAuraForest","EffectAuraFire","EffectAuraMountain","EffectAuraVoid"};for(int i=0;i<5;i++){int affinity=i+1;Candidate(T(keys[i])+" / ball_aura_"+affinity.ToString("D2"),()=>{if(!editor.Document.objects.Any(o=>o.kind==MotionObjectKind.Ball)){AppLog.Warning(T("EffectNeedsBall"));return;}addPanel.SetActive(false);string id=null;editor.ChangeEffects(()=>id=EffectCatalog.AddAura(editor.Document,affinity).id);AttachAddedToBall(id);editor.Select(id);});}}
 void SetInterval(string text,bool start){if(refreshing||Selected==null)return;if(!int.TryParse(text,out int value)||value<0||!start&&value<Selected.startFrame){RefreshInspector();return;}editor.SynchronizeEffects(()=>{var layer=Selected;if(start)EffectTiming.Start(editor.Document,layer,value);else foreach(var member in EffectTiming.Family(editor.Document,layer))member.endFrame=Math.Max(member.startFrame,value);});}
 bool FbxJoint=>Selected?.IsFbx==true&&!string.IsNullOrEmpty(editor.SelectedBone);
 bool LockedFbxJoint=>FbxJoint&&editor.Selected.lockBoneLength;
 internal void RefreshInspector(){
  if(initialized&&editor.Document!=null){
   // A joint has no independent visibility. Reuse that row for the rig lock.
   bool joint=FbxJoint;
   visibleToggle.gameObject.SetActive(!joint);
   if(joint){
    var toggle=(RectTransform)editor.boneLock.transform;
    toggle.anchoredPosition=((RectTransform)visibleToggle.transform).anchoredPosition;
    editor.boneLock.SetIsOnWithoutNotify(editor.Selected.lockBoneLength);
    editor.boneLock.gameObject.SetActive(true);
   }
  }
  if(!initialized||editor.Document==null)return;refreshing=true;editor.lengthInput.interactable=false;var layer=Selected;bool editable=layer!=null;sourceText.text=layer?.assembly==true?T("EffectAssembly"):editor.Selected?.kind==MotionObjectKind.Ball?T("EffectBallAttachment"):layer?.quad==true?T("EffectQuad"):layer?.IsFbx==true?layer.fbxName:layer==null?T("EffectReadOnlyActors"):layer.ballAura?T("EffectSharedAura"):layer.sourceResource+"\n"+layer.actor+(string.IsNullOrEmpty(layer.part)?" / "+T("EffectGroup"):" / "+layer.part);
  startInput.interactable=endInput.interactable=editable;visibleToggle.interactable=editable&&string.IsNullOrEmpty(editor.SelectedBone);startInput.SetTextWithoutNotify(layer?.startFrame.ToString()??"");endInput.SetTextWithoutNotify(layer?.endFrame.ToString()??"");visibleToggle.SetIsOnWithoutNotify(editable&&editor.Selected.Pose(editor.SelectedBone,editor.Frame).visible);
  var pose=editor.Selected?.Pose(editor.SelectedBone,editor.Frame);for(int i=0;i<3;i++){scaleInputs[i].interactable=editable&&!layer.ballAura&&!LockedFbxJoint;if(!scaleInputs[i].isFocused)scaleInputs[i].SetTextWithoutNotify(pose?.scale[i].ToString("0.####",System.Globalization.CultureInfo.InvariantCulture)??"");}
  refreshing=false;RefreshColors();RefreshAudioInspector();var slots=layer==null||layer.assembly?Array.Empty<EffectRuntime.TextureSlot>():editor.Runtime.EffectLayers.Textures(layer);string signature=layer==null?"":layer.id+"|"+slots.Count+"|"+string.Join(";",layer.textures.Select(t=>t.slot+":"+t.bytesBase64.GetHashCode()))+"|"+editor.Runtime.GetHashCode();if(signature!=textureSignature){textureSignature=signature;BuildTextures(layer,slots);}
 }
 void BuildTextures(EffectLayer layer,IReadOnlyList<EffectRuntime.TextureSlot> slots){foreach(var row in textureRows){row.SetActive(false);CharacterManager.DestroyRuntimeObject(row);}textureRows.Clear();if(layer==null)return;foreach(var slot in slots){var row=Instantiate(textureTemplate,textureContent,false);row.SetActive(true);textureRows.Add(row);row.transform.Find("Name").GetComponent<Text>().text=slot.Original.name+"\n"+slot.Current.width+" x "+slot.Current.height;var image=row.transform.Find("Image").GetComponent<RawImage>();image.texture=slot.Current;row.transform.Find("Import").GetComponent<Button>().onClick.AddListener(()=>ImportTexture(layer,slot));row.transform.Find("Export").GetComponent<Button>().onClick.AddListener(()=>ExportTexture(slot));}}
 static bool Linear(Texture texture)=>!UnityEngine.Experimental.Rendering.GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
 void ImportTexture(EffectLayer layer,EffectRuntime.TextureSlot slot){if(Loading.IsRunning)return;var paths=StandaloneFileBrowser.OpenFilePanel(T("EffectImportTexture"),"",new[]{new ExtensionFilter("Texture","png","dds")},false);if(paths==null||paths.Length==0||string.IsNullOrWhiteSpace(paths[0]))return;
  try{var bytes=File.ReadAllBytes(paths[0]);string ext=Path.GetExtension(paths[0]).ToLowerInvariant();bool linear=Linear(slot.Original);int width=slot.Original.width,height=slot.Original.height;if(layer.IsCustom)TextureDimensions(bytes,ext,out width,out height);var checkedTexture=UniformTextureCodec.Decode(bytes,ext,width,height,linear);UniformTextureCodec.Release(checkedTexture);editor.SynchronizeEffects(()=>{layer.textures.RemoveAll(t=>t.slot==slot.Id);layer.textures.Add(new EffectTextureOverride{slot=slot.Id,extension=ext,bytesBase64=ImportedImageLibrary.Reuse(editor.Document,bytes),width=width,height=height,linear=linear});});}catch(Exception e){AppLog.Exception(e,this);}
 }
 void ExportTexture(EffectRuntime.TextureSlot slot){var path=StandaloneFileBrowser.SaveFilePanel(T("EffectExportTexture"),"",slot.Original.name,"png");if(string.IsNullOrWhiteSpace(path))return;Loading.Perform(()=>{File.WriteAllBytes(path,UniformTextureCodec.ToPng(slot.Current,Linear(slot.Original)));AppLog.Result(T("EffectTextureSaved")+" "+path);},"LoadingSave");}
 void OnDisable(){audition?.Stop();CloseColors();CloseAssetPreview();discoveryTicket++;if(assembliesPanel!=null)assembliesPanel.SetActive(false);if(addPanel!=null)addPanel.SetActive(false);if(skillPicker!=null)skillPicker.Close();}
 internal void DisposeUi(){audition?.Dispose();DisposeAssetBrowser();if(skillPicker!=null)skillPicker.Close();}
}
internal static class EffectEditorSession {internal static EffectMakerDocument Pending;internal static HissatsuMotionClip Source;internal static Action<EffectMakerDocument> Apply;internal static string ReturnScene,TechniqueCue;internal static MotionObject[] VoiceRoster;}
