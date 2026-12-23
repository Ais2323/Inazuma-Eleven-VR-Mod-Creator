using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

[Serializable]
public sealed class MotionTimeEdit
{
    public enum Operation { TrimBefore, TrimAfter, InsertBefore, InsertAfter }
    public string id=Guid.NewGuid().ToString("N");
    public Operation operation;
    public int at, count, originalLength;
    bool Insert => operation==Operation.InsertBefore || operation==Operation.InsertAfter;
    int Pivot => operation==Operation.InsertAfter ? at+1 : at;
    int First => operation==Operation.TrimBefore ? at : 0;
    int Last => operation==Operation.TrimAfter ? at : originalLength-1;
    internal int Length => Insert ? checked(originalLength+count) : Last-First+1;
    internal int Cursor => Map(at);

    int Map(int frame) => checked(frame-First+(Insert && frame>=Pivot ? count : 0));

    // EV material/particle playback has an implicit sample on every source frame.
    internal float Source(float frame)
    {
        if(operation==Operation.TrimAfter)return Mathf.Min(frame,Math.Max(0,at));
        if(!Insert)return frame+First;
        if(frame<=Pivot-1)return frame;
        if(frame>=Pivot+count)return frame-count;
        return Mathf.Max(0,Pivot-1+(frame-Pivot+1)/(count+1f));
    }

    internal static float OriginalFrame(List<MotionTimeEdit> edits,float frame)
    {
        if(edits!=null)for(int i=edits.Count-1;i>=0;i--)frame=edits[i].Source(frame);
        return frame;
    }

    // Negative frames seed state at the cut. Dropped future commands must
    // stay dropped even if another operation extends the clip again.
    internal static int CommandFrame(List<MotionTimeEdit> edits,int frame)
    {
        if(edits!=null)foreach(var edit in edits){
            if(frame<edit.First)return -1;
            if(frame>edit.Last)return int.MaxValue;
            frame=edit.Map(frame);
        }
        return frame;
    }

    void Track(MotionTrack track,bool expression=false)
    {
        if(track?.keys==null || track.keys.Count==0)return;
        if(!Insert){
            var sample=track.Sample(at);
            if(expression)sample.expression=MotionExpressions.Value(track,at);
            track.keys.RemoveAll(k=>operation==Operation.TrimBefore?k.frame<at:k.frame>at);
            track.Put(at,sample);
        }
        foreach(var key in track.keys)key.frame=Map(key.frame);
    }

    void ObjectTracks(MotionObject obj)
    {
        foreach(var t in obj.tracks)Track(t);
        Track(obj.faceExpressions,true);Track(obj.mouthExpressions,true);
        foreach(var body in obj.bodyVariants){
            foreach(var t in body.tracks)Track(t);
            Track(body.faceExpressions,true);Track(body.mouthExpressions,true);
        }
    }

    void Sounds(MotionMakerDocument doc)
    {
        foreach(var layer in doc.audio.ToArray()){
            var keys=layer.events.keys;
            if(!layer.shout && layer.enabled && First>0){
                // A continuing sound needs its own trim, not a change to later triggers.
                foreach(var k in keys.Where(k=>k.frame<First).ToArray()){
                    var start=layer.trimStart+(First-k.frame)/60f;
                    if(layer.trimEnd>0 && start>=layer.trimEnd)continue;
                    var tail=JsonUtility.FromJson<EffectAudioLayer>(JsonUtility.ToJson(layer));
                    tail.events=new MotionTrack();tail.trimStart=start;
                    EffectAudioCatalog.Add(doc,tail,0,layer.cue);
                }
            }
            if(!Insert)keys.RemoveAll(k=>k.frame<First||k.frame>Last);
            foreach(var key in keys)key.frame=Map(key.frame);
        }
    }

    internal void Linked(MotionMakerDocument doc)
    {
        foreach(var obj in doc.objects.Where(o=>o.kind==MotionObjectKind.Effect))ObjectTracks(obj);
        foreach(var layer in doc.effects){
            Track(layer.initialPlacement);Track(layer.nativePlacement);
            foreach(var color in layer.colors)Track(color.track);
            if(!Insert && (layer.endFrame<First||layer.startFrame>Last))layer.trimmedOut=true;
            int start=layer.startFrame;
            layer.startFrame=Map(Insert?start:Mathf.Clamp(start,First,Last));
            layer.endFrame=Map(Insert?layer.endFrame:Mathf.Clamp(layer.endFrame,First,Last));
            // Keep source sampling relative to this group even if the user moves it later.
            var local=(MotionTimeEdit)MemberwiseClone();
            local.at-=start;
            if(operation==Operation.TrimBefore)local.at=Math.Max(0,local.at);
            if(!Insert || Pivot>start)(layer.timeEdits??=new()).Add(local);
        }
        Sounds(doc);
        doc.lengthFrames=Length;
    }

    internal void Apply(MotionMakerDocument doc)
    {
        originalLength=doc.lengthFrames;
        if(at<0||at>=originalLength||Insert&&(count<=0||count>65535-originalLength))
            throw new InvalidDataException("Invalid frame range (1–65535).");
        if(!doc.audioInitialized&&!string.IsNullOrEmpty(doc.sourceEvent))EffectAudioCatalog.Initialize(doc);
        foreach(var obj in doc.objects.Where(o=>o.kind!=MotionObjectKind.Effect&&o.kind!=MotionObjectKind.Audio))ObjectTracks(obj);
        Linked(doc);
        (doc.timeEdits??=new()).Add(this);
    }

    internal static IEnumerable<MotionTimeEdit> Changes(MotionMakerDocument before,MotionMakerDocument after)
    {
        int n=before?.timeEdits?.Count??0;
        if(n>after.timeEdits.Count || n>0 && before.timeEdits[n-1].id!=after.timeEdits[n-1].id)yield break;
        foreach(var edit in after.timeEdits.Skip(n))yield return edit;
    }

    internal void Title(HissatsuClipSequence seq,int offset)
    {
        if(!seq.hasTelopTiming)return;
        int Adjust(int f){
            if(f<offset)return f;
            if(f>=offset+originalLength)return f+Length-originalLength;
            return offset+Mathf.Clamp(Map(f-offset),0,Length-1);
        }
        int a=seq.telopStartFrame,b=seq.telopEndFrame;
        if(!Insert){
            int Collapse(int t)=>t-Mathf.Clamp(t-(offset+(First>0?0:Length)),0,originalLength-Length);
            if(operation==Operation.TrimBefore&&First==0)return;
            seq.telopStartFrame=Collapse(a);seq.telopEndFrame=Collapse(b);
        }else{
            seq.telopStartFrame=Adjust(a);seq.telopEndFrame=Adjust(b-1)+1;
        }
        if(seq.telopEndFrame<=seq.telopStartFrame)seq.hasTelopTiming=false;
    }
}
