using System;
using UnityEngine;
using UnityEngine.UI;
using Op=MotionTimeEdit.Operation;

public sealed partial class MotionSceneController
{
    [SerializeField] GameObject timePanel;
    [SerializeField] Button timeTools, timeCancel, trimBefore, trimAfter, insertBefore, insertAfter;
    [SerializeField] InputField timePosition, timeAmount;
    [SerializeField] Text timeWarning;
    void BindTimeEditor()
    {
        timeTools.onClick.AddListener(()=>{
            if(doc==null||Loading.IsRunning)return;
            SetFrame(Math.Min(frame,doc.lengthFrames-1));
            timePosition.SetTextWithoutNotify(frame.ToString());timeWarning.text=T("TimeScope");
            timePanel.transform.SetAsLastSibling();timePanel.SetActive(true);
        });
        void ActionButton(Button button, Op op){
            button.onClick.AddListener(()=>{
                if(!int.TryParse(timePosition.text,out int at)||at<0||at>=doc.lengthFrames){
                    timeWarning.text=T("TimeAt")+" 0 – "+(doc.lengthFrames-1);return;
                }
                int.TryParse(timeAmount.text,out int count);
                if((op==Op.InsertAfter||op==Op.InsertBefore)&&(count<1||count>65535-doc.lengthFrames)){
                    timeWarning.text=T("TimeCount")+" 1 – "+(65535-doc.lengthFrames);return;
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
        ActionButton(trimBefore, Op.TrimBefore);
        ActionButton(trimAfter, Op.TrimAfter);
        ActionButton(insertBefore, Op.InsertBefore);
        ActionButton(insertAfter, Op.InsertAfter);
        timeCancel.onClick.AddListener(()=>timePanel.SetActive(false));
        timePanel.SetActive(false);
    }
}
