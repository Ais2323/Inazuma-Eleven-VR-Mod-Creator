using System;using System.IO;using System.Linq;using UnityEngine;

[Serializable] public sealed class EffectMaterialColor {
 public int material;public string name;public bool enabled,replaceColor=true;public MotionTrack track=new();
 public Color baseColor=Color.white;
 public Color Sample(float frame){if(track.keys.Count==0)return baseColor;var key=track.Sample(frame);return new Color(key.position.x,key.position.y,key.position.z,Mathf.Clamp01(key.fov));}
 public void Put(int frame,Color color)=>track.Put(frame,new MotionKey{position=new Vector3(color.r,color.g,color.b),fov=Mathf.Clamp01(color.a)});
 internal void Validate(){if(material<0||track==null||track.keys==null)throw new InvalidDataException("Invalid effect color animation.");int previous=-1;foreach(var key in track.keys){if(key==null||key.frame<=previous||new[]{key.position.x,key.position.y,key.position.z,key.fov}.Any(v=>float.IsNaN(v)||float.IsInfinity(v)))throw new InvalidDataException("Invalid effect color key.");previous=key.frame;}}
}
