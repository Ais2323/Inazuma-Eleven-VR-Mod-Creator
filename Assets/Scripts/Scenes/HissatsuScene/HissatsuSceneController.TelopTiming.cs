using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class HissatsuSceneController {
    InputField telopStartInput,telopEndInput;Button telopTimingReset;RawImage telopPlayback;
    Component[] InitializeTelopTiming(Transform parent){
        var controls=new List<Component>();
        void Label(string key,int height=24){var label=Instantiate(skillNameInput.textComponent,parent,false);PrepareTelopLabel(label,key);label.horizontalOverflow=HorizontalWrapMode.Wrap;TelopHeight(label.gameObject,height);controls.Add(label);}
        InputField Input(bool start){
            var input=Instantiate(skillNameInput,parent,false);input.name=start?"TelopStartTime":"TelopEndTime";DisableTelopLocalization(input.gameObject);input.onValueChanged=new InputField.OnChangeEvent();input.onEndEdit=new InputField.EndEditEvent();input.contentType=InputField.ContentType.DecimalNumber;input.lineType=InputField.LineType.SingleLine;
            if(input.placeholder is Text placeholder)placeholder.text=TelopLabel("HissatsuTelopOriginalTime");
            TelopHeight(input.gameObject,28);input.onEndEdit.AddListener(value=>SetTelopTime(start,value));controls.Add(input);return input;
        }
        Label("HissatsuTelopTimingHint",48);Label("HissatsuTelopStart");telopStartInput=Input(true);Label("HissatsuTelopEnd");telopEndInput=Input(false);
        telopTimingReset=Instantiate(autoTranslateButton,parent,false);DisableTelopLocalization(telopTimingReset.gameObject);PrepareTelopLabel(telopTimingReset.GetComponentInChildren<Text>(),"HissatsuTelopResetTiming");telopTimingReset.onClick=new Button.ButtonClickedEvent();telopTimingReset.onClick.AddListener(ResetTelopTiming);TelopHeight(telopTimingReset.gameObject,28);controls.Add(telopTimingReset);
        if(display!=null){
            var box=new GameObject("TelopPlayback",typeof(RectTransform));box.layer=display.gameObject.layer;box.transform.SetParent(display.transform,false);var rect=(RectTransform)box.transform;rect.anchorMin=new Vector2(.08f,.03f);rect.anchorMax=new Vector2(.92f,.30f);rect.offsetMin=rect.offsetMax=Vector2.zero;
            var image=new GameObject("Title",typeof(RectTransform),typeof(RawImage),typeof(AspectRatioFitter));image.layer=display.gameObject.layer;image.transform.SetParent(box.transform,false);telopPlayback=image.GetComponent<RawImage>();telopPlayback.raycastTarget=false;image.GetComponent<AspectRatioFitter>().aspectMode=AspectRatioFitter.AspectMode.FitInParent;image.SetActive(false);
        }
        return controls.ToArray();
    }
    void SetTelopTime(bool start,string text){
        if(Sequence==null)return;
        if(string.IsNullOrWhiteSpace(text)){ResetTelopTiming();return;}
        try{
            if(!float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out float seconds))throw new FormatException();
            HissatsuTelopTiming.SetSeconds(Sequence,start,seconds);QueueTelop();
        }catch(Exception error) when(error is FormatException||error is System.IO.InvalidDataException){AppLog.Warning(TelopLabel("HissatsuTelopTimingInvalid"),this);}
        RefreshTelopTiming();UpdateTelopPlayback();
    }
    void ResetTelopTiming(){if(Sequence==null)return;Sequence.hasTelopTiming=false;Sequence.telopStartFrame=Sequence.telopEndFrame=0;RefreshTelopTiming();UpdateTelopPlayback();}
    void RefreshTelopTiming(){
        if(telopStartInput==null)return;var sequence=Sequence;bool editable=sequence!=null&&sequence.Duration>0;
        telopStartInput.interactable=telopEndInput.interactable=editable;telopTimingReset.interactable=sequence?.hasTelopTiming==true;
        if(!telopStartInput.isFocused)telopStartInput.SetTextWithoutNotify(sequence?.hasTelopTiming==true?(sequence.telopStartFrame/60f).ToString("0.###",CultureInfo.InvariantCulture):"");
        if(!telopEndInput.isFocused)telopEndInput.SetTextWithoutNotify(sequence?.hasTelopTiming==true?(sequence.telopEndFrame/60f).ToString("0.###",CultureInfo.InvariantCulture):"");
        foreach(var input in new[]{telopStartInput,telopEndInput})if(input.placeholder is Text placeholder)placeholder.text=TelopLabel("HissatsuTelopOriginalTime");
    }
    void UpdateTelopPlayback(){
        if(telopPlayback==null)return;
        bool visible=settings!=null&&!telopDirty&&telopTexture!=null&&HissatsuTelopTiming.Visible(Sequence,position);
        telopPlayback.gameObject.SetActive(visible);
        if(visible){telopPlayback.texture=telopTexture;telopPlayback.GetComponent<AspectRatioFitter>().aspectRatio=(float)telopTexture.width/telopTexture.height;}
    }
}
