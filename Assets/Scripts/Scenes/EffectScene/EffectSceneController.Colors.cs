using System;using System.Globalization;using System.Linq;using UnityEngine;using UnityEngine.UI;

public sealed partial class EffectSceneController {
 public GameObject colorPanel;public Dropdown colorMaterialDropdown;public Button colorButton,colorResetButton;public Image colorImage;public InputField[] colorInputs;public Toggle colorTimelineToggle,replaceColorToggle;public ColorPicker colorPicker;
 string colorSelection;bool colorRefreshing,colorPicking;string pickerLayer;int pickerMaterial,pickerFrame;Color pickerDisplayed;
 EffectMaterialColor SelectedColor=>Selected==null||Selected.colors.Count==0?null:Selected.colors[Mathf.Clamp(colorMaterialDropdown.value,0,Selected.colors.Count-1)];
 internal MotionTrack ColorTimeline=>colorTimelineToggle!=null&&colorTimelineToggle.isOn?SelectedColor?.track:null;
 internal string ColorTimelineId=>ColorTimeline==null?null:"color:"+SelectedColor.material;
 internal string ColorTimelineLabel=>ColorTimeline==null?null:T("EffectColor")+" / "+SelectedColor.name;
 Color DisplayedColor=>SelectedColor.enabled?SelectedColor.Sample(editor.Frame):editor.Runtime.EffectLayers.NativeColor(Selected,SelectedColor.material);
 internal void MarkColorEdited(){if(ColorTimeline!=null)SelectedColor.enabled=true;}
 internal void LeaveColorTimeline(){if(colorTimelineToggle!=null&&colorTimelineToggle.isOn){colorTimelineToggle.SetIsOnWithoutNotify(false);editor.RefreshEffectTimeline();}}
 void InitializeColors(){
  if(colorPanel==null)return;colorPanel.SetActive(false);colorPicker.gameObject.SetActive(false);
  colorMaterialDropdown.onValueChanged.AddListener(_=>{if(colorRefreshing)return;editor.RefreshEffectTimeline();RefreshColors();});colorTimelineToggle.onValueChanged.AddListener(_=>{if(!colorRefreshing)editor.RefreshEffectTimeline();});
  colorResetButton.onClick.AddListener(()=>{if(SelectedColor!=null)editor.ChangeEffects(()=>SelectedColor.enabled=false);});replaceColorToggle.onValueChanged.AddListener(on=>{if(colorRefreshing||SelectedColor==null)return;editor.ChangeEffects(()=>{SelectedColor.replaceColor=on;SelectedColor.enabled=true;});});
  for(int axis=0;axis<4;axis++){int component=axis;colorInputs[axis].onEndEdit.AddListener(text=>{if(colorRefreshing||SelectedColor==null)return;if(!float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out float value)||float.IsNaN(value)||float.IsInfinity(value)||value<0||component==3&&value>1){RefreshColors();return;}var color=DisplayedColor;color[component]=value;EditColor(color);});}
  colorButton.onClick.AddListener(()=>{if(SelectedColor==null||Loading.IsRunning)return;editor.SetFrame(editor.Frame);colorTimelineToggle.SetIsOnWithoutNotify(true);editor.RefreshEffectTimeline();pickerLayer=Selected.id;pickerMaterial=SelectedColor.material;pickerFrame=editor.Frame;pickerDisplayed=DisplayedColor;colorImage.color=pickerDisplayed;editor.BeginEdit();colorPicking=true;colorPicker.BindImage=colorImage;colorPicker.gameObject.SetActive(true);colorPicker.SetColor(pickerDisplayed);colorPicker.transform.SetAsLastSibling();});
 }
 internal void EditColor(Color value){if(SelectedColor==null)return;colorTimelineToggle.SetIsOnWithoutNotify(true);editor.ChangeEffects(()=>{SelectedColor.enabled=true;SelectedColor.Put(editor.Frame,value);});}
 void RefreshColors(){
  if(colorPanel==null||editor.Document==null)return;string selection=Selected?.id;if(selection!=colorSelection){colorSelection=selection;colorTimelineToggle.SetIsOnWithoutNotify(false);colorMaterialDropdown.SetValueWithoutNotify(0);}
  bool available=Selected!=null&&!Selected.ballAura&&!string.IsNullOrEmpty(Selected.part)&&Selected.colors.Count>0;colorPanel.SetActive(available);if(!available)return;
  colorRefreshing=true;var names=Selected.colors.Select(c=>c.name+" ["+c.material+"]").ToList();if(!colorMaterialDropdown.options.Select(o=>o.text).SequenceEqual(names)){int index=colorMaterialDropdown.value;colorMaterialDropdown.ClearOptions();colorMaterialDropdown.AddOptions(names);colorMaterialDropdown.SetValueWithoutNotify(Mathf.Clamp(index,0,names.Count-1));}
  var data=SelectedColor;var color=DisplayedColor;if(!colorPicking)colorImage.color=color;for(int i=0;i<4;i++)if(!colorInputs[i].isFocused)colorInputs[i].SetTextWithoutNotify(color[i].ToString("0.####",CultureInfo.InvariantCulture));replaceColorToggle.interactable=editor.Runtime.EffectLayers.CanReplaceColor(Selected,data.material);replaceColorToggle.SetIsOnWithoutNotify(data.replaceColor);colorResetButton.interactable=data.enabled;colorRefreshing=false;
 }
 void Update(){
  if(UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame==true){if(assetLoading)Loading.Cancel();else if(addPanel.activeSelf&&!skillPicker.gameObject.activeSelf)closeAddButton.onClick.Invoke();}
  UpdateAssetPreview();
  if(focusAdded&&!Loading.IsRunning){focusAdded=false;editor.FocusSelected();}
  if(!colorPicking)return;if(colorPicker==null||!colorPicker.gameObject.activeInHierarchy){colorPicking=false;editor.EndEdit();RefreshColors();return;}var value=colorImage.color;if(value==pickerDisplayed)return;pickerDisplayed=value;var layer=editor.Document.effects.FirstOrDefault(e=>e.id==pickerLayer);var data=layer?.colors.FirstOrDefault(c=>c.material==pickerMaterial);if(data==null)return;data.enabled=true;data.Put(pickerFrame,value);editor.RefreshEffectTimeline();
 }
 void CloseColors(){if(colorPicker!=null)colorPicker.gameObject.SetActive(false);if(colorPicking){colorPicking=false;editor.EndEdit();}}
}
