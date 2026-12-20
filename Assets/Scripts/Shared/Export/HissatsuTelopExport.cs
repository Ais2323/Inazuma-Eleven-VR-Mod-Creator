using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

internal static class HissatsuTelopExport {
    static string Q(string value)=>Newtonsoft.Json.JsonConvert.ToString(value);
    internal static IEnumerator Write(string root,HissatsuMakerDocument doc,string source,string id,string infoKey,int element){
        foreach(var localized in doc.info.OrderBy(i=>i.locale,StringComparer.Ordinal)){
            Loading.UpdateText("Telop · "+localized.locale+" · "+localized.name);yield return null;
            var size=HissatsuTelop.Size(source,localized.locale);
            var image=HissatsuTelop.Build(localized,element,size);
            try{
                string folder=Path.Combine(root,"content","telops",localized.locale);Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder,id+".png"),image.EncodeToPNG());
                var margins=Margins(image.GetPixels32(),size.x,size.y);
                // `info` creates a private margin row. Never edit the template's
                // row: many unrelated techniques share that row in the game.
                string text="type = \"VRFW.Telop\"\nschema = 2\nfrom = "+Q(source)+"\nimage = "+Q(id+".png")+"\ninfo = "+Q(infoKey)+"\nmargins = ["+margins.left+", "+margins.right+"]\n";
                File.WriteAllText(Path.Combine(folder,id+".toml"),text,new UTF8Encoding(false));
            }finally{HissatsuTelop.Release(image);}
        }
    }
    internal static (int left,int right) Margins(Color32[] pixels,int width,int height){
        int left=width,right=-1;
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)if(pixels[y*width+x].a>8){left=Math.Min(left,x);right=Math.Max(right,x);}
        if(right<0)throw new InvalidDataException("Title PNG is fully transparent.");return(left,width-1-right);
    }
}
