using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class EffectSceneController {
 bool audioBrowsing,audioRefreshing;string replaceAudioId;
 GameObject audioPanel;Dropdown audioKind,audioShoutCue,audioSpeaker,audioTechniquePart;Text audioSpeakerLabel,audioTechniquePartLabel;readonly List<string> audioSpeakerIds=new();InputField audioName,audioVolume,audioTrimStart,audioTrimEnd,audioVoiceSearch,audioFrame;Toggle audioEnabled;Text audioSource,audioFrameLabel,audioFrames;
 Button audioChoose,audioTest;EffectAudioPlayback audition;
 readonly List<Text> audioSettingLabels=new();
 string audioLanguage;
 public override void UpdateLocalization(){
  if(!audioPanel || !audioTest || audioLanguage==LocalizationManager.NowLoc)return;
  audioLanguage=LocalizationManager.NowLoc;
  if(SelectedAudio!=null)RefreshAudioInspector();
  if(audioBrowsing && addPanel.activeSelf)ShowAudioCandidates();
 }
 readonly List<string> voiceChoices=new();string[] allVoiceChoices=Array.Empty<string>();string voiceCatalogSignature,voiceChoicesSignature;
 EffectAudioLayer SelectedAudio=>editor.Document?.audio?.FirstOrDefault(a=>a.id==editor.Selected?.id);
 internal void StopAudioAudition()=>audition?.Stop();
 void InitializeAudio(){
  var add=Instantiate(editor.addCharacterButton,editor.addCharacterButton.transform.parent,false);add.name="AddAudio";add.onClick=new Button.ButtonClickedEvent();DisableAudioLocalization(add.gameObject);LocalizationObject.BindText(add.GetComponentInChildren<Text>(),"AudioAdd","EffectScene");
  AudioRect(editor.addCharacterButton.GetComponent<RectTransform>(),6,6,72,30);AudioRect(add.GetComponent<RectTransform>(),80,6,72,30);AudioRect(editor.addBallButton.GetComponent<RectTransform>(),154,6,80,30);
  foreach(var button in new[]{editor.addCharacterButton,add,editor.addBallButton}){var buttonLabel=button.GetComponentInChildren<Text>();buttonLabel.resizeTextForBestFit=true;buttonLabel.resizeTextMinSize=10;buttonLabel.resizeTextMaxSize=buttonLabel.fontSize;}
  LocalizationObject.Describe(add,"AudioAddDescription");
  add.onClick.AddListener(()=>OpenAudio(null));
  audioPanel=new GameObject("AudioInspector",typeof(RectTransform),typeof(Image));audioPanel.transform.SetParent(editor.nameInput.transform.parent,false);
  var rect=audioPanel.GetComponent<RectTransform>();rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=Vector2.zero;rect.offsetMax=Vector2.zero;audioPanel.GetComponent<Image>().color=new Color(.12f,.12f,.12f,1);
  AudioLabel("AudioTitle",8);audioName=AudioInput(34);audioName.onEndEdit.AddListener(value=>{if(SelectedAudio!=null)editor.ChangeEffects(()=>editor.Selected.name=value);});
  audioKind=Instantiate(cutDropdown,audioPanel.transform,false);DisableAudioLocalization(audioKind.gameObject);audioKind.onValueChanged=new Dropdown.DropdownEvent();AudioRect(audioKind.GetComponent<RectTransform>(),8,70,304,30);LocalizationObject.BindOptions(audioKind,"EffectScene","AudioSound","AudioShout","AudioCharacterShout");
  audioKind.onValueChanged.AddListener(value=>{if(audioRefreshing||SelectedAudio==null)return;if(value==0&&SelectedAudio.shout){OpenAudio(SelectedAudio.id);return;}EditAudio(()=>{SelectedAudio.shout=value>0;SelectedAudio.characterShout=value==2;SelectedAudio.cue=value==2?"sp050":null;SelectedAudio.techniquePart=0;SelectedAudio.nativeSeat=-1;SelectedAudio.speakerId=value==2?MotionCast.Characters(editor.Document).FirstOrDefault()?.id:null;SelectedAudio.trimStart=SelectedAudio.trimEnd=0;});});
  audioSource=AudioLabel("AudioSource",110);audioChoose=AudioButton("AudioChoose",154,()=>OpenAudio(SelectedAudio?.id));
  audioVoiceSearch=AudioInput(198);audioVoiceSearch.SetTextWithoutNotify("");if(audioVoiceSearch.placeholder is Text placeholder)LocalizationObject.BindText(placeholder,"AudioVoiceSearch","EffectScene");audioVoiceSearch.onValueChanged.AddListener(_=>RefreshVoiceChoices());
  audioShoutCue=Instantiate(cutDropdown,audioPanel.transform,false);DisableAudioLocalization(audioShoutCue.gameObject);audioShoutCue.onValueChanged=new Dropdown.DropdownEvent();AudioRect(audioShoutCue.GetComponent<RectTransform>(),8,234,304,30);audioShoutCue.ClearOptions();audioShoutCue.onValueChanged.AddListener(value=>{if(!audioRefreshing&&SelectedAudio?.characterShout==true&&value>=0&&value<voiceChoices.Count)EditAudio(()=>SelectedAudio.cue=voiceChoices[value]);});
  audioTechniquePartLabel=AudioLabel("AudioTechniquePart",194);audioTechniquePart=Instantiate(cutDropdown,audioPanel.transform,false);DisableAudioLocalization(audioTechniquePart.gameObject);audioTechniquePart.onValueChanged=new Dropdown.DropdownEvent();AudioRect(audioTechniquePart.GetComponent<RectTransform>(),8,216,304,28);LocalizationObject.BindOptions(audioTechniquePart,"EffectScene","AudioTechniqueFull","AudioTechniqueUpper","AudioTechniqueLower");
  audioTechniquePart.onValueChanged.AddListener(value=>{if(audioRefreshing||SelectedAudio?.shout!=true||SelectedAudio.characterShout)return;EditAudio(()=>{SelectedAudio.techniquePart=value;SelectedAudio.cue=EffectAudioCatalog.VoiceBase(SelectedAudio.cue);});});
  audioSpeakerLabel=AudioLabel("AudioSpeaker",194);audioSpeaker=Instantiate(cutDropdown,audioPanel.transform,false);DisableAudioLocalization(audioSpeaker.gameObject);audioSpeaker.onValueChanged=new Dropdown.DropdownEvent();AudioRect(audioSpeaker.GetComponent<RectTransform>(),8,216,304,28);
  audioSpeaker.onValueChanged.AddListener(index=>{
   var layer=SelectedAudio;
   if(audioRefreshing||layer==null||!layer.shout||index<0)return;
   if(!layer.characterShout){
    EditAudio(()=>layer.techniqueSpeakers=(TechniqueSpeakers)index);
   }else if(index<audioSpeakerIds.Count){
    EditAudio(()=>{layer.speakerId=audioSpeakerIds[index];layer.nativeSeat=-1;});
   }
  });
  audioSettingLabels.Add(AudioLabel("AudioVolume",194));audioVolume=AudioInput(216);audioSettingLabels.Add(AudioLabel("AudioTrimStart",254));audioTrimStart=AudioInput(276);audioSettingLabels.Add(AudioLabel("AudioTrimEnd",314));audioTrimEnd=AudioInput(336);
  audioVolume.onEndEdit.AddListener(value=>AudioNumber(value,0));audioTrimStart.onEndEdit.AddListener(value=>AudioNumber(value,1));audioTrimEnd.onEndEdit.AddListener(value=>AudioNumber(value,2));
  audioFrameLabel=AudioLabel("AudioTriggerFrame",366);audioFrame=AudioInput(366);audioFrame.onEndEdit.AddListener(value=>{if(int.TryParse(value,out int at)&&at>=0&&at<editor.Document.lengthFrames)editor.SetAudioTriggerFrame(at);else RefreshAudioInspector();});audioFrames=AudioLabel("AudioTriggerFrames",398);audioFrames.fontSize=14;
  audioEnabled=Instantiate(visibleToggle,audioPanel.transform,false);DisableAudioLocalization(audioEnabled.gameObject);audioEnabled.onValueChanged=new Toggle.ToggleEvent();AudioRect(audioEnabled.GetComponent<RectTransform>(),8,374,304,28);var label=audioEnabled.GetComponentInChildren<Text>();if(label!=null)LocalizationObject.BindText(label,"AudioEnabled","EffectScene");audioEnabled.onValueChanged.AddListener(on=>{if(!audioRefreshing)EditAudio(()=>SelectedAudio.enabled=on);});
  audioTest=AudioButton("AudioAudition",412,()=>{if(SelectedAudio==null)return;editor.SetFrame(editor.Frame);audition??=new EffectAudioPlayback(gameObject);audition.Audition(SelectedAudio,editor.Document);});
  LocalizationObject.Describe(audioChoose,"AudioChooseDescription");
  LocalizationObject.Describe(audioTest,"AudioAuditionDescription");
  audioLanguage=LocalizationManager.NowLoc;
  audioPanel.SetActive(false);
 }
 static void AudioRect(RectTransform rect,float x,float y,float width,float height){rect.anchorMin=rect.anchorMax=new Vector2(0,1);rect.pivot=new Vector2(0,1);rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(width,height);}
 static void DisableAudioLocalization(GameObject obj){foreach(var loc in obj.GetComponentsInChildren<LocalizationObject>(true))loc.enabled=false;}
 Text AudioLabel(string key,float y){var label=Instantiate(sourceText,audioPanel.transform,false);DisableAudioLocalization(label.gameObject);if(key!="AudioSource"&&key!="AudioTriggerFrames")LocalizationObject.BindText(label,key,"EffectScene");label.alignment=TextAnchor.UpperLeft;AudioRect(label.rectTransform,8,y,304,key=="AudioSource"?40:24);return label;}
 InputField AudioInput(float y){var input=Instantiate(editor.nameInput,audioPanel.transform,false);DisableAudioLocalization(input.gameObject);input.onValueChanged=new InputField.OnChangeEvent();input.onEndEdit=new InputField.EndEditEvent();input.contentType=InputField.ContentType.Standard;AudioRect(input.GetComponent<RectTransform>(),8,y,304,28);return input;}
 Button AudioButton(string key,float y,Action action){var button=Instantiate(commonButton,audioPanel.transform,false);DisableAudioLocalization(button.gameObject);button.onClick=new Button.ButtonClickedEvent();LocalizationObject.BindText(button.GetComponentInChildren<Text>(),key,"EffectScene");AudioRect(button.GetComponent<RectTransform>(),8,y,304,28);button.onClick.AddListener(()=>action());return button;}
 void EditAudio(Action action){if(SelectedAudio==null)return;audition?.Stop();editor.ChangeEffects(()=>{action();editor.Document.audioEdited=true;});}
 void AudioNumber(string value,int field){if(audioRefreshing||SelectedAudio==null)return;if(!float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out float number)||float.IsNaN(number)||float.IsInfinity(number)||number<0||field==0&&number>2||field==1&&SelectedAudio.trimEnd>0&&number>=SelectedAudio.trimEnd||field==2&&number>0&&number<=SelectedAudio.trimStart){RefreshAudioInspector();return;}EditAudio(()=>{if(field==0)SelectedAudio.volume=number;else if(field==1)SelectedAudio.trimStart=number;else SelectedAudio.trimEnd=number;});}
 void OpenAudio(string replace){if(Loading.IsRunning||editor.Document==null)return;editor.SetFrame(editor.Frame);CloseAssetPreview();replaceAudioId=replace;audioBrowsing=true;addPanel.SetActive(true);addPanel.transform.SetAsLastSibling();ShowAudioCandidates();}
 void SetAudioBrowser(bool enabled){audioBrowsing=enabled;foreach(var control in new Component[]{commonButton,importFbxButton,addQuadButton,cutDropdown,addAssetGroupButton,expandAssetGroupButton,backAssetGroupsButton,assetPreviewText,assetStartInput})if(control!=null)control.gameObject.SetActive(!enabled);}
 void ShowAudioCandidates(){
  SetAudioBrowser(true);CloseAssetPreview();ResetAssetSelection();ClearCandidates();cutDropdown.interactable=false;selectSkillButton.GetComponentInChildren<Text>().text=source?.Label??T("EffectSelectTechnique");
  Candidate(T("AudioShout"),()=>AddAudio(new EffectAudioLayer{shout=true},T("AudioShout")));
  Candidate(T("AudioCharacterShout"),()=>AddAudio(new EffectAudioLayer{shout=true,characterShout=true,cue="sp050"},T("AudioCharacterShout")));
  if(source==null)return;
  foreach(var sound in new[]{source.Event,source.AlternateEvent}.Where(e=>!string.IsNullOrEmpty(e)).SelectMany(EffectAudioCatalog.Read).Where(s=>s.kind==0).GroupBy(s=>s.cue).Select(g=>g.First())){
   string cue=sound.cue;Candidate(cue,()=>AddAudio(new EffectAudioLayer{cue=cue},cue));
  }
 }
 void AddAudio(EffectAudioLayer layer,string label){
  string id=replaceAudioId;editor.ChangeEffects(()=>{editor.Document.audioEdited=true;var old=editor.Document.audio.FirstOrDefault(a=>a.id==id);
   if(old!=null){layer.id=old.id;layer.events=old.events;layer.techniqueSpeakers=old.techniqueSpeakers;layer.speakerId=old.speakerId;layer.nativeSeat=old.nativeSeat;layer.enabled=old.enabled;layer.volume=old.volume;editor.Document.audio[editor.Document.audio.IndexOf(old)]=layer;editor.Document.objects.First(o=>o.id==id).name=label;}
   else {if(layer.characterShout)layer.speakerId=MotionCast.Characters(editor.Document).FirstOrDefault()?.id;id=EffectAudioCatalog.Add(editor.Document,layer,editor.Frame,label).id;}
  });audioBrowsing=false;addPanel.SetActive(false);editor.Select(id);
 }
 string CharacterVoiceLabel(string cue){
  string category=NormalVoiceCategories.Keys.FirstOrDefault(c=>NormalVoiceCategories.Cues(c).Contains(cue));string label;
  if(category!=null)label=LocalizationManager.GetText("Voice"+char.ToUpperInvariant(category[0])+category.Substring(1),"CharacterMaker");
  else label=T(cue=="sp020"||cue=="sp021"?"AudioSmallShout":cue=="sp030"||cue=="sp040"?"AudioAngryVoice":cue=="sp100"||cue=="sp110"?"AudioShortShout":"AudioOtherVoice");
  return label+" / "+cue;
 }
 void RefreshVoiceChoices(){
  if(SelectedAudio?.characterShout!=true)return;bool before=audioRefreshing;audioRefreshing=true;
  try{
   string signature=DumpDataManager.CommonPath+"|"+string.Join("|",editor.Document.objects.Where(o=>o.kind==MotionObjectKind.Character).Select(o=>o.characterId));
   if(signature!=voiceCatalogSignature){allVoiceChoices=EffectAudioCatalog.CharacterVoices(editor.Document);voiceCatalogSignature=signature;}
   string current=EffectAudioCatalog.VoiceCue(SelectedAudio,editor.Document),search=audioVoiceSearch.text.Trim();
   string choicesSignature=signature+"|"+current+"|"+search+"|"+LocalizationManager.NowLoc;if(voiceChoicesSignature==choicesSignature)return;voiceChoicesSignature=choicesSignature;
   voiceChoices.Clear();voiceChoices.AddRange(allVoiceChoices.Concat(new[]{current}).Where(EffectAudioCatalog.IsCharacterVoice).Distinct().Where(c=>search.Length==0||CharacterVoiceLabel(c).IndexOf(search,StringComparison.CurrentCultureIgnoreCase)>=0).OrderBy(CharacterVoiceLabel,StringComparer.CurrentCulture));
   audioShoutCue.ClearOptions();audioShoutCue.AddOptions(voiceChoices.Select(CharacterVoiceLabel).ToList());audioShoutCue.SetValueWithoutNotify(Math.Max(0,voiceChoices.IndexOf(current)));audioShoutCue.interactable=voiceChoices.Count>0;
  }finally{audioRefreshing=before;}
 }
 void RefreshAudioInspector(){if(audioPanel==null)return;var layer=SelectedAudio;audioPanel.SetActive(layer!=null);if(layer==null)return;audioPanel.transform.SetAsLastSibling();audioRefreshing=true;
  if(!audioName.isFocused)audioName.SetTextWithoutNotify(editor.Selected.name);audioKind.SetValueWithoutNotify(layer.characterShout?2:layer.shout?1:0);audioEnabled.SetIsOnWithoutNotify(layer.enabled);
  audioSource.text=layer.characterShout?T("AudioCharacterShoutHint")+"\n"+CharacterVoiceLabel(EffectAudioCatalog.VoiceCue(layer,editor.Document)):layer.shout?T("AudioShoutHint")+"\n"+T("AudioTechniquePartHint"):layer.bank+" / "+layer.cue;audioChoose.gameObject.SetActive(!layer.shout);AudioRect(audioSource.rectTransform,8,110,304,layer.shout?80:40);
  bool technique=layer.shout&&!layer.characterShout;audioTechniquePart.gameObject.SetActive(technique);audioTechniquePartLabel.gameObject.SetActive(technique);if(technique)audioTechniquePart.SetValueWithoutNotify(layer.techniquePart>0?layer.techniquePart:EffectAudioCatalog.VoicePart(layer.cue));
  audioVoiceSearch.gameObject.SetActive(layer.characterShout);audioShoutCue.gameObject.SetActive(layer.characterShout);if(layer.characterShout)RefreshVoiceChoices();
  foreach(var label in audioSettingLabels)label.gameObject.SetActive(!layer.shout);foreach(var input in new[]{audioVolume,audioTrimStart,audioTrimEnd})input.gameObject.SetActive(!layer.shout);
  var cast=MotionCast.Characters(editor.Document);bool showSpeaker=technique||layer.characterShout&&(cast.Length>1||!string.IsNullOrEmpty(layer.speakerId)&&!cast.Any(p=>p.id==layer.speakerId));
  audioSpeaker.gameObject.SetActive(showSpeaker);audioSpeakerLabel.gameObject.SetActive(showSpeaker);
  if(technique){
   audioSpeaker.ClearOptions();
   audioSpeaker.AddOptions(new List<string>{T("AudioTogether"),T("AudioInitiatorOnly"),T("AudioPartnersOnly")});
   audioSpeaker.SetValueWithoutNotify((int)layer.techniqueSpeakers);
  }else if(showSpeaker){
   audioSpeakerIds.Clear();audioSpeakerIds.Add("");var options=new List<string>{T("AudioAllSpeakers")};foreach(var person in cast.Take(4)){audioSpeakerIds.Add(person.id);options.Add(person.name+" / "+person.characterId);}
   string selectedSpeaker=layer.speakerId;if(string.IsNullOrEmpty(selectedSpeaker)&&layer.nativeSeat>=0&&layer.nativeSeat<cast.Length)selectedSpeaker=cast[layer.nativeSeat].id;
   if(!string.IsNullOrEmpty(selectedSpeaker)&&!audioSpeakerIds.Contains(selectedSpeaker)){audioSpeakerIds.Add(selectedSpeaker);options.Add(T("AudioMissingSpeaker"));}
   audioSpeaker.ClearOptions();audioSpeaker.AddOptions(options);audioSpeaker.SetValueWithoutNotify(Math.Max(0,audioSpeakerIds.IndexOf(selectedSpeaker??"")));
  }
  float speakerY=layer.characterShout?194:252;AudioRect(audioSpeakerLabel.rectTransform,8,speakerY,304,20);AudioRect(audioSpeaker.GetComponent<RectTransform>(),8,speakerY+22,304,28);
  float speakerOffset=showSpeaker?54:0;AudioRect(audioVoiceSearch.GetComponent<RectTransform>(),8,198+speakerOffset,304,28);AudioRect(audioShoutCue.GetComponent<RectTransform>(),8,234+speakerOffset,304,30);
  float triggerY=(layer.characterShout?278:layer.shout?258:366)+speakerOffset;AudioRect(audioFrameLabel.rectTransform,8,triggerY,148,28);AudioRect(audioFrame.GetComponent<RectTransform>(),164,triggerY,148,28);if(!audioFrame.isFocused)audioFrame.SetTextWithoutNotify(editor.AudioTriggerFrame.ToString());
  AudioRect(audioFrames.rectTransform,8,triggerY+32,304,36);audioFrames.text=T("AudioTriggerFrames")+" "+string.Join(", ",layer.events.keys.Select(k=>k.frame));
  AudioRect(audioEnabled.GetComponent<RectTransform>(),8,triggerY+76,304,28);AudioRect(audioTest.GetComponent<RectTransform>(),8,triggerY+112,304,28);
  if(!audioVolume.isFocused)audioVolume.SetTextWithoutNotify(layer.volume.ToString("0.####",CultureInfo.InvariantCulture));if(!audioTrimStart.isFocused)audioTrimStart.SetTextWithoutNotify(layer.trimStart.ToString("0.####",CultureInfo.InvariantCulture));if(!audioTrimEnd.isFocused)audioTrimEnd.SetTextWithoutNotify(layer.trimEnd.ToString("0.####",CultureInfo.InvariantCulture));
  audioVolume.interactable=audioTrimStart.interactable=audioTrimEnd.interactable=!layer.shout;audioRefreshing=false;
 }
}
