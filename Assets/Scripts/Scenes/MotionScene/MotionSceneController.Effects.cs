using System;using System.Collections;using System.Linq;using UnityEngine;

public sealed partial class MotionSceneController {
 readonly System.Collections.Generic.HashSet<string> collapsedEffectGroups=new();
 internal bool HasEffectChildren(MotionObject o)=>Effects!=null&&doc.effects.Any(e=>e.parentId==o.id||e.assemblyId==o.id);
 internal EffectSceneController Effects;
 internal MotionRuntime Runtime=>runtime;
 internal string SelectedBone=>bone;
 internal bool CanSelect(MotionObject o)=>o!=null&&(Effects==null?o.kind!=MotionObjectKind.Audio:(o.kind==MotionObjectKind.Effect||o.kind==MotionObjectKind.Ball||o.kind==MotionObjectKind.Audio));
 bool TransformEditable=>!ExpressionTimelineActive&&Selected?.kind!=MotionObjectKind.Audio&&CanSelect(Selected)&&(Effects==null||Selected.kind==MotionObjectKind.Effect&&!doc.effects.First(e=>e.id==Selected.id).ballAura);
 internal bool CanPick(MotionObject o)=>CanSelect(o)&&o.kind!=MotionObjectKind.Audio&&(Effects==null||o.kind==MotionObjectKind.Ball||!string.IsNullOrEmpty(doc.effects.First(e=>e.id==o.id).part)||doc.effects.First(e=>e.id==o.id).ballAura);
 internal GameObject ObjectRoot(MotionObject o)=>o.kind==MotionObjectKind.Effect?runtime.EffectLayers?.Root(o.id):runtime.Actors.TryGetValue(o.id,out var actor)?actor.Root:null;
 internal void RefreshEffectTimeline(){selectedKey=-1;BuildKeys();Evaluate();RefreshInspector();}
 MotionTrack TimelineTrack(bool create=false)=>ExpressionTimelineActive?ExpressionTrack:Selected?.kind==MotionObjectKind.Audio?doc.audio.First(a=>a.id==Selected.id).events:Effects!=null&&Selected?.kind==MotionObjectKind.Ball?null:Effects?.ColorTimeline??(create?Selected?.Track(KeyBone):Selected?.tracks.FirstOrDefault(t=>t.bone==KeyBone));
 string TimelineId=>ExpressionTimelineActive?(expressionTimeline==1?"@face":"@mouth"):Effects?.ColorTimelineId??KeyBone;
 void MarkTimelineEdited(){if(Selected?.kind==MotionObjectKind.Audio)doc.audioEdited=true;else Effects?.MarkColorEdited();}
 internal void ChangeEffects(Action action){Edit(action);}
 internal void SynchronizeEffects(Action action,Action ready=null){if(Loading.IsRunning)return;BeginEdit();action();Loading.Run(()=>Prepare());IEnumerator Prepare(){yield return FinishObjectEdit();ready?.Invoke();}}
 internal void LoadEffects(MotionMakerDocument value)=>RunLoad(value,null);
 internal void MarkEffectsSaved(){saved=JsonUtility.ToJson(doc);}
 internal void ConfirmEffects(Action action)=>Confirm(action);
 internal void CollapseEffectAssembly(string id)=>collapsedEffectGroups.Add(id);
 internal IEnumerator InitializeEffects()=>Effects.Initialize();
 internal void DeleteEffectSelection(){var item=Selected;if(item?.kind==MotionObjectKind.Audio){Edit(()=>{doc.audioEdited=true;doc.audio.RemoveAll(a=>a.id==item.id);doc.objects.Remove(item);objectId=null;bone="";});return;}if(!CanSelect(item)||item.kind!=MotionObjectKind.Effect)return;Edit(()=>{var ids=doc.effects.Where(e=>e.id==item.id||e.parentId==item.id||e.assemblyId==item.id||doc.effects.Any(p=>p.id==e.parentId&&p.assemblyId==item.id)).Select(e=>e.id).ToHashSet();doc.effects.RemoveAll(e=>ids.Contains(e.id));doc.objects.RemoveAll(o=>ids.Contains(o.id));objectId=null;bone="";});}
}
