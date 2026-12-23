using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using G4Composition;

// A motion-only editor still previews its source EV effects. Preserve their
// native commands and particle resources rather than baking them as meshes.
internal static class HissatsuSourceEffects {
 internal static byte[] Combine(IReadOnlyList<byte[]> fragments){
  var output=CfgTable.Read(fragments[0],"Authored effect commands");var commands=new List<Command>();
  foreach(var bytes in fragments){var table=CfgTable.Read(bytes,"Authored effect commands");for(int i=0;i<table.Rows.Count;i+=2)commands.Add(new Command{Header=table.Rows[i],Args=table.Rows[i+1]});}
  output.Rows.Clear();foreach(var command in commands.OrderBy(c=>c.Frame).ThenBy(c=>c.Header.Int(2))){output.Rows.Add(command.Header);output.Rows.Add(command.Args);}return output.Write();
 }
 internal static byte[] Visibility(MotionMakerDocument doc,int start,string native){
  // A cut which previously hid the ball must not leave it hidden when a later
  // authored cut adds it back. Restore actor visibility at the actual boundary,
  // independently of whether the inherited slot had a visibility command there.
  string path=Path.Combine(DumpDataManager.CommonPath,"event_cfg/eff/"+native+"_eff.cfg.bin");
  var table=CfgTable.Read(File.ReadAllBytes(path),path);
  var header=table.Rows.First(r=>r.Name=="EVENT_COMMAND_HEADER").Clone();
  var args=table.Rows.First(r=>r.Name=="EVENT_COMMAND_ARGS").Clone();
  var objects=doc.objects.Where(o=>o.kind==MotionObjectKind.Character||o.kind==MotionObjectKind.Ball).ToArray();
  var source=HissatsuEvent.Read(native);
  table.Rows.Clear();int partner=1;
  foreach(var obj in objects){
   int seat=obj.role==MotionCharacterRole.Initiator?0:partner;
   string actor=obj.kind==MotionObjectKind.Ball?"b000001_s00_p<VARIATION>":source.Commands.Where(c=>c.Code==HissatsuEvent.Actor||c.Code==HissatsuEvent.Model).Select(c=>c.Text(0)).FirstOrDefault(a=>a?.StartsWith("c00",StringComparison.Ordinal)==true&&a.Contains("_s"+seat.ToString("D2")+"_"))??"c00<TYPE><NO>_s"+seat.ToString("D2")+"_p<VARIATION>";
   if(obj.kind==MotionObjectKind.Character&&obj.role!=MotionCharacterRole.Initiator)partner++;
   if(obj.kind==MotionObjectKind.Ball){
    // Authored keys use the editor's scene coordinates. The template's ball
    // belongs to the incoming opponent anchor (s90), which offsets these keys
    // a second time. Use the same scene anchor as the authored initiator.
    var attach=header.Clone();attach.Values=new object[]{(long)start,(long)HissatsuEvent.Attach,110L};attach.Types=new byte[]{1,1,1};
    var parent=args.Clone();parent.Values=new object[]{actor,"point_s00","evp01",0f,0f,0f,1L};parent.Types=new byte[]{0,0,0,2,2,2,1};table.Rows.Add(attach);table.Rows.Add(parent);
   }
   var h=header.Clone();h.Values=new object[]{(long)start,(long)HissatsuEvent.Visible,110L};h.Types=new byte[]{1,1,1};
   var a=args.Clone();a.Values=new object[]{actor,1L};a.Types=new byte[]{0,1};table.Rows.Add(h);table.Rows.Add(a);
  }
  return table.Write();
 }
 sealed class Command {internal CfgTable.Row Header,Args;internal uint Code=>Header.UInt(1);internal int Frame=>(int)Header.Int(0);internal string Actor=>Args.Values.Length==0?null:Args.Text(0);}
 internal static byte[] Build(MotionMakerDocument doc,int targetStart){
  if(doc.effectWorkspace||string.IsNullOrEmpty(doc.sourceEvent))return null;
  string directory=Path.Combine(DumpDataManager.CommonPath,"event_cfg");
  var commands=new List<Command>();CfgTable output=null;
  foreach(string relative in new[]{"evt/"+doc.sourceEvent+".cfg.bin","eff/"+doc.sourceEvent+"_eff.cfg.bin"}){
   string path=Path.Combine(directory,relative);if(!File.Exists(path))continue;
   var table=CfgTable.Read(File.ReadAllBytes(path),path);output??=table;CfgTable.Row header=null;
   foreach(var row in table.Rows){if(row.Name=="EVENT_COMMAND_HEADER")header=row;else if(row.Name=="EVENT_COMMAND_ARGS"&&header!=null){commands.Add(new Command{Header=header.Clone(),Args=row.Clone()});header=null;}}
  }
  if(output==null)throw new FileNotFoundException("Missing source effect commands: "+doc.sourceEvent);
  var actors=commands.Where(c=>c.Code==HissatsuEvent.Model||c.Code==HissatsuEvent.Actor).Select(c=>c.Actor)
   .Where(a=>!string.IsNullOrEmpty(a)&&!EffectCatalog.IsMotionActor(a)&&!a.StartsWith("point",StringComparison.OrdinalIgnoreCase)&&a!="EventMap").ToHashSet();
  if(actors.Count==0)return null;
  string ExpandNative(string s)=>s?.Replace("<TYPE>","01").Replace("<NO>","01").Replace("<VARIATION>","00").Replace("<ASSIGN>",doc.assignedModel??"<ASSIGN>").Replace("<CUT>",doc.sourceMotion);
  string prefix="cmn"+G4Runtime.G4TextureParser.Crc32Utf8(doc.sourceEvent+":"+targetStart).ToString("x8")+"_";
  var aliases=actors.OrderBy(a=>a,StringComparer.Ordinal).Select((a,i)=>(actor:ExpandNative(a),name:prefix+i)).ToDictionary(p=>p.actor,p=>p.name);
  string Expand(string s){var value=ExpandNative(s);return value!=null&&aliases.TryGetValue(value,out var alias)?alias:value;}
  var selected=new List<Command>();
  var scoped=commands.Where(c=>actors.Contains(c.Actor)).OrderBy(c=>c.Frame).ToArray();
  selected.AddRange(scoped.Where(c=>c.Code==HissatsuEvent.Model||c.Code==HissatsuEvent.Actor));
  int Relative(Command c)=>MotionTimeEdit.CommandFrame(doc.timeEdits,c.Frame-doc.sourceStart);
  var actions=scoped.Where(c=>c.Code!=HissatsuEvent.Model&&c.Code!=HissatsuEvent.Actor&&c.Frame<doc.sourceEnd);
  selected.AddRange(actions.Where(c=>Relative(c)<0).GroupBy(c=>(c.Actor,c.Code)).Select(g=>g.Last()));
  selected.AddRange(actions.Where(c=>Relative(c)>=0&&Relative(c)<doc.lengthFrames));
  var rows=new List<(int frame,int order,Command command)>();int order=0;
  foreach(var command in selected){
   bool declaration=command.Code==HissatsuEvent.Model||command.Code==HissatsuEvent.Actor;
   int frame=declaration?0:targetStart+Math.Max(0,Relative(command));
   if(!declaration&&frame>=targetStart+doc.lengthFrames)continue;
   command.Header.Values[0]=(long)frame;
   for(int i=0;i<command.Args.Values.Length;i++)if(command.Args.Values[i] is string s)command.Args.Values[i]=Expand(s);
   rows.Add((frame,order++,command));
  }
  var visible=scoped.FirstOrDefault(c=>c.Code==HissatsuEvent.Visible);
  if(visible!=null)foreach(string actor in actors.OrderBy(a=>a,StringComparer.Ordinal)){
   var stop=new Command{Header=visible.Header.Clone(),Args=visible.Args.Clone()};stop.Header.Values[0]=(long)(targetStart+doc.lengthFrames);stop.Args.Values[0]=Expand(actor);stop.Args.Values[1]=0L;rows.Add((targetStart+doc.lengthFrames,order++,stop));
  }
  output.Rows.Clear();foreach(var row in rows.OrderBy(r=>r.frame).ThenBy(r=>r.command.Header.Int(2)).ThenBy(r=>r.order)){output.Rows.Add(row.command.Header);output.Rows.Add(row.command.Args);}
  return output.Write();
 }
}
