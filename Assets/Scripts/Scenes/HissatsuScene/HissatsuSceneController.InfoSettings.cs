using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class HissatsuSceneController
{
    public Transform skillTypeButtonsParent;
    public Transform skillElementButtonsParent;
    public Transform skillGrowthButtonsParent;
    public InputField skillFoulRateInput,skillParticipantsInput;
    public Toggle longShotToggle,counterShotToggle,chainShotToggle,shotBlockToggle;
    public InputField powerMinInput,powerMaxInput,skillTpInput,skillCooldownInput;
    public Button autoTranslateButton;
    readonly List<Button> skillTypes=new();
    readonly List<Button> skillElements=new();
    readonly List<Button> skillGrowths=new();
    // Native reference moves: Meteor Blade (V)=6, Mugen the Hand (G)=7,
    // God Hand (Shin)=2. The other native subtypes retain their family.
    static readonly int[] GrowthValues={6,7,2};
    internal static int GrowthFamily(int type)=>type>=4&&type<=6?0:type==7?1:type>=1&&type<=3?2:-1;
    // Character UI's first icon is blank. Retail techniques use 5 for void;
    // 0 belongs to swap/placeholder rows and must not be written for that icon.
    static readonly int[] SkillElementValues={5,1,2,3,4};
    CancellationTokenSource infoTranslation;
    HissatsuGameplaySettings Gameplay=>settings==null?null:settings.hasGameplaySettings?settings.gameplay:selected?.Gameplay;
    void InitializeInfoSettings()
    {
        if(skillTypeButtonsParent!=null)foreach(Transform child in skillTypeButtonsParent){
            var button=child.GetComponent<Button>();if(button==null)continue;int index=skillTypes.Count;skillTypes.Add(button);
            button.onClick.AddListener(()=>{var value=EditableGameplay();if(value==null||index>3)return;
                if(value.category!=index){value.category=index;value.effectFlags&=~31u;if(index==3)value.effectFlags|=1;}
                RefreshInfoSettings();});
        }
        if(skillElementButtonsParent!=null)foreach(Transform child in skillElementButtonsParent){
            var button=child.GetComponent<Button>();if(button==null)continue;int element=skillElements.Count;skillElements.Add(button);
            button.onClick.AddListener(()=>{var value=EditableGameplay();if(value==null||element>=SkillElementValues.Length)return;value.element=SkillElementValues[element];value.hasElement=true;RefreshInfoSettings();});
        }
        BindFlag(longShotToggle,4);BindFlag(counterShotToggle,16);BindFlag(chainShotToggle,8);BindFlag(shotBlockToggle,16);
        BindNumber(powerMinInput,0);BindNumber(powerMaxInput,1);BindNumber(skillTpInput,2);BindNumber(skillCooldownInput,3);
        BindNumber(skillFoulRateInput,4);BindNumber(skillParticipantsInput,5);
        if(skillGrowthButtonsParent!=null)foreach(Transform child in skillGrowthButtonsParent){var button=child.GetComponent<Button>();if(button==null)continue;int index=skillGrowths.Count;skillGrowths.Add(button);button.onClick.AddListener(()=>{var value=EditableGameplay();if(value==null||index>=GrowthValues.Length)return;value.growthType=GrowthValues[index];value.hasGrowth=true;RefreshInfoSettings();});}
        if(autoTranslateButton!=null)autoTranslateButton.onClick.AddListener(OnClickAutoTranslate);
    }
    HissatsuGameplaySettings EditableGameplay()
    {
        if(Gameplay==null)return null;
        if(!settings.hasGameplaySettings){settings.gameplay=Gameplay.Copy();settings.hasGameplaySettings=true;}
        return settings.gameplay;
    }
    void BindFlag(Toggle toggle,uint mask)
    {
        if(toggle!=null)toggle.onValueChanged.AddListener(on=>{var value=EditableGameplay();if(value==null)return;value.effectFlags=on?value.effectFlags|mask:value.effectFlags&~mask;});
    }
    void BindNumber(InputField input,int index)
    {
        if(input==null)return;
        input.onEndEdit.AddListener(text=>{
            var current=Gameplay;if(current==null)return;var changed=current.Copy();bool valid;
            if(index==3){valid=float.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out float value);changed.cooldown=value;}
            else{valid=int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int value);if(index==0)changed.powerMin=value;else if(index==1)changed.powerMax=value;else if(index==2)changed.tp=value;else if(index==4){changed.foulRate=value;changed.hasFoulRate=true;}else{if(!changed.hasParticipants&&!settings.isNew&&selected?.Gameplay!=null){changed.partner1=selected.Gameplay.partner1;changed.partner2=selected.Gameplay.partner2;changed.partner3=selected.Gameplay.partner3;}changed.participants=value;changed.hasParticipants=true;if(value<4)changed.partner3=0;if(value<3)changed.partner2=0;if(value<2)changed.partner1=0;}}
            try{if(!valid)throw new FormatException("Invalid number.");changed.Validate();settings.gameplay=changed;settings.hasGameplaySettings=true;}
            catch(Exception error){AppLog.Warning("[Hissatsu] "+error.Message,this);}
            RefreshInfoSettings();
        });
    }
    void RefreshInfoSettings()
    {
        var value=Gameplay;
        for(int i=0;i<skillTypes.Count;i++)skillTypes[i].interactable=value!=null&&i<4&&i!=value.category;
        int element=value==null?-1:value.hasElement?value.element:selected?.Gameplay?.element??-1;
        for(int i=0;i<skillElements.Count;i++)skillElements[i].interactable=value!=null&&i<SkillElementValues.Length&&SkillElementValues[i]!=element;
        int growth=value==null?-1:GrowthFamily(value.hasGrowth?value.growthType:selected.Gameplay.growthType);
        for(int i=0;i<skillGrowths.Count;i++)skillGrowths[i].interactable=value!=null&&i!=growth;
        void Flag(Toggle toggle,uint mask,bool visible){if(toggle==null)return;toggle.gameObject.SetActive(visible);toggle.interactable=value!=null;toggle.SetIsOnWithoutNotify(value!=null&&(value.effectFlags&mask)!=0);}
        Flag(longShotToggle,4,value?.category==0);Flag(counterShotToggle,16,value?.category==0);Flag(chainShotToggle,8,value?.category==0);Flag(shotBlockToggle,16,value?.category==2);
        void Number(InputField input,string text){if(input==null)return;input.interactable=value!=null;input.SetTextWithoutNotify(text);}
        Number(powerMinInput,value?.powerMin.ToString()??"");Number(powerMaxInput,value?.powerMax.ToString()??"");Number(skillTpInput,value?.tp.ToString()??"");Number(skillCooldownInput,value?.cooldown.ToString("0.###",CultureInfo.InvariantCulture)??"");
        Number(skillFoulRateInput,value==null?"":(value.hasFoulRate?value.foulRate:selected.Gameplay.foulRate).ToString());
        Number(skillParticipantsInput,value==null?"":(value.hasParticipants?value.participants:selected.Gameplay.participants).ToString());
        if(autoTranslateButton!=null)autoTranslateButton.interactable=CurrentInfo!=null&&infoTranslation==null;
        QueueTelop();
    }
    public void OnClickAutoTranslate()=>Loading.RunTask(TranslateInfo,"LoadingTranslate",()=>infoTranslation?.Cancel());
    async Task TranslateInfo()
    {
        if(CurrentInfo==null||infoTranslation!=null)return;
        var target=settings;var source=CurrentInfo;var cancellation=infoTranslation=new CancellationTokenSource();RefreshInfoSettings();
        try{
            var result=await AutoTranslationService.TranslateAsync(new Dictionary<string,string>{{"name",source.name},{"description",(source.description??"").Replace("\\n","\n")}},source.locale,target.info.Select(i=>i.locale),cancellation.Token,
                message=>{Loading.UpdateText(message);AppLog.Info("[AutoTranslate][Hissatsu] "+message);});
            if(this==null||cancellation.IsCancellationRequested||!ReferenceEquals(settings,target)||!isActiveAndEnabled)return;
            foreach(var translated in result){var item=target.info.First(i=>i.locale==translated.Key);if(translated.Value.TryGetValue("name",out var name))item.name=name;if(translated.Value.TryGetValue("description",out var description))item.description=description;}
            AppLog.Result(LocalizationManager.GetText("HissatsuTranslationDone",gameObject.scene.name));
        }catch(OperationCanceledException){AppLog.Info("[AutoTranslate][Hissatsu] Cancelled.");}
        catch(Exception error){AppLog.Error(LocalizationManager.GetText("AutoTranslateFailed")+": "+error.Message,this);}
        finally{if(ReferenceEquals(infoTranslation,cancellation))infoTranslation=null;cancellation.Dispose();if(this!=null)RefreshInfo();}
    }
}
