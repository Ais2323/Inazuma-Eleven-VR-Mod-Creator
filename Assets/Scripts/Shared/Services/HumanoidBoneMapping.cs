using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed class HumanoidBoneMapping : ScriptableObject
{
    [Serializable] public class Rule
    {
        public string human, game;
        public string[] aliases;
    }
    public Rule[] rules;
    static HumanoidBoneMapping cached;
    internal static Rule[] Rules => (cached ? cached : cached = Resources.Load<HumanoidBoneMapping>("HumanoidBoneMapping")).rules;

    static string Clean(string name) => new string(UniformFbxReader.Canonical(name).Where(char.IsLetterOrDigit).ToArray());
    static string Normalize(string name)
    {
        var key = Clean(name);
        foreach (var prefix in new[]{"mixamorig","bip001","bip01","jbip","def"})
            if (key.StartsWith(prefix,StringComparison.Ordinal)) key=key.Substring(prefix.Length);
        return key;
    }

    // Higher scores win. Never choose an arbitrary side or duplicate.
    internal static int Score(string source, Rule rule)
    {
        if (source==rule.game) return 5;
        if (Clean(source)==Clean(rule.game)) return 4;
        var key=Normalize(source);
        if (key==Normalize(rule.human)) return 3;
        return rule.aliases!=null && rule.aliases.Any(a=>Normalize(a)==key) ? 2 : 0;
    }

    internal static void AddRemapButton(GameObject template,Transform content,List<GameObject> rows)
    {
        var row=Instantiate(template,content,false);
        row.name="Rebind";rows.Add(row);row.SetActive(true);
        row.transform.Find("Target").gameObject.SetActive(false);
        var label=row.transform.Find("SourceName").GetComponent<Text>();
        LocalizationObject.BindText(label,"FbxAuto","Common");
        label.resizeTextForBestFit=true;label.resizeTextMinSize=9;label.color=Color.white;
        var button=row.AddComponent<Button>();
        var bg=row.GetComponent<Image>()??row.AddComponent<Image>();
        bg.color=new Color(.1f,.4f,.52f);button.targetGraphic=bg;
        LocalizationObject.Describe(button,"FbxAutoDescription");
        button.onClick.AddListener(()=>{
            foreach(var dropdown in content.GetComponentsInChildren<Dropdown>()){
                if(dropdown.transform.parent==row.transform||!rows.Contains(dropdown.transform.parent.gameObject))continue;
                var name=dropdown.transform.parent.Find("SourceName").GetComponent<Text>().text;
                dropdown.value=ModelTarget(name,dropdown.options.Skip(1).Select(x=>x.text).ToArray())+1;
            }
        });
    }

    internal static void Highlight(Dropdown menu)
    {
        var text=menu.transform.parent.Find("SourceName").GetComponent<Text>();
        var normal=text.color;
        void Colorize(int value)=>text.color=value==0?new Color(1,.43f,.12f):normal;
        Colorize(menu.value);menu.onValueChanged.AddListener(Colorize);
    }

    internal static int ModelTarget(string source,string[] targets)
    {
        int exact=Array.IndexOf(targets,source);
        if(exact>=0) return exact;
        var canonical=UniformFbxReader.Canonical(source);
        var matches=Enumerable.Range(0,targets.Length).Where(i=>UniformFbxReader.Canonical(targets[i])==canonical).ToArray();
        if(matches.Length==1)return matches[0];
        var candidates=Rules.Where(r=>Score(source,r)>0).Select(r=>r.game).Distinct().ToArray();
        if(candidates.Length!=1)return -1;
        string game=candidates[0];
        // Prefer skin joints when mapping a foreign weighted bone.
        int skin=Array.IndexOf(targets,game+"_wgt_1_0");
        return skin>=0?skin:Array.IndexOf(targets,game);
    }
}
