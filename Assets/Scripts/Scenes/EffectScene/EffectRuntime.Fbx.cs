using System;using System.Collections;using System.Collections.Generic;using System.Linq;using UnityEngine;using UnityEngine.Rendering;

internal sealed partial class EffectRuntime {
 sealed class CustomModel {internal GameObject Root;internal Mesh Mesh;internal Material[] Materials;internal Texture2D[] Textures;internal MeshRenderer Renderer;internal List<TextureSlot> Slots;}
 readonly Dictionary<string,CustomModel> customs=new();
 ColorMaterial FbxColorTarget(EffectLayer layer,int index){if(!customs.TryGetValue(layer.id,out var model)||index<0||index>=model.Materials.Length)return null;string key="fbx|"+layer.id+"|"+index;if(!colorMaterials.TryGetValue(key,out var state))colorMaterials[key]=state=new ColorMaterial{Renderer=model.Renderer,Index=index,Original=model.Materials[index]};return state;}
 IEnumerator SynchronizeFbx(MotionMakerDocument doc,Func<bool> cancelled){
  foreach(var model in customs.Values)model.Root.SetActive(false);
  foreach(var layer in doc.effects.Where(l=>l.IsCustom)){
   if(cancelled())yield break;
   if(!customs.TryGetValue(layer.id,out var model)){
    var data=layer.quad?QuadGeometry():UniformFbxReader.Read(Convert.FromBase64String(layer.fbxBase64));var positions=data.Parts.SelectMany(p=>p.Positions).ToArray();var bounds=new Bounds(positions[0],Vector3.zero);foreach(var point in positions)bounds.Encapsulate(point);
    model=new CustomModel{Root=new GameObject(layer.fbxName),Materials=new Material[data.Parts.Length],Textures=new Texture2D[data.Parts.Length]};model.Root.transform.SetParent(parent,false);customs[layer.id]=model;
    model.Mesh=new Mesh{name=layer.fbxName,indexFormat=IndexFormat.UInt32};model.Mesh.vertices=positions.Select(v=>v-bounds.center).ToArray();model.Mesh.normals=data.Parts.SelectMany(p=>p.Normals).ToArray();model.Mesh.uv=data.Parts.SelectMany(p=>p.Uv).Select(v=>new Vector2(v.x,1-v.y)).ToArray();model.Mesh.subMeshCount=data.Parts.Length;int offset=0;
    for(int i=0;i<data.Parts.Length;i++){var part=data.Parts[i];var indices=Enumerable.Range(offset,part.Positions.Length).ToArray();for(int t=0;t<indices.Length;t+=3){int swap=indices[t+1];indices[t+1]=indices[t+2];indices[t+2]=swap;}model.Mesh.SetTriangles(indices,i);offset+=part.Positions.Length;var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){name=layer.quad?"Quad_Texture":"FBX_"+i+"_"+part.Name};texture.SetPixels(Enumerable.Repeat(Color.white,4).ToArray());texture.Apply();model.Textures[i]=texture;var material=new Material(Resources.Load<Shader>("G4EventEffect")){name=part.Name};material.mainTexture=texture;material.color=Color.white;material.SetVector("_UvRow0",new Vector4(1,0,0,0));material.SetVector("_UvRow1",new Vector4(0,1,0,0));material.SetFloat("_ZWrite",layer.quad?0:1);model.Materials[i]=material;}
    model.Mesh.RecalculateBounds();model.Root.AddComponent<MeshFilter>().sharedMesh=model.Mesh;model.Renderer=model.Root.AddComponent<MeshRenderer>();model.Renderer.sharedMaterials=model.Materials;model.Renderer.shadowCastingMode=ShadowCastingMode.Off;model.Renderer.receiveShadows=false;model.Slots=TextureSlots(new[]{model.Renderer});
   }
   roots[layer.id]=model.Root.transform;model.Root.SetActive(true);
   foreach(var slot in model.Slots)foreach(var target in slot.Targets)target.renderer.SetPropertyBlock(null,target.index);
   foreach(var patch in layer.textures){var slot=model.Slots.First(s=>s.Id==patch.slot);string key=patch.slot+"|"+patch.bytesBase64;if(!replacements.TryGetValue(key,out var texture)){texture=UniformTextureCodec.Decode(Convert.FromBase64String(patch.bytesBase64),patch.extension,patch.width,patch.height,patch.linear);texture.name=slot.Original.name;replacements[key]=texture;}foreach(var target in slot.Targets){var block=new MaterialPropertyBlock();target.renderer.GetPropertyBlock(block,target.index);block.SetTexture(target.property,texture);target.renderer.SetPropertyBlock(block,target.index);}}
   if(!layer.colorsBaked){layer.colors=Enumerable.Range(0,model.Materials.Length).Select(i=>new EffectMaterialColor{material=i,name=model.Materials[i].name}).ToList();layer.colorsBaked=true;}
   yield return null;
  }
 }
 void EvaluateFbx(float frame,MotionMakerDocument doc){foreach(var model in customs.Values)model.Root.SetActive(false);foreach(var layer in doc.effects.Where(l=>l.IsCustom)){if(!customs.TryGetValue(layer.id,out var model))continue;var key=doc.objects.First(o=>o.id==layer.id).Pose("",frame);model.Root.transform.SetPositionAndRotation(key.position,key.rotation);model.Root.transform.localScale=key.scale;model.Renderer.enabled=true;model.Root.SetActive(key.visible&&frame>=layer.startFrame&&frame<=layer.endFrame);bases[layer.id]=Matrix4x4.identity;worlds[layer.id]=model.Root.transform.localToWorldMatrix;ApplyColors(layer,frame);}}
 void DisposeFbx(){foreach(var model in customs.Values){foreach(var material in model.Materials)CharacterManager.DestroyRuntimeObject(material);foreach(var texture in model.Textures)UniformTextureCodec.Release(texture);CharacterManager.DestroyRuntimeObject(model.Mesh);CharacterManager.DestroyRuntimeObject(model.Root);}customs.Clear();}
}
