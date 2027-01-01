using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class HissatsuSceneController {
    [SerializeField] InputField telopStartInput,telopEndInput;
    [SerializeField] Button telopTimingReset;
    [SerializeField] RawImage telopPlayback;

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
