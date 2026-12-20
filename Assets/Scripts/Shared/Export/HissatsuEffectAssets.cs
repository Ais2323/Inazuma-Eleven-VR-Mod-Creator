using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using G4Composition;using G4Runtime;using UnityEngine;

internal static class HissatsuEffectAssets {
 internal static void Write(string root,string stem,EffectLayer layer,MotionMakerDocument doc,MotionRuntime runtime,HissatsuEffectSampling.Samples sampled=null,string objectPath=null){
  if(objectPath!=null&&!objectPath.StartsWith("effect/",StringComparison.Ordinal))throw new InvalidDataException("Event effect object must be exported under effect/ for framework indexing.");
  bool custom=layer.IsCustom;var effects=runtime.EffectLayers;var actor=custom?HissatsuActor.Resource("Effect export template","effect/event/ev63/ev63004600/ev63004600.g4pkm",runtime.Root.transform):effects.ExportActor(layer);
  try{
   string source=actor.ResourcePath;var blocks=G4AnimationBank.Package(File.ReadAllBytes(source),source);if(!blocks.TryGetValue("G4MD",out var metadata))throw new InvalidDataException("Effect resource has no mesh metadata: "+source);
   byte[] geometry=blocks.TryGetValue("G4MG",out var embedded)?embedded:File.ReadAllBytes(Path.ChangeExtension(source,".g4mg"));var parsed=G4ModelParser.Parse(metadata,geometry,source);int slot=custom?64:int.Parse(effects.ExportVisual(layer).Label.Split('[').Last().TrimEnd(']'));var selected=parsed.Parts.First(p=>p.SourceMeshIndex==slot);var rig=actor.Rig;
   var sourceMetadata=new G4ModelParser.Binary(metadata,"Effect mesh binding");
   ushort sourceBinding=sourceMetadata.U16(sourceMetadata.U16(4)+slot*0x50+0x3c);
   if(layer.part?.StartsWith("particle:",StringComparison.Ordinal)==true)throw new InvalidDataException("Particle emitter export is not supported: "+layer.part);
   var render=effects.ExportRenderer(layer);Mesh mesh=HissatsuActor.EffectMesh(render);if(mesh==null)throw new InvalidDataException("Effect mesh is missing.");
   if(custom&&mesh.subMeshCount!=1)throw new InvalidDataException("FBX effect export currently requires a single material/mesh part: "+layer.fbxName);
   BinaryFbxExporter.Scene scene=null;
   // Native parts and Quads retain their native mesh bytes. Only an imported
   // FBX needs the temporary conversion scene and vertex/weight allocations.
   if(custom&&!layer.quad){
   scene=new BinaryFbxExporter.Scene{BoneNames=rig.Names,Parents=rig.Parents,Bind=rig.Bind.Select(m=>Matrix4x4.Scale(new Vector3(1,1,-1))*m*Matrix4x4.Scale(new Vector3(1,1,-1))).ToArray()};scene.Materials.Add(new BinaryFbxExporter.Surface{Name="Effect"});
   var positions=custom?mesh.vertices:selected.Positions;var normals=custom?mesh.normals:selected.Normals;var uv=custom?mesh.uv:selected.UV;var triangles=custom?mesh.triangles:selected.Indices;var bones=new int[positions.Length,8];var weights=new float[positions.Length,8];
   for(int v=0;v<positions.Length;v++){if(custom||selected.BonePalette==null){bones[v,0]=!custom&&rig.ByHash.TryGetValue(selected.NodeHash,out int rigid)?rigid:0;weights[v,0]=1;}else for(int n=0;n<8;n++){weights[v,n]=selected.BoneWeights[v,n]/65535f;if(weights[v,n]>0)bones[v,n]=rig.ByHash[selected.BonePalette[selected.BoneIndices[v,n]]];}}
   scene.Meshes.Add(new BinaryFbxExporter.Geometry{Name="Effect",Positions=positions,Normals=normals,Uv=uv,Triangles=triangles,Bones=bones,Weights=weights,Colors=custom||layer.colors.Any(c=>c.enabled&&c.replaceColor)?Enumerable.Repeat(new Color32(255,255,255,255),positions.Length).ToArray():selected.Colors});
   }
   if(layer.quad){var result=NativeQuad(metadata,geometry,mesh,slot,rig.Hashes[0]);metadata=result.Metadata;geometry=result.Geometry;}
   else if(custom){var bytes=BinaryFbxExporter.Encode(scene);var settings=UniformFbxReader.Read(bytes).BindAutomatically(bytes,"effect.fbx",rig);settings.flipV=false;settings.meshSlots=new[]{slot};var sourceColors=Enumerable.Repeat(new Color32(255,255,255,255),mesh.triangles.Length).ToArray();var result=UniformFbxWriter.Build(metadata,geometry,settings,rig,vertexColors:sourceColors);metadata=result.Metadata;geometry=result.Geometry;}
   else{metadata=(byte[])metadata.Clone();var reader=new G4ModelParser.Binary(metadata,"Native effect scope");int table=reader.U16(4);for(int i=0;i<reader.U16(0x20);i++)if(i!=slot){Array.Clear(metadata,table+i*0x50+8,8);Array.Clear(metadata,table+i*0x50+0x30,4);}}
   if(!custom&&layer.colors.Any(c=>c.enabled&&c.replaceColor))geometry=HissatsuEffectNames.NeutralVertexHue(metadata,geometry,slot);
   // Empty mesh descriptors alone do not remove their vertex/index buffers.
   // Each private effect needs only its selected mesh, not another copy of
   // the source event's complete geometry. Preserve its native bytes/layout.
   var compact=CompactGeometry(metadata,geometry,slot);metadata=compact.Metadata;geometry=compact.Geometry;
   // Preserve the native shader/material contract and put authored geometry in
   // its selected slot. Every other mesh is empty in this private object.
   var model=G4ModelParser.Parse(metadata,geometry,"Export effect");var originalMaterial=model.Materials[selected.Material];var setup=CfgTable.Read(File.ReadAllBytes(Path.ChangeExtension(source,".objbin")),source);
   if(custom){
    // The selected sprite has no vertex weight/joint attributes. Preserve its
    // native rigid descriptor rather than the FBX writer's added skin palette.
    // The palette section itself is still rebuilt/validated for every mesh,
    // including empty slots, independently of this active-mesh descriptor.
    var binding=new G4ModelParser.Binary(metadata,"Custom effect binding");
    BitConverter.GetBytes(sourceBinding).CopyTo(metadata,binding.U16(4)+slot*0x50+0x3c);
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
   var obj=doc.objects.First(o=>o.id==layer.id);var names=custom?new[]{rig.Names[0]}:obj.bones.Select(b=>b.name).ToArray();if(names.Length==0)names=new[]{rig.Names[0]};
   Bounds animatedBounds=default;bool haveAnimatedBounds=false;
   if(sampled!=null){samples=sampled.Bones;colors=sampled.Colors;gains=sampled.Gains;parameters=sampled.Parameters;animatedBounds=sampled.Bounds;haveAnimatedBounds=sampled.HaveBounds;}
   else {
   for(int frame=0;frame<frames;frame++){
    runtime.Evaluate(frame,true);var rootPose=obj.Pose("",frame);bool visible=rootPose.visible&&render.enabled&&render.gameObject.activeInHierarchy&&frame>=layer.startFrame&&frame<=layer.endFrame;
    if(visible){var bounds=render.bounds;if(!haveAnimatedBounds){animatedBounds=bounds;haveAnimatedBounds=true;}else animatedBounds.Encapsulate(bounds);}
    foreach(var name in names){int at=rig.ByHash[G4TextureParser.Crc32(name)],parent=rig.Parents[at];Matrix4x4 world;
     if(custom)world=layer.quad?render.transform.localToWorldMatrix:render.transform.localToWorldMatrix*scene.Bind[0];else world=effects.World(layer.id,name);
     var parentName=parent<rig.Names.Length&&parent!=at?rig.Names[parent]:null;bool hasParent=!custom&&parentName!=null&&names.Contains(parentName);var local=hasParent?effects.World(layer.id,parentName).inverse*world:world;var pose=new MotionKey{position=local.GetColumn(3),rotation=local.rotation,scale=local.lossyScale};if(!hasParent&&!visible)pose.scale=Vector3.zero;
     uint hash=rig.Hashes[at];if(!samples.TryGetValue(hash,out var list))samples[hash]=list=new();list.Add(pose);
    }
    var displayed=render.sharedMaterials[custom?0:selected.Material<render.sharedMaterials.Length?selected.Material:0];var edited=layer.colors.FirstOrDefault(c=>c.enabled);var color=edited!=null&&edited.replaceColor?edited.Sample(frame):displayed.color;if(displayed.HasProperty("_ModelOpacity"))color.a*=displayed.GetFloat("_ModelOpacity");colors.Add(color);gains.Add(displayed.HasProperty("_Gain")?displayed.GetFloat("_Gain")-1:0);parameters.Add(Enumerable.Range(0,8).Select(i=>displayed.HasProperty("_Param"+i)?displayed.GetVector("_Param"+i):Vector4.zero).ToArray());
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
   int textureIndex=0;var unusedTextureRows=new HashSet<CfgTable.Row>();
   foreach(var row in setup.Rows){if(row.Name=="OBJ_BGN")row.Values[0]=stem;if(row.Name!="SETUP_PARAM"||row.Values.Length<2)continue;string kind=row.Text(0);if(kind=="NonUniformScale")row.Values[1]=0L;if(kind=="Skeleton"||kind=="Anime")row.Values[1]="common/"+directory+stem+".g4pkm";if(kind!="Texture")continue;string rel=row.Text(1).Replace("#/","").Replace('\\','/');string path=Path.Combine(DumpDataManager.Dx11Path,rel);if(!File.Exists(path))path=Path.Combine(DumpDataManager.CommonPath,rel);if(!File.Exists(path))throw new FileNotFoundException("Effect texture container missing",path);var container=File.ReadAllBytes(path);var textures=RawTexture.Read(container,path);textures.RemoveAll(t=>!originalMaterial.TextureHashes.Contains(t.Hash));if(textures.Count==0){unusedTextureRows.Add(row);continue;}foreach(var patch in (string.IsNullOrEmpty(layer.parentId)?Enumerable.Empty<EffectTextureOverride>():doc.effects.First(e=>e.id==layer.parentId).textures).Concat(layer.textures)){string name=patch.slot.Split('|')[0];var texture=textures.FirstOrDefault(t=>t.Name==name);if(custom)texture=textures.FirstOrDefault(t=>t.Hash==originalMaterial.TextureHashes[0]);if(texture==null)continue;texture.Dds=UniformTextureCodec.ToDds(new UniformMakerTexture{fileName=name,extension=patch.extension,width=patch.width,height=patch.height,mipCount=1,bytesBase64=patch.bytesBase64});BitConverter.GetBytes((ushort)patch.width).CopyTo(texture.Descriptor,24);BitConverter.GetBytes((ushort)patch.height).CopyTo(texture.Descriptor,26);}
    foreach(var texture in textures)if(privateTextures.TryGetValue(texture.Hash,out var renamed)){texture.Name=renamed;texture.Hash=G4TextureParser.Crc32(renamed);}
    string destination=directory+stem+"_"+(textureIndex++)+".g4tx";row.Values[1]="#/"+destination;WriteFile(root,"data/dx11/"+destination,RawTexture.WriteNativeLayout(container,container,textures));}
   setup.Rows.RemoveAll(r=>unusedTextureRows.Contains(r));
   WriteFile(root,"data/common/"+(objectPath??directory+stem+".objbin"),setup.Write());
  }finally{if(custom)CharacterManager.DestroyRuntimeObject(actor.Root);}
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
 static UniformFbxWriter.Result NativeQuad(byte[] metadata,byte[] geometry,Mesh mesh,int slot,uint root){
  var md=(byte[])metadata.Clone();var b=new G4ModelParser.Binary(md,"Native Quad template");int table=b.U16(4),record=table+slot*0x50;
  if(b.U8(record+0x42)!=7||(b.U16(record+0x3e)&255)!=32||b.U16(record+0x3c)!=0x100)throw new InvalidDataException("Native Quad template layout changed.");
  var vertices=mesh.vertices;var normals=mesh.normals;var uv=mesh.uv;var indices=mesh.triangles;
  int vertexBytes=(vertices.Length*32+15)&~15;var mg=new byte[(vertexBytes+indices.Length*2+15)&~15];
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
