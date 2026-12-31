using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using G4Runtime;

// Keep discrete native face/mesh channels out of the framework's float resampler,
// and replace inherited point animation / omitted ball resets on authored cuts.
// Full source cuts are the only intervals currently supported by the editor.
internal sealed class HissatsuNativeTracks
{
    readonly List<string> events=new();
    static string Q(string s)=>Newtonsoft.Json.JsonConvert.ToString(s);
    static IEnumerable<string> Packages(HissatsuEvent ev,string cut)
    {
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string pattern){
            if(string.IsNullOrEmpty(pattern)||!pattern.EndsWith(".g4pk",StringComparison.OrdinalIgnoreCase))return;
            pattern=System.Text.RegularExpressions.Regex.Replace(pattern,@"<[^>]+>","*");
            string full=HissatsuEvent.Resolve(pattern),dir=Path.GetDirectoryName(full);
            if(Directory.Exists(dir))foreach(var p in Directory.GetFiles(dir,Path.GetFileName(full)))paths.Add(p);
        }
        Add(Path.Combine(ev.Directory,ev.Name+"_*_"+cut+".g4pk"));
        foreach(var command in ev.Commands){
            if(command.Code==HissatsuEvent.Motion&&command.Text(1)==cut)Add(command.Text(5)?.Replace("<CUT>",cut));
            if(command.Code==0xD552FA5D&&command.Text(3)==cut)Add(command.Text(1)?.Replace("<CUT>",cut));
        }
        return paths.OrderBy(p=>p,StringComparer.Ordinal);
    }
    // VRFW's generated cut timeline starts at 1000. Shift key indices once on
    // export, preserving shared keys, duplicate step frames and alignment bytes.
    internal static void PlaceBank(byte[] bytes,int start)
    {
        var b=new G4ModelParser.Binary(bytes,"Technique track");
        int h=b.U16(4),shift=b.U8(54);
        if(b.U16(32)!=1||shift>4)throw new InvalidDataException("Invalid technique track layout.");
        int delta=checked(1000+start-b.U16(h));
        if(delta==0)return;
        void Shift(int at){
            int value=checked(b.U16(at)+delta);
            if((uint)value>ushort.MaxValue)throw new InvalidDataException("Technique track exceeds the native frame range.");
            bytes[at]=(byte)(value&255);bytes[at+1]=(byte)(value>>8);
        }
        Shift(h);Shift(h+2);
        int infos=h+(b.U16(36)<<shift)*4,channels=h+(b.U16(38)<<shift)*4;
        int keys=h+(b.U16(48)<<(shift*2))*4;
        int first=b.U16(h+4)+(b.U8(h+10)<<16);
        var visited=new HashSet<int>();
        for(int i=first;i<first+b.U16(h+6);i++){
            int info=infos+i*8;
            int channel=b.U16(info+2)+(b.U8(info+5)<<16);
            for(int j=0;j<b.U8(info+4);j++){
                int c=checked(channels+(channel+j)*20);
                int index=b.Int(c+8),count=b.Int(c+16);
                for(int k=0;k<count;k++){
                    int at=checked(keys+(index+k)*2);
                    if(visited.Add(at))Shift(at);
                }
            }
        }
    }
    // One binary resource per animation. Lua only references byte ranges, never
    // a text encoding of every frame. The loader builds the destination later.
    internal void Add(string root,string resource,string skill,string field,HissatsuClipSequence sequence,string native,HissatsuAuthoredExport authored,string local,int ownSeats=0,int clones=0)
    {
        // Keep a single bank intact, but never load an entire multi-cut sequence
        // into the VRFW Lua heap alongside the generated package.
        const int chunkLimit=192*1024;
        string relative="data/common/event/cm_tracks/"+resource;
        using var data=new MemoryStream();
        int chunk=0;
        void FlushChunk(){
            if(data.Length==0)return;
            string dest=Path.Combine(root,relative+"_"+chunk+".bin");
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            using(var file=File.Create(dest))data.WriteTo(file);
            data.SetLength(0);
            chunk++;
        }
        string Store(byte[] bytes){
            if(data.Length+bytes.Length>chunkLimit)FlushChunk();
            long offset=data.Position;
            data.Write(bytes,0,bytes.Length);
            return "{"+(offset+1)+","+data.Position+","+chunk+"}";
        }
        string Bank(byte[] bytes,int start){
            PlaceBank(bytes,start);
            return Store(bytes);
        }
        var packs=new List<string>();var spans=new List<string>();var effects=new List<byte[]>();int timeline=0;
        for(int i=0;i<sequence.clips.Count;i++){
            var clip=sequence.clips[i];
            int start=timeline;timeline+=UnityEngine.Mathf.RoundToInt(clip.Duration*60);
            string output="c"+((i+1)*10).ToString("D4");
            if(clip.IsAuthored||clip.hasEffects){
                // VRFW imports character/ball GLB channels, but retains the
                // slot's point rigs. Neutralize those generated banks too;
                // otherwise an inherited Ex offset moves the whole authored
                // scene (including its camera) a second time.
                var doc=clip.hasEffects?clip.effects.motion:clip.authoredMotion;
                if(ownSeats>0||doc.objects.Any(o=>MotionBallSource.Needed(doc,o))){doc=doc.Copy();HissatsuAuthoredExport.PrepareCast(doc,ownSeats,clones);}
                foreach(var actor in authored.TakeActorBanks(local,output)){
                    var sections=actor.Value.Select(pair=>pair.Key+"="+Bank(pair.Value,start));
                    packs.Add("{actor="+Q(actor.Key)+",cut="+Q(output)+",banks={"+string.Join(",",sections)+"}}");
                }
                effects.Add(HissatsuSourceEffects.Visibility(doc,start,native));
                var fragment=clip.hasEffects?null:HissatsuSourceEffects.Build(doc,start);
                if(fragment!=null)effects.Add(fragment);
                spans.Add("{first="+start+",last="+timeline+",chars="+doc.objects.Count(o=>o.kind==MotionObjectKind.Character)+"}");
                foreach(var ball in doc.objects.Where(o=>o.kind==MotionObjectKind.Ball)){
                    string actorName=string.IsNullOrEmpty(ball.sourceActor)?"b000001_s00_p00":ball.sourceActor;
                    var bank=HissatsuMotionGlb.BallBank(ball,doc.lengthFrames,output);
                    var visibility=HissatsuMotionGlb.BallVisibility(doc.lengthFrames,output);
                    packs.Add("{actor="+Q(actorName)+",cut="+Q(output)+",banks={G4MT="+Bank(bank,start)+",G4VS="+Bank(visibility,start)+"}}");
                }
                foreach(string actorName in MotionCast.Anchors(doc)){
                    string kind=actorName=="point_eff"?"point_eff":"point";
                    var actor=HissatsuActor.Resource(actorName,"event/ev_point/"+kind+"/"+kind+".g4sk",null);
                    try{
                        var rest=actor.RestLocalPose();var tracks=new List<G4AnimationBank.Track>();
                        for(int bone=0;bone<rest.Length;bone++){
                            var pose=rest[bone];var track=new G4AnimationBank.Track{Target=actor.Rig.Hashes[bone]};
                            G4AnimationBank.Curve Constant(int type,UnityEngine.Vector4 value)=>new(){Type=type,Frames=new ushort[]{0},Values=new[]{value}};
                            for(int axis=0;axis<3;axis++){int a=axis;track.Curves.Add(Constant(1+a,new UnityEngine.Vector4(pose.scale[a],0,0,0)));track.Curves.Add(Constant(10+a,new UnityEngine.Vector4(pose.position[a]*(a==2?-1:1),0,0,0)));}
                            var q=pose.rotation;track.Curves.Add(Constant(9,new UnityEngine.Vector4(-q.x,-q.y,q.z,q.w)));
                            if(actorName=="point_eff"&&(actor.Rig.Names[bone]=="eff_cam"||actor.Rig.Names[bone]=="eff_int")){
                                // These are camera eye/target locators, not neutral
                                // actor placement anchors. The engine's event
                                // camera can follow them instead of G4CM position.
                                bool target=actor.Rig.Names[bone]=="eff_int";var camera=doc.objects.First(o=>o.kind==MotionObjectKind.Camera);
                                track.Curves.RemoveAll(c=>c.Type>=10&&c.Type<=12);
                                for(int axis=0;axis<3;axis++){int a=axis;track.Curves.Add(HissatsuEffectAssets.Curve(10+a,doc.lengthFrames,f=>{
                                    var key=camera.Pose("",f);var position=target?key.position+key.rotation*UnityEngine.Vector3.forward:key.position;
                                    return new UnityEngine.Vector4(position[a]*(a==2?-1:1),0,0,0);
                                }));}
                            }
                            tracks.Add(track);
                        }
                        var bytes=HissatsuAnimationWriter.Bank("G4MT",output,doc.lengthFrames,tracks);
                        packs.Add("{actor="+Q(actorName)+",cut="+Q(output)+",banks={G4MT="+Bank(bytes,start)+"}}");
                    }finally{CharacterManager.DestroyRuntimeObject(actor.Root);}
                }
                continue;
            }
            var ev=HissatsuEvent.Read(clip.EventFor(native));
            foreach(string path in Packages(ev,clip.motion)){
                var blocks=G4AnimationBank.Package(File.ReadAllBytes(path),path);var banks=new List<string>();
                foreach(string kind in new[]{"G4MA","G4VS","G4TP"}){
                    if(!blocks.TryGetValue(kind,out var bytes))continue;
                    var bank=G4AnimationBank.Read(bytes,path+"/"+kind);
                    if(bank.Clips.Count!=1||bank.Clips[0].Name!=clip.motion)
                        throw new InvalidDataException("Native side bank must contain its full source cut: "+path+"/"+kind);
                    bytes=(byte[])bytes.Clone();
                    // All generated cut names have the same length. Keep keys,
                    // codecs, integer values and duplicate step keys byte-exact.
                    var b=new G4ModelParser.Binary(bytes,path);int header=b.U16(4);
                    int hashes=header+b.U16(0x2a)*4,names=header+b.U16(0x2e)*4;
                    int keys=header+(b.U16(0x30)<<(b.U8(0x36)*2))*4;
                    Buffer.BlockCopy(BitConverter.GetBytes(G4TextureParser.Crc32(output)),0,bytes,hashes,4);
                    var old=Encoding.ASCII.GetBytes(clip.motion);var replacement=Encoding.ASCII.GetBytes(output);bool renamed=false;
                    for(int at=names;at+old.Length<keys;at++){
                        if(bytes[at+old.Length]!=0||!old.SequenceEqual(bytes.Skip(at).Take(old.Length)))continue;
                        Buffer.BlockCopy(replacement,0,bytes,at,replacement.Length);renamed=true;break;
                    }
                    if(!renamed)throw new InvalidDataException("Missing side-bank clip name: "+path);
                    banks.Add(kind+"="+Bank(bytes,start));
                }
                if(banks.Count==0)continue;
                string name=Path.GetFileNameWithoutExtension(path);
                var match=System.Text.RegularExpressions.Regex.Match(name,@"^ev\d+_\d+(?:_\d+)?_(.+)_c\d{4}$");
                if(!match.Success)throw new InvalidDataException("Unknown native animation pack name: "+path);
                string actor=match.Groups[1].Value;
                packs.Add("{actor="+Q(actor)+",cut="+Q(output)+",banks={"+string.Join(",",banks)+"}}");
            }
        }
        if(packs.Count==0&&effects.Count==0)return;
        string effect="nil",marker="nil";
        if(effects.Count>0){
            var fragment=HissatsuSourceEffects.Combine(effects);
            effect=Store(fragment);
            uint digest=5381;
            foreach(byte value in fragment)digest=unchecked(digest*33+value);
            marker=Q("CharMakerSourceEffects_"+digest.ToString("x8"));
        }
        FlushChunk();
        events.Add("{seats="+ownSeats+",clones="+clones+",skill="+Q(skill)+",field="+Q(field)+",file="+Q(relative)+",effect="+effect+",marker="+marker+",spans={"+string.Join(",",spans)+"},packs={\n"+string.Join(",\n",packs)+"\n}}");
    }
    internal void Write(string root,string mod,List<string> voiceFilters)
    {
        if(events.Count==0&&voiceFilters.Count==0)return;
        string dir=Directory.CreateDirectory(Path.Combine(root,"scripts")).FullName;
        var script=new StringBuilder();
        if(voiceFilters.Count>0)
            script.Append("do\nlocal events={").Append(string.Join(",\n",voiceFilters)).Append("}\n").Append(HissatsuAudioExport.VoiceFilter).Append("\nend\n");
        if(events.Count>0)
            script.Append("local owner=").Append(Q(mod)).Append("\nlocal events={\n").Append(string.Join(",\n",events)).Append("\n}\n").Append(Runtime);
        File.WriteAllText(Path.Combine(dir,"hissatsumaker.lua"),script.ToString(),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir,"scripts.toml"),"type = \"VRFW.Script\"\nschema = 1\n\n[[script]]\nfile = \"hissatsumaker.lua\"\nbudget = 5000000\n",new UTF8Encoding(false));
    }
    internal const string Runtime=@"
local info,warn=VRFW.logger('hissatsumaker')
local jobs=VRFW.job
local sliced=jobs and jobs.start and jobs.step
local function step() if sliced then jobs.step() end end
local function u16(s,p)
  local a,b=s:byte(p+1,p+2); assert(b,'truncated u16'); return a+b*256
end
local function u32(s,p)
  local a,b,c,d=s:byte(p+1,p+4); assert(d,'truncated u32'); return a+b*256+c*65536+d*16777216
end
local function le(n,w)
  local s={}; for i=1,w do s[i]=string.char(n%256); n=math.floor(n/256) end; return table.concat(s)
end
local function put(s,p,v) return s:sub(1,p)..v..s:sub(p+#v+1) end
local function blocks(s)
  assert(s:sub(1,4)=='G4PK','not a G4PK')
  local t,n=u16(s,4),u32(s,32); assert(n>0 and n<256 and t+n*8<=#s,'invalid package table')
  local out={}
  for i=0,n-1 do
    local at,size=t+u32(s,t+i*4)*4,u32(s,t+(n+i)*4)
    assert(size>=4 and at+size<=#s,'invalid package block')
    out[s:sub(at+1,at+4)]={at=at,size=size,index=i}
  end
  return out,t,n
end
local function add_sections(bytes,missing)
  local bs,t,n=blocks(bytes)
  local names=t+u16(bytes,42)*4;local records={};local motion_name
  for i=0,n-1 do
    local at=names+u16(bytes,names+i*2)+1;local last=bytes:find(string.char(0),at,true)
    assert(last,'unterminated package entry name')
    local name=bytes:sub(at,last-1);local section
    for _,b in pairs(bs) do if b.index==i then section=b;break end end
    assert(section,'missing package entry')
    local data=bytes:sub(section.at+1,section.at+section.size)
    records[#records+1]={name=name,data=data};if data:sub(1,4)=='G4MT' then motion_name=name end
  end
  assert(motion_name,'missing motion bank for new side section')
  for _,item in ipairs(missing) do records[#records+1]={name=motion_name:gsub('%.[^.]+$','.'..item.kind:lower()),data=item.data} end
  n=#records
  local pieces={bytes:sub(1,t),string.rep(string.char(0),n*8)};local length=t+n*8
  local function add(s) pieces[#pieces+1]=s;length=length+#s end
  local function align(a) add(string.rep(string.char(0),(a-length%a)%a)) end
  local hashes=length;for _,r in ipairs(records) do r.hash=VRFW.ids.unsigned(VRFW.crc32(r.name));add(le(r.hash,4)) end
  local order={};for i=1,n do order[i]=i end;table.sort(order,function(a,b)return records[a].hash<records[b].hash end)
  local lookup=length;for _,i in ipairs(order) do add(le(i-1,2)) end
  align(4);names=length;local offsets={};local name_bytes={};local offset=math.floor((n*2+3)/4)*4
  for _,r in ipairs(records) do assert(offset<65536,'package name offset overflow');offsets[#offsets+1]=le(offset,2);name_bytes[#name_bytes+1]=r.name..string.char(0);offset=offset+#r.name+1 end
  add(table.concat(offsets));align(4);add(table.concat(name_bytes))
  local starts,sizes={},{}
  for _,r in ipairs(records) do align(64);starts[#starts+1]=le((length-t)/4,4);sizes[#sizes+1]=le(#r.data,4);add(r.data) end
  local result=table.concat(pieces)
  result=put(result,t,table.concat(starts)..table.concat(sizes))
  result=put(put(result,12,le(length-t,4)),32,le(n,4))
  result=put(result,36,le(n,2)..le((hashes-t)/4,2)..le((lookup-t)/4,2)..le((names-t)/4,2))
  blocks(result);return result
end
local function read_track(prefix,range)
  local path=prefix..'_'..range[3]..'.bin'
  local data=assert(VRFW.files.game_read(path),'missing technique tracks: '..path)
  assert(#data>=range[2],'truncated technique tracks: '..path)
  return data:sub(range[1],range[2])
end
local function patch(bytes,replacements,prefix)
  local bs,t,n=blocks(bytes);local added,missing={},{};local length=#bytes
  local header=bytes:sub(1,t+n*8)
  for _,kind in ipairs({'G4MT','G4MA','G4VS','G4TP'}) do
    local range,b=replacements[kind],bs[kind]
    if range then
      -- Authored face tracks follow the actor motion even if the template
      -- material bank has its own interval.
      local interval=(kind=='G4MA' and replacements.G4MT and bs.G4MT) or b or bs.G4MT
      assert(interval,'missing bank interval')
      local native=read_track(prefix,range)
      assert(native:sub(1,4)==kind,'invalid technique bank')
      local h,th=u16(native,4),interval.at+u16(bytes,interval.at+4)
      assert(u32(native,h)==u32(bytes,th),'unexpected generated cut interval')
      if not b then
        missing[#missing+1]={kind=kind,data=native}
      elseif #native~=b.size or native~=bytes:sub(b.at+1,b.at+b.size) then
        local pad=(64-length%64)%64
        added[#added+1]=string.rep(string.char(0),pad)
        added[#added+1]=native
        length=length+pad
        header=put(header,t+b.index*4,le((length-t)/4,4))
        header=put(header,t+(n+b.index)*4,le(#native,4))
        length=length+#native
      end
    end
  end
  if #added==0 and #missing==0 then return bytes end
  if #added>0 then
    header=put(header,12,le(length-t,4))
    bytes=header..bytes:sub(#header+1)..table.concat(added)
  end
  if #missing>0 then bytes=add_sections(bytes,missing) end
  blocks(bytes);return bytes
end
local function visible_actors(bytes,spans)
  local strings=u32(bytes,4)
  local function parse()
    local width=4 -- merge_effects already validates the 32-bit event layout
    local cursor,frame,command=16,0,0;local positions={}
    for row=1,u32(bytes,0) do
      if row%128==0 then step() end
      assert(cursor+5<=strings,'truncated cfg row')
      local hash,n=u32(bytes,cursor),bytes:byte(cursor+5);local types=cursor+5
      cursor=math.floor((types+math.floor((n+3)/4)+3)/4)*4
      assert(cursor+n*width<=strings,'invalid cfg width')
      if hash==0x724243f8 then frame=u32(bytes,cursor);command=u32(bytes,cursor+width)
      elseif hash==0x2f2a5b39 and ((command==0xafe3804d and n>=2 and u32(bytes,cursor+width)==0) or (command==0xc3fb5cc5 and n>=3 and u32(bytes,cursor+width*2)==0)) then
        local at=strings+u32(bytes,cursor)+1;local ending=bytes:find(string.char(0),at,true)
        assert(ending,'unterminated actor');local actor=bytes:sub(at,ending-1)
        local seat=actor:match('^c00.-_s(%d%d)_')
        if seat then for _,span in ipairs(spans) do
          -- The native jelly-body status also hides the regular character
          -- through its material alpha, independently of actor visibility.
          -- End that inherited status instead of starting it on authored cuts.
          if frame>=span.first and frame<span.last and tonumber(seat)<span.chars then positions[#positions+1]=cursor+width*(command==0xc3fb5cc5 and 2 or 1);break end
        end end
      end
      cursor=cursor+n*width
    end
    assert(cursor<=strings and strings-cursor<16,'invalid cfg rows')
    return positions
  end
  local positions=parse()
  if #positions==0 then return bytes end
  local pieces,at={},1
  for _,p in ipairs(positions) do pieces[#pieces+1]=bytes:sub(at,p);pieces[#pieces+1]=le(1,4);at=p+5 end
  pieces[#pieces+1]=bytes:sub(at);return table.concat(pieces)
end
-- Merge only this generated event's source-effect commands. The source
-- model/particle files stay native; no shared resource is rewritten.
local function event_counts(bytes)
  local rows,strings,length=u32(bytes,0),u32(bytes,4),u32(bytes,8)
  assert(rows>=1 and rows%2==1 and u32(bytes,16)==0xee85f6ad,'invalid counted event command list')
  assert(bytes:byte(21)==1 and bytes:byte(22)==1,'invalid event command-count row')
  assert(strings+length<=#bytes,'invalid event string pool')
  local _,count=bytes:sub(strings+1,strings+length):gsub('%z','')
  bytes=put(bytes,12,le(count,4))
  return put(bytes,24,le((rows-1)/2,4))
end
local function merge_effects(target,fragment,marker)
  marker=marker..string.char(0)
  if target:find(marker,1,true) then return event_counts(target) end
  local function parse(bytes,offset)
    local count,strings,length=u32(bytes,0),u32(bytes,4),u32(bytes,8)
    local cursor,groups,prefix,tail=16,{},'', ''
    for row=1,count do
      if row%128==0 then step() end
      local begin=cursor;local hash,n=u32(bytes,cursor),bytes:byte(cursor+5)
      local types=cursor+5;local cells=math.floor((types+math.floor((n+3)/4)+3)/4)*4
      cursor=cells+n*4;assert(cursor<=strings,'source effects require 32-bit event rows')
      local raw=bytes:sub(begin+1,cursor)
      if offset>0 then for i=0,n-1 do
        local kind=math.floor(bytes:byte(types+math.floor(i/4)+1)/2^((i%4)*2))%4
        if kind==0 then local at=cells+i*4;local value=u32(bytes,at)
          if value~=4294967295 then raw=put(raw,at-begin,le(value+offset,4)) end
        end
      end end
      if hash==0x724243f8 then
        groups[#groups+1]={frame=u32(bytes,cells),stage=u32(bytes,cells+8),rows=1,data=raw}
      elseif hash==0x2f2a5b39 then
        assert(#groups>0,'source effect args without header');local g=groups[#groups];g.data=g.data..raw;g.rows=g.rows+1
      elseif #groups==0 then prefix=prefix..raw else tail=tail..raw end
    end
    assert(strings-cursor>=0 and strings-cursor<16,'invalid effect command rows')
    local pool=bytes:sub(strings+1,strings+length)
    local footer=math.floor((strings+length+15)/16)*16
    return groups,prefix,tail,pool,bytes:sub(footer+1),count
  end
  local a,prefix,tail,pool,suffix,count=parse(target,0)
  step()
  local b,fp,ft,other,_,extra=parse(fragment,#pool)
  assert(fp=='' and ft=='','fragment must contain only event commands')
  step()
  for _,g in ipairs(b) do a[#a+1]=g end
  for i,g in ipairs(a) do g.order=i end
  table.sort(a,function(x,y)if x.frame~=y.frame then return x.frame<y.frame end;if x.stage~=y.stage then return x.stage<y.stage end;return x.order<y.order end)
  local pieces={prefix};for _,g in ipairs(a) do pieces[#pieces+1]=g.data end;pieces[#pieces+1]=tail
  local body=table.concat(pieces);local strings=16+#body;local length=#pool+#other+#marker
  local header=put(put(put(target:sub(1,16),0,le(count+extra,4)),4,le(strings,4)),8,le(length,4))
  local padding=string.rep(string.char(0),(16-(strings+length)%16)%16)
  return event_counts(header..body..pool..other..marker..padding..suffix)
end
-- Each copy has its own animation pack. Only change the player lookup in EVT.
local function bind_copies(bytes,first,last)
  local cursor,strings,command=16,u32(bytes,4),0
  local parts,start={},1
  for row=1,u32(bytes,0) do
    if row%128==0 then step() end
    local hash,n=u32(bytes,cursor),bytes:byte(cursor+5)
    local cells=math.floor((cursor+5+math.floor((n+3)/4)+3)/4)*4
    cursor=cells+n*4
    assert(cursor<=strings,'invalid actor declaration')
    if hash==0x724243f8 then command=u32(bytes,cells+4)
    elseif hash==0x2f2a5b39 and command==0x35746e60 and n>=5 and u32(bytes,cells+8)==6 then
      local at=strings+u32(bytes,cells)+1
      local seat=tonumber(bytes:sub(at,at+63):match('^c00[^%z]-_s(%d%d)_'))
      if seat and seat>=first and seat<last and u32(bytes,cells+16)~=0 then
        parts[#parts+1]=bytes:sub(start,cells+16)
        parts[#parts+1]=le(0,4)
        start=cells+21
      end
    end
  end
  parts[#parts+1]=bytes:sub(start)
  return table.concat(parts)
end
local function install()
  assert(VRFW.files and VRFW.files.serve and VRFW.files.redirect,'runtime file serving unavailable')
  local by={}
  for _,event in ipairs(events) do by[VRFW.ids.unsigned(VRFW.technique(event.skill))]=true end
  for i,r in ipairs(VRFW.table.rows('skill/skill')) do
    local id=VRFW.ids.unsigned(r.skill_id)
    if by[id] then by[id]=r end
    if i%128==0 then step() end
  end
  local count,variants=0,0
  for _,event in ipairs(events) do
    step()
    local id=VRFW.technique(event.skill)
    local row=by[VRFW.ids.unsigned(id)]
    local name=row and row~=true and row[event.field]
    assert(type(name)=='string' and name:match('^ev%d+_%d+$'),'missing exported event: '..event.skill)
    if event.clones>0 then
      local path='data/common/event_cfg/evt/'..name..'.cfg.bin'
      local bytes=assert(VRFW.files.game_read(path),'missing authored actor declarations')
      local fixed=bind_copies(bytes,event.seats-event.clones,event.seats)
      local private='data/common/event/cm_native_tracks/'..owner..'/'..name..'.cfg.bin'
      assert(VRFW.files.serve(path,fixed),'cannot serve actor declarations')
      assert(VRFW.files.serve(private,fixed),'cannot serve private actor declarations')
      assert(VRFW.files.redirect(path,private),'cannot redirect actor declarations')
    end
    if #event.spans>0 then
      local path='data/common/event_cfg/eff/'..name..'_eff.cfg.bin'
      local bytes=VRFW.files.game_read(path);assert(type(bytes)=='string','missing authored effect commands')
      local fixed=bytes
      if event.effect then fixed=merge_effects(fixed,read_track(event.file,event.effect),event.marker) end
      step()
      fixed=visible_actors(fixed,event.spans)
      -- The menu preview clones the canonical event resource before the
      -- engine's path redirects run. Publish the same repaired EFF there too;
      -- retain the private match redirect and identical animation/model data.
      -- Repeat this on warm installs even if game_read already follows a
      -- persisted private redirect and fixed equals bytes.
      local published,publish_error=VRFW.files.serve(path,fixed)
      assert(published,'canonical effect serve: '..tostring(publish_error))
      if fixed~=bytes then
        local private='data/common/event/cm_native_tracks/'..owner..'/'..name..'_eff.cfg.bin'
        local ok,err=VRFW.files.serve(private,fixed);assert(ok,'serve: '..tostring(err))
        ok,err=VRFW.files.redirect(path,private);assert(ok,'redirect: '..tostring(err))
      end
    end
    for _,p in ipairs(event.packs) do
      step()
      local file=name..'_'..p.actor..'_'..p.cut..'.g4pk'
      local path='data/common/event/'..name:match('^(ev%d+)_')..'/'..name..'/'..file
      local bytes,why=VRFW.files.game_read(path)
      -- A slot may omit an actor the source cut does not actually play.
      if type(bytes)=='string' then
        local fixed=patch(bytes,p.banks,event.file)
        if fixed~=bytes then
          local private='data/common/event/cm_native_tracks/'..owner..'/'..file
          local ok,err=VRFW.files.serve(private,fixed);assert(ok,'serve: '..tostring(err))
          ok,err=VRFW.files.redirect(path,private);assert(ok,'redirect: '..tostring(err))
          -- Match actors may request p01..p09 (the observed keeper uses p04),
          -- whereas the menu carrier requests p00. Generated authored motion
          -- is the same for these variants: route them to the complete bank
          -- too, rather than falling through to the unpatched generated pack.
          -- Native source-only side banks must keep their own variant choice.
          if p.banks.G4MT and p.actor:match('_p00$') then
            for variation=1,9 do
              local alias=path:gsub('_p00_',string.format('_p%02d_',variation))
              assert(alias~=path,'missing authored variation token')
              ok,err=VRFW.files.redirect(alias,private);assert(ok,'variant redirect: '..tostring(err))
              variants=variants+1
            end
          end
          count=count+1
        end
      end
    end
  end
  info('installed native face/material/visibility and authored point/ball tracks in '..count..' private animation pack(s), '..variants..' authored variation alias(es)')
end
if sliced then
  jobs.start('hissatsumaker_'..owner,install)
  return
end
local ok,why=pcall(install)
if not ok then warn('native animation tracks not installed: '..tostring(why)) end
";
}
