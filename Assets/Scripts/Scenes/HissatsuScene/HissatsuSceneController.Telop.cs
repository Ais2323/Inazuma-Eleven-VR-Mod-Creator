using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using SFB;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class HissatsuSceneController {
    [SerializeField] RawImage telopImage;
    [SerializeField] Text telopStatus;
    [SerializeField] Button telopImport,telopRemove,telopExport;

    Texture2D telopTexture;string telopSignature;float telopRefreshAt;bool telopDirty;
    int TelopElement=>Gameplay?.hasElement==true?Gameplay.element:selected?.Gameplay?.element??5;
    string TelopLabel(string key)=>LocalizationManager.GetText(key,gameObject.scene.name);
    [SerializeField] Button voicePicker,voiceReset;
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
        telopImport.onClick.AddListener(ImportTelop);
        telopRemove.onClick.AddListener(() => {
            if (CurrentInfo == null) return;
            CurrentInfo.telopPng = null;
            QueueTelop();
        });
        telopExport.onClick.AddListener(ExportTelop);
        voicePicker.onClick.AddListener(PickVoice);
        voiceReset.onClick.AddListener(() => SetVoice(null));
        telopStartInput.onEndEdit.AddListener(value => SetTelopTime(true, value));
        telopEndInput.onEndEdit.AddListener(value => SetTelopTime(false, value));
        telopTimingReset.onClick.AddListener(ResetTelopTiming);
        InitializeCliTitles();
    }
    static void TelopHeight(GameObject obj,float height){var layout=obj.GetComponent<LayoutElement>()??obj.AddComponent<LayoutElement>();layout.minHeight=layout.preferredHeight=height;layout.flexibleHeight=0;}
    void QueueTelop(){telopDirty=true;telopRefreshAt=Time.realtimeSinceStartup+.25f;}
    void RefreshTelop(){
        if(telopImage==null)return;RefreshTelopTiming();var info=CurrentInfo;
        voicePicker.GetComponentInChildren<Text>(true).text=TelopLabel("VoicePick");
        var voice=settings?.voiceSource;
        voicePicker.interactable=settings!=null;voiceReset.interactable=!string.IsNullOrEmpty(voice);
        TelopHeight(voicePicker.gameObject,voiceReset.interactable?48:28);
        if(voiceReset.interactable)voicePicker.GetComponentInChildren<Text>().text=TelopLabel("VoicePick")+"\n"+(catalog?.Entries.FirstOrDefault(e=>e.Resource==voice)?.Label??voice);
        RefreshCliSelection();
        cliGenerate.interactable=settings!=null;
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
