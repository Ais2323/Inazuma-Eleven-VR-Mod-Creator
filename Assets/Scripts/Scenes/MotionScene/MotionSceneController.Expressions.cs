using System;using System.Linq;using UnityEngine;using UnityEngine.UI;

public sealed partial class MotionSceneController {
 GameObject expressionPanel;Dropdown faceExpressionDropdown,mouthExpressionDropdown,expressionTimelineDropdown,bodyFamilyDropdown;int expressionTimeline;
 bool ExpressionTimelineActive=>Effects==null&&Selected?.kind==MotionObjectKind.Character&&string.IsNullOrEmpty(bone)&&expressionTimeline>0;
 MotionTrack ExpressionTrack=>!ExpressionTimelineActive?null:expressionTimeline==1?Selected.faceExpressions:Selected.mouthExpressions;
 string ExpressionTimelineLabel=>ExpressionTimelineActive?T(expressionTimeline==1?"MotionFaceExpression":"MotionMouthExpression"):null;
 void InitializeExpressions(){
  var parent=appearanceButton.transform.parent;expressionPanel=new GameObject("Expressions",typeof(RectTransform),typeof(VerticalLayoutGroup),typeof(LayoutElement));expressionPanel.transform.SetParent(parent,false);
  var panelRect=expressionPanel.GetComponent<RectTransform>();panelRect.anchorMin=new Vector2(0,1);panelRect.anchorMax=new Vector2(1,1);panelRect.pivot=new Vector2(.5f,1);
  var appearanceRect=appearanceButton.GetComponent<RectTransform>();panelRect.anchoredPosition=new Vector2(0,appearanceRect.anchoredPosition.y-appearanceRect.rect.height-8);panelRect.sizeDelta=new Vector2(-16,158);
  var layout=expressionPanel.GetComponent<VerticalLayoutGroup>();layout.spacing=2;layout.childControlWidth=layout.childControlHeight=true;layout.childForceExpandHeight=false;expressionPanel.GetComponent<LayoutElement>().preferredHeight=158;
  void Label(string key){var text=Instantiate(selectionText,expressionPanel.transform,false);LocalizationObject.BindText(text,key,"MotionScene");text.fontSize=14;text.alignment=TextAnchor.MiddleLeft;var size=text.GetComponent<LayoutElement>()??text.gameObject.AddComponent<LayoutElement>();size.preferredHeight=16;}
  Dropdown Choices(int count,System.Func<int,string> translate){var dropdown=Instantiate(roleDropdown,expressionPanel.transform,false);foreach(var loc in dropdown.GetComponentsInChildren<LocalizationObject>(true)){loc.enabled=false;CharacterManager.DestroyRuntimeObject(loc);}dropdown.onValueChanged=new Dropdown.DropdownEvent();LocalizationObject.BindOptions(dropdown,count,translate);var size=dropdown.GetComponent<LayoutElement>()??dropdown.gameObject.AddComponent<LayoutElement>();size.preferredHeight=24;return dropdown;}
  Label("MotionBodyFamily");bodyFamilyDropdown=Choices(4,i=>string.Format(T("MotionBodyOption"),i+1));bodyFamilyDropdown.onValueChanged.AddListener(value=>SwitchBodyFamily(value+1));
  Label("MotionFaceExpression");faceExpressionDropdown=Choices(8,i=>(i+1).ToString());faceExpressionDropdown.onValueChanged.AddListener(value=>SetExpressionKey(1,value));
  Label("MotionMouthExpression");mouthExpressionDropdown=Choices(8,i=>(i+1).ToString());mouthExpressionDropdown.onValueChanged.AddListener(value=>SetExpressionKey(2,value));
  var timelines=new[]{"MotionTransformTimeline","MotionFaceTimeline","MotionMouthTimeline"};expressionTimelineDropdown=Choices(timelines.Length,i=>T(timelines[i]));expressionTimelineDropdown.onValueChanged.AddListener(value=>{if(refreshing)return;expressionTimeline=value;selectedKey=-1;selectedKeys.Clear();BuildKeys();RefreshInspector();});
  expressionPanel.SetActive(false);
 }
 void SwitchBodyFamily(int family){
  if(refreshing||Effects!=null||Selected?.kind!=MotionObjectKind.Character||Loading.IsRunning||Selected.bodyFamily==family)return;
  BeginEdit();try{MotionBodyVariants.Switch(Selected,family);bone="";expressionTimeline=0;selectedKey=-1;selectedKeys.Clear();rangeAnchor=null;ResetAimTarget();Loading.Run(()=>FinishObjectEdit());}
  catch(Exception error){dragEditing=false;editBefore=null;RefreshAll();AppLog.Exception(error,this);}
 }
 void SetExpressionKey(int channel,int value){
  if(refreshing||Effects!=null||Selected?.kind!=MotionObjectKind.Character||Loading.IsRunning)return;
  expressionTimeline=channel;selectedKeys.Clear();selectedKey=frame;
  Edit(()=>ExpressionTrack.Put(frame,new MotionKey{expression=value}));
 }
 void RefreshExpressions(){
  if(expressionPanel==null)return;bool visible=Effects==null&&Selected?.kind==MotionObjectKind.Character&&string.IsNullOrEmpty(bone);expressionPanel.SetActive(visible);if(!visible)return;
  bodyFamilyDropdown.SetValueWithoutNotify(Selected.bodyFamily-1);bodyFamilyDropdown.interactable=true;
  faceExpressionDropdown.SetValueWithoutNotify(MotionExpressions.Value(Selected.faceExpressions,frame));mouthExpressionDropdown.SetValueWithoutNotify(MotionExpressions.Value(Selected.mouthExpressions,frame));expressionTimelineDropdown.SetValueWithoutNotify(expressionTimeline);
 }
}
