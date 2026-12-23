using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using G4Composition;
using G4Runtime;
using UnityEngine;

// The standalone exporter uses a disabled controller for outfit composition.
// No UniformMaker UI or parked editor state is shared with the export scene.
public sealed partial class UniformMakerController
{
    Color? exportSkin;
    RawHeadAsset exportHead;
    GameObject headPreview;
    Color defaultExportSkin;
    readonly HashSet<Material> checkedFaces = new();

    // Some native face atlases have a flat skin fill and no mask. Limit the
    // fallback to a dominant warm colour on the face itself, never hair/eyes.
    void PrepareFaceMask(Material material)
    {
        if (material.GetFloat("_HasMsk") > .5f || material.mainTexture == null ||
            !material.mainTexture.name.EndsWith("_10", StringComparison.OrdinalIgnoreCase) ||
            !checkedFaces.Add(material)) return;
        var source = material.mainTexture;
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(source.width,source.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var image = new Texture2D(source.width,source.height,TextureFormat.RGBA32,false);
        Color32[] pixels;
        try {
            Graphics.Blit(source,target);
            RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,source.width,source.height),0,0);
            pixels=image.GetPixels32();
        } finally {
            RenderTexture.active=previous;
            RenderTexture.ReleaseTemporary(target);
            DestroyAsset(image);
        }
        var counts=new Dictionary<int,int>();
        int best=0, count=0;
        foreach(var p in pixels){
            if(p.a<240 || p.r<80 || p.r<p.g+5 || p.g<p.b || p.r-p.g>85 || p.g-p.b>70)continue;
            int key=(p.r<<16)|(p.g<<8)|p.b;
            int n=counts[key]=counts.GetValueOrDefault(key)+1;
            if(n>count){best=key;count=n;}
        }
        if(count<pixels.Length/12 || count==0)return;
        for(int i=0;i<pixels.Length;i++){
            var p=pixels[i];
            bool match=p.a>=240 && Math.Abs(p.r-(best>>16))<=5 && Math.Abs(p.g-((best>>8)&255))<=5 && Math.Abs(p.b-(best&255))<=5;
            pixels[i]=match?new Color32(255,0,0,255):new Color32(0,0,0,255);
        }
        var mask=headPreview.GetComponent<RuntimeHeadResources>().Own(new Texture2D(source.width,source.height,TextureFormat.RGBA32,false,true));
        mask.name=source.name+"_skin";
        mask.filterMode=FilterMode.Point;
        mask.SetPixels32(pixels);
        mask.Apply(false,true);
        material.SetTexture("_MskTex",mask);
        material.SetFloat("_HasMsk",1);
    }

    byte[] BakeFullBodySkin(Texture texture, Material source)
    {
        var bake = new Material(Resources.Load<Shader>("G4AvatarMaterialBake"));
        try {
            bake.CopyPropertiesFromMaterial(source);
            // The FBX already carries the material UV transform.
            bake.mainTextureScale = Vector2.one;
            bake.mainTextureOffset = Vector2.zero;
            bake.SetColor("_SkinColor", QualitySettings.activeColorSpace == ColorSpace.Linear ? SelectedSkinColor.linear : SelectedSkinColor);
            return UniformTextureCodec.ToPng(texture, false, bake);
        } finally { DestroyAsset(bake); }
    }

    internal void SetFullBodySkin(Color skin)
    {
        exportSkin = skin;
        if (model == null) return;
        if (headPreview != null && skin != defaultExportSkin)
            foreach(var r in headPreview.GetComponentsInChildren<Renderer>(true))
                if (r.name.EndsWith("_10",StringComparison.OrdinalIgnoreCase)) PrepareFaceMask(r.sharedMaterial);
        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true)) {
            var material = renderer.sharedMaterial;
            if (material != null && material.HasProperty("_SkinColor")) material.SetColor("_SkinColor", skin);
        }
    }

    internal void ComposeFullBody(UniformCatalog uniforms, int index, UniformMakerDocument kit,
        int homeAway, int playerRole, CfgTable.Row body, Color skin, int chest, int neck,
        int sleeves, int bottom, RawHeadAsset head, string shoe, string shoeTexture, uint clothes=0, Color? originalSkin=null)
    {
        catalog = uniforms;
        checkedFaces.Clear();
        defaultExportSkin=originalSkin??skin;
        ClearPreview();
        DisposePartEditor();
        shareAwayModels = false;
        selected = index;
        if (kit != null) RestoreDocument(kit, true);
        side = homeAway;
        role = playerRole;
        copyContextBody = body;
        bodyType = NativeBodyTypes.FromRow(body);
        gender = body.Int(5) >= 4 ? 2 : 1;
        exportSkin = skin;
        chestSize = chest;
        collar = neck;
        sleeve = sleeves;
        hem = bottom;
        uniformNumber = kit?.number ?? 10;
        selections.Clear();
        if (clothes != 0) {
            var edit = ModelEdit;
            edit.Clothes = clothes;
            edit.HideNumber = edit.HideName = edit.HideArmband = edit.HideGloves = true;
            sleeve = hem = 0;
        }
        NormalizeFashion();
        LoadPreview();
        if (model == null) throw new InvalidDataException(LocalizationManager.GetText("FullNoVariant"));
        try {
            if (!string.IsNullOrEmpty(shoe)) {
                var shoes = G4ModelLoader.CreateModel(Path.Combine("chr", Path.GetDirectoryName(shoe)),
                    Path.GetFileNameWithoutExtension(shoe), Path.GetFileNameWithoutExtension(shoeTexture),
                    Path.Combine("chr", Path.GetDirectoryName(shoeTexture)),
                    boneTransforms: NativeBodyShape.Outfit(body, chest, hem),
                    skeletonOverride: NativeBodyShape.Skeleton(body), headLocalSkinning: false,
                    meshCreated: (filter, slot) => exportMeshSources.Add(filter,
                        new ExportMeshSource { Shoes = true, Path = shoe, Slot = slot }));
                shoes.transform.SetParent(model.transform, false);
            }
            exportHead = head;
            headPreview = CharacterFbxAsset.Preview(head, head.RelativePath);
            headPreview.transform.SetParent(model.transform, false);
            headPreview.transform.localPosition = HeadAttachmentAnchor.GetBody(body) - HeadAttachmentAnchor.Get(head);
            SetFullBodySkin(skin);
        } catch { ClearPreview(); throw; }
    }

    internal void FrameFullBody()
    {
        if (model == null) return;
        var visible = model.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
        if (visible.Length == 0) return;
        var bounds = visible[0].bounds;
        foreach (var r in visible) bounds.Encapsulate(r.bounds);
        preview.fallbackCenter = bounds.center;
        preview.FrameBounds(bounds);
    }

    internal void WriteFullBody(string path)
    {
        if (model == null || headPreview == null) throw new InvalidOperationException("Missing full body preview.");
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var scene = CaptureSelectedFbx(Path.GetFileName(BinaryFbxExporter.TextureDirectory(path)), files, null, true);
        WriteScene(Path.GetFullPath(path), scene, files);
    }

    void AppendHead(BinaryFbxExporter.Scene scene, Func<UnityEngine.Material,string,string> texture)
    {
        var parts = exportHead.Preview.Parts;
        var renderers = headPreview.GetComponentsInChildren<Renderer>(true);
        var face = CharacterFbxAsset.Capture(exportHead, new HashSet<string>(parts.Select(p => p.Name)),
            slot => renderers.First(r => r.name == parts.First(p => p.SourceMeshIndex == slot).Name).sharedMaterial, texture);
        var offset = headPreview.transform.localPosition;
        var names = scene.BoneNames.ToList();
        // The native root sentinel (bone count) can become a valid index after
        // appending hair joints, creating a cycle back to the body.
        var parents = scene.Parents.Select((p,i)=>p>=names.Count || p==i ? -1 : p).ToList();
        var binds = scene.Bind.ToList();
        int anchor = names.IndexOf("c_head_1_0");
        if (anchor < 0) throw new InvalidDataException("Body has no head joint.");
        // Keep the body's bind for shared joints. Add only extra joints actually
        // used by the head and their ancestors, never a second body hierarchy.
        var map = new Dictionary<int,int>();
        int Joint(int i)
        {
            if (map.TryGetValue(i, out int known)) return known;
            string name = face.BoneNames[i];
            int existing = names.IndexOf(name);
            if (existing >= 0) return map[i] = existing;
            int parent = face.Parents[i];
            map[i] = anchor;
            int target = parent < 0 || parent >= face.Parents.Length ? anchor : Joint(parent);
            map[i] = names.Count;
            names.Add(name);
            parents.Add(target);
            binds.Add(Matrix4x4.Translate(offset) * face.Bind[i]);
            return map[i];
        }
        foreach (var mesh in face.Meshes) {
            mesh.Positions = mesh.Positions.Select(p => p + offset).ToArray();
            mesh.Material += scene.Materials.Count;
            for (int v = 0; v < mesh.Positions.Length; v++)
                for (int w = 0; w < 8; w++)
                    if (mesh.Weights[v,w] > 0) mesh.Bones[v,w] = Joint(mesh.Bones[v,w]);
            scene.Meshes.Add(mesh);
        }
        scene.Materials.AddRange(face.Materials);
        scene.BoneNames = names.ToArray();
        scene.Parents = parents.ToArray();
        scene.Bind = binds.ToArray();
        scene.Armature = "Character";
    }
}
