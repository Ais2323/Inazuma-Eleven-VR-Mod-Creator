using System;using System.IO;using System.Linq;using UnityEngine;using UnityEngine.UI;using SFB;

public sealed partial class EffectSceneController {
 public Button addQuadButton;
 void InitializeQuad(){if(addQuadButton!=null)addQuadButton.onClick.AddListener(()=>{if(Loading.IsRunning)return;var files=StandaloneFileBrowser.OpenFilePanel(T("EffectQuad"),"",new[]{new ExtensionFilter("Texture","png","dds")},false);try{AddQuad(files!=null&&files.Length>0?files[0]:null);}catch(Exception error){AppLog.Exception(error,this);}});}
 internal void AddQuad(string texturePath=null){
  var obj=new MotionObject{kind=MotionObjectKind.Effect,name=T("EffectQuad"),lockBoneLength=false};obj.tracks.Clear();
  var layer=new EffectLayer{id=obj.id,quad=true,group=Guid.NewGuid().ToString("N"),part="quad",fbxName="Quad",materialOnly=true,partsExpanded=true,startFrame=0,endFrame=editor.Document.lengthFrames};
  if(!string.IsNullOrWhiteSpace(texturePath)){var bytes=File.ReadAllBytes(texturePath);string ext=Path.GetExtension(texturePath).ToLowerInvariant();TextureDimensions(bytes,ext,out int width,out int height);var texture=UniformTextureCodec.Decode(bytes,ext,width,height,false);UniformTextureCodec.Release(texture);layer.textures.Add(new EffectTextureOverride{slot="Quad_Texture|2x2",extension=ext,width=width,height=height,bytesBase64=ImportedImageLibrary.Reuse(editor.Document,bytes),linear=false});obj.name=Path.GetFileNameWithoutExtension(texturePath);}
  addPanel.SetActive(false);editor.SynchronizeEffects(()=>{editor.Document.objects.Add(obj);editor.Document.effects.Add(layer);},()=>SelectAdded(obj.id));
 }
}

internal sealed partial class EffectRuntime {
 static UniformFbxReader QuadGeometry(){
  // The shared custom-mesh builder flips FBX V and face winding. These source
  // coordinates use the same convention; the texture decoder flips PNG rows.
  return new UniformFbxReader{Parts=new[]{new UniformFbxReader.Part{Name="Quad",Positions=new[]{new Vector3(-.5f,-.5f,0),new Vector3(.5f,-.5f,0),new Vector3(.5f,.5f,0),new Vector3(-.5f,-.5f,0),new Vector3(.5f,.5f,0),new Vector3(-.5f,.5f,0)},Normals=Enumerable.Repeat(Vector3.back,6).ToArray(),Uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.zero,Vector2.one,Vector2.up}}}};
 }
}
