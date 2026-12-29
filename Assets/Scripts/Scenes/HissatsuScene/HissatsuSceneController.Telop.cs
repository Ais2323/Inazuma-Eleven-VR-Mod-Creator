using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using SFB;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class HissatsuSceneController {
    RawImage telopImage;Text telopStatus;Button telopImport,telopRemove,telopExport;
    readonly List<(Text label,string key)> telopLabels=new();
    Texture2D telopTexture;string telopSignature;float telopRefreshAt;bool telopDirty;
    int TelopElement=>Gameplay?.hasElement==true?Gameplay.element:selected?.Gameplay?.element??5;
    string TelopLabel(string key)=>LocalizationManager.GetText(key,gameObject.scene.name);
    Button voicePicker,voiceReset;
    void PickVoice(){
        if(settings==null||catalog==null||clipSkillPicker==null||Loading.IsRunning)return;
        var owner=settings;
        var current=catalog.PreviewEntries.FirstOrDefault(e=>e.Resource==owner.voiceSource);
        clipSkillPicker.Open(catalog.PreviewEntries,current?.Category??category,current,
            ()=>isActiveAndEnabled&&owner==settings,entry=>SetVoice(entry.Resource));
    }
    void SetVoice(string resource){
        if(settings==null)return;
        StopAudio();playing=false;settings.voiceSource=resource;RefreshTelop();UpdateControls();
    }
    void InitializeTelop(){
        if(skillNameInput==null||skillDescriptionInput==null||autoTranslateButton==null)return;
        var parent=skillNameInput.transform.parent;
        var hint=Instantiate(skillNameInput.textComponent,parent,false);PrepareTelopLabel(hint,"HissatsuTelopHint");TelopHeight(hint.gameObject,60);hint.horizontalOverflow=HorizontalWrapMode.Wrap;
        var preview=new GameObject("TelopPreview",typeof(RectTransform),typeof(Image),typeof(LayoutElement));preview.transform.SetParent(parent,false);preview.GetComponent<Image>().color=new Color(.12f,.14f,.18f,1);TelopHeight(preview,92);
        var imageObject=new GameObject("Title",typeof(RectTransform),typeof(RawImage),typeof(AspectRatioFitter));imageObject.transform.SetParent(preview.transform,false);telopImage=imageObject.GetComponent<RawImage>();telopImage.raycastTarget=false;var imageRect=(RectTransform)imageObject.transform;imageRect.anchorMin=Vector2.zero;imageRect.anchorMax=Vector2.one;imageRect.offsetMin=imageRect.offsetMax=Vector2.zero;imageObject.GetComponent<AspectRatioFitter>().aspectMode=AspectRatioFitter.AspectMode.FitInParent;
        telopStatus=Instantiate(skillNameInput.textComponent,parent,false);DisableTelopLocalization(telopStatus.gameObject);telopStatus.color=Color.white;telopStatus.horizontalOverflow=HorizontalWrapMode.Wrap;TelopHeight(telopStatus.gameObject,48);
        Button Add(string key,Action action){var button=Instantiate(autoTranslateButton,parent,false);DisableTelopLocalization(button.gameObject);button.name=key;button.onClick=new Button.ButtonClickedEvent();PrepareTelopLabel(button.GetComponentInChildren<Text>(),key);TelopHeight(button.gameObject,28);button.onClick.AddListener(()=>action());return button;}
        telopImport=Add("HissatsuTelopImport",ImportTelop);telopRemove=Add("HissatsuTelopRemove",()=>{if(CurrentInfo==null)return;CurrentInfo.telopPng=null;QueueTelop();});telopExport=Add("HissatsuTelopExport",ExportTelop);
        voicePicker=Add("VoicePick",PickVoice);voiceReset=Add("VoiceReset",()=>SetVoice(null));
        foreach(var button in new[]{telopImport,telopRemove,telopExport,voicePicker,voiceReset})
            LocalizationObject.Describe(button,button.name+"Description");
        var timingControls=InitializeTelopTiming(parent);
        // Put the title controls directly after the existing description.
        int insert=skillDescriptionInput.transform.GetSiblingIndex()+1;
        foreach(var control in new Component[]{hint,preview.transform,telopStatus,telopImport,telopRemove,telopExport})control.transform.SetSiblingIndex(insert++);
        foreach(var control in timingControls)control.transform.SetSiblingIndex(insert++);
        voicePicker.transform.SetSiblingIndex(insert++);voiceReset.transform.SetSiblingIndex(insert++);
    }
    static void DisableTelopLocalization(GameObject obj){foreach(var loc in obj.GetComponentsInChildren<LocalizationObject>(true)){loc.enabled=false;HissatsuTelop.Release(loc);}}
    void PrepareTelopLabel(Text label,string key){DisableTelopLocalization(label.gameObject);bool button=label.GetComponentInParent<Button>()!=null;label.color=button?Color.black:Color.white;label.alignment=button?TextAnchor.MiddleCenter:TextAnchor.UpperLeft;label.text=TelopLabel(key);telopLabels.Add((label,key));}
    static void TelopHeight(GameObject obj,float height){var layout=obj.GetComponent<LayoutElement>()??obj.AddComponent<LayoutElement>();layout.minHeight=layout.preferredHeight=height;layout.flexibleHeight=0;}
    void QueueTelop(){telopDirty=true;telopRefreshAt=Time.realtimeSinceStartup+.25f;}
    void RefreshTelop(){
        if(telopImage==null)return;RefreshTelopTiming();var info=CurrentInfo;
        foreach(var item in telopLabels)item.label.text=TelopLabel(item.key);
        var voice=settings?.voiceSource;
        voicePicker.interactable=settings!=null;voiceReset.interactable=!string.IsNullOrEmpty(voice);
        TelopHeight(voicePicker.gameObject,voiceReset.interactable?48:28);
        if(voiceReset.interactable)voicePicker.GetComponentInChildren<Text>().text=TelopLabel("VoicePick")+"\n"+(catalog?.Entries.FirstOrDefault(e=>e.Resource==voice)?.Label??voice);
        telopImport.interactable=telopExport.interactable=info!=null;telopRemove.interactable=!string.IsNullOrEmpty(info?.telopPng);QueueTelop();
    }
    void UpdateTelop(){
        if(!telopDirty||Time.realtimeSinceStartup<telopRefreshAt||infoPanel==null||!infoPanel.activeInHierarchy&&Sequence?.hasTelopTiming!=true)return;
        telopDirty=false;var info=CurrentInfo;if(info==null||string.IsNullOrWhiteSpace(info.name)&&string.IsNullOrEmpty(info.telopPng)){ClearTelop();telopStatus.text="";return;}
        int element=TelopElement;string signature=settings.sourceResource+"|"+info.locale+"|"+info.name+"|"+element+"|"+info.telopPng;
        if(signature==telopSignature)return;
        try{
            var size=HissatsuTelop.Size(settings.sourceResource,info.locale);var image=HissatsuTelop.Build(info,element,size);ClearTelop();telopTexture=image;telopImage.texture=image;telopImage.enabled=true;telopImage.GetComponent<AspectRatioFitter>().aspectRatio=(float)size.x/size.y;telopSignature=signature;
            telopStatus.text=TelopLabel(string.IsNullOrEmpty(info.telopPng)?"HissatsuTelopAutomatic":"HissatsuTelopCustom")+" · "+size.x+" × "+size.y;telopRemove.interactable=!string.IsNullOrEmpty(info.telopPng);
        }catch(Exception e){ClearTelop();telopStatus.text=e.Message;AppLog.Warning("[Hissatsu telop] "+e.Message,this);}
    }
    void ClearTelop(){if(telopPlayback!=null){telopPlayback.texture=null;telopPlayback.gameObject.SetActive(false);}if(telopImage!=null){telopImage.texture=null;telopImage.enabled=false;}HissatsuTelop.Release(telopTexture);telopTexture=null;telopSignature=null;}
    void ImportTelop(){
        if(CurrentInfo==null||Loading.IsRunning)return;var paths=StandaloneFileBrowser.OpenFilePanel(TelopLabel("HissatsuTelopImport"),"","png",false);if(paths==null||paths.Length==0||string.IsNullOrEmpty(paths[0]))return;
        try{var bytes=File.ReadAllBytes(paths[0]);HissatsuTelop.ValidatePng(bytes);var temporary=new Texture2D(2,2);try{if(!temporary.LoadImage(bytes))throw new InvalidDataException("Cannot decode PNG.");}finally{HissatsuTelop.Release(temporary);}CurrentInfo.telopPng=ImportedImageLibrary.Reuse(settings.info.Select(i=>i.telopPng),bytes);QueueTelop();}
        catch(Exception e){AppLog.Error("[Hissatsu telop] "+e.Message,this);}
    }
    void ExportTelop(){
        if(CurrentInfo==null||Loading.IsRunning)return;var path=StandaloneFileBrowser.SaveFilePanel(TelopLabel("HissatsuTelopExport"),"",settings.sourceResource+"_"+CurrentInfo.locale,"png");if(string.IsNullOrEmpty(path))return;
        try{if(!path.EndsWith(".png",StringComparison.OrdinalIgnoreCase))path+=".png";var image=HissatsuTelop.Build(CurrentInfo,TelopElement,HissatsuTelop.Size(settings.sourceResource,CurrentInfo.locale));try{File.WriteAllBytes(path,image.EncodeToPNG());}finally{HissatsuTelop.Release(image);}AppLog.Result("Telop PNG saved: "+path);}
        catch(Exception e){AppLog.Error("[Hissatsu telop] "+e.Message,this);}
    }
}
