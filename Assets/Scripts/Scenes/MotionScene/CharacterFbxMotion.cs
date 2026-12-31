using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

internal sealed class CharacterFbxMotion
{
    internal string[] names,takes;
    internal int[] parents,kind;
    internal Pose[] rest;
    Pose[] poses;
    byte[] channels;
    internal int Last => poses==null ? -1 : poses.Length/names.Length-1;
    Pose At(int frame,int i)=>i<0?Pose.identity:frame<0?rest[i]:poses[frame*names.Length+i];

    internal static CharacterFbxMotion Read(byte[] source,int take=-1)
    {
        var bytes=UniformFbxReader.ReadPacket(source,FbxImportMode.Motion,take:take);
        using var r=new BinaryReader(new MemoryStream(bytes));
        string Name()=>Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
        Pose ReadPose(){
            var p=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            var q=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            if(!float.IsFinite(p.sqrMagnitude+Quaternion.Dot(q,q))||Quaternion.Dot(q,q)<1e-8f)
                throw new InvalidDataException("Invalid FBX pose.");
            return new Pose(p,q.normalized);
        }
        int n=r.ReadInt32();
        var m=new CharacterFbxMotion{names=new string[n],parents=new int[n],kind=new int[n],rest=new Pose[n]};
        for(int i=0;i<n;i++){
            m.names[i]=Name();m.parents[i]=r.ReadInt32();m.kind[i]=r.ReadInt32();m.rest[i]=ReadPose();
            if(m.parents[i]>=i||m.parents[i]<-1)throw new InvalidDataException("Invalid FBX hierarchy.");
        }
        m.takes=new string[r.ReadInt32()];
        for(int i=0;i<m.takes.Length;i++)m.takes[i]=Name();
        if(take>=0){
            m.channels=r.ReadBytes(n);
            m.poses=new Pose[checked(r.ReadInt32()*n)];
            for(int i=0;i<m.poses.Length;i++)m.poses[i]=ReadPose();
        }
        return m;
    }

    internal Dictionary<int,int> Auto(MotionObject actor)
    {
        var map=new Dictionary<int,int>();
        foreach(var rule in HumanoidBoneMapping.Rules){
            int target=actor.bones.FindIndex(b=>b.name==rule.game);
            if(target<0)continue;
            int parent=actor.bones[target].parent;
            while(parent>=0&&!map.ContainsKey(parent))parent=actor.bones[parent].parent;
            int best=0,match=-1;
            for(int i=0;i<names.Length;i++){
                if(kind[i]==0||map.ContainsValue(i))continue;
                int score=HumanoidBoneMapping.Score(names[i],rule);
                if(score==0)continue;
                score=score*10+kind[i];
                if(parent>=0){
                    int p=parents[i];
                    while(p>=0&&p!=map[parent])p=parents[p];
                    if(p>=0)score+=3;
                    else if(score<40)continue;
                    // Use a known left/right reference only to break ties.
                    int reference=actor.bones.FindIndex(b=>b.name=="l_s_1_0");
                    int opposite=actor.bones.FindIndex(b=>b.name=="r_s_1_0");
                    if(map.TryGetValue(reference,out int left)&&map.TryGetValue(opposite,out int right)){
                        var axis=rest[left].position-rest[right].position;
                        float side=Vector3.Dot(axis,rest[i].position-(rest[left].position+rest[right].position)*.5f);
                        if(rule.game.StartsWith("l_")&&side>0||rule.game.StartsWith("r_")&&side<0)score++;
                    }
                }
                if(score>best){best=score;match=i;}
                else if(score==best)match=-1;
            }
            if(match>=0)map[target]=match;
        }
        return map;
    }

    static Quaternion RestWorld(MotionObject actor,int i){
        var q=Quaternion.identity;
        for(;i>=0;i=actor.bones[i].parent)q=actor.bones[i].rest.rotation*q;
        return q;
    }

    // Bake only selected channels into a private copy. Hold the old interpolation
    // just outside the replaced interval even for sparsely keyed source clips.
    internal MotionObject Bake(MotionObject actor,Dictionary<int,int> map,int start,int duration,bool move,Vector3 origin,int first=0,int last=-1)
    {
        if(last==-1)last=Last;
        if(first<0||last<first||last>Last||Last<1||map.Count==0||start>int.MaxValue-(last-first))return null;
        if(map.Values.Distinct().Count()!=map.Count)throw new InvalidDataException(LocalizationManager.GetText("FbxDuplicate","MotionScene"));
        var result=actor.ShallowCopy();
        result.tracks=actor.tracks.Select(t=>new MotionTrack{bone=t.bone,keys=new List<MotionKey>(t.keys)}).ToList();
        bool changed=false,written=false;
        void Replace(string bone,Action<int,MotionKey> apply){
            var keys=result.Track(bone).keys;
            int end=start+(last-first);
            keys.RemoveAll(k=>k.frame>=start&&k.frame<=end);
            void Add(int f){
                if(keys.Any(k=>k.frame==f))return;
                var value=actor.Pose(bone,f);value.frame=f;keys.Add(value);
            }
            if(start>0)Add(start-1);
            if(end<duration)Add(end+1);
            for(int f=0;f<=last-first;f++){
                var value=actor.Pose(bone,start+f);
                value.frame=start+f;apply(first+f,value);keys.Add(value);
            }
            keys.Sort((a,b)=>a.frame.CompareTo(b.frame));
        }
        // FBX exporters often bake a constant translation curve for every joint.
        // Measure actual movement over the take, including stretches held throughout a crop.
        bool Travels(Func<int,Vector3> position){
            var originPoint=position(0);
            for(int f=1;f<=Last;f++)
                if((position(f)-originPoint).sqrMagnitude>1e-10f)return true;
            return false;
        }
        int hip=actor.bones.FindIndex(b=>b.name=="c_c_1_0");
        int hips=-1;
        bool importTravel=move&&map.TryGetValue(hip,out hips)&&Travels(f=>At(f,hips).position);
        foreach(var pair in map){
            int t=pair.Key,s=pair.Value,p=actor.bones[t].parent;
            while(p>=0&&!map.ContainsKey(p))p=actor.bones[p].parent;
            int ancestor=p<0?parents[s]:map[p];
            bool keyed=false;
            for(int j=s;j>=0&&j!=ancestor;j=parents[j])keyed|=(channels[j]&1)!=0;
            // Hip travel belongs to the optional actor movement. Child translations
            // are local offsets, so they must not include motion inherited from the parent.
            var target=actor.bones[t];
            Quaternion Local(int f)=>Quaternion.Inverse(At(f,ancestor).rotation)*At(f,s).rotation;
            var reference=Local(-1);
            var basis=Quaternion.Inverse(RestWorld(actor,t))*rest[s].rotation;
            var initial=Local(first);
            int parent=parents[s];
            Vector3 Offset(int f){
                var pose=At(f,parent);
                return Quaternion.Inverse(pose.rotation)*(At(f,s).position-pose.position);
            }
            bool translate=t!=hip&&(channels[s]&2)!=0&&Travels(Offset);
            bool anchorHip=t==hip&&importTravel;
            if(!keyed&&!translate&&!anchorHip)continue;
            written|=keyed||translate;
            var anchor=anchorHip?actor.Pose(target.name,start).position:Vector3.zero;
            var bind=Offset(-1);
            var axes=Quaternion.Inverse(RestWorld(actor,target.parent))*At(-1,parent).rotation;
            float length=target.rest.position.magnitude;
            float ratio=bind.magnitude>1e-6f&&length>1e-6f?length/bind.magnitude:1f;
            var initialOffset=Offset(first);
            Replace(target.name,(f,k)=>{
                // Replace only the channels present in the take. Preserve authored
                // local positions on rotation-only joints and avoid applying hip travel twice.
                if(anchorHip)k.position=anchor;
                if(translate){
                    var offset=Offset(f);
                    changed|=(offset-initialOffset).sqrMagnitude>1e-10f;
                    var delta=axes*(offset-bind)*ratio;
                    k.position=target.rest.position+(delta.sqrMagnitude>1e-12f?delta:Vector3.zero);
                }
                if(!keyed)return;
                var local=Local(f);
                changed|=Mathf.Abs(Quaternion.Dot(local,initial))<.9999999f;
                k.rotation=(target.rest.rotation*basis*Quaternion.Inverse(reference)*local*Quaternion.Inverse(basis)).normalized;
            });
        }
        if(importTravel){
            written=true;
            Vector3 initialPosition=At(first,hips).position;
            Replace("",(f,k)=>{
                Vector3 delta=At(f,hips).position-initialPosition;
                changed|=delta.sqrMagnitude>1e-10f;
                k.position=origin+delta;
            });
        }
        return changed||((first!=0||last!=Last)&&written)?result:null;
    }
}
