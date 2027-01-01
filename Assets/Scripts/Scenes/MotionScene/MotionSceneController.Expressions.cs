using System;using System.Linq;using UnityEngine;using UnityEngine.UI;

public sealed partial class MotionSceneController {
 [SerializeField] GameObject expressionPanel;
 [SerializeField] Dropdown faceExpressionDropdown,mouthExpressionDropdown,expressionTimelineDropdown,bodyFamilyDropdown;int expressionTimeline;
 bool ExpressionTimelineActive=>Effects==null&&Selected?.kind==MotionObjectKind.Character&&string.IsNullOrEmpty(bone)&&expressionTimeline>0;
 MotionTrack ExpressionTrack=>!ExpressionTimelineActive?null:expressionTimeline==1?Selected.faceExpressions:Selected.mouthExpressions;
 string ExpressionTimelineLabel=>ExpressionTimelineActive?T(expressionTimeline==1?"MotionFaceExpression":"MotionMouthExpression"):null;
 void InitializeExpressions(){
  LocalizationObject.BindOptions(bodyFamilyDropdown,4,i=>string.Format(T("MotionBodyOption"),i+1));
  bodyFamilyDropdown.onValueChanged.AddListener(value=>SwitchBodyFamily(value+1));
  faceExpressionDropdown.onValueChanged.AddListener(value=>SetExpressionKey(1,value));
  mouthExpressionDropdown.onValueChanged.AddListener(value=>SetExpressionKey(2,value));
  LocalizationObject.BindOptions(expressionTimelineDropdown,"MotionScene","MotionTransformTimeline","MotionFaceTimeline","MotionMouthTimeline");
  expressionTimelineDropdown.onValueChanged.AddListener(value=>{
   if(refreshing)return;
   expressionTimeline=value;selectedKey=-1;selectedKeys.Clear();BuildKeys();RefreshInspector();
  });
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
