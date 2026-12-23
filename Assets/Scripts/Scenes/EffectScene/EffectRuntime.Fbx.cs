using System;using System.Collections;using System.Collections.Generic;using System.Linq;using UnityEngine;using UnityEngine.Rendering;

internal sealed partial class EffectRuntime {
 sealed class CustomModel {internal GameObject Root;internal Mesh Mesh;internal Material[] Materials;internal Texture2D[] Textures;internal Renderer Renderer;internal Transform[] Joints;internal MotionBone[] Skeleton;internal List<TextureSlot> Slots;}
 readonly Dictionary<string,CustomModel> customs=new();
 ColorMaterial FbxColorTarget(EffectLayer layer,int index){if(!customs.TryGetValue(layer.id,out var model)||index<0||index>=model.Materials.Length)return null;string key="fbx|"+layer.id+"|"+index;if(!colorMaterials.TryGetValue(key,out var state))colorMaterials[key]=state=new ColorMaterial{Renderer=model.Renderer,Index=index,Original=model.Materials[index]};return state;}
 IEnumerator SynchronizeFbx(MotionMakerDocument doc,Func<bool> cancelled){
  foreach(var model in customs.Values)model.Root.SetActive(false);
  foreach(var layer in doc.effects.Where(l=>l.IsCustom)){
   if(cancelled())yield break;
   if(!customs.TryGetValue(layer.id,out var model)){
    var data=layer.quad?QuadGeometry():layer.fbxAnimatedRig?UniformFbxReader.ReadEffectMotion(Convert.FromBase64String(layer.fbxBase64),-1):UniformFbxReader.ReadEffect(Convert.FromBase64String(layer.fbxBase64));var positions=data.Parts.SelectMany(p=>p.Positions).ToArray();var bounds=new Bounds(positions[0],Vector3.zero);foreach(var point in positions)bounds.Encapsulate(point);
    model=new CustomModel{Root=new GameObject(layer.fbxName),Materials=new Material[data.Parts.Length],Textures=new Texture2D[data.Parts.Length]};model.Root.transform.SetParent(parent,false);customs[layer.id]=model;
    model.Mesh=new Mesh{name=layer.fbxName,indexFormat=IndexFormat.UInt32};model.Mesh.vertices=positions.Select(v=>v-bounds.center).ToArray();model.Mesh.normals=data.Parts.SelectMany(p=>p.Normals).ToArray();model.Mesh.uv=data.Parts.SelectMany(p=>p.Uv).Select(v=>new Vector2(v.x,1-v.y)).ToArray();model.Mesh.subMeshCount=data.Parts.Length;int offset=0;
    for(int i=0;i<data.Parts.Length;i++){var part=data.Parts[i];var indices=Enumerable.Range(offset,part.Positions.Length).ToArray();for(int t=0;t<indices.Length;t+=3){int swap=indices[t+1];indices[t+1]=indices[t+2];indices[t+2]=swap;}model.Mesh.SetTriangles(indices,i);offset+=part.Positions.Length;var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){name=layer.quad?"Quad_Texture":"FBX_"+i+"_"+part.Name};texture.SetPixels(Enumerable.Repeat(Color.white,4).ToArray());texture.Apply();model.Textures[i]=texture;var material=new Material(Resources.Load<Shader>("G4EventEffect")){name=part.Name};material.mainTexture=texture;material.color=Color.white;material.SetVector("_UvRow0",new Vector4(1,0,0,0));material.SetVector("_UvRow1",new Vector4(0,1,0,0));material.SetFloat("_ZWrite",layer.quad?0:1);model.Materials[i]=material;}
    model.Mesh.RecalculateBounds();if(data.Parents!=null)BindSkin(model,data,bounds.center);else{model.Root.AddComponent<MeshFilter>().sharedMesh=model.Mesh;model.Renderer=model.Root.AddComponent<MeshRenderer>();}model.Renderer.sharedMaterials=model.Materials;model.Renderer.shadowCastingMode=ShadowCastingMode.Off;model.Renderer.receiveShadows=false;model.Slots=TextureSlots(new[]{model.Renderer});
   }
   if(model.Skeleton!=null){
    var obj=doc.objects.First(o=>o.id==layer.id);
    EnsureSkeleton(obj,model.Skeleton);
    // Older effect documents always wrote false, with no lock control.
    if(!layer.fbxBoneLockInitialized){obj.lockBoneLength=true;layer.fbxBoneLockInitialized=true;}
   }
   roots[layer.id]=model.Root.transform;model.Root.SetActive(true);
   foreach(var slot in model.Slots)foreach(var target in slot.Targets)target.renderer.SetPropertyBlock(null,target.index);
   foreach(var patch in layer.textures){var slot=model.Slots.First(s=>s.Id==patch.slot);string key=patch.slot+"|"+patch.bytesBase64;if(!replacements.TryGetValue(key,out var texture)){texture=UniformTextureCodec.Decode(Convert.FromBase64String(patch.bytesBase64),patch.extension,patch.width,patch.height,patch.linear);texture.name=slot.Original.name;replacements[key]=texture;}foreach(var target in slot.Targets){var block=new MaterialPropertyBlock();target.renderer.GetPropertyBlock(block,target.index);block.SetTexture(target.property,texture);target.renderer.SetPropertyBlock(block,target.index);}}
   if(!layer.colorsBaked){layer.colors=Enumerable.Range(0,model.Materials.Length).Select(i=>new EffectMaterialColor{material=i,name=model.Materials[i].name}).ToList();layer.colorsBaked=true;}
   yield return null;
  }
 }
 void EvaluateFbx(float frame,MotionMakerDocument doc){foreach(var model in customs.Values)model.Root.SetActive(false);foreach(var layer in doc.effects.Where(l=>l.IsCustom&&!l.trimmedOut)){if(!customs.TryGetValue(layer.id,out var model))continue;var obj=doc.objects.First(o=>o.id==layer.id);var key=obj.Pose("",frame);model.Root.transform.SetPositionAndRotation(key.position,key.rotation);model.Root.transform.localScale=key.scale;model.Renderer.enabled=true;model.Root.SetActive(key.visible&&frame>=layer.startFrame&&frame<=layer.endFrame);bases[layer.id]=Matrix4x4.identity;worlds[layer.id]=model.Root.transform.localToWorldMatrix;if(model.Joints!=null)PoseSkin(model,obj,frame);ApplyColors(layer,frame);}}
 static void EnsureSkeleton(MotionObject obj,MotionBone[] skeleton){
  if(obj.bones.Count==0)obj.bones.AddRange(skeleton);
  else if(!obj.bones.Select(b=>b.name).SequenceEqual(skeleton.Select(b=>b.name)))
   throw new System.IO.InvalidDataException("FBX skeleton differs from saved tracks: "+obj.name);
 }
 internal static MotionBone[] FbxBones(UniformFbxReader data,Vector3 center,out Matrix4x4[] inverse){
  int count=data.Bones.Length;
  var skeleton=new MotionBone[count];
  inverse=new Matrix4x4[count];
  var used=new HashSet<string>();
  for(int i=0;i<count;i++){
   var source=data.Bones[i];
   int parentIndex=data.Parents[i];
   string stem=string.IsNullOrWhiteSpace(source.Name)?"Bone":source.Name,name=stem;
   for(int n=2;!used.Add(name);n++)name=stem+"_"+n;
   var bind=Matrix4x4.Translate(-center)*source.Bind;
   if(bind.determinant==0)throw new System.IO.InvalidDataException("Singular FBX bone: "+name);
   inverse[i]=bind.inverse;
   var local=parentIndex<0?bind:inverse[parentIndex]*bind;
   var scale=local.lossyScale;
   // A mirrored local transform needs a proper rotation after removing scale.
   var rest=new MotionKey{position=local.GetColumn(3),rotation=Quaternion.LookRotation((Vector3)local.GetColumn(2)/scale.z,(Vector3)local.GetColumn(1)/scale.y),scale=scale};
   skeleton[i]=new MotionBone{name=name,parent=parentIndex,rest=rest};
  }
  return skeleton;
 }
 static void BindSkin(CustomModel model,UniformFbxReader data,Vector3 center){
  model.Skeleton=FbxBones(data,center,out var inverse);
  model.Joints=new Transform[model.Skeleton.Length];
  for(int i=0;i<model.Joints.Length;i++){
   var bone=model.Skeleton[i];var rest=bone.rest;int parentIndex=bone.parent;
   var joint=model.Joints[i]=new GameObject(bone.name).transform;
   joint.SetParent(parentIndex<0?model.Root.transform:model.Joints[parentIndex],false);
   joint.SetLocalPositionAndRotation(rest.position,rest.rotation);
   joint.localScale=rest.scale;
  }
  model.Mesh.bindposes=inverse;
  var counts=new byte[model.Mesh.vertexCount];
  var weights=new List<BoneWeight1>();
  int offset=0;
  foreach(var part in data.Parts){
   for(int v=0;v<part.Positions.Length;v++){
    for(int j=0;j<8;j++){
     float w=part.Weights[v,j];
     if(w<=0)continue;
     counts[offset+v]++;
     weights.Add(new BoneWeight1{boneIndex=part.Bones[v,j],weight=w});
    }
   }
   offset+=part.Positions.Length;
  }
  using var perVertex=new Unity.Collections.NativeArray<byte>(counts,Unity.Collections.Allocator.Temp);
  using var skin=new Unity.Collections.NativeArray<BoneWeight1>(weights.ToArray(),Unity.Collections.Allocator.Temp);
  model.Mesh.SetBoneWeights(perVertex,skin);
  var renderer=model.Root.AddComponent<SkinnedMeshRenderer>();
  renderer.bones=model.Joints;
  renderer.rootBone=model.Root.transform;
  renderer.sharedMesh=model.Mesh;
  renderer.updateWhenOffscreen=true;
  model.Renderer=renderer;
 }
 void PoseSkin(CustomModel model,MotionObject obj,float frame){
  if(!boneWorlds.TryGetValue(obj.id,out var output))boneWorlds[obj.id]=output=new();
  boneRoots[obj.id]=model.Root.transform.localToWorldMatrix;
  for(int i=0;i<model.Joints.Length;i++){
   var bone=obj.bones[i];
   var track=obj.tracks.FirstOrDefault(t=>t.bone==bone.name);
   var pose=track!=null&&track.keys.Count>0?track.Sample(frame):bone.rest;
   var joint=model.Joints[i];
   joint.SetLocalPositionAndRotation(pose.position,pose.rotation);
   joint.localScale=pose.scale;
   output[bone.name]=joint.localToWorldMatrix;
  }
 }
 void DisposeFbx(){foreach(var model in customs.Values){foreach(var material in model.Materials)CharacterManager.DestroyRuntimeObject(material);foreach(var texture in model.Textures)UniformTextureCodec.Release(texture);CharacterManager.DestroyRuntimeObject(model.Mesh);CharacterManager.DestroyRuntimeObject(model.Root);}customs.Clear();}
}
