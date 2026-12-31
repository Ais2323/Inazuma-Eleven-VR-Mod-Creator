using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

// Resource numbers are one-based within a single document. Zero keeps legacy inline data.
// Build a detached view instead of rewriting tracks in the live editor while saving.
internal sealed class MotionArchive {
    [Serializable] sealed class Bank {
        public List<string> motionResourcesV1 = new();
    }
    readonly Bank bank;
    readonly Dictionary<string,int> ids = new(StringComparer.Ordinal);
    readonly bool reading;
    MotionArchive(Bank source = null) {
        reading = source != null;
        bank = source ?? new Bank();
    }

    int Store(string data) {
        if (ids.TryGetValue(data,out int id)) return id;
        bank.motionResourcesV1.Add(data);
        ids.Add(data,id=bank.motionResourcesV1.Count);
        return id;
    }

    string Get(int id,string prefix) {
        var entries = bank.motionResourcesV1;
        if (entries == null || id <= 0 || id > entries.Count ||
            entries[id-1]?.StartsWith(prefix,StringComparison.Ordinal) != true)
            throw new InvalidDataException("Missing or invalid motion resource " + id);
        return entries[id-1].Substring(prefix.Length);
    }

    // Each key uses 53 bytes. Preserve the original floats exactly, including scale,
    // visibility and keys beyond the current end of a shortened clip.
    static string Encode(List<MotionKey> keys) {
        using var bytes = new MemoryStream(checked(keys.Count*53));
        using var w = new BinaryWriter(bytes);
        void Vector(Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        foreach (var k in keys) {
            w.Write(k.frame); w.Write(k.expression); w.Write(k.visible);
            Vector(k.position);
            w.Write(k.rotation.x); w.Write(k.rotation.y); w.Write(k.rotation.z); w.Write(k.rotation.w);
            Vector(k.scale); w.Write(k.fov);
        }
        return "keys:" + Convert.ToBase64String(bytes.GetBuffer(),0,(int)bytes.Length);
    }
    static List<MotionKey> Decode(string encoded) {
        byte[] bytes = Convert.FromBase64String(encoded);
        if (bytes.Length == 0 || bytes.Length % 53 != 0) throw new InvalidDataException("Invalid motion key data.");
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Vector3 Vector() => new(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        var keys = new List<MotionKey>(bytes.Length/53);
        while (reader.BaseStream.Position < bytes.Length) {
            keys.Add(new MotionKey {
                frame=reader.ReadInt32(), expression=reader.ReadInt32(), visible=reader.ReadBoolean(),
                position=Vector(),
                rotation=new Quaternion(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()),
                scale=Vector(), fov=reader.ReadSingle()
            });
        }
        return keys;
    }
    MotionTrack Track(MotionTrack track) {
        if (track == null) return null;
        if (reading) {
            if (track.keyResource == 0) return track;
            if (track.keys?.Count > 0) throw new InvalidDataException("Ambiguous motion keys.");
            return new MotionTrack {bone=track.bone, keys=Decode(Get(track.keyResource,"keys:"))};
        }
        if (track.keys == null || track.keys.Count < 8) return track;
        return new MotionTrack {bone=track.bone, keyResource=Store(Encode(track.keys))};
    }

    EffectLayer Layer(EffectLayer source) {
        if (source == null) return null;
        var layer = source.ShallowCopy();
        if (reading && layer.fbxResource != 0) {
            layer.fbxBase64 = Get(layer.fbxResource,"fbx:");
            layer.fbxResource = 0;
        } else if (!reading && layer.IsFbx) {
            layer.fbxResource = Store("fbx:"+layer.fbxBase64);
            layer.fbxBase64 = null;
        }
        return layer;
    }
    MotionBodyPose Body(MotionBodyPose source) {
        var body = source?.ShallowCopy();
        if (body != null) body.tracks = body.tracks?.Select(Track).ToList();
        return body;
    }
    MotionObject Actor(MotionObject source) {
        var actor = source?.ShallowCopy();
        if (actor == null) return null;
        actor.tracks = actor.tracks?.Select(Track).ToList();
        actor.bodyVariants = actor.bodyVariants?.Select(Body).ToList();
        return actor;
    }
    MotionMakerDocument Motion(MotionMakerDocument source) {
        var motion = source?.ShallowCopy();
        if (motion == null) return null;
        motion.objects = motion.objects?.Select(Actor).ToList();
        motion.effects = motion.effects?.Select(Layer).ToList();
        return motion;
    }
    EffectMakerDocument Effect(EffectMakerDocument source) {
        var effect = source?.ShallowCopy();
        if (effect != null) effect.motion = Motion(effect.motion);
        return effect;
    }
    HissatsuMotionClip Clip(HissatsuMotionClip source) {
        var clip = source?.ShallowCopy();
        if (clip == null) return null;
        clip.authoredMotion = Motion(clip.authoredMotion);
        clip.effects = Effect(clip.effects);
        return clip;
    }
    HissatsuClipSequence Sequence(HissatsuClipSequence source) {
        var seq = source?.ShallowCopy();
        if (seq != null) seq.clips = seq.clips?.Select(Clip).ToList();
        return seq;
    }
    object Project(object source) {
        switch(source) {
            case HissatsuMakerDocument skill:
                var copy = skill.ShallowCopy();
                copy.sequences = copy.sequences?.Select(Sequence).ToList();
                return copy;
            case HissatsuMotionClip clip: return Clip(clip);
            case EffectMakerDocument effect: return Effect(effect);
            case MotionMakerDocument motion: return Motion(motion);
            default: return source;
        }
    }
    internal static string Save(object source) {
        var archive = new MotionArchive();
        string json = JsonUtility.ToJson(archive.Project(source));
        if (archive.bank.motionResourcesV1.Count == 0) return json;
        return json.Substring(0,json.Length-1) + "," + JsonUtility.ToJson(archive.bank).Substring(1);
    }
    internal static T Load<T>(string json) {
        var doc = JsonUtility.FromJson<T>(json);
        if (json.IndexOf("\"keyResource\"",StringComparison.Ordinal)<0 &&
            json.IndexOf("\"fbxResource\"",StringComparison.Ordinal)<0) return doc;
        var bank = json.IndexOf("\"motionResourcesV1\"",StringComparison.Ordinal)<0 ? new Bank() : JsonUtility.FromJson<Bank>(json);
        return (T)new MotionArchive(bank).Project(doc);
    }
    internal static T Copy<T>(T source) => Load<T>(Save(source));
}
