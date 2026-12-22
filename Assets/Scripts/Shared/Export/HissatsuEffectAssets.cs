using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using G4Composition;using G4Runtime;using UnityEngine;

internal static class HissatsuEffectAssets {
 // Keep the working Quad renderer separate from the single-texture FBX template.
 internal static string Template(EffectLayer layer,bool skin)=>skin?HissatsuFbxSkin.Template:layer.quad?"effect/event/ev63/ev63004600/ev63004600.g4pkm":"effect/event/ev60/ev60100400/ev60100400.g4pkm";
 internal static void Write(string root,string stem,EffectLayer layer,MotionMakerDocument doc,MotionRuntime runtime,HissatsuEffectSampling.Samples sampled=null,string objectPath=null){
  if(objectPath!=null&&!objectPath.StartsWith("effect/",StringComparison.Ordinal))throw new InvalidDataException("Event effect object must be exported under effect/ for framework indexing.");
  bool custom=layer.IsCustom;var effects=runtime.EffectLayers;var render=effects.ExportRenderer(layer);bool skin=custom&&render is SkinnedMeshRenderer;var actor=custom?HissatsuActor.Resource("Effect export template",Template(layer,skin),runtime.Root.transform):effects.ExportActor(layer);
  try{
   string source=actor.ResourcePath;var blocks=G4AnimationBank.Package(File.ReadAllBytes(source),source);if(!blocks.TryGetValue("G4MD",out var metadata))throw new InvalidDataException("Effect resource has no mesh metadata: "+source);
   byte[] geometry=blocks.TryGetValue("G4MG",out var embedded)?embedded:File.ReadAllBytes(Path.ChangeExtension(source,".g4mg"));var parsed=G4ModelParser.Parse(metadata,geometry,source);int slot=skin?0:custom?(layer.quad?64:21):int.Parse(effects.ExportVisual(layer).Label.Split('[').Last().TrimEnd(']'));var selected=parsed.Parts.First(p=>p.SourceMeshIndex==slot);var rig=actor.Rig;
   Mesh mesh=HissatsuActor.EffectMesh(render);if(mesh==null)throw new InvalidDataException("Effect mesh is missing.");
   if(custom&&mesh.subMeshCount!=1)throw new InvalidDataException("FBX effect export currently requires a single material/mesh part: "+layer.fbxName);
   var obj=doc.objects.First(o=>o.id==layer.id);
   if(skin){
    blocks["G4SK"]=HissatsuFbxSkin.Skeleton(blocks["G4SK"],rig.Names[0],obj,mesh);
    rig=G4Skeleton.Read(blocks["G4SK"],layer.fbxName,"FBX effect skin");
    geometry=HissatsuFbxSkin.Geometry(ref metadata,mesh,rig);
   }else if(custom){
    var result=NativeRigidMesh(metadata,geometry,mesh,slot,rig.Hashes[0],!layer.quad);
    metadata=result.Metadata;geometry=result.Geometry;
   }
   else{metadata=(byte[])metadata.Clone();var reader=new G4ModelParser.Binary(metadata,"Native effect scope");int table=reader.U16(4);for(int i=0;i<reader.U16(0x20);i++)if(i!=slot){Array.Clear(metadata,table+i*0x50+8,8);Array.Clear(metadata,table+i*0x50+0x30,4);}}
   if(!custom&&layer.colors.Any(c=>c.enabled&&c.replaceColor))geometry=HissatsuEffectNames.NeutralVertexHue(metadata,geometry,slot);
   // Empty mesh descriptors alone do not remove their vertex/index buffers.
   // Each private effect needs only its selected mesh, not another copy of
   // the source event's complete geometry. Preserve its native bytes/layout.
   var compact=CompactGeometry(metadata,geometry,slot);metadata=compact.Metadata;geometry=compact.Geometry;
   // Preserve the native shader/material contract and put authored geometry in
   // its selected slot. Every other mesh is empty in this private object.
   var model=G4ModelParser.Parse(metadata,geometry,"Export effect");var originalMaterial=model.Materials[selected.Material];var setup=CfgTable.Read(File.ReadAllBytes(Path.ChangeExtension(source,".objbin")),source);
   // Emitters have their own actors. A mesh must never start the entire
   // original particle bank, especially after batching/renaming its bones.
   for(int i=setup.Rows.Count-1;i>=0;i--){
    var row=setup.Rows[i];
    if(row.Name!="PROP_INFO_BGN"||row.Text(0)!="ParticleSetup")continue;
    int end=setup.Rows.FindIndex(i+1,r=>r.Name=="PROP_INFO_END");
    if(end<0)throw new InvalidDataException("Unterminated ParticleSetup: "+source);
    setup.Rows.RemoveRange(i,end-i+1);
   }
   if(custom){
    // Use the template's two-sided, single-texture sprite material, with
    // identity UVs. Ice-ring shader/UV state is not a plain uploaded image.
    var reader=new G4ModelParser.Binary(metadata,"Custom effect UV");int bias=reader.U16(10)*4;
    int record=bias+reader.U16(0x64)*4+selected.Material*16;
    int start=reader.U16(record+14),count=reader.U8(record+12);
    for(int sampler=0;sampler<count;sampler++){
     int at=bias+reader.U16(0x88)*4+(start+sampler)*32;
     for(int component=0;component<8;component++)BitConverter.GetBytes(component==0||component==5?1f:0f).CopyTo(metadata,at+component*4);
    }
   }
   // Several native objects omit Texture setup and implicitly load their own
   // same-name container. Private object names must make that reference explicit.
   string own=Path.ChangeExtension(source,".g4tx").Substring(DumpDataManager.CommonPath.TrimEnd('\\','/').Length+1).Replace('\\','/');
   if(File.Exists(Path.Combine(DumpDataManager.Dx11Path,own))&&!setup.Rows.Any(r=>r.Name=="SETUP_PARAM"&&r.Values.Length>1&&r.Text(0)=="Texture"&&r.Text(1).Replace("#/","").Replace('\\','/')==own)){
    var row=setup.Rows.First(r=>r.Name=="SETUP_PARAM"&&r.Text(0)=="Skeleton").Clone();row.Values=new object[]{"Texture","#/"+own};setup.Rows.Insert(setup.Rows.FindIndex(r=>r.Name=="SETUP_END"),row);
   }
   var available=new HashSet<uint>();foreach(var row in setup.Rows.Where(r=>r.Name=="SETUP_PARAM"&&r.Values.Length>1&&r.Text(0)=="Texture")){
    string rel=row.Text(1).Replace("#/","").Replace('\\','/');string texturePath=Path.Combine(DumpDataManager.Dx11Path,rel);if(!File.Exists(texturePath))texturePath=Path.Combine(DumpDataManager.CommonPath,rel);
    foreach(var texture in RawTexture.Read(File.ReadAllBytes(texturePath),texturePath))available.Add(texture.Hash);
   }
   available.IntersectWith(originalMaterial.TextureHashes);
   var sourceUvTargets=new HashSet<uint>();var sourceUvReader=new G4ModelParser.Binary(metadata,"Selected effect samplers");
   int sourceBias=sourceUvReader.U16(10)*4,sourceRecord=sourceBias+sourceUvReader.U16(0x64)*4+selected.Material*16;
   int sourceStart=sourceUvReader.U16(sourceRecord+14),sourceCount=sourceUvReader.U8(sourceRecord+12);
   for(int i=0;i<sourceCount;i++)sourceUvTargets.Add(sourceUvReader.U32(sourceBias+sourceUvReader.U16(0x7a)*4+(sourceStart+i)*4));
   metadata=HissatsuEffectNames.Apply(metadata,stem,out var privateTextures,available,out var privateUv);model=G4ModelParser.Parse(metadata,geometry,"Private effect");var material=model.Materials[selected.Material];
   var tracks=new Dictionary<uint,G4AnimationBank.Track>();var samples=new Dictionary<uint,List<MotionKey>>();var colors=new List<Color>();var gains=new List<float>();var parameters=new List<Vector4[]>();int frames=doc.lengthFrames;
   var names=custom?new[]{rig.Names[0]}:obj.bones.Select(b=>b.name).ToArray();if(names.Length==0)names=new[]{rig.Names[0]};
   Bounds animatedBounds=default;bool haveAnimatedBounds=false;
   if(sampled!=null){samples=sampled.Bones;colors=sampled.Colors;gains=sampled.Gains;parameters=sampled.Parameters;animatedBounds=sampled.Bounds;haveAnimatedBounds=sampled.HaveBounds;}
   else {
   for(int frame=0;frame<frames;frame++){
    runtime.Evaluate(frame,true);var rootPose=obj.Pose("",frame);bool visible=rootPose.visible&&render.enabled&&render.gameObject.activeInHierarchy&&frame>=layer.startFrame&&frame<=layer.endFrame;
    if(visible){var bounds=render.bounds;if(!haveAnimatedBounds){animatedBounds=bounds;haveAnimatedBounds=true;}else animatedBounds.Encapsulate(bounds);}
    foreach(var name in names){int at=rig.ByHash[G4TextureParser.Crc32(name)],parent=rig.Parents[at];Matrix4x4 world;
     if(custom)world=render.transform.localToWorldMatrix;else world=effects.World(layer.id,name);
     var parentName=parent<rig.Names.Length&&parent!=at?rig.Names[parent]:null;bool hasParent=!custom&&parentName!=null&&names.Contains(parentName);var local=hasParent?effects.World(layer.id,parentName).inverse*world:world;var pose=new MotionKey{position=local.GetColumn(3),rotation=local.rotation,scale=local.lossyScale};if(!hasParent&&!visible)pose.scale=Vector3.zero;
     uint hash=rig.Hashes[at];if(!samples.TryGetValue(hash,out var list))samples[hash]=list=new();list.Add(pose);
    }
    var displayed=render.sharedMaterials[custom?0:selected.Material<render.sharedMaterials.Length?selected.Material:0];var edited=layer.colors.FirstOrDefault(c=>c.enabled);var color=edited!=null&&edited.replaceColor?edited.Sample(frame):displayed.color;if(displayed.HasProperty("_ModelOpacity"))color.a*=displayed.GetFloat("_ModelOpacity");colors.Add(color);gains.Add(displayed.HasProperty("_Gain")?displayed.GetFloat("_Gain")-1:0);parameters.Add(Enumerable.Range(0,8).Select(i=>displayed.HasProperty("_Param"+i)?displayed.GetVector("_Param"+i):Vector4.zero).ToArray());
   }
   }
   if(skin){
    for(int i=0;i<obj.bones.Count;i++){
     var bone=obj.bones[i];
     var track=obj.tracks.FirstOrDefault(t=>t.bone==bone.name);
     samples.Add(rig.Hashes[i+1],track==null||track.keys.Count==0
      ?Enumerable.Repeat(bone.rest,frames).ToList()
      :Enumerable.Range(0,frames).Select(f=>track.Sample(f)).ToList());
    }
   }
   foreach(var pair in samples){var track=new G4AnimationBank.Track{Target=pair.Key};for(int axis=0;axis<3;axis++){int k=axis;track.Curves.Add(Curve(1+k,frames,f=>new Vector4(pair.Value[f].scale[k],0,0,0)));track.Curves.Add(Curve(10+k,frames,f=>new Vector4(pair.Value[f].position[k]*(k==2?-1:1),0,0,0)));}track.Curves.Add(Curve(9,frames,f=>{var q=pair.Value[f].rotation;return new Vector4(-q.x,-q.y,q.z,q.w);}));tracks[pair.Key]=track;}
   var tint=new G4AnimationBank.Track{Target=G4TextureParser.Crc32(material.Name)};for(int i=0;i<4;i++){int axis=i;tint.Curves.Add(Curve(16+i,frames,f=>new Vector4(colors[f][axis],0,0,0)));}
   for(int parameter=0;parameter<8;parameter++)for(int axis=0;axis<4;axis++){int p=parameter,a=axis;var curve=Curve(32+axis,frames,f=>new Vector4(parameters[f][p][a],0,0,0));curve.Parameter=parameter;tint.Curves.Add(curve);}
   var ambient=Curve(16,frames,f=>new Vector4(gains[f],0,0,0));ambient.Parameter=1;tint.Curves.Add(ambient);
   var uvTracks=new List<G4AnimationBank.Track>();
   if(!custom&&blocks.TryGetValue("G4TP",out var sourceUv)){
    var bank=G4AnimationBank.Read(sourceUv,source+"/G4TP");
    // Material-only additions freeze their chosen source frame; original animated
    // additions keep their source UV timing, rebased to the authored cut.
    foreach(uint target in bank.Clips.SelectMany(c=>c.Tracks).Select(t=>t.Target).Distinct()){
     if(!sourceUvTargets.Contains(target)||!privateUv.TryGetValue(target,out uint privateTarget))continue;
     var track=new G4AnimationBank.Track{Target=privateTarget};
     foreach(var key in bank.Clips.SelectMany(c=>c.Tracks).Where(t=>t.Target==target).SelectMany(t=>t.Curves).Select(c=>(c.Type,c.Parameter)).Distinct()){
      var curve=Curve(key.Type,frames,f=>{
       var motion=effects.ExportMotion(layer,f,out float seconds);var clip=bank.Find(motion?.Name??"");
       if(clip==null&&!bank.Clips.Any(c=>System.Text.RegularExpressions.Regex.IsMatch(c.Name,@"^c\d+$")))clip=bank.Clips.FirstOrDefault();
       var original=clip?.Tracks.Where(t=>t.Target==target).SelectMany(t=>t.Curves).LastOrDefault(c=>c.Type==key.Type&&c.Parameter==key.Parameter);
       return original?.Sample(clip.Start+seconds*clip.Fps)??new Vector4(key.Type==1||key.Type==2?1:0,0,0,0);
      });curve.Parameter=key.Parameter;track.Curves.Add(curve);
     }uvTracks.Add(track);
    }
   }
   // The authored animation can move a mesh far outside its original bind
   // bounds. Native culling uses these stored bounds, unlike Unity's mesh
   // preview which recalculates them after each deformation.
   if(haveAnimatedBounds){
    var reader=new G4ModelParser.Binary(metadata,"Effect bounds");int meshRecord=reader.U16(4)+slot*0x50;
    // Retain bind-space coverage too: rigid meshes can have their per-mesh
    // bound transformed by their node, while the object bound is root-local.
    foreach(int at in new[]{0x30,meshRecord+0x10}){
     var originalMin=new Vector3(reader.F32(at),reader.F32(at+4),-reader.F32(at+20));
     var originalMax=new Vector3(reader.F32(at+12),reader.F32(at+16),-reader.F32(at+8));
     animatedBounds.Encapsulate(originalMin);animatedBounds.Encapsulate(originalMax);
    }
    animatedBounds.Expand(.02f);var min=animatedBounds.min;var max=animatedBounds.max;
    var nativeBounds=new[]{min.x,min.y,-max.z,max.x,max.y,-min.z};
    for(int axis=0;axis<6;axis++){BitConverter.GetBytes(nativeBounds[axis]).CopyTo(metadata,0x30+axis*4);BitConverter.GetBytes(nativeBounds[axis]).CopyTo(metadata,meshRecord+0x10+axis*4);}
   }
   var scopedRig=HissatsuEffectSkeleton.Compact(blocks["G4SK"],metadata,tracks.Keys);
   blocks["G4SK"]=scopedRig.Skeleton;metadata=scopedRig.Metadata;
   blocks["G4MD"]=metadata;blocks.Remove("G4MG");blocks["G4MT"]=HissatsuAnimationWriter.Bank("G4MT","c0100",frames,tracks.Values.ToArray());blocks["G4MA"]=HissatsuAnimationWriter.Bank("G4MA","c0100",frames,new[]{tint});var visibility=new G4AnimationBank.Track{Target=G4TextureParser.Crc32(model.Parts.First(p=>p.SourceMeshIndex==slot).Name)};visibility.Curves.Add(Curve(15,frames,f=>Vector4.one));blocks["G4VS"]=HissatsuAnimationWriter.Bank("G4VS","c0100",frames,new[]{visibility});
   if(uvTracks.Count>0)blocks["G4TP"]=HissatsuAnimationWriter.Bank("G4TP","c0100",frames,uvTracks);else blocks.Remove("G4TP");
   string directory="effect/event/cm/"+stem+"/";WriteFile(root,"data/common/"+directory+stem+".g4pkm",HissatsuAnimationWriter.Package(blocks,stem));WriteFile(root,"data/common/"+directory+stem+".g4mg",geometry);
   var patches=(string.IsNullOrEmpty(layer.parentId)?Enumerable.Empty<EffectTextureOverride>():doc.effects.First(e=>e.id==layer.parentId).textures).Concat(layer.textures).ToList();
   if(skin&&patches.Count==0){
    // The renderer defaults to white. Never inherit the source model artwork.
    var white=new Texture2D(4,4,TextureFormat.RGBA32,false);
    try{
     white.SetPixels(Enumerable.Repeat(Color.white,16).ToArray());white.Apply();
     patches.Add(new EffectTextureOverride{slot="FBX",extension=".png",width=4,height=4,bytesBase64=Convert.ToBase64String(white.EncodeToPNG())});
    }finally{UniformTextureCodec.Release(white);}
   }
   int textureIndex=0;var unusedTextureRows=new HashSet<CfgTable.Row>();
   foreach(var row in setup.Rows){if(row.Name=="OBJ_BGN")row.Values[0]=stem;if(row.Name!="SETUP_PARAM"||row.Values.Length<2)continue;string kind=row.Text(0);if(kind=="NonUniformScale")row.Values[1]=0L;if(kind=="Skeleton"||kind=="Anime")row.Values[1]="common/"+directory+stem+".g4pkm";if(kind!="Texture")continue;string rel=row.Text(1).Replace("#/","").Replace('\\','/');string path=Path.Combine(DumpDataManager.Dx11Path,rel);if(!File.Exists(path))path=Path.Combine(DumpDataManager.CommonPath,rel);if(!File.Exists(path))throw new FileNotFoundException("Effect texture container missing",path);var container=File.ReadAllBytes(path);var textures=RawTexture.Read(container,path);textures.RemoveAll(t=>!originalMaterial.TextureHashes.Contains(t.Hash));if(textures.Count==0){unusedTextureRows.Add(row);continue;}foreach(var patch in patches){string name=patch.slot.Split('|')[0];var texture=textures.FirstOrDefault(t=>t.Name==name);if(custom)texture=textures.FirstOrDefault(t=>t.Hash==originalMaterial.TextureHashes[0]);if(texture==null)continue;texture.Dds=UniformTextureCodec.ToDds(new UniformMakerTexture{fileName=name,extension=patch.extension,width=patch.width,height=patch.height,mipCount=1,bytesBase64=patch.bytesBase64});BitConverter.GetBytes((ushort)patch.width).CopyTo(texture.Descriptor,24);BitConverter.GetBytes((ushort)patch.height).CopyTo(texture.Descriptor,26);}
    foreach(var texture in textures)if(privateTextures.TryGetValue(texture.Hash,out var renamed)){texture.Name=renamed;texture.Hash=G4TextureParser.Crc32(renamed);}
    string destination=directory+stem+"_"+(textureIndex++)+".g4tx";row.Values[1]="#/"+destination;WriteFile(root,"data/dx11/"+destination,RawTexture.WriteNativeLayout(container,container,textures));}
   setup.Rows.RemoveAll(r=>unusedTextureRows.Contains(r));
   WriteFile(root,"data/common/"+(objectPath??directory+stem+".objbin"),setup.Write());
  }finally{if(custom)CharacterManager.DestroyRuntimeObject(actor.Root);}
 }
 // A PTLB emitter follows a named skeleton node. Keep its native shader,
 // shape and lifetime rows, and drive that node from the edited world pose.
 internal static string WriteEmitter(string root,string stem,EffectLayer layer,MotionMakerDocument doc,MotionRuntime runtime,List<MotionKey> poses){
  var actor=runtime.EffectLayers.ExportActor(layer);
  string source=actor.ResourcePath,path=Path.ChangeExtension(source,".ptlb");
  var table=CfgTable.Read(File.ReadAllBytes(path),path);
  int index=int.Parse(layer.part.Substring("particle:".Length));
  var nodes=table.Rows.Where(r=>r.Name=="PARTICLE_NODE_INFO").ToArray();
  var node=nodes[index];
  var header=table.Rows.First(r=>r.Name=="PARTICLE_NODE_INFO_BGN");
  header.Values[0]=1L;
  int first=table.Rows.IndexOf(table.Rows.Where(r=>r.Name=="PARTICLE_INFO_BGN").ElementAt(index));
  int last=table.Rows.FindIndex(first,r=>r.Name=="PARTICLE_INFO_END");
  if(last<first)throw new InvalidDataException("Incomplete particle block: "+path);
  var selected=table.Rows.GetRange(first,last-first+1);
  var close=table.Rows.First(r=>r.Name=="PARTICLE_NODE_INFO_END");
  table.Rows.Clear();table.Rows.Add(header);table.Rows.Add(node);table.Rows.Add(close);table.Rows.AddRange(selected);
  var motion=selected.Single(r=>r.Name=="MOTION_INFO");
  motion.Types=new byte[]{1,0,1};motion.Values=new object[]{1L,"c0100",0L};
  var rig=actor.Rig;
  if(!rig.ByHash.TryGetValue(G4TextureParser.Crc32(node.Text(0)),out int pivot))throw new InvalidDataException("Missing emitter bone: "+node.Text(0));
  var tracks=new List<G4AnimationBank.Track>();
  var seen=new HashSet<int>();
  for(int at=pivot;at>=0&&at<rig.Names.Length&&seen.Add(at);at=rig.Parents[at]){
   bool leaf=at==pivot;
   var track=new G4AnimationBank.Track{Target=rig.Hashes[at]};
   for(int axis=0;axis<3;axis++){
    int k=axis;
    track.Curves.Add(Curve(1+k,doc.lengthFrames,f=>new Vector4(leaf?poses[f].scale[k]:1,0,0,0)));
    track.Curves.Add(Curve(10+k,doc.lengthFrames,f=>new Vector4(leaf?poses[f].position[k]*(k==2?-1:1):0,0,0,0)));
   }
   track.Curves.Add(Curve(9,doc.lengthFrames,f=>{var q=leaf?poses[f].rotation:Quaternion.identity;return new Vector4(-q.x,-q.y,q.z,q.w);}));
   tracks.Add(track);
  }
  string prefix="common/effect/event/cm/"+stem+"/"+stem;
  var blocks=G4AnimationBank.Package(File.ReadAllBytes(source),source);
  var packet=new Dictionary<string,byte[]>{{"G4SK",blocks["G4SK"]},{"G4MT",HissatsuAnimationWriter.Bank("G4MT","c0100",doc.lengthFrames,tracks)}};
  var setup=CfgTable.Read(File.ReadAllBytes(Path.ChangeExtension(source,".objbin")),source);
  var begin=setup.Rows.FindIndex(r=>r.Name=="PROP_INFO_BGN"&&r.Text(0)=="ParticleSetup");
  if(begin<0)throw new InvalidDataException("Missing ParticleSetup: "+source);
  int finish=setup.Rows.FindIndex(begin,r=>r.Name=="PROP_INFO_END");
  var property=setup.Rows.GetRange(begin,finish-begin+1);
  property.First(r=>r.Name=="PROP_PARAM"&&r.Text(0)=="File").Values[1]=prefix+".ptlb";
  var objEnd=setup.Rows.Last(r=>r.Name=="OBJ_END");
  int setupEnd=setup.Rows.FindIndex(r=>r.Name=="SETUP_END");
  setup.Rows.RemoveRange(setupEnd+1,setup.Rows.Count-setupEnd-1);
  setup.Rows.AddRange(property);setup.Rows.Add(objEnd);
  setup.Rows.First(r=>r.Name=="OBJ_BGN").Values[0]=stem;
  var skeleton=setup.Rows.First(r=>r.Name=="SETUP_PARAM"&&r.Text(0)=="Skeleton");
  foreach(var row in setup.Rows.Where(r=>r.Name=="SETUP_PARAM"&&(r.Text(0)=="Skeleton"||r.Text(0)=="Anime")))row.Values[1]=prefix+".g4pkm";
  string own=Path.ChangeExtension(source,".g4tx").Substring(DumpDataManager.CommonPath.TrimEnd('\\','/').Length+1).Replace('\\','/');
  if(File.Exists(Path.Combine(DumpDataManager.Dx11Path,own))&&!setup.Rows.Any(r=>r.Name=="SETUP_PARAM"&&r.Text(0)=="Texture"&&r.Text(1)=="#/"+own)){
   var texture=skeleton.Clone();texture.Values=new object[]{"Texture","#/"+own};setup.Rows.Insert(setupEnd,texture);
  }
  string file="effect/cm/"+stem+".objbin";
  WriteFile(root,"data/"+prefix+".g4pkm",HissatsuAnimationWriter.Package(packet,stem));
  WriteFile(root,"data/"+prefix+".ptlb",table.Write());
  WriteFile(root,"data/common/"+file,setup.Write());
  return file;
 }
 internal static UniformFbxWriter.Result CompactGeometry(byte[] metadata,byte[] geometry,int slot){
  var b=new G4ModelParser.Binary(metadata,"Effect geometry scope");int table=b.U16(4),count=b.U16(0x20);
  if(slot<0||slot>=count)throw new InvalidDataException("Effect mesh slot outside model.");
  for(int i=0;i<count;i++)if(i!=slot&&(b.Int(table+i*0x50+8)!=0||b.Int(table+i*0x50+12)!=0))throw new InvalidDataException("Effect geometry still contains another active mesh.");
  int record=table+slot*0x50,stride=b.U16(record+0x3e)&255;if(stride==0)stride=0x44;
  int vertexLength=checked(b.Int(record+8)*stride),indexLength=checked(b.Int(record+12)*2);
  int vertexStart=b.Int(record),indexStart=checked(b.Int(0x5c)+b.Int(record+4));
  if(vertexLength<=0||indexLength<=0||vertexStart<0||indexStart<0||vertexStart+(long)vertexLength>geometry.Length||indexStart+(long)indexLength>geometry.Length)throw new InvalidDataException("Effect geometry buffer outside model.");
  int vertexBytes=checked((vertexLength+15)&~15);var mg=new byte[checked((vertexBytes+indexLength+15)&~15)];
  Buffer.BlockCopy(geometry,vertexStart,mg,0,vertexLength);Buffer.BlockCopy(geometry,indexStart,mg,vertexBytes,indexLength);
  var md=(byte[])metadata.Clone();void Int(int at,int value)=>BitConverter.GetBytes(value).CopyTo(md,at);
  for(int i=0;i<count;i++){Int(table+i*0x50,0);Int(table+i*0x50+4,0);}
  Int(0x50,vertexBytes);Int(0x54,indexLength);Int(0x5c,vertexBytes);
  return new UniformFbxWriter.Result{Metadata=md,Geometry=mg};
 }
 // Use the retail single-panel mesh directly. Keep its layout, material,
 // rigid descriptor and node directory; no FBX conversion or skin palette.
 static UniformFbxWriter.Result NativeRigidMesh(byte[] metadata,byte[] geometry,Mesh mesh,int slot,uint root,bool imported){
  var md=(byte[])metadata.Clone();var b=new G4ModelParser.Binary(md,"Native rigid effect template");int table=b.U16(4),record=table+slot*0x50;
  if(b.U8(record+0x42)!=(imported?1:7)||(b.U16(record+0x3e)&255)!=32||b.U16(record+0x3c)!=0x100)throw new InvalidDataException("Native rigid effect template layout changed.");
  var vertices=mesh.vertices;var normals=mesh.normals;var uv=mesh.uv;var indices=mesh.triangles;
  if(imported){
   // FBX imports have one vertex per triangle corner. Share only exact
   // matches so normal and UV seams survive the 16-bit index conversion.
   var map=new Dictionary<(Vector3,Vector3,Vector2),int>();
   var points=new List<Vector3>();var directions=new List<Vector3>();var coords=new List<Vector2>();
   for(int i=0;i<indices.Length;i++){
    int v=indices[i];var p=vertices[v];var n=normals.Length==vertices.Length?normals[v]:Vector3.back;var t=uv.Length==vertices.Length?uv[v]:Vector2.zero;
    if(!float.IsFinite(p.sqrMagnitude)||!float.IsFinite(n.sqrMagnitude)||!float.IsFinite(t.sqrMagnitude))throw new InvalidDataException("FBX effect contains invalid vertex data.");
    if(!map.TryGetValue((p,n,t),out int index)){
     index=points.Count;if(index>=ushort.MaxValue)throw new InvalidDataException("FBX effect exceeds 65535 distinct vertices.");
     map.Add((p,n,t),index);points.Add(p);directions.Add(n);coords.Add(t);
    }
    indices[i]=index;
   }
   vertices=points.ToArray();normals=directions.ToArray();uv=coords.ToArray();
   var min=mesh.bounds.min;var max=mesh.bounds.max;
   foreach(int offset in new[]{record+0x10,0x30}){
    int at=offset;foreach(float value in new[]{min.x,min.y,-max.z,max.x,max.y,-min.z}){BitConverter.GetBytes(value).CopyTo(md,at);at+=4;}
   }
  }
  int vertexBytes=checked((vertices.Length*32+15)&~15);var mg=new byte[checked((vertexBytes+indices.Length*2+15)&~15)];
  void Int(int at,int value)=>BitConverter.GetBytes(value).CopyTo(md,at);
  for(int i=0;i<vertices.Length;i++){
   int at=i*32;Buffer.BlockCopy(geometry,b.Int(record),mg,at,32);
   var v=vertices[i];for(int a=0;a<3;a++)BitConverter.GetBytes(v[a]*(a==2?-1:1)).CopyTo(mg,at+a*4);
   var normal=normals.Length==vertices.Length?normals[i]:Vector3.back;
   for(int a=0;a<3;a++)BitConverter.GetBytes((short)Mathf.RoundToInt(Mathf.Clamp(normal[a]*(a==2?-1:1),-1,1)*32767)).CopyTo(mg,at+12+a*2);
   for(int a=0;a<4;a++)mg[at+20+a]=255;
   BitConverter.GetBytes(uv[i].x).CopyTo(mg,at+24);BitConverter.GetBytes(uv[i].y).CopyTo(mg,at+28);
  }
  for(int i=0;i<indices.Length;i+=3)for(int a=0;a<3;a++)BitConverter.GetBytes(checked((ushort)indices[i+(a==0?0:3-a)])).CopyTo(mg,vertexBytes+(i+a)*2);
  for(int i=0;i<b.U16(0x20);i++){int at=table+i*0x50;Int(at,0);Int(at+4,0);Int(at+8,i==slot?vertices.Length:0);Int(at+12,i==slot?indices.Length:0);Int(at+0x30,i==slot?indices.Length/3:0);}
  int node=b.U16(record+0x38);BitConverter.GetBytes(root).CopyTo(md,b.U16(10)*4+b.U16(0x74)*4+node*4);
  Int(0x50,vertexBytes);Int(0x54,indices.Length*2);Int(0x5c,vertexBytes);
  return new UniformFbxWriter.Result{Metadata=md,Geometry=mg};
 }
 internal static G4AnimationBank.Curve Curve(int type,int frames,Func<int,Vector4> sample)=>new(){Type=type,Frames=Enumerable.Range(0,frames).Select(f=>(ushort)f).ToArray(),Values=Enumerable.Range(0,frames).Select(sample).ToArray()};
 static void WriteFile(string root,string path,byte[] bytes){path=Path.Combine(root,path);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,bytes);}
}
