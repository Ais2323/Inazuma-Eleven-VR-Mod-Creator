using System;
using UnityEngine;
using UnityEngine.UI;
using Op=MotionTimeEdit.Operation;

public sealed partial class MotionSceneController
{
    GameObject timePanel;
    void BindTimeEditor()
    {
        var canvas=keyText.GetComponentInParent<Canvas>().transform;
        timePanel=new GameObject("FrameOperations",typeof(RectTransform),typeof(Image));
        timePanel.transform.SetParent(canvas,false);
        var cover=(RectTransform)timePanel.transform;
        cover.anchorMin=Vector2.zero;cover.anchorMax=Vector2.one;cover.offsetMin=cover.offsetMax=Vector2.zero;
        timePanel.GetComponent<Image>().color=new Color(0,0,0,.58f);
        var box=new GameObject("Panel",typeof(RectTransform),typeof(Image));
        box.transform.SetParent(cover,false);
        var panel=(RectTransform)box.transform;panel.sizeDelta=new Vector2(510,288);
        box.GetComponent<Image>().color=new Color(.14f,.16f,.19f);
        void Place(Component c,float x,float y,float width,float height=34){
            var r=(RectTransform)c.transform;
            r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);
            r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(width,height);
            foreach(var l in c.GetComponentsInChildren<LocalizationObject>(true))l.enabled=false;
        }
        Button ButtonAt(Transform parent,string label,float x,float y,float width,float height=34){
            var b=Instantiate(playButton,parent,false);Place(b,x,y,width,height);
            b.name=label;b.onClick=new Button.ButtonClickedEvent();
            if(label!="TimeCancel")LocalizationObject.Describe(b,label+"Description");
            var text=b.GetComponentInChildren<Text>();LocalizationObject.BindText(text,label,"MotionScene");text.resizeTextForBestFit=true;text.resizeTextMinSize=10;
            return b;
        }
        InputField Field(string key,int y){
            var text=Instantiate(keyText,panel,false);Place(text,20,y,260);LocalizationObject.BindText(text,key,"MotionScene");
            var input=Instantiate(keyFrameInput,panel,false);Place(input,294,y,196);
            input.onEndEdit=new InputField.EndEditEvent();input.onValueChanged=new InputField.OnChangeEvent();
            input.contentType=InputField.ContentType.IntegerNumber;input.characterLimit=5;
            if(input.placeholder!=null)input.placeholder.gameObject.SetActive(false);
            return input;
        }
        var position=Field("TimeAt",18);var amount=Field("TimeCount",64);
        amount.SetTextWithoutNotify("30");
        var warning=Instantiate(keyText,panel,false);Place(warning,20,192,470,42);warning.color=new Color(1,.75f,.35f);
        LocalizationObject.BindText(warning,"TimeScope","MotionScene");
        keyText.rectTransform.sizeDelta=new Vector2(555,22);
        ButtonAt(keyText.transform.parent,"TimeTools",570,75,142,26).onClick.AddListener(()=>{
            if(doc==null||Loading.IsRunning)return;
            SetFrame(Math.Min(frame,doc.lengthFrames-1));
            position.SetTextWithoutNotify(frame.ToString());warning.text=T("TimeScope");
            cover.SetAsLastSibling();timePanel.SetActive(true);
        });
        void ActionButton(string key,int x,int y,Op op){
            ButtonAt(panel,key,x,y,230).onClick.AddListener(()=>{
                if(!int.TryParse(position.text,out int at)||at<0||at>=doc.lengthFrames){
                    warning.text=T("TimeAt")+" 0 – "+(doc.lengthFrames-1);return;
                }
                int.TryParse(amount.text,out int count);
                if((op==Op.InsertAfter||op==Op.InsertBefore)&&(count<1||count>65535-doc.lengthFrames)){
                    warning.text=T("TimeCount")+" 1 – "+(65535-doc.lengthFrames);return;
                }
                try{
                    var edit=new MotionTimeEdit{at=at,operation=op,count=count};
                    var next=doc.Copy();edit.Apply(next);next.Validate();
                    timePanel.SetActive(false);
                    Edit(()=>{
                        doc=next;frame=edit.Cursor;lastFrame=frame;
                        selectedKey=-1;selectedKeys.Clear();rangeAnchor=null;ResetAimTarget();
                    });
                }catch(Exception ex){AppLog.Exception(ex,this);}
            });
        }
        ActionButton("TimeTrimBefore",20,110,Op.TrimBefore);
        ActionButton("TimeTrimAfter",260,110,Op.TrimAfter);
        ActionButton("TimeInsertBefore",20,152,Op.InsertBefore);
        ActionButton("TimeInsertAfter",260,152,Op.InsertAfter);
        ButtonAt(panel,"TimeCancel",140,238,230).onClick.AddListener(()=>timePanel.SetActive(false));
        timePanel.SetActive(false);
    }
}
