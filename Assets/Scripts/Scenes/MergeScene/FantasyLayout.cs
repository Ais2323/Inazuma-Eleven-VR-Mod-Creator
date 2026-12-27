using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

// Convert the maker's generated records, never arbitrary user-authored TOML.
internal static class FantasyLayout
{
    static string Q(string value) => JsonConvert.ToString(value);
    static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, text, new UTF8Encoding(false));
    }

    static string ConvertRecords(string text, string path, string id)
    {
        string s = Regex.Replace(text.Replace("\r\n", "\n"), @"(?m)^schema = \d+\n", "");
        if (s.StartsWith("type = \"VRFW.Animation\"")) {
            s = s.Replace("[[camera]]", "[[VRFW.AnimationCamera]]").Replace("[[script]]", "[[VRFW.AnimationScript]]");
            s = Regex.Replace(s, @"(?m)^id = ", "game_id = ");
            s = Regex.Replace(s, @"(?m)^\[\[event\]\]\nname = ", "[[add]]\nid = ");
            var bases = new StringBuilder();
            var sources = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            s = Regex.Replace(s, "(?m)^from = \"(ev\\w+)\"", m => {
                var key = "source_" + m.Groups[1].Value;
                if (sources.Add(key)) bases.Append("\n[[VRFW.AnimationEventName]]\nid = " + Q(key) + "\nevent = " + Q(m.Groups[1].Value) + "\n");
                return "base = " + Q(id+"."+key);
            });
            return s + bases;
        }
        if (s.StartsWith("type = \"VRFW.Look\""))
            return s.Replace("[[clothes]]","[[VRFW.LookClothes]]").Replace("[[gloves]]","[[VRFW.LookGloves]]");
        if (s.StartsWith("type = \"VRFW.Image\"")) {
            string atlas = Regex.Match(s,@"(?m)^atlas = .+").Value;
            return s.Replace("[[texture]]\n"+atlas+"\nname = ","[[VRFW.ImageTexture]]\nid = ")
                .Replace("type = \"VRFW.Image\"","type = \"VRFW.Image\"\n"+atlas);
        }
        if (s.StartsWith("type = \"VRFW.Shop\"")) return s.Replace("\ntarget = ","\nid = ");
        if (s.StartsWith("type = \"VRFW.Character\"")) {
            s = s.Replace("default_lang = \"en\"\n","").Replace("[[character]]\nname = ", "[[add]]\nid = ")
                .Replace("[character.", "[add.").Replace("based_on = ", "template = ").Replace("[add.base]", "[add.base_row]");
            s = Regex.Replace(s, "(?m)^\\[\\[add\\]\\]\\nid = (\"c\\d+\")", "[[add]]\nid = $1\nrow = $1");
            s = Regex.Replace(s, @"(?m)^\[add\.text\.[^\]]+\]\n(?:[a-z]+ = .*\n?)*", "");
        }
        if (s.StartsWith("type = \"VRFW.Hissatsu\"")) {
            s = s.Replace("[[technique]]\nname = ", "[[add]]\nid = ").Replace("[technique.", "[add.");
        }
        if (s.StartsWith("type = \"VRFW.Effect\""))
            return s.Replace("[[event_command]]","[[VRFW.EffectEventCommand]]").Replace("[[event_effect]]","[[VRFW.EffectEventEffect]]");
        if (s.StartsWith("type = \"VRFW.Sound\""))
            return s.Replace("[[bank]]\nname = ", "[[VRFW.SoundBank]]\nname = ").Replace("[[sfx]]\nadd = ", "[[add]]\nkind = \"sfx\"\nid = ");
        if (s.StartsWith("type = \"VRFW.Game.Table\"")) {
            string table = path.Substring("content/base_tables/".Length);
            s = s.Replace("type = \"VRFW.Game.Table\"", "type = \"VRFW.Game.Table\"\ngame_path = " + Q(Path.ChangeExtension(table,null)));
            return s.Replace("[[keyed]]","[[VRFW.Game.TableKeyed]]").Replace("[[keyed.","[[VRFW.Game.TableKeyed.").Replace("[[list]]\nname = ","[[VRFW.Game.TableList]]\nid = ");
        }
        if (s.StartsWith("type = \"VRFW.Game.Text\"")) {
            if (!s.Contains("\ntable = ")) s = s.Replace("type = \"VRFW.Game.Text\"", "type = \"VRFW.Game.Text\"\ntable = "+Q(Path.GetFileNameWithoutExtension(path)));
            s = s.Replace("[[row]]", "[[add]]");
            s = Regex.Replace(s, @"(?m)^(?:(?!id )[a-z]{2}(?:_han[st])? = .*\n?)+", m => "text = { " + string.Join(", ",m.Value.Trim().Split('\n')) + " }\n");
        }
        return s;
    }

    internal static void Build(string stage, string dst, string id)
    {
        string Read(string file) => File.ReadAllText(Path.Combine(stage,file));
        void Put(string file,string text) => Write(Path.Combine(dst,file),text);
        void Copy(string src,string target) {
            string file=Path.Combine(dst,target);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.Copy(Path.Combine(stage,src),file);
        }
        string manifest = Read("mod.toml").Replace("\r\n","\n");
        manifest = Regex.Replace(manifest,@"(?m)^(loader_min|prefix|folder|requires|optional|loader_modules|lua_roots) = .*\n?", "");
        Put("mod.toml",manifest + "\nvrfw = \"0.4.10\"\nformat = 1\n[dependencies]\nVRFW = \">=0.4.10\"\nVictoryRoadDeluxe = { version = \">=0.4.0\", optional = true }\nInazumaFantasy = { version = \">=0.4.0\", optional = true }\n");
        var files = Directory.GetFiles(stage, "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(dst + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Substring(stage.Length + 1).Replace('\\', '/'))
            .OrderBy(f => f, StringComparer.Ordinal).ToArray();
        string section = Directory.GetDirectories(Path.Combine(dst,"Content/Series")).Select(Path.GetFileName).Single();
        var overlay = new StringBuilder("type = \"VRFW.Game.File\"\n");
        foreach (var path in files) {
            if (path == "mod.toml" || path=="scripts/scripts.toml") continue;
            if (path.StartsWith("scripts/")) { Copy(path,"Features/Maker/Scripts/"+Path.GetFileName(path)); continue; }
            if (path.StartsWith("assets/lua/")) { Copy(path,"Features/Maker/Patches/"+path.Substring(11)); continue; }
            if (path.StartsWith("assets/")) {
                if(path.StartsWith("assets/anims/")) Copy(path,"Content/anims/"+path);
                else if(path.StartsWith("assets/audio/")) Copy(path,"Content/sounds/"+path);
                else Copy(path,"Content/"+path);
                continue;
            }
            if (path.StartsWith("Framework/")) { Copy(path,path); continue; }
            if (path.StartsWith("content/models/")) {
                if(path.EndsWith(".toml")) {
                    string model=Path.GetFileNameWithoutExtension(path);
                    string dir="Content/Characters/Series/"+section+"/"+model+"/Model/";
                    Put(dir+"model.toml","type = \"VRFW.Model\"\n[[add]]\nid = "+Q(model)+"\nformat = \"native\"\nkind = \"character\"\n"+Regex.Match(Read(path),@"(?m)^game_path = .*").Value+"\n");
                    // Native models keep the common mesh and DX11 textures beside model.toml.
                    string source = Path.ChangeExtension(path, null) + "/";
                    var modelFiles = files.Where(f => f.StartsWith(source, StringComparison.Ordinal)).ToArray();
                    if (modelFiles.Length == 0) throw new InvalidDataException("Missing model files: " + model);
                    foreach (var f in modelFiles) Copy(f, dir + Path.GetFileName(f));
                }
                continue;
            }
            if (path.StartsWith("content/telops/")) continue;
            string target = "Content/"+(path.StartsWith("content/") ? path.Substring(8) : path);
            if (path.StartsWith("content/characters/")) target = "Content/Characters/"+Path.GetFileName(path);
            if (path.EndsWith(".toml")) Put(target,ConvertRecords(Read(path),path,id));
            else Copy(path,target);
        }
        foreach (string top in files.Where(p=>p.StartsWith("assets/")).Select(p=>p.Split('/')[1]).Distinct()
            .Where(name=>name!="lua" && name!="anims" && name!="audio"))
            if (Directory.Exists(Path.Combine(stage,"assets",top))) overlay.Append("\n[[add]]\nfolder = \"assets/"+top+"\"\ngame_path = \""+top+"\"\n");
        Put("Content/assets.toml",overlay.ToString());
        foreach(var group in files.Where(p=>p.StartsWith("content/telops/")&&p.EndsWith(".toml")).GroupBy(Path.GetFileNameWithoutExtension)) {
            var s = new StringBuilder("type = \"VRFW.Telop\"\n[[add]]\nid = "+Q(group.Key)+"\n");
            s.Append(Regex.Replace(Read(group.First()),@"(?m)^(type|schema|image) = .*\n?",""));
            s.Append("\nimage = {\n");
            foreach(string path in group) {
                string image = Path.ChangeExtension(path,"png");
                Copy(image,"Content/"+image.Substring(8));
                s.Append(path.Split('/')[2]+" = "+Q(image.Substring("content/telops/".Length))+",\n");
            }
            Put("Content/telops/"+group.Key+".toml",s+"}\n");
        }
    }
}
