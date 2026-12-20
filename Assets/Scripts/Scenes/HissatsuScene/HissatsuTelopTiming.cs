using System;
using System.IO;
using System.Text;
using UnityEngine;

internal static class HissatsuTelopTiming {
    internal static int Frames(HissatsuClipSequence sequence){int frames=0;foreach(var clip in sequence.clips)frames+=Mathf.RoundToInt(clip.Duration*60);return frames;}
    internal static void Validate(HissatsuClipSequence sequence){
        if(sequence.hasTelopTiming)ValidateRange(sequence.telopStartFrame,sequence.telopEndFrame,Frames(sequence));
    }
    static void ValidateRange(int start,int end,int length){
        if(start<0||end<=start||end>length)throw new InvalidDataException("Title timing must satisfy 0 <= start < end <= animation duration.");
    }
    internal static void SetSeconds(HissatsuClipSequence sequence,bool start,float seconds){
        int length=Frames(sequence);
        if(float.IsNaN(seconds)||float.IsInfinity(seconds)||seconds<0||seconds>length/60f)throw new InvalidDataException("Title time is outside the animation duration.");
        int first=sequence.hasTelopTiming?sequence.telopStartFrame:0,last=sequence.hasTelopTiming?sequence.telopEndFrame:length;
        int frame=Mathf.RoundToInt(seconds*60);if(start)first=frame;else last=frame;
        ValidateRange(first,last,length);sequence.telopStartFrame=first;sequence.telopEndFrame=last;sequence.hasTelopTiming=true;
    }
    internal static bool Visible(HissatsuClipSequence sequence,float seconds){
        if(sequence?.hasTelopTiming!=true)return false;
        float frame=seconds*60;return frame+.0001f>=sequence.telopStartFrame&&frame+.0001f<sequence.telopEndFrame;
    }
    internal static void Append(StringBuilder output,HissatsuClipSequence sequence){
        Validate(sequence);if(sequence.hasTelopTiming)output.Append("telop_frames = [").Append(sequence.telopStartFrame).Append(", ").Append(sequence.telopEndFrame).Append("]\n");
    }
}
