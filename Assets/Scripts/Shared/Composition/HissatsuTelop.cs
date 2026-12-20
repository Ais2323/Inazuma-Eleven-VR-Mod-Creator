using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using G4Composition;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

// The name plate only; evolution badges remain owned by the game.
internal static class HissatsuTelop {
    const int MaxPngBytes=16*1024*1024;
    static readonly Dictionary<string,TMP_FontAsset> fonts=new();
    static readonly Dictionary<string,Vector2Int> sizes=new();
    internal static void ValidateImage(string encoded){if(!string.IsNullOrEmpty(encoded)){if(encoded.Length>MaxPngBytes*4L/3+8)throw new InvalidDataException("Telop PNG is too large.");ValidatePng(Convert.FromBase64String(encoded));}}
    internal static void ValidatePng(byte[] bytes){
        byte[] signature={137,80,78,71,13,10,26,10};
        if(bytes==null||bytes.Length<33||bytes.Length>MaxPngBytes||!bytes.Take(8).SequenceEqual(signature)||System.Text.Encoding.ASCII.GetString(bytes,12,4)!="IHDR")throw new InvalidDataException("Select a PNG image (maximum 16 MB).");
        uint Read(int p)=>(uint)bytes[p]<<24|(uint)bytes[p+1]<<16|(uint)bytes[p+2]<<8|bytes[p+3];
        uint w=Read(16),h=Read(20);if(w==0||h==0||w>4096||h>4096)throw new InvalidDataException("Telop PNG dimensions must be between 1 and 4096 pixels.");
    }
    internal static Vector2Int Size(string source,string locale){
        bool Safe(string value)=>!string.IsNullOrEmpty(value)&&value.All(c=>char.IsLetterOrDigit(c)||c=='_');
        if(!Safe(source)||!Safe(locale))throw new InvalidDataException("Invalid telop source or locale.");
        string folder=Path.Combine(DumpDataManager.Dx11Path,"menu","220_img","telop_waza");
        string path=Path.Combine(folder,locale,source+".g4tx");if(!File.Exists(path))path=Path.Combine(folder,source+".g4tx");
        if(sizes.TryGetValue(path,out var size))return size;
        if(!File.Exists(path))throw new FileNotFoundException("Missing native technique title template.",path);
        var layer=RawTexture.Read(File.ReadAllBytes(path),path).First();
        int w=BitConverter.ToUInt16(layer.Descriptor,24),h=BitConverter.ToUInt16(layer.Descriptor,26);
        if(w<64||h<32||w>4096||h>4096)throw new InvalidDataException("Unsupported title template size.");
        return sizes[path]=new Vector2Int(w,h);
    }
    static TMP_FontAsset Font(string name){
        if(fonts.TryGetValue(name,out var value)&&value!=null)return value;
        value=Resources.Load<TMP_FontAsset>("HissatsuTelopFonts/"+name+" SDF");if(value!=null)return fonts[name]=value;
        value=Resources.Load<TMP_FontAsset>("HissatsuTelopFonts/"+name+" SDF");if(value!=null)return fonts[name]=value;
        var source=Resources.Load<Font>("HissatsuTelopFonts/"+name);if(source==null)throw new FileNotFoundException("Missing bundled telop font: "+name);
        value=TMP_FontAsset.CreateFontAsset(source,90,12,GlyphRenderMode.SDFAA,2048,2048,AtlasPopulationMode.Dynamic,true);
        if(value==null)throw new InvalidDataException("Cannot create TMP font: "+name);
        value.name="Telop "+name;value.hideFlags=HideFlags.HideAndDontSave;return fonts[name]=value;
    }
    static TMP_FontAsset FontFor(string locale){
        var primary=Font("ReggaeOne-Regular");
        primary.fallbackFontAssetTable=new List<TMP_FontAsset>{Font(locale=="zh_hans"?"NotoSerifSC-Black":"NotoSerifTC-Black")};
        return primary;
    }
    internal static Texture2D Build(HissatsuLocalizedInfo info,int element,Vector2Int size){
        if(info==null)throw new ArgumentNullException(nameof(info));
        if(!string.IsNullOrEmpty(info.telopPng))return Uploaded(info.telopPng,size);
        string text=(info.name??"").Replace("\\n","\n").Replace("\r\n","\n");
        if(string.IsNullOrWhiteSpace(text))throw new InvalidDataException("Empty technique title: "+info.locale);
        var font=FontFor(info.locale);
        // Query/add through the fallback chain. TryAddCharacters returns false
        // when everything already exists and cannot resolve fallback glyphs.
        string missing=new string(text.Where(c=>!char.IsWhiteSpace(c)&&!font.HasCharacter(c,true,true)).Distinct().ToArray());
        if(missing.Length>0)throw new InvalidDataException("Missing title glyphs ("+info.locale+"): "+missing);
        return Render(text,font,element,size);
    }
    static Texture2D Uploaded(string encoded,Vector2Int size){
        ValidateImage(encoded);var input=new Texture2D(2,2,TextureFormat.RGBA32,false);
        try{
            if(!input.LoadImage(Convert.FromBase64String(encoded)))throw new InvalidDataException("Cannot decode telop PNG.");
            var pixels=new Color32[size.x*size.y];float scale=Mathf.Min((float)size.x/input.width,(float)size.y/input.height);
            float width=input.width*scale,height=input.height*scale,left=(size.x-width)/2,top=(size.y-height)/2;
            for(int y=0;y<size.y;y++)for(int x=0;x<size.x;x++)if(x+.5f>=left&&x+.5f<left+width&&y+.5f>=top&&y+.5f<top+height)pixels[y*size.x+x]=input.GetPixelBilinear((x+.5f-left)/width,(y+.5f-top)/height);
            if(!pixels.Any(p=>p.a>8))throw new InvalidDataException("Title PNG is fully transparent.");
            return Texture(pixels,size);
        }finally{Release(input);}
    }
    static Texture2D Render(string text,TMP_FontAsset font,int element,Vector2Int size){
        GameObject root=null;RenderTexture target=null;Texture2D mask=null;Material material=null;var previous=RenderTexture.active;
        try{
            root=new GameObject("Telop render"){hideFlags=HideFlags.HideAndDontSave};root.transform.position=new Vector3(100000,100000,100000);
            var labelObject=new GameObject("Text",typeof(TextMeshPro));labelObject.layer=31;labelObject.transform.SetParent(root.transform,false);
            var label=labelObject.GetComponent<TextMeshPro>();label.font=font;label.fontSize=90;label.text=text;label.richText=false;label.color=Color.white;label.alignment=TextAlignmentOptions.Center;label.enableWordWrapping=false;
        label.rectTransform.sizeDelta=new Vector2(10000,10000);
            material=new Material(font.material);label.fontSharedMaterial=material;material.SetColor("_FaceColor",Color.white);material.SetFloat("_OutlineWidth",0);material.SetFloat("_FaceDilate",.04f);
            label.ForceMeshUpdate();
            // Include every material mesh: rare Chinese glyphs may belong to
            // the fallback font, and fitting only the primary mesh clips them.
            var textInfo=label.textInfo;
            for(int i=0;i<textInfo.characterCount;i++){
                var character=textInfo.characterInfo[i];if(!character.isVisible)continue;
                var vertices=textInfo.meshInfo[character.materialReferenceIndex].vertices;int start=character.vertexIndex;var center=(vertices[start]+vertices[start+2])*.5f;
                float angle=character.character>=0x3000?new[]{-2.5f,2f,-1f,3f}[i%4]:0;
                var rotation=Quaternion.Euler(0,0,angle);
                for(int v=0;v<4;v++){var point=rotation*(vertices[start+v]-center)+center;point.x+=point.y*.22f;vertices[start+v]=point;}
            }
            label.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices);
            bool first=true;Bounds bounds=default;
            foreach(var meshInfo in textInfo.meshInfo)for(int v=0;v<meshInfo.vertexCount;v++){if(first){bounds=new Bounds(meshInfo.vertices[v],Vector3.zero);first=false;}else bounds.Encapsulate(meshInfo.vertices[v]);}
            foreach(var child in labelObject.GetComponentsInChildren<Transform>(true))child.gameObject.layer=31;
            float aspect=(float)size.x/size.y;
            var cameraObject=new GameObject("Camera",typeof(Camera));cameraObject.transform.SetParent(root.transform,false);var camera=cameraObject.GetComponent<Camera>();camera.enabled=false;camera.cullingMask=1<<31;camera.orthographic=true;camera.aspect=aspect;
            camera.orthographicSize=Mathf.Max(bounds.extents.y,bounds.extents.x/aspect)*1.2f;
            camera.transform.position=root.transform.position+bounds.center+new Vector3(0,0,-10);camera.nearClipPlane=.1f;camera.farClipPlane=20;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.clear;camera.allowHDR=false;
            target=new RenderTexture(size.x,size.y,24,RenderTextureFormat.ARGB32);target.Create();camera.targetTexture=target;camera.Render();RenderTexture.active=target;
            mask=new Texture2D(size.x,size.y,TextureFormat.RGBA32,false);mask.ReadPixels(new Rect(0,0,size.x,size.y),0,0);mask.Apply();
            if(!mask.GetPixels32().Any(p=>p.a>127))throw new InvalidDataException("TMP produced an empty title image.");
            return Texture(Style(mask.GetPixels32(),size.x,size.y,element),size);
        }finally{RenderTexture.active=previous;if(root!=null)root.SetActive(false);Release(root);Release(mask);Release(material);if(target!=null)target.Release();Release(target);}
    }
    internal static Color32[] Style(Color32[] mask,int width,int height,int element){
        if(mask.Length!=width*height)throw new ArgumentException("Title mask size mismatch.");
        var distance=new float[mask.Length];for(int i=0;i<distance.Length;i++)distance[i]=mask[i].a>127?0:10000;
        // Chamfer distance gives outlines and glow in two linear-time passes.
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){int i=y*width+x;float d=distance[i];if(x>0)d=Math.Min(d,distance[i-1]+1);if(y>0){d=Math.Min(d,distance[i-width]+1);if(x>0)d=Math.Min(d,distance[i-width-1]+1.4142f);if(x+1<width)d=Math.Min(d,distance[i-width+1]+1.4142f);}distance[i]=d;}
        for(int y=height-1;y>=0;y--)for(int x=width-1;x>=0;x--){int i=y*width+x;float d=distance[i];if(x+1<width)d=Math.Min(d,distance[i+1]+1);if(y+1<height){d=Math.Min(d,distance[i+width]+1);if(x>0)d=Math.Min(d,distance[i+width-1]+1.4142f);if(x+1<width)d=Math.Min(d,distance[i+width+1]+1.4142f);}distance[i]=d;}
        Palette(element,out var dark,out var bright);float unit=Math.Max(1,height/176f);var output=new Color32[mask.Length];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){
            int i=y*width+x;float d=distance[i]/unit,alpha=mask[i].a/255f;Color color=Color.clear;
            if(d<13){color=bright;color.a=.22f*Mathf.Pow(1-d/13,2);}
            int sx=x-(int)(3*unit),sy=y+(int)(4*unit);if(sx>=0&&sy<height&&distance[sy*width+sx]<3*unit)color=new Color(.01f,.015f,.04f,.85f);
            if(d<5){color=new Color(.015f,.025f,.08f,1);}if(d<3){color=Color.Lerp(bright,Color.white,.75f);color.a=1;}
            if(alpha>0){float t=1-(float)y/Math.Max(1,height-1);float bands=.08f*Mathf.Sin(y/unit*.48f);Color fill=Color.Lerp(dark,bright,Mathf.Clamp01(t+bands));fill.a=1;color=Color.Lerp(color,fill,alpha);}
            output[i]=color;
        }return output;
    }
    internal static void Palette(int element,out Color dark,out Color bright){
        switch(element){case 1:dark=new Color(.015f,.08f,.5f);bright=new Color(.1f,.85f,1);break;case 2:dark=new Color(.03f,.25f,.05f);bright=new Color(.7f,1,.15f);break;case 3:dark=new Color(.5f,.015f,.025f);bright=new Color(1,.72f,.08f);break;case 4:dark=new Color(.28f,.09f,.015f);bright=new Color(1,.86f,.25f);break;default:dark=new Color(.15f,.025f,.35f);bright=new Color(.85f,.55f,1);break;}
    }
    static Texture2D Texture(Color32[] pixels,Vector2Int size){var texture=new Texture2D(size.x,size.y,TextureFormat.RGBA32,false);texture.SetPixels32(pixels);texture.Apply();return texture;}
    internal static void Release(UnityEngine.Object obj){if(obj==null)return;if(Application.isPlaying)UnityEngine.Object.Destroy(obj);else UnityEngine.Object.DestroyImmediate(obj);}
}
