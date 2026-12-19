using System;using System.Collections.Generic;using System.Linq;using System.Text.RegularExpressions;

// These are native rig branches, not filename-prefix collections of unrelated meshes.
internal static class EffectAssetGroups {
 internal sealed class Part {internal string Actor,Id,Label;}
 internal sealed class Group {internal string Id,Branch,Kind,Resource;internal int AnchorBone=-1;internal bool Direct,Container;internal Group Parent;internal readonly List<Group> Children=new();internal readonly List<Part> Parts=new();}
 internal static List<Group> Read(HissatsuPreview preview,HissatsuCatalog.Entry entry,HissatsuEvent ev){
  var groups=new List<Group>();foreach(var declaration in EffectCatalog.Objects(entry,ev)){
   if(!preview.MotionActors.TryGetValue(declaration.actor,out var actor))continue;
   var bindings=actor.EffectVisuals.Select(v=>(part:new Part{Actor=declaration.actor,Id=v.Id,Label=v.Label},bone:v.PivotBone>=0?v.PivotBone:(v.BoneIndices??Array.Empty<int>()).DefaultIfEmpty(-1).Last()));
   groups.AddRange(Partition(declaration.actor,actor.ResourcePath,actor.Rig.Names,actor.Rig.Parents,bindings));
  }
  return groups.GroupBy(g=>(g.Resource??"")+"|"+g.Branch+"|"+string.Join(";",g.Parts.Select(p=>p.Id+"/"+p.Label))).Select(g=>g.First()).ToList();
 }
 // The partitioner uses the same rig/binding data for every technique. No
 // technique IDs, resource names or per-move overrides determine boundaries.
 internal static List<Group> Partition(string actor,string resource,string[] names,int[] parents,IEnumerable<(Part part,int bone)> input){
  var bindings=input.ToArray();var groups=new List<Group>();var map=new Dictionary<string,Group>();
  List<int> Chain(int at){var chain=new List<int>();var seen=new HashSet<int>();while(at>=0&&at<names.Length&&seen.Add(at)){chain.Add(at);at=parents[at];}chain.Reverse();return chain;}
  string Path(int node){var chain=Chain(node);return string.Join(" / ",chain.Skip(chain.Count>1?1:0).Select(i=>names[i]));}
  foreach(var binding in bindings){var part=binding.part;var chain=Chain(binding.bone);int level=chain.Count>1?1:0;
   while(level<chain.Count-1&&PlacementHub(names[chain[level]]))level++;
   bool camera=chain.Take(level+1).Any(i=>CameraHub(names[i]));
   if(level<chain.Count-1&&CameraHub(names[chain[level]])&&parents.Any(p=>p==chain[level+1])){level++;camera=true;}
   int branch=chain.Count>0?chain[level]:-1;string name=branch>=0?Path(branch):part.Label;string key=branch>=0?branch.ToString():"visual:"+part.Id;
   if(branch>=0&&level==chain.Count-1&&names[branch].StartsWith("_",StringComparison.Ordinal))key="leaf:"+parents[branch]+"/"+Regex.Replace(names[branch],@"_\d+$","");
   if(!map.TryGetValue(key,out var group)){group=new Group{Id=actor+"|"+key,Branch=name,Kind=Kind(branch>=0?names[branch]:name,part.Label,camera),Resource=resource,Container=branch>=0&&ControlName(names[branch]),AnchorBone=key.StartsWith("leaf:",StringComparison.Ordinal)?parents[branch]:branch};map[key]=group;groups.Add(group);}group.Parts.Add(part);
  }
  var byPart=bindings.ToDictionary(b=>b.part.Id,b=>b.bone);
  void Children(Group parent){
   if(parent.Parts.Count<2||parent.AnchorBone<0||parent.AnchorBone>=names.Length)return;
   int cursor=parent.AnchorBone;var visited=new HashSet<int>();
   while(visited.Add(cursor)){
    var branches=parent.Parts.GroupBy(p=>{var chain=Chain(byPart[p.Id]);int at=chain.IndexOf(cursor);return at>=0&&at+1<chain.Count?chain[at+1]:cursor;}).ToArray();
    // A chain of transform controls does not require a page per control.
    if(branches.Length==1){if(branches[0].Key==cursor)return;cursor=branches[0].Key;continue;}
    foreach(var branch in branches){var parts=branch.ToArray();var child=new Group{Id=parent.Id+"/node:"+branch.Key,Branch=Path(branch.Key),Kind=Kind(names[branch.Key],parts[0].Label,Chain(branch.Key).Any(i=>CameraHub(names[i]))),Resource=resource,AnchorBone=branch.Key,Direct=branch.Key==cursor,Container=ControlName(names[branch.Key]),Parent=parent};child.Parts.AddRange(parts);parent.Children.Add(child);if(branch.Key!=cursor)Children(child);}return;
   }
  }
  void Describe(Group group){if(group.Kind=="Object"&&group.Parts.Any(p=>Regex.IsMatch(p.Label,"dome|shield|barrier",RegexOptions.IgnoreCase)))group.Kind="Shield";foreach(var child in group.Children)Describe(child);}
  foreach(var group in groups){Children(group);Describe(group);}return groups;
 }
 static string Kind(string branch,string label,bool camera){
  if(camera)return "Camera";
  string Match(string text){
   if(Regex.IsMatch(text,"back|background",RegexOptions.IgnoreCase))return "Background";
   if(Regex.IsMatch(text,"wing|wng",RegexOptions.IgnoreCase))return "Wing";
   if(Regex.IsMatch(text,"ball",RegexOptions.IgnoreCase))return "Ball";
   if(Regex.IsMatch(text,"wind",RegexOptions.IgnoreCase))return "Wind";
   if(Regex.IsMatch(text,"trail|(?:catch|fail).*line",RegexOptions.IgnoreCase))return "Trail";
   if(Regex.IsMatch(text,"hand",RegexOptions.IgnoreCase))return "Hand";
   if(Regex.IsMatch(text,"shougeki|hitPos|impact|KeeperHit",RegexOptions.IgnoreCase))return "Impact";
   if(Regex.IsMatch(text,"uzu|vortex",RegexOptions.IgnoreCase))return "Vortex";
   if(Regex.IsMatch(text,"aura",RegexOptions.IgnoreCase))return "Aura";
   if(Regex.IsMatch(text,"smoke",RegexOptions.IgnoreCase))return "Smoke";
   return null;
  }return Match(branch)??Match(label)??"Object";
 }
 static bool CameraHub(string name)=>Regex.IsMatch(name,@"^(cam|camera)(_|$)",RegexOptions.IgnoreCase);
 static readonly HashSet<string> GenericWords=new(){"all","global","root","main","world","offset","transform","position","pos","translation","translate","rotation","rot","scale","scl","center","centre","control","controller","ctrl","location","locator","loc","output","eff","effect","chara","character","player","actor","keeper"};
 static string[] ControlWords(string name)=>Regex.Split(Regex.Replace(name,@"([a-z])([A-Z])","$1_$2").ToLowerInvariant(),@"[^a-z]+").Where(w=>w.Length>0).ToArray();
 static bool ControlName(string name)=>ControlWords(name).All(GenericWords.Contains);
 static bool PlacementHub(string name){
  // Normalize naming syntax, including ALL_POS, allPos, root_loc_01, etc.
  // Only generic coordinate/role words are discarded. A semantic control
  // such as ball_pos, back_black or ring_set remains a selectable unit.
  var words=ControlWords(name);return words.Length>0&&words.All(GenericWords.Contains)&&words.Any(w=>w=="all"||w=="global"||w=="root"||w=="main"||w=="world"||w=="offset"||w=="transform"||w=="position"||w=="pos"||w=="translation"||w=="location"||w=="loc");
 }
}
