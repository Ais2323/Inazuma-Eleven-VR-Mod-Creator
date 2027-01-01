using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class EffectSceneController {
 bool audioBrowsing,audioRefreshing;string replaceAudioId;
 [SerializeField] GameObject mainInspector, audioPanel, soundSettings, techniqueSettings, characterSettings, branchSettings, speakerSettings;
 [SerializeField] RectTransform triggerSettings;
 [SerializeField] Button addAudio, audioChoose, audioTest;
 [SerializeField] Dropdown audioKind, audioShoutCue, audioSpeaker, audioTechniquePart, audioBranch, audioCondition;
 [SerializeField] InputField audioName, audioVolume, audioTrimStart, audioTrimEnd, audioVoiceSearch, audioFrame;
 [SerializeField] Toggle audioEnabled;
 [SerializeField] Text audioSource, audioFrames;
 readonly List<string> conditionFlags=new(), audioSpeakerIds=new();
 EffectAudioPlayback audition;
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
  addAudio.onClick.AddListener(()=>OpenAudio(null));
  audioName.onEndEdit.AddListener(value=>{if(SelectedAudio!=null)editor.ChangeEffects(()=>editor.Selected.name=value);});
  LocalizationObject.BindOptions(audioKind,"EffectScene","AudioSound","AudioShout","AudioCharacterShout");
  audioKind.onValueChanged.AddListener(value=>{
   var layer=SelectedAudio;
   if(audioRefreshing||layer==null)return;
   if(value==0&&layer.shout){OpenAudio(layer.id);return;}
   EditAudio(()=>{
    var cast=EffectAudioCatalog.VoiceCast(editor.Document);
    int seat=layer.characterShout&&!string.IsNullOrEmpty(layer.speakerId)
     ?Array.FindIndex(cast,p=>p.id==layer.speakerId):layer.nativeSeat;
    if(layer.External){layer.bank="waza_stream";layer.externalPcm=layer.externalFileName=null;layer.externalRate=layer.externalChannels=0;}
    layer.shout=value>0;layer.characterShout=value==2;
    layer.cue=value==2?"sp050":null;layer.techniquePart=0;
    layer.nativeSeat=seat;
    layer.techniqueSpeakers=seat>=0?TechniqueSpeakers.NativeSeat:TechniqueSpeakers.Together;
    layer.speakerId=null;
    if(value==2)SetVoicePlayer(layer,cast.ElementAtOrDefault(Math.Max(0,seat))?.id,Math.Max(0,seat));
    layer.trimStart=layer.trimEnd=0;
   });
  });
  audioChoose.onClick.AddListener(()=>OpenAudio(SelectedAudio?.id));
  audioVoiceSearch.onValueChanged.AddListener(_=>RefreshVoiceChoices());
  audioShoutCue.onValueChanged.AddListener(value=>{
   if(!audioRefreshing&&SelectedAudio?.characterShout==true&&value>=0&&value<voiceChoices.Count)
    EditAudio(()=>SelectedAudio.cue=voiceChoices[value]);
  });
  LocalizationObject.BindOptions(audioTechniquePart,"EffectScene","AudioTechniqueFull","AudioTechniqueUpper","AudioTechniqueLower","AudioTechniqueThird");
  audioTechniquePart.onValueChanged.AddListener(value=>{if(audioRefreshing||SelectedAudio?.shout!=true||SelectedAudio.characterShout)return;EditAudio(()=>{SelectedAudio.techniquePart=value;SelectedAudio.cue=EffectAudioCatalog.VoiceBase(SelectedAudio.cue);});});

  LocalizationObject.BindOptions(audioBranch,"EffectScene","AudioAlways","AudioSplitBranch","AudioFullBranch");
  audioBranch.onValueChanged.AddListener(value=>{
   var layer=SelectedAudio;
   if(audioRefreshing||layer?.shout!=true||value<0||conditionFlags.Count==0)return;
   EditAudio(()=>{
    layer.voiceBranch=(VoiceBranch)value;
    if(value!=0&&!conditionFlags.Contains(layer.voiceFlag))layer.voiceFlag=conditionFlags[audioCondition.value];
   });
  });
  audioCondition.onValueChanged.AddListener(index=>{
   if(!audioRefreshing&&SelectedAudio?.shout==true&&index>=0&&index<conditionFlags.Count)
    EditAudio(()=>SelectedAudio.voiceFlag=conditionFlags[index]);
  });

  audioSpeaker.onValueChanged.AddListener(index=>{
   var layer=SelectedAudio;
   if(audioRefreshing||layer==null||!layer.shout||index<0)return;
   if(!layer.characterShout){
    EditAudio(()=>{
     layer.techniqueSpeakers=index<3?(TechniqueSpeakers)index:TechniqueSpeakers.NativeSeat;
     layer.nativeSeat=index>=3?index-3:-1;
    });
   }else if(index<audioSpeakerIds.Count){
    EditAudio(()=>SetVoicePlayer(layer,audioSpeakerIds[index],index-1));
   }
  });

  audioVolume.onEndEdit.AddListener(value=>AudioNumber(value,0));audioTrimStart.onEndEdit.AddListener(value=>AudioNumber(value,1));audioTrimEnd.onEndEdit.AddListener(value=>AudioNumber(value,2));
  audioFrame.onEndEdit.AddListener(value=>{
   if(int.TryParse(value,out int at)&&at>=0&&at<editor.Document.lengthFrames)editor.SetAudioTriggerFrame(at);
   else RefreshAudioInspector();
  });
  audioEnabled.onValueChanged.AddListener(on=>{if(!audioRefreshing)EditAudio(()=>SelectedAudio.enabled=on);});
  audioTest.onClick.AddListener(()=>{
   if(SelectedAudio==null)return;
   editor.SetFrame(editor.Frame);
   audition??=new EffectAudioPlayback(gameObject);
   audition.Audition(SelectedAudio,editor.Document);
  });
  audioLanguage=LocalizationManager.NowLoc;
  audioPanel.SetActive(false);
 }
 void RefreshCondition(EffectAudioLayer layer){
  branchSettings.SetActive(layer.shout);
  bool conditional=layer.shout&&layer.voiceBranch!=VoiceBranch.Always;
  audioCondition.gameObject.SetActive(conditional);audioSource.gameObject.SetActive(!conditional);
  if(!layer.shout)return;
  TechniqueVoiceConditions.Load();
  conditionFlags.Clear();conditionFlags.AddRange(TechniqueVoiceConditions.Flags);
  if(!string.IsNullOrEmpty(layer.voiceFlag)&&!conditionFlags.Contains(layer.voiceFlag))conditionFlags.Add(layer.voiceFlag);
  audioBranch.interactable=conditionFlags.Count>0;
  audioBranch.SetValueWithoutNotify((int)layer.voiceBranch);
  audioCondition.ClearOptions();
  audioCondition.AddOptions(conditionFlags.Select(flag=>{
   var skill=flag.Substring(0,flag.Length-"_sp_voice".Length);
   var entry=catalog?.Entries.FirstOrDefault(e=>e.Resource==skill);
   return entry==null?flag:entry.Label+" / "+skill;
  }).ToList());
  var preferred=new[]{layer.voiceFlag,editor.Document.audioTechnique+"_sp_voice",layer.cue+"_sp_voice",
    editor.Document.sourceResource+"_sp_voice"}.FirstOrDefault(conditionFlags.Contains);
  audioCondition.SetValueWithoutNotify(Math.Max(0,conditionFlags.IndexOf(preferred)));
 }
 void EditAudio(Action action){if(SelectedAudio==null)return;audition?.Stop();editor.ChangeEffects(()=>{action();editor.Document.audioEdited=true;});}
 void AudioNumber(string value,int field){if(audioRefreshing||SelectedAudio==null)return;if(!float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out float number)||float.IsNaN(number)||float.IsInfinity(number)||number<0||field==0&&number>2||field==1&&SelectedAudio.trimEnd>0&&number>=SelectedAudio.trimEnd||field==2&&number>0&&number<=SelectedAudio.trimStart){RefreshAudioInspector();return;}EditAudio(()=>{if(field==0)SelectedAudio.volume=number;else if(field==1)SelectedAudio.trimStart=number;else SelectedAudio.trimEnd=number;});}
 void OpenAudio(string replace){if(Loading.IsRunning||editor.Document==null)return;editor.SetFrame(editor.Frame);CloseAssetPreview();replaceAudioId=replace;audioBrowsing=true;addPanel.SetActive(true);addPanel.transform.SetAsLastSibling();ShowAudioCandidates();}
 void SetAudioBrowser(bool enabled){audioBrowsing=enabled;foreach(var control in new Component[]{commonButton,importFbxButton,addQuadButton,cutDropdown,addAssetGroupButton,expandAssetGroupButton,backAssetGroupsButton,assetPreviewText,assetStartInput})if(control!=null)control.gameObject.SetActive(!enabled);}
 void ShowAudioCandidates(){
  SetAudioBrowser(true);CloseAssetPreview();ResetAssetSelection();ClearCandidates();cutDropdown.interactable=false;selectSkillButton.GetComponentInChildren<Text>().text=source?.Label??T("EffectSelectTechnique");
  Candidate(T("AudioImportExternal"),ImportExternalAudio);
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
   else {if(layer.characterShout)SetVoicePlayer(layer,EffectAudioCatalog.VoiceCast(editor.Document).FirstOrDefault()?.id,0);id=EffectAudioCatalog.Add(editor.Document,layer,editor.Frame,label).id;}
  });audioBrowsing=false;addPanel.SetActive(false);editor.Select(id);
 }
 string CharacterVoiceLabel(string cue){
  string category=NormalVoiceCategories.Keys.FirstOrDefault(c=>NormalVoiceCategories.Cues(c).Contains(cue));string label;
  if(category!=null)label=LocalizationManager.GetText("Voice"+char.ToUpperInvariant(category[0])+category.Substring(1),"CharacterMaker");
  else label=T(cue=="sp020"||cue=="sp021"?"AudioSmallShout":cue=="sp030"||cue=="sp040"?"AudioAngryVoice":cue=="sp100"||cue=="sp110"?"AudioShortShout":"AudioOtherVoice");
  return label+" / "+cue;
 }
 static void SetVoicePlayer(EffectAudioLayer layer,string id,int seat){
  bool offscreen=id=="voice-seat-"+seat;
  layer.speakerId=offscreen?null:id;
  layer.nativeSeat=offscreen?seat:-1;
 }
 string VoicePlayerLabel(MotionObject player,int seat)=>player.id=="voice-seat-"+seat
  ?seat==0?T("AudioOffscreenInitiator"):string.Format(T("AudioOffscreenPartner"),seat)
  :player.name;
 void RefreshVoiceChoices(){
  if(SelectedAudio?.characterShout!=true)return;bool before=audioRefreshing;audioRefreshing=true;
  try{
   string signature=DumpDataManager.CommonPath+"|"+string.Join("|",EffectAudioCatalog.VoiceCast(editor.Document).Select(o=>o.characterId));
   if(signature!=voiceCatalogSignature){allVoiceChoices=EffectAudioCatalog.CharacterVoices(editor.Document);voiceCatalogSignature=signature;}
   string current=EffectAudioCatalog.VoiceCue(SelectedAudio,editor.Document),search=audioVoiceSearch.text.Trim();
   string choicesSignature=signature+"|"+current+"|"+search+"|"+LocalizationManager.NowLoc;if(voiceChoicesSignature==choicesSignature)return;voiceChoicesSignature=choicesSignature;
   voiceChoices.Clear();voiceChoices.AddRange(allVoiceChoices.Concat(new[]{current}).Where(EffectAudioCatalog.IsCharacterVoice).Distinct().Where(c=>search.Length==0||CharacterVoiceLabel(c).IndexOf(search,StringComparison.CurrentCultureIgnoreCase)>=0).OrderBy(CharacterVoiceLabel,StringComparer.CurrentCulture));
   audioShoutCue.ClearOptions();audioShoutCue.AddOptions(voiceChoices.Select(CharacterVoiceLabel).ToList());audioShoutCue.SetValueWithoutNotify(Math.Max(0,voiceChoices.IndexOf(current)));audioShoutCue.interactable=voiceChoices.Count>0;
  }finally{audioRefreshing=before;}
 }
 void RefreshAudioInspector(){
  if(!audioPanel)return;
  var layer=SelectedAudio;
  bool audio=layer!=null;
  mainInspector.SetActive(!audio);
  audioPanel.SetActive(audio);
  if(!audio)return;
  audioRefreshing=true;
  if(editor.Document.voiceCast==null)EffectAudioCatalog.BindCast(editor.Document,EffectEditorSession.VoiceRoster);
  if(!audioName.isFocused)audioName.SetTextWithoutNotify(editor.Selected.name);audioKind.SetValueWithoutNotify(layer.characterShout?2:layer.shout?1:0);audioEnabled.SetIsOnWithoutNotify(layer.enabled);
  audioSource.text=layer.characterShout?CharacterVoiceLabel(EffectAudioCatalog.VoiceCue(layer,editor.Document)):layer.shout?T("AudioShoutHint"):layer.External?layer.externalFileName:layer.bank+" / "+layer.cue;
  soundSettings.SetActive(!layer.shout);
  RefreshCondition(layer);
  bool technique=layer.shout&&!layer.characterShout;
  techniqueSettings.SetActive(technique);
  if(technique)audioTechniquePart.SetValueWithoutNotify(layer.techniquePart>0?layer.techniquePart:EffectAudioCatalog.VoicePart(layer.cue));
  characterSettings.SetActive(layer.characterShout);
  if(layer.characterShout)RefreshVoiceChoices();
  var cast=EffectAudioCatalog.VoiceCast(editor.Document);bool showSpeaker=technique||layer.characterShout&&(cast.Length>1||!string.IsNullOrEmpty(layer.speakerId)&&!cast.Any(p=>p.id==layer.speakerId));
  speakerSettings.SetActive(showSpeaker);
  if(technique){
   audioSpeaker.ClearOptions();
   audioSpeaker.AddOptions(new List<string>{T("AudioTogether"),T("AudioInitiatorOnly"),T("AudioPartnersOnly")});
   var seats=cast.Take(4).Select((p,i)=>"s0"+i+" / "+VoicePlayerLabel(p,i)).ToList();
   if(layer.techniqueSpeakers==TechniqueSpeakers.NativeSeat)
    while(seats.Count<=layer.nativeSeat)seats.Add("s0"+seats.Count+" / "+T("AudioMissingSpeaker"));
   audioSpeaker.AddOptions(seats);
   audioSpeaker.SetValueWithoutNotify(layer.techniqueSpeakers==TechniqueSpeakers.NativeSeat?3+layer.nativeSeat:(int)layer.techniqueSpeakers);
  }else if(showSpeaker){
   audioSpeakerIds.Clear();audioSpeakerIds.Add("");var options=new List<string>{T("AudioAllSpeakers")};foreach(var person in cast.Take(4)){int seat=audioSpeakerIds.Count-1;audioSpeakerIds.Add(person.id);options.Add(VoicePlayerLabel(person,seat)+" / "+person.characterId);}
   string selectedSpeaker=layer.speakerId;if(string.IsNullOrEmpty(selectedSpeaker)&&layer.nativeSeat>=0&&layer.nativeSeat<cast.Length)selectedSpeaker=cast[layer.nativeSeat].id;
   if(!string.IsNullOrEmpty(selectedSpeaker)&&!audioSpeakerIds.Contains(selectedSpeaker)){audioSpeakerIds.Add(selectedSpeaker);options.Add(T("AudioMissingSpeaker"));}
   audioSpeaker.ClearOptions();audioSpeaker.AddOptions(options);audioSpeaker.SetValueWithoutNotify(Math.Max(0,audioSpeakerIds.IndexOf(selectedSpeaker??"")));
  }
  float speakerOffset=showSpeaker?54:0;
  audioSource.rectTransform.anchoredPosition=new Vector2(8,layer.shout?-142:-110);
  audioSource.rectTransform.sizeDelta=new Vector2(304,layer.shout?46:40);
  ((RectTransform)speakerSettings.transform).anchoredPosition=new Vector2(0,technique?-58:0);
  ((RectTransform)characterSettings.transform).anchoredPosition=new Vector2(0,-speakerOffset);
  float triggerY=(layer.characterShout?278:layer.shout?258:366)+speakerOffset;
  triggerSettings.anchoredPosition=new Vector2(0,-triggerY);
  if(!audioFrame.isFocused)audioFrame.SetTextWithoutNotify(editor.AudioTriggerFrame.ToString());
  audioFrames.text=T("AudioTriggerFrames")+" "+string.Join(", ",layer.events.keys.Select(k=>k.frame));
  if(!audioVolume.isFocused)audioVolume.SetTextWithoutNotify(layer.volume.ToString("0.####",CultureInfo.InvariantCulture));if(!audioTrimStart.isFocused)audioTrimStart.SetTextWithoutNotify(layer.trimStart.ToString("0.####",CultureInfo.InvariantCulture));if(!audioTrimEnd.isFocused)audioTrimEnd.SetTextWithoutNotify(layer.trimEnd.ToString("0.####",CultureInfo.InvariantCulture));
  audioVolume.interactable=audioTrimStart.interactable=audioTrimEnd.interactable=!layer.shout;audioRefreshing=false;
 }
}
