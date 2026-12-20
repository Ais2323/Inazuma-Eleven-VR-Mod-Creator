using System;using System.Collections.Generic;using System.Linq;using UnityEngine;using UnityEngine.Rendering;

internal sealed partial class EffectRuntime {
 sealed class ColorMaterial {internal Renderer Renderer;internal int Index;internal Material Original,Edited;}
 readonly Dictionary<string,ColorMaterial> colorMaterials=new();
 ColorMaterial ColorTarget(EffectLayer layer,int index){
  if(layer.IsCustom)return FbxColorTarget(layer,index);
  if(!groups.TryGetValue(layer.group,out var group)||!group.Preview.MotionActors.TryGetValue(layer.actor,out var actor))return null;var visual=actor.EffectVisuals.FirstOrDefault(v=>v.Id==layer.part);if(visual==null||index<0||index>=visual.Renderer.sharedMaterials.Length)return null;
  string id=layer.group+"|"+layer.actor+"|"+layer.part+"|"+index;if(!colorMaterials.TryGetValue(id,out var state))colorMaterials[id]=state=new ColorMaterial{Renderer=visual.Renderer,Index=index,Original=visual.Renderer.sharedMaterials[index]};return state;
 }
 internal IReadOnlyList<(int index,string name)> ColorSlots(EffectLayer layer){
  if(layer.IsCustom&&customs.TryGetValue(layer.id,out var custom))return Enumerable.Range(0,custom.Materials.Length).Select(i=>(i,custom.Materials[i].name)).ToArray();
  if(layer.ballAura||string.IsNullOrEmpty(layer.part)||!groups.TryGetValue(layer.group,out var group))return Array.Empty<(int,string)>();var visual=group.Preview.MotionActors[layer.actor].EffectVisuals.First(v=>v.Id==layer.part);var list=new List<(int,string)>();for(int i=0;i<visual.Renderer.sharedMaterials.Length;i++){var state=ColorTarget(layer,i);if(state.Original!=null&&state.Original.HasProperty("_Color"))list.Add((i,state.Original.name));}return list;
 }
 internal Color NativeColor(EffectLayer layer,int index){
  var state=ColorTarget(layer,index);var color=state.Original.color;if(state.Original.HasProperty("_ModelOpacity"))color.a*=state.Original.GetFloat("_ModelOpacity");
  if(state.Original.HasProperty("_EditedColorEnabled")){var mesh=HissatsuActor.EffectMesh(state.Renderer);var colors=mesh!=null?mesh.colors:null;Color vertex=Color.white;float saturation=0;if(colors!=null)foreach(var candidate in colors){float max=Mathf.Max(candidate.r,Mathf.Max(candidate.g,candidate.b));float min=Mathf.Min(candidate.r,Mathf.Min(candidate.g,candidate.b));float s=max-min;if(s>saturation){saturation=s;vertex=candidate;}}color.r*=vertex.r;color.g*=vertex.g;color.b*=vertex.b;}
  return color;
 }
 internal bool CanReplaceColor(EffectLayer layer,int material)=>ColorTarget(layer,material)?.Original.HasProperty("_EditedColorEnabled")==true;
 void RestoreColorMaterials(){foreach(var state in colorMaterials.Values){if(state.Renderer==null)continue;var materials=state.Renderer.sharedMaterials;if(state.Index<materials.Length&&materials[state.Index]!=state.Original){materials[state.Index]=state.Original;state.Renderer.sharedMaterials=materials;}}}
 void ApplyColors(EffectLayer layer,float frame){
  foreach(var color in layer.colors){var state=ColorTarget(layer,color.material);if(state==null)continue;var materials=state.Renderer.sharedMaterials;if(!color.enabled){if(materials[state.Index]!=state.Original){materials[state.Index]=state.Original;state.Renderer.sharedMaterials=materials;}continue;}
   if(state.Edited==null)state.Edited=new Material(state.Original){name=state.Original.name};var material=state.Edited;material.CopyPropertiesFromMaterial(state.Original);var value=color.Sample(frame);bool replace=color.replaceColor&&material.HasProperty("_EditedColorEnabled");material.SetColor("_Color",replace?new Color(1,1,1,value.a):value);if(material.HasProperty("_EditedColorEnabled")){material.SetFloat("_EditedColorEnabled",replace?1:0);material.SetColor("_EditedColor",value);}if(material.HasProperty("_ModelOpacity"))material.SetFloat("_ModelOpacity",1);
   if(value.a<.999f&&material.HasProperty("_SrcBlend")){int src=(int)material.GetFloat("_SrcBlend"),dst=(int)material.GetFloat("_DstBlend");if(src==(int)BlendMode.One&&(dst==(int)BlendMode.Zero||dst==(int)BlendMode.One)){material.SetFloat("_SrcBlend",(int)BlendMode.SrcAlpha);if(dst==(int)BlendMode.Zero)material.SetFloat("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);if(material.HasProperty("_ZWrite"))material.SetFloat("_ZWrite",0);material.renderQueue=3000;}}
   if(materials[state.Index]!=material){materials[state.Index]=material;state.Renderer.sharedMaterials=materials;}
  }
 }
 void DisposeColors(){foreach(var state in colorMaterials.Values)if(state.Edited!=null)CharacterManager.DestroyRuntimeObject(state.Edited);colorMaterials.Clear();}
}
