using System;
using System.IO;
using System.Linq;
using UnityEngine;

internal static partial class BinaryFbxExporter
{
    const long MotionTick=46186158000L/60;
    internal const string MotionRoot = "CharMakerMotion";
    internal static byte[] EncodeMotion(MotionObject actor,int last)
    {
        if(actor.kind!=MotionObjectKind.Character || actor.bones.Count==0 || last<1 ||
           last>36000 || (long)(last+1)*(actor.bones.Count+2)>1000000)
            throw new InvalidDataException("Invalid skeleton or FBX animation exceeds sample limit.");
        var scene=new Scene { Actor=actor,LastFrame=last,Armature=MotionRoot,
            BoneNames=actor.bones.Select(b=>b.name).ToArray(),Parents=actor.bones.Select(b=>b.parent).ToArray(),
            Bind=new Matrix4x4[actor.bones.Count] };
        for(int i=0;i<actor.bones.Count;i++){
            var m=Matrix4x4.identity;
            for(int j=i;j>=0;j=scene.Parents[j]){
                var rest=actor.bones[j].rest;
                m=Matrix4x4.TRS(rest.position,rest.rotation,Vector3.one)*m;
            }
            scene.Bind[i]=m;
        }
        return Encode(scene);
    }

    static void AddAnimation(Scene scene,Node global,Node objects,Node links,long root,long[] bones,ref long id)
    {
        int count=scene.LastFrame+1;
        var times=Enumerable.Range(0,count).Select(i=>i*MotionTick).ToArray();
        Property(global,"TimeMode","enum",3);
        Property(global,"TimeSpanStart","KTime",0L);
        Property(global,"TimeSpanStop","KTime",times[count-1]);
        long stack=id++,layer=id++;
        var props=objects.Add("AnimationStack",stack,"Motion\0\u0001AnimStack","").Add("Properties70");
        foreach(string key in new[]{"Local","Reference"}){
            Property(props,key+"Start","KTime",0L);
            Property(props,key+"Stop","KTime",times[count-1]);
        }
        objects.Add("AnimationLayer",layer,"Base\0\u0001AnimLayer","");
        Connect(links,layer,stack);
        for(int i=-1;i<bones.Length;i++){
            string bone=i<0?"":scene.BoneNames[i];
            var track=scene.Actor.tracks.FirstOrDefault(t=>t.bone==bone);
            if(track==null||track.keys.Count==0)continue;
            var pos=new Vector3[count];var rot=new Vector3[count];
            for(int f=0;f<count;f++){
                var k=track.Sample(f);
                var m=ToFbx(Matrix4x4.TRS(k.position,k.rotation,Vector3.one));
                pos[f]=m.GetColumn(3);rot[f]=m.rotation.eulerAngles;
                if(f>0)for(int axis=0;axis<3;axis++)
                    rot[f][axis]=rot[f-1][axis]+Mathf.DeltaAngle(rot[f-1][axis],rot[f][axis]);
            }
            foreach(bool rotation in new[]{false,true}){
                long group=id++;
                var values=rotation?rot:pos;
                var attrs=objects.Add("AnimationCurveNode",group,(rotation?"R":"T")+"\0\u0001AnimCurveNode","").Add("Properties70");
                Connect(links,group,layer);
                links.Add("C","OP",group,i<0?root:bones[i],rotation?"Lcl Rotation":"Lcl Translation");
                for(int axis=0;axis<3;axis++){
                    string channel="d|"+"XYZ"[axis];
                    attrs.Add("P",channel,"Number","","A",(double)values[0][axis]);
                    long curve=id++;
                    var node=objects.Add("AnimationCurve",curve,"\0\u0001AnimCurve","");
                    node.Add("Default",(double)values[0][axis]);node.Add("KeyVer",4008);
                    node.Add("KeyTime",times);node.Add("KeyValueFloat",values.Select(v=>v[axis]).ToArray());
                    node.Add("KeyAttrFlags",new[]{24836});node.Add("KeyAttrDataFloat",new float[4]);
                    node.Add("KeyAttrRefCount",new[]{count});
                    links.Add("C","OP",curve,group,channel);
                }
            }
        }
    }
}
