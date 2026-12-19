using System.Linq;using UnityEngine;
internal sealed partial class EffectRuntime {
 internal HissatsuActor ExportActor(EffectLayer layer)=>groups[layer.group].Preview.MotionActors[layer.actor];
 internal HissatsuActor.EffectVisual ExportVisual(EffectLayer layer)=>ExportActor(layer).EffectVisuals.First(v=>v.Id==layer.part);
 internal G4Runtime.G4AnimationBank.Clip ExportMotion(EffectLayer layer,float frame,out float seconds){
  float source=layer.materialOnly?layer.materialFrame:layer.sourceStart+Mathf.Clamp(frame-layer.startFrame,0,layer.sourceEnd-layer.sourceStart-1);
  var preview=groups[layer.group].Preview;var cut=preview.Event.At(source/60f);seconds=(source-cut.Start)/60f;return preview.Motion(layer.actor,cut.Name);
 }
 internal Renderer ExportRenderer(EffectLayer layer)=>layer.IsCustom?customs[layer.id].Renderer:ExportVisual(layer).Renderer;
}
