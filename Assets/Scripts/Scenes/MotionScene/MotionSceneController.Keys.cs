using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class MotionSceneController
{
    public Button copyKeyButton,pasteKeyButton;
    MotionKey copiedKey;
    readonly List<MotionKey> copiedKeys=new();
    string copiedObject,copiedBone;
    readonly List<(string Id,string Bone,Text Label,string Caption)> boneLabels=new();
    MotionKey CurrentKey=>TimelineTrack()?.keys.FirstOrDefault(k=>k.frame==frame);
    bool CanPasteKey=>Selected!=null&&copiedKey!=null&&Selected.id==copiedObject&&TimelineId==copiedBone&&copiedKeys[copiedKeys.Count-1].frame-copiedKey.frame<=doc.lengthFrames;
    public void CopyKeyframe()
    {
        SyncKeySelection();if(Loading.IsRunning||dragEditing||CurrentKey==null&&selectedKeys.Count==0)return;
        copiedKeys.Clear();copiedKeys.AddRange((selectedKeys.Count>0?selectedKeys.OrderBy(k=>k.frame):new[]{CurrentKey}.AsEnumerable()).Select(k=>k.Copy()));
        copiedKey=copiedKeys[0];copiedObject=Selected.id;copiedBone=TimelineId;RefreshInspector();
    }
    public void PasteKeyframe()
    {
        if(Loading.IsRunning||dragEditing||!CanPasteKey)return;
        int target=Mathf.Min(frame,doc.lengthFrames-(copiedKeys[copiedKeys.Count-1].frame-copiedKey.frame));
        Edit(()=>{MarkTimelineEdited();var track=TimelineTrack(true);selectedKeys.Clear();foreach(var key in copiedKeys){int destination=target+key.frame-copiedKey.frame;if(destination>doc.lengthFrames)continue;track.Put(destination,key);selectedKeys.Add(track.keys.First(k=>k.frame==destination));}selectedKey=target;ResetAimTarget();});
    }
    void ClearKeyClipboard(){copiedKey=null;copiedKeys.Clear();selectedKeys.Clear();selectionTrack=null;copiedObject=copiedBone=null;}
    void RegisterBoneLabel(Button button,MotionObject item,string joint)
    {
        var label=button.GetComponentInChildren<Text>();boneLabels.Add((item.id,joint,label,label.text));
    }
    internal int BoneKeyState(MotionObject item,string joint)
    {
        var track=item==Selected&&joint==""&&ExpressionTimelineActive?ExpressionTrack:item?.kind==MotionObjectKind.Audio?doc.audio.FirstOrDefault(a=>a.id==item.id)?.events:item?.tracks.FirstOrDefault(t=>t.bone==joint);
        return track==null||track.keys.Count==0?0:track.keys.Any(k=>k.frame==frame)?2:1;
    }
    internal Color BoneMarkerColor(MotionObject item,string joint)
    {
        if(item.id==objectId&&joint==bone)return Color.yellow;
        return BoneKeyState(item,joint) switch{2=>new Color(1,.35f,.9f),1=>new Color(1,.55f,.12f),_=>new Color(.4f,.8f,1)};
    }
    void RefreshKeyIndicators()
    {
        foreach(var row in boneLabels){
            if(row.Label==null)continue;var item=doc.objects.FirstOrDefault(o=>o.id==row.Id);if(item==null)continue;
            int state=BoneKeyState(item,row.Bone);bool selected=item.id==objectId&&row.Bone==bone;
            row.Label.color=selected?new Color(.55f,.4f,0):state==2?new Color(.65f,.12f,.65f):state==1?new Color(.65f,.3f,0):Color.black;
            string caption=row.Caption;
            if(item.kind==MotionObjectKind.Audio){
                var call=doc.audio.FirstOrDefault(a=>a.id==item.id&&a.shout&&!a.characterShout);
                if(call!=null){
                    var frames=call.events.keys.Where(k=>k.frame<doc.lengthFrames).Select(k=>k.frame);
                    caption=LocalizationManager.GetText("AudioShout","EffectScene")+" ["+string.Join(", ",frames)+"]";
                }
            }
            row.Label.text=(state>0?"● ":"")+caption;
        }
        SyncKeySelection();if(copyKeyButton!=null)copyKeyButton.interactable=(CurrentKey!=null||selectedKeys.Count>0)&&!dragEditing;
        if(pasteKeyButton!=null)pasteKeyButton.interactable=CanPasteKey&&!dragEditing;
    }
}
