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
    internal void Add(string skill,string field,HissatsuClipSequence sequence,string native)
    {
        var packs=new List<string>();var spans=new List<string>();int timeline=0;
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
                spans.Add("{first="+start+",last="+timeline+",chars="+doc.objects.Count(o=>o.kind==MotionObjectKind.Character)+"}");
                foreach(var ball in doc.objects.Where(o=>o.kind==MotionObjectKind.Ball)){
                    string actorName=string.IsNullOrEmpty(ball.sourceActor)?"b000001_s00_p00":ball.sourceActor;
                    var bank=HissatsuMotionGlb.BallBank(ball,doc.lengthFrames,output);
                    packs.Add("{actor="+Q(actorName)+",cut="+Q(output)+",banks={G4MT="+Q(BitConverter.ToString(bank).Replace("-","").ToLowerInvariant())+"}}");
                }
                foreach(string actorName in new[]{"point_eff","point_s00","point_s90"}){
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
                        packs.Add("{actor="+Q(actorName)+",cut="+Q(output)+",banks={G4MT="+Q(BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant())+"}}");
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
                    banks.Add(kind+"="+Q(BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant()));
                }
                if(banks.Count==0)continue;
                string name=Path.GetFileNameWithoutExtension(path);
                var match=System.Text.RegularExpressions.Regex.Match(name,@"^ev\d+_\d+(?:_\d+)?_(.+)_c\d{4}$");
                if(!match.Success)throw new InvalidDataException("Unknown native animation pack name: "+path);
                string actor=match.Groups[1].Value;
                packs.Add("{actor="+Q(actor)+",cut="+Q(output)+",banks={"+string.Join(",",banks)+"}}");
            }
        }
        if(packs.Count>0)events.Add("{skill="+Q(skill)+",field="+Q(field)+",spans={"+string.Join(",",spans)+"},packs={\n"+string.Join(",\n",packs)+"\n}}");
    }
    internal void Write(string root,string mod)
    {
        if(events.Count==0)return;
        string path=Path.Combine(root,"scripts","hissatsumaker_native_tracks.lua");Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path,"-- Generated native face/material/visibility and authored point tracks for this Mod only.\nlocal owner="+Q(mod)+"\nlocal events={\n"+string.Join(",\n",events)+"\n}\n"+Runtime,new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root,"scripts","scripts.toml"),"type = \"VRFW.Script\"\nschema = 1\n\n[[script]]\nfile = \"hissatsumaker_native_tracks.lua\"\nbudget = 5000000\n",new UTF8Encoding(false));
    }
    internal const string Runtime=@"
local info,warn=VRFW.logger('hissatsumaker_native_tracks')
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
local hexbytes={}
for i=0,255 do hexbytes[string.format('%02x',i)]=string.char(i) end
local function unhex(s) return (s:gsub('%x%x',hexbytes)) end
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
local function relocate(bank,target)
  assert(u16(bank,32)==1 and u16(target,32)==1,'expected one side-bank clip')
  local h,th=u16(bank,4),u16(target,4)
  local a,b=u16(bank,h),u16(bank,h+2)
  local ta,tb=u16(target,th),u16(target,th+2)
  assert(b-a==tb-ta,'side-bank interval differs from the full source cut')
  local delta=ta-a
  if delta==0 then return bank end
  bank=put(bank,h,le(ta,2)..le(tb,2))
  local shift=bank:byte(55)
  local channels=h+u16(bank,38)*2^shift*4
  local keys=h+u16(bank,48)*2^(shift*2)*4
  local infos=h+u16(bank,36)*2^shift*4
  local first=u16(bank,h+4)+bank:byte(h+11)*65536
  local changed,positions={},{}
  for i=first,first+u16(bank,h+6)-1 do
    local at=infos+i*8
    local ch=u16(bank,at+2)+bank:byte(at+6)*65536
    for j=ch,ch+bank:byte(at+5)-1 do
      local c=channels+j*20
      for k=u32(bank,c+8),u32(bank,c+8)+u32(bank,c+16)-1 do
        if not changed[k] then
          local p=keys+k*2;local v=u16(bank,p)+delta
          assert(v>=0 and v<=65535,'side-bank key out of range')
          positions[#positions+1]=p;changed[k]=le(v,2)
        end
      end
    end
  end
  table.sort(positions)
  local pieces,at={},1
  for _,p in ipairs(positions) do
    pieces[#pieces+1]=bank:sub(at,p)
    pieces[#pieces+1]=changed[(p-keys)/2]
    at=p+3
  end
  pieces[#pieces+1]=bank:sub(at)
  return table.concat(pieces)
end
local function patch(bytes,replacements)
  local bs,t,n=blocks(bytes);local original=bytes;local added={};local length=#bytes
  for _,kind in ipairs({'G4MT','G4MA','G4VS','G4TP'}) do
    local hex,b=replacements[kind],bs[kind]
    if hex and b then
      local old=original:sub(b.at+1,b.at+b.size)
      local native=relocate(unhex(hex),old)
      if native~=old then
        local pad=(64-length%64)%64
        added[#added+1]=string.rep(string.char(0),pad)..native
        length=length+pad
        bytes=put(bytes,t+b.index*4,le((length-t)/4,4))
        bytes=put(bytes,t+(n+b.index)*4,le(#native,4))
        length=length+#native
      end
    end
  end
  if #added==0 then return original end
  bytes=put(bytes,12,le(length-u16(bytes,4),4))..table.concat(added)
  blocks(bytes);return bytes
end
local function visible_actors(bytes,spans)
  local strings=u32(bytes,4)
  local function parse(width)
    local cursor,frame,command=16,0,0;local positions={}
    for row=1,u32(bytes,0) do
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
  local ok,positions=pcall(parse,4);local width=4
  if not ok then positions=parse(8);width=8 end
  if #positions==0 then return bytes end
  local pieces,at={},1
  for _,p in ipairs(positions) do pieces[#pieces+1]=bytes:sub(at,p);pieces[#pieces+1]=le(1,width);at=p+width+1 end
  pieces[#pieces+1]=bytes:sub(at);return table.concat(pieces)
end
local function install()
  assert(VRFW.files and VRFW.files.serve and VRFW.files.redirect,'runtime file serving unavailable')
  local by={}
  for _,r in ipairs(VRFW.table.rows('skill/skill')) do by[VRFW.ids.unsigned(r.skill_id)]=r end
  local count=0
  for _,event in ipairs(events) do
    local id=VRFW.technique(event.skill)
    local row=by[VRFW.ids.unsigned(id)]
    local name=row and row[event.field]
    assert(type(name)=='string' and name:match('^ev%d+_%d+$'),'missing exported event: '..event.skill)
    if #event.spans>0 then
      local path='data/common/event_cfg/eff/'..name..'_eff.cfg.bin'
      local bytes=VRFW.files.game_read(path);assert(type(bytes)=='string','missing authored effect commands')
      local fixed=visible_actors(bytes,event.spans)
      if fixed~=bytes then
        local private='data/common/event/cm_native_tracks/'..owner..'/'..name..'_eff.cfg.bin'
        local ok,err=VRFW.files.serve(private,fixed);assert(ok,'serve: '..tostring(err))
        ok,err=VRFW.files.redirect(path,private);assert(ok,'redirect: '..tostring(err))
      end
    end
    for _,p in ipairs(event.packs) do
      local file=name..'_'..p.actor..'_'..p.cut..'.g4pk'
      local path='data/common/event/'..name:match('^(ev%d+)_')..'/'..name..'/'..file
      local bytes,why=VRFW.files.game_read(path)
      -- A slot may omit an actor the source cut does not actually play.
      if type(bytes)=='string' then
        local fixed=patch(bytes,p.banks)
        if fixed~=bytes then
          local private='data/common/event/cm_native_tracks/'..owner..'/'..file
          local ok,err=VRFW.files.serve(private,fixed);assert(ok,'serve: '..tostring(err))
          ok,err=VRFW.files.redirect(path,private);assert(ok,'redirect: '..tostring(err))
          count=count+1
        end
      end
    end
  end
  info('installed native face/material/visibility and authored point/ball tracks in '..count..' private animation pack(s)')
end
local ok,why=pcall(install)
if not ok then warn('native animation tracks not installed: '..tostring(why)) end
";
}
