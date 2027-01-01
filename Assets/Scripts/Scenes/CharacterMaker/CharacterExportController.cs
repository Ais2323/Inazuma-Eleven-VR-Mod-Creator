using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SFB;
using UnityEngine;
using UnityEngine.UI;


public sealed class CharacterExportController : BaseUIController
{
    public Camera viewCamera;
    [SerializeField] UniformMakerController outfit;
    CharacterExportCatalog catalog;
    UniformMakerDocument kit;
    UniformCatalog.ModelOption clothes;
    string player, kitName, id;
    int tab, page, uniform, side, role;
    uint? shoes;
    [SerializeField] InputField search;
    [SerializeField] Button previous, next, load, export;
    [SerializeField] Text status, counter;
    [SerializeField] Button[] bodies=new Button[8];
    [SerializeField] Slider[] rgb=new Slider[3];
    [SerializeField] Text[] values=new Text[3];
    [SerializeField] Image swatch;
    [SerializeField] List<Button> tabs = new(), variants = new(), rows = new();
    readonly List<(string label,Action choose)> options = new(), results = new();

    [SerializeField] Button resetView, back, defaultBody;

    static string T(string key) => LocalizationManager.GetText("Full"+key);

    string displayLanguage;
    bool loadedPlayer;

    protected override void Start()
    {
        BindUI();
        displayLanguage=LocalizationManager.NowLoc;
        base.Start();
        Loading.Perform(Initialize,"LoadingInitialize");
    }

    public override void UpdateLocalization()
    {
        if(displayLanguage==LocalizationManager.NowLoc || catalog==null || id==null)return;
        displayLanguage=LocalizationManager.NowLoc;
        Caption(load).text=T(tab==0?"LoadPlayer":"LoadKit");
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

    static Text Caption(Button b) => b.GetComponentInChildren<Text>(true);

    void BindUI()
    {
        void Bind(Button button, Action action)
        {
            button.onClick.AddListener(() => { if (!Loading.IsRunning) action(); });
        }
        void BindList(IList<Button> buttons, Action<int> action)
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                int index = i;
                Bind(buttons[i], () => action(index));
            }
        }
        Bind(resetView, () => outfit.FrameFullBody());
        Bind(export, Export);
        Bind(back, () => ScenePageCache.Open("MainScene"));
        Bind(load, Open);
        Bind(previous, () => Page(page - 1));
        Bind(next, () => Page(page + 1));
        Bind(defaultBody, () => Loading.Perform(() => ChangeBody(0), "LoadingModel"));
        search.onValueChanged.AddListener(Filter);
        BindList(tabs, index => Show(index));
        BindList(rows, row => {
            int index = page * rows.Count + row;
            if (index < results.Count) Loading.Perform(results[index].choose, "LoadingModel");
        });
        BindList(variants, index => {
            if (catalog == null) return;
            if (index < 2) side = index;
            else role = index - 2;
            Loading.Perform(() => Refresh(), "LoadingModel");
        });
        BindList(bodies, index => Loading.Perform(() => ChangeBody(index + 1), "LoadingModel"));
        foreach (var slider in rgb)
            slider.onValueChanged.AddListener(_ => {
                if (id == null) return;
                UpdateSwatch();
                catalog.Skin = swatch.color;
                outfit.SetFullBodySkin(catalog.Skin);
            });
    }
}
