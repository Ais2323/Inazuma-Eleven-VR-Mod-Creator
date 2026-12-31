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
    GameObject fbxActions,fbxModal;
    MotionMakerDocument fbxPreview;
    float fbxStartTime;
    int fbxLength;

    static RectTransform FbxRect(Transform parent,string name,float x,float y,float w,float h){
        var r=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();
        r.SetParent(parent,false);PlaceFbx(r,x,y,w,h);
        return r;
    }
    static void PlaceFbx(Component c,float x,float y,float w,float h){
        var r=(RectTransform)c.transform;
        r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);
        r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);
        foreach(var loc in c.GetComponentsInChildren<LocalizationObject>(true))loc.enabled=false;
    }
    Button FbxButton(Transform parent,string key,int x,int y,int w,Action click){
        var b=Instantiate(playButton,parent,false);PlaceFbx(b,x,y,w,32);
        b.name=key;b.onClick=new Button.ButtonClickedEvent();b.interactable=true;
        b.onClick.AddListener(()=>{try{click();}catch(Exception e){AppLog.Exception(e,this);}});
        var label=b.GetComponentInChildren<Text>();
        LocalizationObject.BindText(label,key,"MotionScene");
        label.resizeTextForBestFit=true;label.resizeTextMinSize=10;
        if(key!="TimeCancel")LocalizationObject.Describe(b,key+"Description");
        return b;
    }
    void BindFbxActions(){
        if(Effects!=null)return;
        var inspector=appearanceButton.transform.parent;
        var help=inspector.Find("NavigationHelp") as RectTransform;
        if(help){help.anchoredPosition=new Vector2(8,-516);help.sizeDelta=new Vector2(304,145);}
        var row=FbxRect(inspector,"Actor FBX",8,478,304,32);
        fbxActions=row.gameObject;
        FbxButton(row,"FbxImportMotion",0,0,100,OpenFbxMotion);
        FbxButton(row,"FbxReuse",102,0,100,ReuseMotion);
        FbxButton(row,"FbxExportMotion",204,0,100,()=>{
            playing=false;StopAudio();
            string file=StandaloneFileBrowser.SaveFilePanel(T("FbxExportMotion"),"","Motion","fbx");
            if(string.IsNullOrWhiteSpace(file))return;
            if(!file.EndsWith(".fbx",StringComparison.OrdinalIgnoreCase))file+=".fbx";
            File.WriteAllBytes(file,BinaryFbxExporter.EncodeMotion(Selected,doc.lengthFrames));
            AppLog.Result(T("MotionSaved")+" "+file);
        });
        row.gameObject.SetActive(false);
    }
    void CloseFbxMotion(bool restore=true){
        fbxPreview=null;
        if(!fbxModal)return;
        fbxModal.SetActive(false);Destroy(fbxModal);fbxModal=null;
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
        var overlay=FbxRect(keyText.GetComponentInParent<Canvas>().transform,"Motion FBX",0,0,0,0);
        fbxModal=overlay.gameObject;
        overlay.anchorMax=Vector2.one;overlay.offsetMin=overlay.offsetMax=Vector2.zero;
        overlay.gameObject.AddComponent<Image>().color=new Color(0,0,0,.08f);
        var panel=FbxRect(overlay,"Mapping",-8,8,404,656);
        panel.anchorMin=panel.anchorMax=panel.pivot=Vector2.one;
        panel.gameObject.AddComponent<Image>().color=new Color(.12f,.14f,.17f);
        Text Label(Transform parent,string text,int x,int y,int width){
            var t=Instantiate(keyText,parent,false);PlaceFbx(t,x,y,width,28);
            t.text=text;t.alignment=TextAnchor.MiddleLeft;t.resizeTextForBestFit=true;
            t.resizeTextMinSize=10;t.resizeTextMaxSize=17;t.color=Color.white;return t;
        }
        Dropdown Choices(Transform parent,int x,int y,int width,List<string> items,int index){
            var d=Instantiate(roleDropdown,parent,false);PlaceFbx(d,x,y,width,28);
            d.gameObject.SetActive(true);d.interactable=true;d.onValueChanged=new Dropdown.DropdownEvent();
            d.ClearOptions();d.AddOptions(items);d.SetValueWithoutNotify(index);return d;
        }
        var map=reuse?new Dictionary<int,int>():data.Auto(actor);
        var nodes=Enumerable.Range(0,data?.names.Length??0).Where(i=>data.kind[i]!=0).ToList();
        var names=nodes.Select(i=>data.names[i]+" ["+i+"]").ToList();names.Insert(0,"—");
        Label(panel,T(reuse?"FbxReuse":"FbxImportMotion")+" / "+actor.name,10,5,384);
        var takes=Choices(panel,10,39,384,reuse?sources.Select(o=>$"{doc.objects.IndexOf(o)+1}  {o.name}").ToList():data.takes.Select((n,i)=>$"{i+1}  {n}").ToList(),take);
        var info=Label(panel,"",10,72,384);
        InputField Boundary(string key,int x,int value){
            Label(panel,T(key),x,104,112);
            var input=Instantiate(positionInputs[0],panel,false);
            input.name=key;PlaceFbx(input,x+112,104,76,28);
            input.onEndEdit=new InputField.EndEditEvent();input.onValueChanged=new InputField.OnChangeEvent();
            input.contentType=InputField.ContentType.IntegerNumber;input.interactable=true;
            input.SetTextWithoutNotify(value.ToString());
            return input;
        }
        var begin=Boundary("FbxFirst",10,0);
        var end=Boundary("FbxLast",204,Last());
        var scroll=FbxRect(panel,"Bones",10,140,384,356);
        scroll.gameObject.AddComponent<Image>().color=new Color(0,0,0,.2f);
        scroll.gameObject.AddComponent<RectMask2D>();
        var list=scroll.gameObject.AddComponent<ScrollRect>();list.horizontal=false;list.scrollSensitivity=32;
        list.viewport=scroll;list.movementType=ScrollRect.MovementType.Clamped;
        var content=FbxRect(scroll,"Content",0,0,384,0);list.content=content;
        var rows=new Dictionary<int,Dropdown>();
        var enabledMove=Instantiate(boneLock,panel,false);PlaceFbx(enabledMove,10,503,384,30);
        enabledMove.gameObject.SetActive(true);enabledMove.onValueChanged=new Toggle.ToggleEvent();
        enabledMove.SetIsOnWithoutNotify(false);
        var caption=enabledMove.GetComponentInChildren<Text>();
        if(caption)caption.text=T("FbxMove");else Label(panel,T("FbxMove"),44,503,338).raycastTarget=false;
        var fields=new InputField[3];var origin=actor.Pose("",frame).position;
        for(int i=0;i<3;i++){
            Label(panel,"XYZ"[i].ToString(),10+130*i,540,20);
            var input=fields[i]=Instantiate(positionInputs[i],panel,false);PlaceFbx(input,30+130*i,540,104,28);
            input.onEndEdit=new InputField.EndEditEvent();input.onValueChanged=new InputField.OnChangeEvent();
            input.interactable=false;input.SetTextWithoutNotify(Number(origin[i]));
            input.onValueChanged.AddListener(_=>Reset());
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
        if(reuse){
            scroll.gameObject.SetActive(false);
            Label(panel,T("FbxReuseHint"),10,152,384);
        } else foreach(var rule in HumanoidBoneMapping.Rules){
            int target=actor.bones.FindIndex(b=>b.name==rule.game);if(target<0)continue;
            int y=rows.Count*33;
            Label(content,rule.human+" / "+rule.game,3,y,180);
            var d=Choices(content,185,y,195,names,map.TryGetValue(target,out int s)?nodes.IndexOf(s)+1:0);
            rows[target]=d;
            d.onValueChanged.AddListener(v=>{if(v==0)map.Remove(target);else map[target]=nodes[v-1];Reset();});
        }
        content.sizeDelta=new Vector2(384,rows.Count*33);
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
        if(!reuse)FbxButton(panel,"FbxAuto",10,580,184,()=>{
            map=data.Auto(actor);
            foreach(var item in rows)item.Value.SetValueWithoutNotify(map.TryGetValue(item.Key,out int s)?nodes.IndexOf(s)+1:0);
            Reset();
        });
        FbxButton(panel,"FbxPreview",201,580,193,()=>Bake(false));
        FbxButton(panel,"TimeCancel",10,618,184,()=>CloseFbxMotion());
        FbxButton(panel,"FbxApply",201,618,193,()=>Bake(true));
        Reset();
    }
}
