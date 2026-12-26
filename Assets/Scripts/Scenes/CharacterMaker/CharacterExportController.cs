using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SFB;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public sealed class CharacterExportController : BaseUIController
{
    public Camera viewCamera;
    UniformMakerController outfit;
    CharacterExportCatalog catalog;
    UniformMakerDocument kit;
    UniformCatalog.ModelOption clothes;
    string player, kitName, id;
    int tab, page, uniform, side, role;
    uint? shoes;
    InputField search;
    Button previous, next, load, export;
    Text status, counter;
    readonly Button[] bodies=new Button[8];
    readonly Slider[] rgb=new Slider[3];
    readonly Text[] values=new Text[3];
    Image swatch;
    readonly List<Button> tabs = new(), variants = new(), rows = new();
    readonly List<(string label,Action choose)> options = new(), results = new();
    readonly Color panel = new Color32(42,46,53,255), accent = new Color32(20,115,144,255);
    Font font;
    static string T(string key) => LocalizationManager.GetText("Full"+key);

    string displayLanguage;
    bool loadedPlayer;

    protected override void Start()
    {
        BuildUI();
        displayLanguage=LocalizationManager.NowLoc;
        base.Start();
        Loading.Perform(Initialize,"LoadingInitialize");
    }

    public override void UpdateLocalization()
    {
        if(displayLanguage==LocalizationManager.NowLoc || catalog==null || id==null)return;
        displayLanguage=LocalizationManager.NowLoc;
        catalog.RefreshNames();
        if(!loadedPlayer)player=catalog.Names[id];
        UpdateStatus();
        Show(tab,true);
    }

    internal void Initialize()
    {
        if (!DumpDataManager.ValidateSavedPath()) { AppLog.Error(DumpDataManager.LastError,this); return; }
        catalog = new CharacterExportCatalog();
        string initial = catalog.Names.ContainsKey("c01000010") ? "c01000010" : catalog.Names.Keys.First();
        SelectPlayer(initial,null,null);
        Show(0);
    }

    void SelectPlayer(string key, CharacterMakerDocument doc, string label)
    {
        catalog.Select(key,doc);
        loadedPlayer=label!=null;
        player=label??catalog.Names[key];
        id=key;
        SyncAppearance();
    }

    void ChangeBody(int type)
    {
        if(id==null)return;
        catalog.SetBody(type);
        if(type==0)catalog.Skin=catalog.DefaultSkin;
        SyncAppearance();
        if(tab>=2){
            string query=search.text;
            Show(tab);
            search.text=query;
        }
    }

    void SyncAppearance()
    {
        for(int i=0;i<bodies.Length;i++)bodies[i].interactable=i+1!=catalog.BodyType;
        for(int i=0;i<3;i++)rgb[i].SetValueWithoutNotify(Mathf.Round(catalog.Skin[i]*255));
        UpdateSwatch();
        if(clothes!=null)
            clothes=catalog.Uniforms.OptionsFor(UniformPartKind.Upper,catalog.Body).FirstOrDefault(o=>o.TypeKey==clothes.TypeKey);
        if(shoes.HasValue && shoes.Value!=0 && catalog.Shoe(shoes.Value)==null)shoes=null;
        if(!shoes.HasValue && catalog.Shoe(catalog.DefaultShoe)==null)shoes=0;
        Refresh(true);
    }

    void UpdateSwatch()
    {
        swatch.color=new Color(rgb[0].value/255f,rgb[1].value/255f,rgb[2].value/255f);
        for(int i=0;i<3;i++)values[i].text=rgb[i].value.ToString("0");
    }

    void BuildAppearance(Transform right)
    {
        LocalizedLabel(Box(right,"Body",0,.16f,.4f,.065f),"Body");
        LocalizedButton(right,"Default",.4f,.16f,.6f,.065f,()=>Loading.Perform(()=>ChangeBody(0),"LoadingModel"));
        for(int i=0;i<8;i++){
            int type=i+1;
            bodies[i]=ButtonAt(right,type.ToString(),i%4*.25f,.225f+i/4*.07f,.25f,.07f,
                ()=>Loading.Perform(()=>ChangeBody(type),"LoadingModel"));
        }
        Label(Box(right,"Skin",0,.37f,.52f,.065f),LocalizationManager.GetText("SkinColor"));
        swatch=Box(right,"Swatch",.52f,.37f,.48f,.065f).gameObject.AddComponent<Image>();
        for(int i=0;i<3;i++){
            float y=.435f+i*.06f;
            Label(Box(right,"Channel",0,y,.14f,.06f),"RGB"[i].ToString(),16);
            values[i]=Label(Box(right,"Value",.78f,y,.22f,.06f),"",16);
            var track=Box(right,"Slider",.14f,y,.64f,.06f);
            track.gameObject.AddComponent<Image>().color=panel;
            Box(track,"Bar",0,.22f,1,.56f).gameObject.AddComponent<Image>().color=
                i==0?new Color32(240,104,100,255):i==1?new Color32(93,201,127,255):new Color32(88,165,242,255);
            var handle=Box(track,"Handle",0,0,0,1);
            handle.sizeDelta=new Vector2(12,0);
            var slider=rgb[i]=track.gameObject.AddComponent<Slider>();
            slider.targetGraphic=handle.gameObject.AddComponent<Image>();
            slider.handleRect=handle;
            slider.maxValue=255;
            slider.wholeNumbers=true;
            slider.onValueChanged.AddListener(_=>{
                if(id==null)return;
                UpdateSwatch();
                catalog.Skin=swatch.color;
                outfit.SetFullBodySkin(catalog.Skin);
            });
        }
    }

    string KitLabel(int index) => catalog.Uniforms.Name(catalog.Uniforms.Entries[index],UniformCatalog.Locale);
    string ShoeLabel(uint? key)
    {
        if(key==0)return T("Bare");
        uint shoe=key??catalog.DefaultShoe;
        if(shoe==0)return T("Bare");
        string texture=Path.GetFileNameWithoutExtension(catalog.ShoeTexture(shoe));
        string name=(catalog.ShoeName(shoe)??T("OtherShoes"))+"  "+(texture??Path.GetFileNameWithoutExtension(catalog.Shoe(shoe)?.Text(0)));
        return key.HasValue?name:T("Default")+"  "+name;
    }

    void Refresh(bool frame=false)
    {
        export.interactable=false;
        UpdateStatus();
        for(int i=0;i<4;i++)variants[i].interactable=clothes==null && i!=(i<2?side:role+2);
        catalog.Preview(outfit,uniform,kit,clothes==null?side:0,clothes==null?role:0,shoes,clothes?.Id??0);
        if(frame)outfit.FrameFullBody();
        export.interactable=true;
    }

    void UpdateStatus()
    {
        status.text=T("Player")+"  "+player+"\n"+T(clothes==null?"Kit":"Clothes")+"  "+(clothes?.Name??kitName??KitLabel(uniform))+"\n"+T("Shoes")+"  "+ShoeLabel(shoes);
    }

    void Show(int value,bool keepFilter=false)
    {
        if(catalog==null)return;
        tab=value;
        for(int i=0;i<tabs.Count;i++)tabs[i].interactable=i!=tab;
        load.gameObject.SetActive(tab<2);
        Caption(load).text=T(tab==0?"LoadPlayer":"LoadKit");
        options.Clear();
        if(tab==0){
            foreach(var pair in catalog.Names.OrderBy(p=>p.Value))
                options.Add((pair.Value,()=>SelectPlayer(pair.Key,null,null)));
        }else if(tab==1){
            for(int i=0;i<catalog.Uniforms.Entries.Count;i++){
                int index=i;
                options.Add((KitLabel(index),()=>{uniform=index;kit=null;kitName=null;clothes=null;Refresh();}));
            }
        }else if(tab==2){
            foreach(var item in catalog.Uniforms.OptionsFor(UniformPartKind.Upper,catalog.Body))
                options.Add((item.Name,()=>{clothes=item;kit=null;kitName=null;Refresh();}));
        }else{
            void Add(uint? key)=>options.Add((ShoeLabel(key),()=>{shoes=key;Refresh();}));
            Add(null);Add(0);
            foreach(var key in catalog.Shoes.Keys.Where(k=>catalog.Shoe(k)!=null)
                .GroupBy(k=>(catalog.Shoe(k).Text(0),catalog.ShoeTexture(k))).Select(g=>g.OrderByDescending(k=>catalog.Uniforms.ShoeTextIds.ContainsKey(k)).First()).OrderBy(k=>ShoeLabel(k)))Add(key);
        }
        int savedPage=page;
        if(!keepFilter)search.SetTextWithoutNotify("");
        Filter(search.text);
        if(keepFilter)Page(savedPage);
    }

    void Filter(string query)
    {
        results.Clear();
        results.AddRange(options.Where(o=>o.label.IndexOf(query.Trim(),StringComparison.OrdinalIgnoreCase)>=0));
        Page(0);
    }

    void Page(int value)
    {
        int pages=Math.Max(1,(results.Count+rows.Count-1)/rows.Count);
        page=Mathf.Clamp(value,0,pages-1);
        previous.interactable=page>0;
        next.interactable=page+1<pages;
        counter.text=(page+1)+" / "+pages;
        for(int i=0;i<rows.Count;i++){
            int j=page*rows.Count+i;
            rows[i].gameObject.SetActive(j<results.Count);
            if(j<results.Count)Caption(rows[i]).text=results[j].label;
        }
    }

    void Open()
    {
        bool character=tab==0;
        var paths=StandaloneFileBrowser.OpenFilePanel(Caption(load).text,"",character?"charamaker":"uniformmaker",false);
        if(paths==null||paths.Length==0||string.IsNullOrEmpty(paths[0]))return;
        string path=paths[0], label=Path.GetFileNameWithoutExtension(path);
        Loading.Perform(()=>{
            if(character){
                var doc=CharacterMakerDocument.Read(path);
                SelectPlayer(doc.TemplateId,doc,label);
            }else{
                kit=UniformMakerDocument.Read(path);kitName=label;clothes=null;
                role=kit.role;side=kit.side;
                Refresh();
            }
        },"LoadingModel");
    }

    void Export()
    {
        const string key="fullBodyFbxExportDirectory";
        string path=StandaloneFileBrowser.SaveFilePanel(T("Export"),SettingManager.GetExportDirectory(key),
            id+"_"+(clothes?.Name??((kitName??catalog.Uniforms.Entries[uniform].Key)+"_"+side+"_"+role)),"fbx");
        if(string.IsNullOrWhiteSpace(path))return;
        if(!path.EndsWith(".fbx",StringComparison.OrdinalIgnoreCase))path+=".fbx";
        Loading.Perform(()=>{
            outfit.WriteFullBody(path);
            SettingManager.RememberExportDirectory(key,Path.GetDirectoryName(path));
            AppLog.Result("[FBX] "+path+"\n"+T("TextureHint")+"\n"+BinaryFbxExporter.TextureDirectory(path),this);
        },"LoadingExport");
    }

    static RectTransform Box(Transform parent,string name,float x,float y,float w,float h)
    {
        var r=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();
        r.SetParent(parent,false);
        r.anchorMin=new Vector2(x,1-y-h);r.anchorMax=new Vector2(x+w,1-y);
        r.offsetMin=new Vector2(3,3);r.offsetMax=new Vector2(-3,-3);
        return r;
    }

    Text Label(RectTransform rect,string value,int size=19)
    {
        var t=rect.gameObject.AddComponent<Text>();
        t.font=font;t.text=value;t.fontSize=size;t.alignment=TextAnchor.MiddleCenter;
        t.resizeTextForBestFit=true;t.resizeTextMinSize=10;t.resizeTextMaxSize=size;
        t.raycastTarget=false;t.supportRichText=false;
        return t;
    }

    Text LocalizedLabel(RectTransform rect,string key,int size=19)
    {
        var label=Label(rect,"",size);
        LocalizationObject.BindText(label,"Full"+key,"Common");
        return label;
    }

    Button LocalizedButton(Transform parent,string key,float x,float y,float w,float h,Action action,bool primary=false)
    {
        var button=ButtonAt(parent,key,x,y,w,h,action,primary);
        LocalizationObject.BindText(Caption(button),"Full"+key,"Common");
        return button;
    }

    static Text Caption(Button b)=>b.GetComponentInChildren<Text>(true);
    Button ButtonAt(Transform parent,string label,float x,float y,float w,float h,Action action,bool primary=false)
    {
        var rect=Box(parent,label,x,y,w,h);
        var image=rect.gameObject.AddComponent<Image>();
        var b=rect.gameObject.AddComponent<Button>();b.targetGraphic=image;
        var colors=b.colors;
        colors.normalColor=primary?accent:new Color32(68,75,86,255);
        colors.highlightedColor=new Color32(48,129,152,255);
        colors.selectedColor=colors.normalColor;
        colors.pressedColor=panel;colors.disabledColor=primary||label=="<"||label==">"?panel:accent;
        b.colors=colors;
        Label(Box(rect,"Text",0,0,1,1),label);
        b.onClick.AddListener(()=>{if(!Loading.IsRunning)action();});
        return b;
    }

    internal void BuildUI()
    {
        font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        gameObject.AddComponent<Image>().color=new Color32(28,31,36,255);
        LocalizedLabel(Box(transform,"Title",0,0,.25f,.08f),"Title",24);
        LocalizedButton(transform,"Reset",.26f,0,.16f,.08f,()=>outfit.FrameFullBody());
        export=LocalizedButton(transform,"Export",.75f,0,.15f,.08f,Export,true);
        LocalizationObject.Describe(export,"FullExportDescription");
        export.interactable=false;
        LocalizedButton(transform,"Back",.90f,0,.1f,.08f,()=>ScenePageCache.Open("MainScene"));
        var left=Box(transform,"Library",0,.08f,.25f,.92f);
        left.gameObject.AddComponent<Image>().color=panel;
        string[] categories={"Player","Kit","Clothes","Shoes"};
        float width=1f/categories.Length;
        for(int i=0;i<categories.Length;i++){
            int k=i;
            tabs.Add(LocalizedButton(left,categories[i],i*width,0,width,.07f,()=>Show(k)));
        }
        var input=Box(left,"Filter",0,.07f,1,.07f);
        input.gameObject.AddComponent<Image>().color=Color.white;
        search=input.gameObject.AddComponent<InputField>();
        search.textComponent=Label(Box(input,"Query",.02f,0,.96f,1),"");
        search.textComponent.color=Color.black;
        search.textComponent.alignment=TextAnchor.MiddleLeft;
        search.textComponent.resizeTextForBestFit=false;
        var hint=LocalizedLabel(Box(input,"Hint",0,0,1,1),"Search");hint.color=Color.gray;
        search.placeholder=hint;search.onValueChanged.AddListener(Filter);
        load=ButtonAt(left,T("LoadPlayer"),0,.14f,1,.07f,Open,true);
        LocalizationObject.Describe(load,"FullLoadDescription");
        for(int i=0;i<12;i++){
            int k=i;
            rows.Add(ButtonAt(left,"",0,.21f+i*.06f,1,.06f,()=>{
                int index=page*rows.Count+k;
                if(index<results.Count)Loading.Perform(results[index].choose,"LoadingModel");
            }));
        }
        previous=ButtonAt(left,"<",0,.93f,.24f,.07f,()=>Page(page-1));
        counter=Label(Box(left,"Page",.24f,.93f,.52f,.07f),"");
        next=ButtonAt(left,">",.76f,.93f,.24f,.07f,()=>Page(page+1));
        var right=Box(transform,"Selection",.75f,.08f,.25f,.92f);
        right.gameObject.AddComponent<Image>().color=panel;
        string[] modes={"Home","Away","PlayerRole","Keeper"};
        for(int i=0;i<4;i++){
            int k=i;
            variants.Add(LocalizedButton(right,modes[i],(i%2)*.5f,(i/2)*.08f,.5f,.08f,()=>{
                if(catalog==null)return;
                if(k<2)side=k;else role=k-2;
                Loading.Perform(()=>Refresh(),"LoadingModel");
            }));
        }
        BuildAppearance(right);
        status=Label(Box(right,"Info",.04f,.63f,.92f,.22f),"",17);
        status.alignment=TextAnchor.UpperLeft;
        LocalizedLabel(Box(right,"Help",.04f,.86f,.92f,.13f),"Help",16);
        var screen=Box(transform,"Preview",.25f,.08f,.5f,.92f);
        var view=screen.gameObject.AddComponent<PreviewCameraController>();
        view.allowPan=true;view.previewCamera=viewCamera;
        viewCamera.clearFlags=CameraClearFlags.SolidColor;
        viewCamera.backgroundColor=new Color32(91,108,129,255);
        viewCamera.fieldOfView=35;viewCamera.nearClipPlane=.01f;
        var display=new GameObject("DisplayCamera").AddComponent<Camera>();
        SceneManager.MoveGameObjectToScene(display.gameObject,gameObject.scene);
        display.cullingMask=0;
        display.depth=-100;
        display.clearFlags=CameraClearFlags.SolidColor;
        display.backgroundColor=panel;
        var root=new GameObject("ExportModel");
        SceneManager.MoveGameObjectToScene(root,gameObject.scene);
        outfit=root.AddComponent<UniformMakerController>();outfit.enabled=false;
        outfit.modelParent=root.transform;outfit.preview=view;
    }
}
