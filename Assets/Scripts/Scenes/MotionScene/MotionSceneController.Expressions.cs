using System;using System.Linq;using UnityEngine;using UnityEngine.UI;

public sealed partial class MotionSceneController {
 GameObject expressionPanel;Dropdown faceExpressionDropdown,mouthExpressionDropdown,expressionTimelineDropdown;int expressionTimeline;
 bool ExpressionTimelineActive=>Effects==null&&Selected?.kind==MotionObjectKind.Character&&string.IsNullOrEmpty(bone)&&expressionTimeline>0;
 MotionTrack ExpressionTrack=>!ExpressionTimelineActive?null:expressionTimeline==1?Selected.faceExpressions:Selected.mouthExpressions;
 string ExpressionTimelineLabel=>ExpressionTimelineActive?T(expressionTimeline==1?"MotionFaceExpression":"MotionMouthExpression"):null;
 void InitializeExpressions(){
  var parent=appearanceButton.transform.parent;expressionPanel=new GameObject("Expressions",typeof(RectTransform),typeof(VerticalLayoutGroup),typeof(LayoutElement));expressionPanel.transform.SetParent(parent,false);
  var panelRect=expressionPanel.GetComponent<RectTransform>();panelRect.anchorMin=new Vector2(0,1);panelRect.anchorMax=new Vector2(1,1);panelRect.pivot=new Vector2(.5f,1);
  var appearanceRect=appearanceButton.GetComponent<RectTransform>();panelRect.anchoredPosition=new Vector2(0,appearanceRect.anchoredPosition.y-appearanceRect.rect.height-8);panelRect.sizeDelta=new Vector2(-16,158);
  var layout=expressionPanel.GetComponent<VerticalLayoutGroup>();layout.spacing=4;layout.childControlWidth=layout.childControlHeight=true;layout.childForceExpandHeight=false;expressionPanel.GetComponent<LayoutElement>().preferredHeight=158;
  void Label(string key){var text=Instantiate(selectionText,expressionPanel.transform,false);foreach(var loc in text.GetComponentsInChildren<LocalizationObject>(true)){loc.enabled=false;CharacterManager.DestroyRuntimeObject(loc);}text.text=T(key);text.fontSize=14;text.alignment=TextAnchor.MiddleLeft;var size=text.GetComponent<LayoutElement>()??text.gameObject.AddComponent<LayoutElement>();size.preferredHeight=18;}
  Dropdown Choices(string[] options){var dropdown=Instantiate(roleDropdown,expressionPanel.transform,false);foreach(var loc in dropdown.GetComponentsInChildren<LocalizationObject>(true)){loc.enabled=false;CharacterManager.DestroyRuntimeObject(loc);}dropdown.onValueChanged=new Dropdown.DropdownEvent();dropdown.ClearOptions();dropdown.AddOptions(options.ToList());var size=dropdown.GetComponent<LayoutElement>()??dropdown.gameObject.AddComponent<LayoutElement>();size.preferredHeight=26;return dropdown;}
  Label("MotionFaceExpression");faceExpressionDropdown=Choices(Enumerable.Range(1,8).Select(i=>i.ToString()).ToArray());faceExpressionDropdown.onValueChanged.AddListener(value=>SetExpressionKey(1,value));
  Label("MotionMouthExpression");mouthExpressionDropdown=Choices(Enumerable.Range(1,8).Select(i=>i.ToString()).ToArray());mouthExpressionDropdown.onValueChanged.AddListener(value=>SetExpressionKey(2,value));
  expressionTimelineDropdown=Choices(new[]{T("MotionTransformTimeline"),T("MotionFaceTimeline"),T("MotionMouthTimeline")});expressionTimelineDropdown.onValueChanged.AddListener(value=>{if(refreshing)return;expressionTimeline=value;selectedKey=-1;selectedKeys.Clear();BuildKeys();RefreshInspector();});
  expressionPanel.SetActive(false);
 }
 void SetExpressionKey(int channel,int value){
  if(refreshing||Effects!=null||Selected?.kind!=MotionObjectKind.Character||Loading.IsRunning)return;
  expressionTimeline=channel;selectedKeys.Clear();selectedKey=frame;
  Edit(()=>ExpressionTrack.Put(frame,new MotionKey{expression=value}));
 }
 void RefreshExpressions(){
  if(expressionPanel==null)return;bool visible=Effects==null&&Selected?.kind==MotionObjectKind.Character&&string.IsNullOrEmpty(bone);expressionPanel.SetActive(visible);if(!visible)return;
  faceExpressionDropdown.SetValueWithoutNotify(MotionExpressions.Value(Selected.faceExpressions,frame));mouthExpressionDropdown.SetValueWithoutNotify(MotionExpressions.Value(Selected.mouthExpressions,frame));expressionTimelineDropdown.SetValueWithoutNotify(expressionTimeline);
 }
}