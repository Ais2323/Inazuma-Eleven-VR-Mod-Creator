using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using G4Composition;
using UnityEngine;

internal sealed class CharacterExportCatalog
{
    internal readonly UniformCatalog Uniforms = new();
    internal readonly Dictionary<string,string> Names = new();
    internal readonly Dictionary<uint,CfgTable.Row[]> Shoes = new();
    readonly Dictionary<uint,string> shoeWearers = new();
    readonly Dictionary<string,CfgTable.Row> characters = new();
    readonly Dictionary<string,string> faces = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,CfgTable.Row> headModels = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<uint,CfgTable.Row> models;
    readonly CfgTable modelTable;
    internal CfgTable.Row Body { get; private set; }
    internal uint DefaultShoe { get; private set; }
    internal int Family => (int)Body.Int(5) % 4;
    internal int BodyType => NativeBodyTypes.FromRow(Body);
    RawHeadAsset head;
    internal Color Skin { get; set; }
    internal Color DefaultSkin { get; private set; }
    CfgTable.Row originalBody;
    internal void SetBody(int type)
    {
        Body=type==0?originalBody:NativeBodyTypes.Resolve(modelTable,type,0,originalBody.Int(5)>=4,originalBody)
            ?? throw new InvalidDataException(LocalizationManager.GetText("FullNoVariant"));
    }
    int chest, collar, sleeve, hem;

    internal void RefreshNames()
    {
        var localized = CharacterIdentityCatalog.Get().TextTable(UniformCatalog.Locale,"chara_text").Rows
            .Where(r=>r.Name=="NOUN_INFO" && r.Values.Length>5 && r.Int(1)==0)
            .GroupBy(r=>r.UInt(0)).ToDictionary(g=>g.Key,g=>g.First().Text(5));
        Names.Clear();
        shoeWearers.Clear();
        foreach(var entry in characters){
            var id=entry.Key;
            var row=entry.Value;
            localized.TryGetValue(row.UInt(3),out var label);
            Names.Add(id,string.IsNullOrWhiteSpace(label)?id:label+"  "+id);
            if(!string.IsNullOrWhiteSpace(label))shoeWearers.TryAdd(models[row.UInt(6)].UInt(6),label);
        }
        foreach(string id in faces.Keys) Names.TryAdd(id,id);
    }

    internal CharacterExportCatalog()
    {
        string dir = Path.Combine(DumpDataManager.CommonPath,"gamedata","character");
        CfgTable Table(string prefix) => CharacterIdentityCatalog.Read(CharacterIdentityCatalog.Find(dir,prefix));
        modelTable = Table("chara_model_");
        models = modelTable.Rows.Where(r=>r.Name=="CHARA_MODEL_INFO" && r.Values.Length>31)
            .GroupBy(r=>r.UInt(0)).ToDictionary(g=>g.Key,g=>g.First());
        foreach(var m in models.Values)
            headModels.TryAdd(Path.GetFileNameWithoutExtension(m.Text(1))??"",m);
        string root=Path.Combine(DumpDataManager.CommonPath,"chr","_face");
        foreach(string series in Directory.GetDirectories(root))
        foreach(string folder in Directory.GetDirectories(series)){
            string id=Path.GetFileName(folder);
            string path=Path.Combine(folder,id);
            if(!File.Exists(path+".g4mg") || !(File.Exists(path+".g4md") || File.Exists(path+".g4pkm")))continue;
            faces.TryAdd(id,Path.Combine(Path.GetFileName(series),id,id+".g4md"));
        }
        foreach(var row in Table("chara_base_").Rows.Where(r=>r.Name=="CHARA_BASE_INFO" && r.Values.Length>11)){
            string id=row.Text(1);
            if(!faces.ContainsKey(id)||!models.ContainsKey(row.UInt(6))||characters.ContainsKey(id))continue;
            characters.Add(id,row);
        }
        RefreshNames();
        var parts=Table("chara_parts_").Rows;
        var info=parts.Where(r=>r.Name=="CHARA_PARTS_SHOES_INFO").ToArray();
        for(int i=0;i+1<parts.Count;i++){
            if(parts[i].Name!="CHARA_PARTS_SHOES_MODEL"||parts[i+1].Name!="CHARA_PARTS_SHOES_MODEL_REF_INFO") continue;
            var row=parts[i+1];
            var list=info.Skip((int)row.Int(0)).Take((int)row.Int(1)).ToArray();
            if(list.Length>0)Shoes[parts[i].UInt(0)]=list;
        }
    }

    internal void Select(string id, CharacterMakerDocument custom=null)
    {
        characters.TryGetValue(id,out var row);
        var m=row!=null?models[row.UInt(6)]:headModels.GetValueOrDefault(id);
        var original=modelTable.Rows.FirstOrDefault(r=>NativeBodyTypes.IsBody(r)&&r.UInt(0)==m?.UInt(4))??Uniforms.Body;
        if(custom!=null){
            // New characters use their template's native head slots.
            custom.targetId=id;
            custom.UpgradeBodySettings(modelTable);
            custom.NormalizeBodyGender(modelTable,custom.identity?.gender??(int)(row?.Int(11)??0),original);
        }
        var body=custom==null?original:NativeBodyTypes.Resolve(modelTable,custom.bodyType,custom.bodyVariantId,original.Int(5)>=4,original);
        var asset=custom==null?ReadHead(faces[id]):CharacterManager.BuildFullHead(custom);
        if(m==null){
            head=asset;originalBody=Body=body;DefaultShoe=0;
            DefaultSkin=Skin=new Color32(255,204,164,255);
            chest=collar=sleeve=hem=0;
            return;
        }
        uint c=m.UInt(16);
        string kit=NativeUniformFashion.ModelName(m.UInt(5))??"";
        head=asset;
        originalBody=Body=body;
        DefaultShoe=m.UInt(6);
        DefaultSkin=Skin=custom?.skinColor??new Color32((byte)(c>>24),(byte)(c>>16),(byte)(c>>8),(byte)c);
        chest=custom?.chestSize??NativeBodyShape.FromNativeChestSize((int)m.Int(31));
        collar=custom?.uniformCollar??(int)m.Int(12);
        sleeve=custom?.uniformSleeve??(kit.EndsWith("_slv")?1:0);
        hem=custom?.Hem??(kit.EndsWith("_blyR")?2:(int)m.Int(13));
    }

    static RawHeadAsset ReadHead(string relative)
    {
        string path=Path.Combine(DumpDataManager.CommonPath,"chr","_face",relative);
        byte[] metadata=null;
        if(!File.Exists(path)){
            string package=Path.ChangeExtension(path,".g4pkm");
            metadata=G4Runtime.G4AnimationBank.Package(File.ReadAllBytes(package),package)["G4MD"];
        }
        return RawHeadAsset.Read(DumpDataManager.CommonPath,DumpDataManager.Dx11Path,relative,CancellationToken.None,metadata);
    }

    internal string ShoeName(uint id)
    {
        if(Uniforms.ShoeTextIds.TryGetValue(id,out var textId))
            return Uniforms.ItemName(textId,UniformCatalog.Locale);
        if(Uniforms.KitShoeTextIds.TryGetValue(id,out textId))
            return LocalizationManager.GetText("FullKit")+" / "+Uniforms.ItemName(textId,UniformCatalog.Locale);
        return shoeWearers.TryGetValue(id,out var wearer)?LocalizationManager.GetText("FullPlayer")+" / "+wearer:null;
    }
    internal CfgTable.Row Shoe(uint id) => Shoes.TryGetValue(id,out var rows)?rows.FirstOrDefault(r=>r.Int(2)==Family):null;
    internal string ShoeTexture(uint id)
    {
        string texture=Shoe(id)?.Text(1);
        return string.IsNullOrWhiteSpace(texture) && Shoes.TryGetValue(id,out var rows) ? rows[0].Text(1) : texture;
    }
    internal void Preview(UniformMakerController outfit,int uniform,UniformMakerDocument custom,int side,int role,uint? shoes,uint clothes=0)
    {
        uint id=shoes??DefaultShoe;
        var pair=Shoe(id);
        if(id!=0 && pair==null)throw new InvalidDataException(LocalizationManager.GetText("FullNoShoes"));
        outfit.ComposeFullBody(Uniforms,uniform,custom,side,role,Body,Skin,chest,collar,sleeve,hem,head,pair?.Text(0),ShoeTexture(id),clothes,DefaultSkin);
    }
}
