using System;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

// Keep source fonts in the player: TMP adds only the glyphs requested by a title.
// This also supports newly typed Chinese titles after a player has been built.
internal sealed class HissatsuTelopFonts:IPreprocessBuildWithReport {
    public int callbackOrder=>-100;
    public void OnPreprocessBuild(BuildReport report)=>Generate();
    [MenuItem("Tools/Inazuma/Create title TMP fonts")]
    public static void Generate(){
        foreach(string name in new[]{"ReggaeOne-Regular","NotoSerifTC-Black","NotoSerifSC-Black"}){
            string folder="Assets/Resources/HissatsuTelopFonts/",path=folder+name+" SDF.asset";
            if(AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path)!=null)continue;
            var source=Resources.Load<Font>("HissatsuTelopFonts/"+name);if(source==null)throw new BuildFailedException("Missing title font: "+name);
            var font=TMP_FontAsset.CreateFontAsset(source,90,12,GlyphRenderMode.SDFAA,2048,2048,AtlasPopulationMode.Dynamic,true);
            if(font==null)throw new BuildFailedException("Cannot create title TMP font: "+name);
            font.name=name+" SDF";AssetDatabase.CreateAsset(font,path);font.material.name=name+" Material";AssetDatabase.AddObjectToAsset(font.material,font);
            foreach(var atlas in font.atlasTextures){atlas.name=name+" Atlas";AssetDatabase.AddObjectToAsset(atlas,font);}
            EditorUtility.SetDirty(font);
        }
        AssetDatabase.SaveAssets();
    }
    // Batch-mode smoke check exercises the real TMP/camera/PNG path.
    public static void ValidateRendering(){
        Generate();string folder=".scratch_cfg/telop_review";Directory.CreateDirectory(folder);
        var samples=new[]{new HissatsuLocalizedInfo{locale="zh_hant",name="鐘錶大師"},new HissatsuLocalizedInfo{locale="zh_hans",name="钟表大师"},new HissatsuLocalizedInfo{locale="ja",name="クロックマスター"},new HissatsuLocalizedInfo{locale="en",name="Clockmaster"},new HissatsuLocalizedInfo{locale="fr",name="Éclat de lumière"},new HissatsuLocalizedInfo{locale="de",name="Übermäßiger Stoß"},new HissatsuLocalizedInfo{locale="es",name="Técnica del corazón"},new HissatsuLocalizedInfo{locale="pt",name="Explosão do trovão"},new HissatsuLocalizedInfo{locale="it",name="Velocità suprema"}};
        var build=typeof(HissatsuLocalizedInfo).Assembly.GetType("HissatsuTelop").GetMethod("Build",BindingFlags.Static|BindingFlags.NonPublic);
        foreach(var sample in samples)for(int element=1;element<=5;element++){
            var image=(Texture2D)build.Invoke(null,new object[]{sample,element,new Vector2Int(1728,352)});
            try{var pixels=image.GetPixels32();if(!pixels.Any(p=>p.a>127)||Enumerable.Range(0,image.height).Any(y=>pixels[y*image.width].a>8||pixels[(y+1)*image.width-1].a>8))throw new Exception("Empty or clipped title: "+sample.locale);File.WriteAllBytes(Path.Combine(folder,sample.locale+"_"+element+".png"),image.EncodeToPNG());}finally{UnityEngine.Object.DestroyImmediate(image);}
        }
        Debug.Log("TELOP RENDER CHECKS PASSED");
    }
}
