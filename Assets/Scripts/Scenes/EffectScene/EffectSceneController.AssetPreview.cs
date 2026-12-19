using System;using System.Collections;using System.Collections.Generic;using System.Linq;using UnityEngine;

public sealed partial class EffectSceneController {
 sealed class AssetPose {internal int Frame,FirstFrame;internal Bounds Bounds;internal readonly List<EffectAssetGroups.Part> Parts=new();internal readonly Dictionary<EffectAssetGroups.Part,MotionKey> Placements=new();}
 HissatsuPreview assetSource;Camera assetCamera;RenderTexture assetTexture;Texture savedAssetView;string assetSourceKey;bool assetPreviewActive,savedAssetPlayEnabled,savedAssetTimelineEnabled;int savedAssetMask;
 static string AssetSourceKey(HissatsuCatalog.Entry entry,HissatsuEvent ev)=>ev.Name+"|"+entry.AssignedModel+"|"+entry.AssignedPath;
 IEnumerator EnsureAssetSource(HissatsuCatalog.Entry entry,HissatsuEvent ev,Func<bool> cancelled){
  string key=AssetSourceKey(entry,ev);if(assetSource!=null&&key==assetSourceKey)yield break;CloseAssetPreview();assetSource?.Dispose();assetSource=null;assetParticles.Clear();
  if(assetCamera==null){var go=new GameObject("Effect asset preview camera");go.transform.SetParent(editor.modelParent,false);assetCamera=go.AddComponent<Camera>();assetCamera.CopyFrom(editor.previewCamera);assetCamera.enabled=false;assetCamera.clearFlags=CameraClearFlags.SolidColor;assetCamera.backgroundColor=new Color(.1f,.12f,.15f);assetCamera.cullingMask=1<<31;}
  var preview=new HissatsuPreview(ev,editor.modelParent,assetCamera,entry.AssignedModel,entry.AssignedPath);bool accepted=false;
  try{yield return preview.Load(cancelled);if(cancelled())yield break;foreach(var t in preview.Root.GetComponentsInChildren<Transform>(true))t.gameObject.layer=31;assetSource=preview;assetSourceKey=key;accepted=true;preview.Root.SetActive(false);}finally{if(!accepted)preview.Dispose();}
 }
 HissatsuActor.EffectVisual AssetVisual(EffectAssetGroups.Part part)=>assetSource.MotionActors[part.Actor].EffectVisuals.First(v=>v.Id==part.Id);
 static bool AssetVisible(HissatsuActor.EffectVisual visual){var r=visual.Renderer;if(r==null||!r.enabled||!r.gameObject.activeInHierarchy||visual.Particle!=null&&visual.Particle.particleCount==0)return false;var b=r.bounds;if(b.size.sqrMagnitude<.0000001f||float.IsNaN(b.center.x)||float.IsInfinity(b.size.sqrMagnitude))return false;return r.sharedMaterials.Any(m=>m!=null&&(!m.HasProperty("_Color")||m.color.a>.001f)&&(!m.HasProperty("_ModelOpacity")||m.GetFloat("_ModelOpacity")>.001f));}
 readonly Dictionary<string,AssetPose> assetPoses=new();
 IEnumerator FindAssetPose(EffectAssetGroups.Group group,HissatsuEvent.Cut cut,Func<bool> cancelled,Action<AssetPose> ready){
  string key=assetSourceKey+"|"+group.Id+"|"+cut.Name;
  if(assetPoses.TryGetValue(key,out var cached)){ready(cached);yield break;}
  // A full event evaluation skins every character and prop. Keep discovery
  // bounded and yield after each sample so Cancel/Escape remains responsive.
  IEnumerable<int> Frames(HissatsuEvent.Cut c,int count){int length=c.End-c.Start;if(length<=0)yield break;int n=Math.Min(count,length);for(int i=0;i<n;i++)yield return c.Start+(int)((long)i*(length-1)/Math.Max(1,n-1));}
  var frames=Frames(cut,32).Concat(assetSource.Event.Cuts.Where(c=>c.Name!=cut.Name).SelectMany(c=>Frames(c,8))).Distinct().Take(80).ToArray();
  int best=-1,bestFrame=cut.Start;var elapsed=System.Diagnostics.Stopwatch.StartNew();assetSource.Root.SetActive(true);
  try{
   for(int i=0;i<frames.Length;i++){
    if(cancelled())yield break;foreach(var actor in assetSource.MotionActors.Values)actor.ResetEffectVisuals();assetSource.Evaluate(frames[i]/60f,applyCamera:true);
    int count=group.Parts.Count(p=>AssetVisible(AssetVisual(p)));if(count>best){best=count;bestFrame=frames[i];}
    Loading.UpdateText(T("EffectAssetPreview")+" / "+AssetLabel(group));Loading.UpdateProgress((i+1)*95/Math.Max(1,frames.Length));
    if(best==group.Parts.Count||elapsed.Elapsed.TotalSeconds>=6)break;
    yield return null;
   }
   if(cancelled())yield break;foreach(var actor in assetSource.MotionActors.Values)actor.ResetEffectVisuals();assetSource.Evaluate(bestFrame/60f,applyCamera:true);int firstFrame=bestFrame;var sourceCut=assetSource.Event.At(bestFrame/60f);
   for(int f=sourceCut.Start;f<=bestFrame;f++){if(cancelled())yield break;foreach(var actor in assetSource.MotionActors.Values)actor.ResetEffectVisuals();assetSource.Evaluate(f/60f,applyCamera:true);Loading.UpdateText(T("EffectAssetFindStart")+" / "+AssetLabel(group));Loading.UpdateProgress((f-sourceCut.Start+1)*100/Math.Max(1,bestFrame-sourceCut.Start+1));if(group.Parts.Any(p=>AssetVisible(AssetVisual(p)))){firstFrame=f;break;}yield return null;}
   if(cancelled())yield break;foreach(var actor in assetSource.MotionActors.Values)actor.ResetEffectVisuals();assetSource.Evaluate(bestFrame/60f,applyCamera:true);var pose=new AssetPose{Frame=bestFrame,FirstFrame=firstFrame};bool found=false;
   foreach(var part in group.Parts){var visual=AssetVisual(part);if(!AssetVisible(visual))continue;pose.Parts.Add(part);var filter=visual.Renderer.GetComponent<MeshFilter>();var center=visual.Particle==null&&filter!=null&&filter.sharedMesh!=null?filter.sharedMesh.bounds.center:Vector3.zero;pose.Placements[part]=EffectAssemblies.Key(visual.Renderer.transform.localToWorldMatrix*Matrix4x4.Translate(center));if(!found){pose.Bounds=visual.Renderer.bounds;found=true;}else pose.Bounds.Encapsulate(visual.Renderer.bounds);}
   // Empty results may come from the time limit, so let a later click retry.
   if(pose.Parts.Count>0)assetPoses[key]=pose;ready(pose);
  }finally{assetSource.Root.SetActive(false);}
 }
 void ShowAssetPreview(AssetPose pose){if(pose.Parts.Count==0){CloseAssetPreview();return;}assetSource.Root.SetActive(true);assetSource.Evaluate(pose.Frame/60f,applyCamera:true);var included=pose.Parts.Select(p=>p.Actor+"|"+p.Id).ToHashSet();foreach(var pair in assetSource.MotionActors){bool any=false;foreach(var visual in pair.Value.EffectVisuals){bool show=included.Contains(pair.Key+"|"+visual.Id);visual.Renderer.enabled&=show;any|=show;}pair.Value.Root.SetActive(any);}
  FitAssetPreview(pose.Bounds);BeginAssetPlayback(pose);
  foreach(var actor in assetSource.MotionActors.Values)actor.ApplyBillboards(assetCamera);if(!assetPreviewActive){savedAssetView=editor.view.texture;savedAssetMask=editor.previewCamera.cullingMask;savedAssetPlayEnabled=editor.playButton.interactable;savedAssetTimelineEnabled=editor.timeSlider.interactable;}editor.playButton.interactable=false;editor.timeSlider.interactable=false;editor.previewCamera.cullingMask&=~(1<<31);assetPreviewActive=true;UpdateAssetPreview();
 }
 void UpdateAssetPreview(){if(!assetPreviewActive)return;if(addPanel==null||!addPanel.activeInHierarchy){CloseAssetPreview();return;}TickAssetPlayback();int w=editor.view.texture?.width??960,h=editor.view.texture?.height??540;if(assetTexture==null||assetTexture.width!=w||assetTexture.height!=h){if(assetTexture!=null){assetTexture.Release();CharacterManager.DestroyRuntimeObject(assetTexture);}assetTexture=new RenderTexture(w,h,24){name="Effect group preview"};assetTexture.Create();assetCamera.targetTexture=assetTexture;assetCamera.aspect=w/(float)h;assetCamera.Render();}editor.view.texture=assetTexture;assetCamera.enabled=true;}
 void CloseAssetPreview(){assetPlaying=false;if(assetPlaybackPanel!=null)assetPlaybackPanel.SetActive(false);if(assetSource!=null)assetSource.Root.SetActive(false);if(assetCamera!=null)assetCamera.enabled=false;if(assetPreviewActive&&editor!=null){editor.view.texture=editor.previewCamera.targetTexture!=null?editor.previewCamera.targetTexture:savedAssetView;editor.previewCamera.cullingMask=savedAssetMask;editor.playButton.interactable=savedAssetPlayEnabled;editor.timeSlider.interactable=savedAssetTimelineEnabled;}assetPreviewActive=false;if(assetSourceStartInput!=null)assetSourceStartInput.interactable=false;if(assetUsePreviewFrameButton!=null)assetUsePreviewFrameButton.interactable=false;}
 void DisposeAssetBrowser(){CloseAssetPreview();assetSource?.Dispose();assetSource=null;assetParticles.Clear();assetPoses.Clear();if(assetTexture!=null){assetTexture.Release();CharacterManager.DestroyRuntimeObject(assetTexture);}if(assetCamera!=null)CharacterManager.DestroyRuntimeObject(assetCamera.gameObject);}
}
