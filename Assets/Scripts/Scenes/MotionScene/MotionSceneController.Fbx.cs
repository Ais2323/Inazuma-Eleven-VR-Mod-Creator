using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using SFB;

public sealed partial class MotionSceneController
{
    [SerializeField] GameObject fbxActions;
    [SerializeField] Button importMotion, reuseMotion, exportMotion;
    [SerializeField] GameObject fbxModal;
    [SerializeField] Text mappingTitle, mappingInfo, reuseHint, boneLabel;
    [SerializeField] Dropdown motionTakes, boneChoice;
    [SerializeField] InputField mappingFirst, mappingLast;
    [SerializeField] Toggle importMovement;
    [SerializeField] InputField[] motionOrigin;
    [SerializeField] ScrollRect mappingScroll;
    [SerializeField] Button autoMap, previewMapping, cancelMapping, applyMapping;
    MotionMakerDocument fbxPreview;
    float fbxStartTime;
    int fbxLength;

    readonly List<GameObject> mappingRows = new();

    static void BindMappingButton(Button button, Action action)
    {
        button.onClick.AddListener(() => {
            try { action(); }
            catch (Exception e) { AppLog.Exception(e, button); }
        });
    }

    void BindFbxActions(){
        if(Effects!=null)return;
        void Bind(Button button, Action action){
            button.onClick.AddListener(()=>{
                try { action(); }
                catch(Exception e) { AppLog.Exception(e,this); }
            });
        }
        Bind(importMotion,OpenFbxMotion);
        Bind(reuseMotion,ReuseMotion);
        Bind(exportMotion,()=>{
            playing=false;StopAudio();
            string file=StandaloneFileBrowser.SaveFilePanel(T("FbxExportMotion"),"","Motion","fbx");
            if(string.IsNullOrWhiteSpace(file))return;
            if(!file.EndsWith(".fbx",StringComparison.OrdinalIgnoreCase))file+=".fbx";
            File.WriteAllBytes(file,BinaryFbxExporter.EncodeMotion(Selected,doc.lengthFrames));
            AppLog.Result(T("MotionSaved")+" "+file);
        });
        fbxActions.SetActive(false);
    }
    void CloseFbxMotion(bool restore=true){
        fbxPreview=null;
        if (!fbxModal || !fbxModal.activeSelf) return;
        fbxModal.SetActive(false);
        motionTakes.onValueChanged.RemoveAllListeners();
        mappingFirst.onValueChanged.RemoveAllListeners();
        mappingLast.onValueChanged.RemoveAllListeners();
        importMovement.onValueChanged.RemoveAllListeners();
        foreach (var input in motionOrigin) input.onValueChanged.RemoveAllListeners();
        foreach (var button in new[]{autoMap,previewMapping,cancelMapping,applyMapping})
            button.onClick.RemoveAllListeners();
        foreach (var row in mappingRows)
            if (row)
            {
                row.SetActive(false);
                CharacterManager.DestroyRuntimeObject(row);
            }
        mappingRows.Clear();
        if(restore)Evaluate();
    }
    void UpdateFbxPreview(){
        if(Keyboard.current?.escapeKey.wasPressedThisFrame==true){CloseFbxMotion();return;}
        if(fbxPreview==null)return;
        runtime.Document=fbxPreview;
        try{runtime.Evaluate(frame+Mathf.Min(fbxLength,Mathf.Repeat((Time.unscaledTime-fbxStartTime)*60,fbxLength+1)),shotView.isOn);}
        finally{runtime.Document=doc;}
    }
    internal static MotionObject CopyMotionRange(MotionObject source,MotionObject target,int start,int duration,int first,int last,bool move,Vector3 origin){
        var result=target.ShallowCopy();
        result.tracks=new List<MotionTrack>(target.tracks);
        int end=start+(last-first);
        bool copied=false;
        // Missing tracks mean bind pose, not "keep the previous actor's motion".
        var animated=source.tracks.Where(t=>t.keys.Count>0).ToDictionary(t=>t.bone);
        var names=animated.Keys.Union(target.tracks.Where(t=>t.keys.Count>0).Select(t=>t.bone));
        foreach(var name in names){
            if(!animated.TryGetValue(name,out var track)){
                if(string.IsNullOrEmpty(name))continue;
                var joint=target.bones.Find(b=>b.name==name);
                if(joint==null)continue;
                track=new MotionTrack{bone=name};
                track.Put(0,source.bones.Find(b=>b.name==name)?.rest??joint.rest);
            }
            bool root=string.IsNullOrEmpty(track.bone);
            if(root&&!move)continue;
            var from=source.bones.Find(b=>b.name==track.bone);
            var to=target.bones.Find(b=>b.name==track.bone);
            if(!root&&to==null)continue;
            var previous=target.tracks.Find(t=>t.bone==track.bone);
            var next=new MotionTrack{bone=track.bone};
            if(previous!=null)next.keys.AddRange(previous.keys.Where(k=>k.frame<start||k.frame>end));
            void Preserve(int f){
                if(next.keys.Exists(k=>k.frame==f))return;
                var k=target.Pose(track.bone,f);k.frame=f;next.keys.Add(k);
            }
            if(start>0)Preserve(start-1);
            if(end<duration)Preserve(end+1);
            var initial=root?track.Sample(first).position:Vector3.zero;
            void Insert(int f){
                int at=start+(f-first);
                var value=track.Sample(f);
                if(root){
                    var pose=target.Pose("",at);
                    pose.position=origin+(value.position-initial);value=pose;
                }else if(from!=null&&source.bodyFamily!=target.bodyFamily)value=MotionBodyVariants.Retarget(value,from.rest,to.rest);
                value.frame=at;next.keys.Add(value);
            }
            Insert(first);
            foreach(var key in track.keys)if(key.frame>first&&key.frame<last)Insert(key.frame);
            if(root&&previous!=null){
                // Keep orientation and visibility keys even when the source has sparse translation.
                var frames=new HashSet<int>(next.keys.Select(k=>k.frame));
                foreach(var key in previous.keys)
                    if(key.frame>start&&key.frame<end&&frames.Add(key.frame))Insert(first+(key.frame-start));
            }
            if(last!=first)Insert(last);
            next.keys.Sort((a,b)=>a.frame.CompareTo(b.frame));
            if(previous==null)result.tracks.Add(next);else result.tracks[result.tracks.IndexOf(previous)]=next;
            copied=true;
        }
        return copied?result:null;
    }
    void OpenFbxMotion(){
        playing=false;StopAudio();
        var files=StandaloneFileBrowser.OpenFilePanel(T("FbxImportMotion"),"","fbx",false);
        if(files==null||files.Length==0||string.IsNullOrEmpty(files[0]))return;
        if(new FileInfo(files[0]).Length>64*1024*1024)throw new InvalidDataException("FBX exceeds 64 MB.");
        var bytes=File.ReadAllBytes(files[0]);
        var data=CharacterFbxMotion.Read(bytes);
        if(data.takes.Length==0){AppLog.Error(T("FbxNoMotion"),this);return;}
        int first=0;
        do{data=CharacterFbxMotion.Read(bytes,first++);}while(data.Last<1&&first<data.takes.Length);
        if(data.Last<1){AppLog.Error(T("FbxNoMotion"),this);return;}
        try{ShowFbxMotion(bytes,data,first-1);}catch{CloseFbxMotion();throw;}
    }
    void ReuseMotion(){
        playing=false;StopAudio();
        var sources=doc.objects.Where(o=>o!=Selected&&o.kind==MotionObjectKind.Character&&
            o.tracks.Any(t=>t.keys.Count>1)).ToList();
        if(sources.Count==0){AppLog.Error(T("FbxNoSource"),this);return;}
        try{ShowFbxMotion(null,null,0,sources);}catch{CloseFbxMotion();throw;}
    }
    void ShowFbxMotion(byte[] bytes,CharacterFbxMotion data,int take,List<MotionObject> sources=null){
        bool reuse=sources!=null;
        int Last()=>reuse?doc.lengthFrames:data.Last;
        var actor=Selected;
        CloseFbxMotion(false);
        fbxModal.transform.SetAsLastSibling();
        fbxModal.SetActive(true);
        var map=reuse?new Dictionary<int,int>():data.Auto(actor);
        var nodes=Enumerable.Range(0,data?.names.Length??0).Where(i=>data.kind[i]!=0).ToList();
        var names=nodes.Select(i=>data.names[i]+" ["+i+"]").ToList();names.Insert(0,"—");
        mappingTitle.text=T(reuse?"FbxReuse":"FbxImportMotion")+" / "+actor.name;
        var takes=motionTakes;
        takes.ClearOptions();
        takes.AddOptions(reuse?sources.Select(o=>$"{doc.objects.IndexOf(o)+1}  {o.name}").ToList():data.takes.Select((n,i)=>$"{i+1}  {n}").ToList());
        takes.SetValueWithoutNotify(take);
        var info=mappingInfo;
        var begin=mappingFirst;
        var end=mappingLast;
        begin.SetTextWithoutNotify("0");
        end.SetTextWithoutNotify(Last().ToString());
        var content=mappingScroll.content;
        mappingScroll.StopMovement();
        content.anchoredPosition=Vector2.zero;
        mappingScroll.gameObject.SetActive(!reuse);
        autoMap.gameObject.SetActive(!reuse);
        reuseHint.gameObject.SetActive(reuse);
        var rows=new Dictionary<int,Dropdown>();
        var enabledMove=importMovement;
        enabledMove.SetIsOnWithoutNotify(false);
        var fields=motionOrigin;
        var origin=actor.Pose("",frame).position;
        for(int i=0;i<3;i++){
            fields[i].interactable=false;
            fields[i].SetTextWithoutNotify(Number(origin[i]));
            fields[i].onValueChanged.AddListener(_=>Reset());
        }
        void Reset(){
            if(fbxPreview!=null){fbxPreview=null;Evaluate();}
            info.text=string.Format(T("FbxMapped"),map.Count,rows.Count,frame,Math.Max(0,Last()));
            if(reuse)info.text=string.Format(T("FbxReuseSummary"),frame,Last());
            foreach(var item in rows){
                bool valid=map.TryGetValue(item.Key,out int s)&&map.Values.Count(x=>x==s)==1;
                item.Value.targetGraphic.color=valid?Color.white:new Color(1,.65f,.36f);
            }
        }
        begin.onValueChanged.AddListener(_=>Reset());
        end.onValueChanged.AddListener(_=>Reset());
        if(!reuse)foreach(var rule in HumanoidBoneMapping.Rules){
            int target=actor.bones.FindIndex(b=>b.name==rule.game);if(target<0)continue;
            var offset=Vector2.down*(rows.Count*33);
            var label=Instantiate(boneLabel,content,false);
            var d=Instantiate(boneChoice,content,false);
            mappingRows.Add(label.gameObject);
            mappingRows.Add(d.gameObject);
            label.text=rule.human+" / "+rule.game;
            label.rectTransform.anchoredPosition+=offset;
            ((RectTransform)d.transform).anchoredPosition+=offset;
            d.AddOptions(names);
            d.SetValueWithoutNotify(map.TryGetValue(target,out int s)?nodes.IndexOf(s)+1:0);
            label.gameObject.SetActive(true);
            d.gameObject.SetActive(true);
            rows[target]=d;
            d.onValueChanged.AddListener(v=>{if(v==0)map.Remove(target);else map[target]=nodes[v-1];Reset();});
        }
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,rows.Count*33);
        takes.onValueChanged.AddListener(i=>{
            try{
                if(!reuse)data=CharacterFbxMotion.Read(bytes,i);
                take=i;begin.SetTextWithoutNotify("0");end.SetTextWithoutNotify(Last().ToString());Reset();
            }
            catch(Exception e){takes.SetValueWithoutNotify(take);AppLog.Exception(e,this);}
        });
        enabledMove.onValueChanged.AddListener(v=>{foreach(var input in fields)input.interactable=v;Reset();});
        void Bake(bool apply){
            if(!int.TryParse(begin.text,out int first)||!int.TryParse(end.text,out int last)||
               first<0||last<first||last>Last()||last-first>int.MaxValue-frame){
                AppLog.Error(string.Format(T("FbxBadRange"),Last()),this);return;
            }
            var pos=origin;
            if(enabledMove.isOn)for(int i=0;i<3;i++){
                if(!Parse(fields[i].text,out float value)){AppLog.Error(T("FbxBadOrigin"),this);return;}
                pos[i]=value;
            }
            if(!reuse&&enabledMove.isOn&&!map.Keys.Any(i=>actor.bones[i].name=="c_c_1_0")){AppLog.Error(T("FbxNeedHips"),this);return;}
            var result=reuse?CopyMotionRange(sources[take],actor,frame,doc.lengthFrames,first,last,enabledMove.isOn,pos)
                :data.Bake(actor,map,frame,doc.lengthFrames,enabledMove.isOn,pos,first,last);
            if(result==null){AppLog.Error(T("FbxNoMotion"),this);return;}
            int duration=Math.Max(doc.lengthFrames,frame+(last-first));
            if(!apply){
                foreach(var line in lines)if(line)line.gameObject.SetActive(false);
                fbxPreview=doc.ShallowCopy();fbxPreview.objects=new List<MotionObject>(doc.objects);fbxPreview.objects[doc.objects.IndexOf(actor)]=result;
                fbxPreview.lengthFrames=duration;fbxLength=last-first;fbxStartTime=Time.unscaledTime;
                return;
            }
            CloseFbxMotion(false);selectedKeys.Clear();selectedKey=-1;
            Edit(()=>{actor.tracks=result.tracks;doc.lengthFrames=duration;});
        }
        if(!reuse)BindMappingButton(autoMap,()=>{
            map=data.Auto(actor);
            foreach(var item in rows)item.Value.SetValueWithoutNotify(map.TryGetValue(item.Key,out int s)?nodes.IndexOf(s)+1:0);
            Reset();
        });
        BindMappingButton(previewMapping,()=>Bake(false));
        BindMappingButton(cancelMapping,()=>CloseFbxMotion());
        BindMappingButton(applyMapping,()=>Bake(true));
        Reset();
    }
}
