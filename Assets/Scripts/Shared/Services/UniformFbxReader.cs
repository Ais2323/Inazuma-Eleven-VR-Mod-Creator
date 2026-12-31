using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using G4Composition;
using G4Runtime;
using UnityEngine;

internal enum FbxImportMode { Model, Motion, Effect }

internal sealed class UniformFbxReader
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, UniformFbxReader> parsedFiles = new();
    internal static UniformFbxReader Read(UniformFbxModel model)
    {
        var parsed = parsedFiles.GetValue(model.bytesBase64, value => Read(Convert.FromBase64String(value)));
        if (model.meshIndices == null || model.meshIndices.Length == 0) return parsed;
        if (model.meshIndices.Any(i => i < 0 || i >= parsed.Parts.Length)) throw new InvalidDataException("FBX mesh selection exceeds the source file.");
        return new UniformFbxReader { Bones = parsed.Bones, Parts = model.meshIndices.Select(i => parsed.Parts[i]).ToArray(), ExportPose = parsed.ExportPose };
    }
    internal sealed class Bone { internal string Name; internal Matrix4x4 Bind; }
    internal sealed class Part { internal string Name; internal Vector3[] Positions, Normals; internal Vector2[] Uv; internal int[,] Bones; internal float[,] Weights; }
    internal Bone[] Bones;
    internal int[] Parents;
    internal MotionKey[][] Samples;
    internal Part[] Parts;
    Dictionary<uint, Matrix4x4> ExportPose;
    [DllImport("UniformFbx", CallingConvention = CallingConvention.Cdecl)]
    static extern int uniform_fbx_read(byte[] data, UIntPtr size, out IntPtr output, out UIntPtr outputSize, StringBuilder error, UIntPtr errorSize);
    [DllImport("UniformFbx", CallingConvention = CallingConvention.Cdecl)] static extern void uniform_fbx_free(IntPtr data);

    [DllImport("UniformFbx", CallingConvention = CallingConvention.Cdecl)]
    static extern int effect_fbx_read(byte[] data, UIntPtr size, out IntPtr output, out UIntPtr outputSize, StringBuilder error, UIntPtr errorSize);
    internal static UniformFbxReader Read(byte[] bytes) => Read(bytes, FbxImportMode.Model);
    internal static UniformFbxReader ReadEffect(byte[] bytes) => Read(bytes, FbxImportMode.Effect);
    [DllImport("UniformFbx", CallingConvention = CallingConvention.Cdecl)]
    static extern int effect_fbx_motion(byte[] data, UIntPtr size, out IntPtr output, out UIntPtr outputSize, StringBuilder error, UIntPtr errorSize, int lastFrame);
    internal static UniformFbxReader ReadEffectMotion(byte[] bytes, int lastFrame)
    {
        try { return Read(bytes, FbxImportMode.Effect, lastFrame); }
        catch (EntryPointNotFoundException ex) {
            bool chinese = Application.systemLanguage == SystemLanguage.ChineseTraditional ||
                           Application.systemLanguage == SystemLanguage.ChineseSimplified;
            string message = Application.isEditor
                ? (chinese ? "Unity 仍載入舊版 UniformFbx.dll。請儲存工作，完整關閉並重開 Unity，再匯入 FBX。只停止播放無法更新 DLL。"
                           : "Unity loaded an older UniformFbx.dll. Save your work and restart the Unity Editor before importing FBX. Stopping Play Mode alone cannot reload the DLL.")
                : (chinese ? "請關閉編輯器，更新完整程式（含新版 UniformFbx.dll），再重新開啟。"
                           : "Close the app and install the complete update including UniformFbx.dll before restarting.");
            throw new InvalidOperationException(message, ex);
        }
    }
    [DllImport("UniformFbx", CallingConvention = CallingConvention.Cdecl)]
    static extern int character_fbx_motion(byte[] data, UIntPtr size, out IntPtr output, out UIntPtr length, StringBuilder error, UIntPtr capacity, int take);

    internal static byte[] ReadPacket(byte[] bytes, FbxImportMode mode, int? lastFrame = null, int take = -1)
    {
        bool effect = mode == FbxImportMode.Effect;
        if (bytes.Length == 0 || bytes.Length > 64 * 1024 * 1024) throw new InvalidDataException("FBX must be between 1 byte and 64 MB.");
        var error = new StringBuilder(4096); IntPtr output = IntPtr.Zero;
        try {
            UIntPtr size;
            int ok = mode == FbxImportMode.Motion ? character_fbx_motion(bytes,(UIntPtr)bytes.Length,out output,out size,error,(UIntPtr)4096,take)
                   : lastFrame.HasValue ? effect_fbx_motion(bytes, (UIntPtr)bytes.Length, out output, out size, error, (UIntPtr)4096, lastFrame.Value)
                   : effect ? effect_fbx_read(bytes, (UIntPtr)bytes.Length, out output, out size, error, (UIntPtr)4096)
                            : uniform_fbx_read(bytes, (UIntPtr)bytes.Length, out output, out size, error, (UIntPtr)4096);
            if (ok == 0) throw new InvalidDataException(error.ToString());
            if (size.ToUInt64() > 256 * 1024 * 1024) throw new InvalidDataException("FBX geometry exceeds memory limit.");
            byte[] packet = new byte[(int)size.ToUInt64()]; Marshal.Copy(output, packet, 0, packet.Length);
            return packet;
        }
        finally { if (output != IntPtr.Zero) uniform_fbx_free(output); }
    }

    static UniformFbxReader Read(byte[] bytes, FbxImportMode mode, int? lastFrame = null)
    {
            bool effect = mode == FbxImportMode.Effect;
            var packet = ReadPacket(bytes,mode,lastFrame);
            using var stream = new MemoryStream(packet); using var reader = new BinaryReader(stream, Encoding.UTF8);
            uint version = reader.ReadUInt32();
            bool rig = effect && version == 0x32424655;
            if (!rig && version != 0x31424655) throw new InvalidDataException("Unsupported FBX bridge version.");
            int Count(int max) { int count = reader.ReadInt32(); if (count < 0 || count > max) throw new InvalidDataException("Invalid FBX element count."); return count; }
            string Name() { int length = Count(1024 * 1024); var data = reader.ReadBytes(length); if (data.Length != length) throw new EndOfStreamException(); return Encoding.UTF8.GetString(data); }
            Vector3 Vec3() => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var result = new UniformFbxReader { Bones = new Bone[Count(4096)] };
            if (rig) result.Parents = new int[result.Bones.Length];
            result.ExportPose = ReadExportPose(bytes);
            for (int i = 0; i < result.Bones.Length; i++) {
                var bone = new Bone { Name = Name() }; var matrix = new Matrix4x4();
                for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) matrix[r, c] = reader.ReadSingle();
                bone.Bind = matrix; result.Bones[i] = bone;
                if (rig) {
                    int parent = reader.ReadInt32();
                    if (parent < -1 || parent >= i) throw new InvalidDataException("Invalid effect FBX bone hierarchy.");
                    result.Parents[i] = parent;
                }
            }
            result.Parts = new Part[Count(256)];
            for (int i = 0; i < result.Parts.Length; i++) {
                string name = Name(); int count = Count(2 * 1024 * 1024);
                if (count == 0 || count % 3 != 0) throw new InvalidDataException("FBX has empty or invalid mesh: " + name);
                var part = new Part { Name = name, Positions = new Vector3[count], Normals = new Vector3[count], Uv = new Vector2[count], Bones = new int[count, 8], Weights = new float[count, 8] };
                for (int v = 0; v < count; v++) {
                    part.Positions[v] = Vec3(); part.Normals[v] = Vec3().normalized; part.Uv[v] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                    for (int w = 0; w < 8; w++) part.Bones[v, w] = reader.ReadInt32();
                    float total = 0;
                    for (int w = 0; w < 8; w++) { float value = reader.ReadSingle(); if (value < 0 || float.IsNaN(value) || float.IsInfinity(value)) throw new InvalidDataException("Invalid FBX skin weight."); part.Weights[v, w] = value; total += value;
                        if (value > 0 && (part.Bones[v, w] < 0 || part.Bones[v, w] >= result.Bones.Length)) throw new InvalidDataException("Invalid FBX skin bone."); }
                    if (total <= 0) throw new InvalidDataException("FBX has an unweighted vertex: " + name);
                    for (int w = 0; w < 8; w++) part.Weights[v, w] /= total;
                }
                result.Parts[i] = part;
            }
            if (rig && lastFrame >= 0 && stream.Position < stream.Length) {
                int count = Count(36001);
                if (count == 0 || (long)count * result.Bones.Length * 40 != stream.Length - stream.Position)
                    throw new InvalidDataException("Invalid FBX animation packet.");
                result.Samples = result.Bones.Select(_ => new MotionKey[count]).ToArray();
                for (int frame = 0; frame < count; frame++) foreach (var track in result.Samples) {
                    var pos = Vec3();
                    var scale = Vec3();
                    var q = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    float norm = pos.sqrMagnitude + scale.sqrMagnitude + Quaternion.Dot(q, q);
                    if (float.IsNaN(norm) || float.IsInfinity(norm) || Quaternion.Dot(q, q) < 1e-8f)
                        throw new InvalidDataException("Invalid FBX animation transform.");
                    track[frame] = new MotionKey { frame = frame, position = pos, scale = scale, rotation = q.normalized };
                }
            }
            if (stream.Position != stream.Length || result.Parts.Length == 0) throw new InvalidDataException("Invalid FBX geometry packet.");
            return result;
    }

    internal static string Canonical(string value) => value.Split('|', ':').Last().ToLowerInvariant().Replace("_wgt_1_0", "");
    internal UniformFbxModel BindAutomatically(byte[] bytes, string fileName, G4Skeleton rig)
    {
        var model = new UniformFbxModel { fileName = fileName, bytesBase64 = Convert.ToBase64String(bytes), meshSlots = new int[Parts.Length],
            restoreBindPose = ExportPose != null };
        foreach (var bone in Bones) {
            int index = HumanoidBoneMapping.ModelTarget(bone.Name,rig.Names);
            model.bones.Add(new UniformFbxBoneBinding { sourceName = bone.Name, targetHash = index >= 0 ? rig.Hashes[index] : 0 });
        }
        return model;
    }

    static string ExportPoseTag(byte[] bytes)
    {
        byte[] marker = Encoding.ASCII.GetBytes(BinaryFbxExporter.ArmatureName + "_B");
        for (int i = 0; i <= bytes.Length - marker.Length; i++) {
            if (bytes[i] != marker[0]) continue;
            int length = 1;
            while (length < marker.Length && bytes[i + length] == marker[length]) length++;
            if (length == marker.Length) {
                int end = i + length;
                while (end < bytes.Length && end - i < 128 && (bytes[end] >= '0' && bytes[end] <= '9' || bytes[end] == '_' || bytes[end] == '-' || bytes[end] == 'C' || bytes[end] == 'H')) end++;
                return Encoding.ASCII.GetString(bytes, i, end - i);
            }
        }
        return null;
    }

    static Dictionary<uint, Matrix4x4> ReadExportPose(byte[] bytes)
    {
        // DCC applications can change rest-bone axes and remove rest scales.
        // The source body tag reproduces the exact NativeBodyShape deformation
        // to undo before applying the destination preview's body settings.
        string tag = ExportPoseTag(bytes);
        if (tag == null) return null;
        var match = Regex.Match(tag, @"_B(\d+)_C(-?\d+)_H(\d+)$");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out int attribute) || attribute < 0 || attribute > 17 ||
            !int.TryParse(match.Groups[2].Value, out int chest) || chest < -1 || chest > 2 ||
            !int.TryParse(match.Groups[3].Value, out int hem) || hem < 0 || hem > 2)
            throw new InvalidDataException("Invalid exported FBX body settings.");
        string directory = Path.Combine(DumpDataManager.CommonPath, "gamedata", "character");
        string path = CharacterIdentityCatalog.Find(directory, "chara_model_");
        var body = CfgTable.Read(File.ReadAllBytes(path), path).Rows.FirstOrDefault(r => NativeBodyTypes.IsBody(r) && r.Int(4) == attribute)
            ?? throw new InvalidDataException("The exported FBX body is missing from this game data.");
        var rig = NativeBodyShape.Skeleton(body);
        var pose = G4ModelLoader.BuildDeformedBind(rig, NativeBodyShape.Outfit(body, chest, hem));
        var mirror = Matrix4x4.Scale(new Vector3(1, 1, -1));
        return Enumerable.Range(0, rig.Hashes.Length).ToDictionary(i => rig.Hashes[i], i => mirror * pose[i] * mirror);
    }

    internal void BindMesh(UniformFbxModel settings, G4Skeleton rig, int slot, out Mesh mesh, out uint[] hashes, out ushort[] weights)
    {
        settings.Validate();
        if (settings.bones.Count != Bones.Length || settings.meshSlots.Length != Parts.Length) throw new InvalidDataException("FBX binding does not match the source file.");
        var mirror = Matrix4x4.Scale(new Vector3(1, 1, -1));
        var transforms = new Matrix4x4[Bones.Length];
        var skinTransforms = settings.restoreBindPose ? new Matrix4x4[Bones.Length] : null;
        for (int i = 0; i < Bones.Length; i++) {
            if (settings.bones[i].sourceName != Bones[i].Name || !rig.ByHash.TryGetValue(settings.bones[i].targetHash, out int target)) throw new InvalidDataException("Missing target bone: " + Bones[i].Name);
            // Vertices are already in normalized scene/world space. FBX bone
            // axes (including Blender's bone rolls) need not match G4 axes.
            // Copy weights to the target skeleton without rotating that baked
            // rest geometry a second time; only align the bone anchor positions.
            Vector3 sourceAnchor = Bones[i].Bind.GetColumn(3);
            Vector3 targetAnchor = (mirror * rig.Bind[target] * mirror).GetColumn(3);
            transforms[i] = Matrix4x4.TRS(targetAnchor, Quaternion.identity, Vector3.one * settings.scale) * Matrix4x4.Translate(-sourceAnchor);
            if (skinTransforms != null) {
                uint sourceHash = G4TextureParser.Crc32(Bones[i].Name.Split('|', ':').Last());
                if (ExportPose == null || !ExportPose.TryGetValue(sourceHash, out var sourceBind) && !ExportPose.TryGetValue(settings.bones[i].targetHash, out sourceBind))
                    throw new InvalidDataException("The exported FBX body does not contain bone " + Bones[i].Name);
                skinTransforms[i] = sourceBind * (mirror * rig.Bind[target] * mirror).inverse;
            }
        }
        var positions = new List<Vector3>(); var normals = new List<Vector3>(); var uv = new List<Vector2>(); var hashList = new List<uint>(); var weightList = new List<ushort>();
        for (int p = 0; p < Parts.Length; p++) {
            if (settings.meshSlots[p] != slot) continue; var part = Parts[p];
            for (int v = 0; v < part.Positions.Length; v++) {
                Vector3 point = Vector3.zero, normal = Vector3.zero; int sum = 0, first = weightList.Count;
                Matrix4x4 skin = Matrix4x4.zero, skinNormal = Matrix4x4.zero;
                for (int w = 0; w < 8; w++) {
                    float amount = part.Weights[v, w]; int source = part.Bones[v, w];
                    if (amount > 0) { point += transforms[source].MultiplyPoint3x4(part.Positions[v]) * amount; normal += transforms[source].inverse.transpose.MultiplyVector(part.Normals[v]) * amount; }
                    if (amount > 0 && skinTransforms != null) {
                        Matrix4x4 transform = skinTransforms[source], normalTransform = transform.inverse.transpose;
                        for (int row = 0; row < 4; row++) for (int column = 0; column < 4; column++) {
                            skin[row, column] += transform[row, column] * amount;
                            skinNormal[row, column] += normalTransform[row, column] * amount;
                        }
                    }
                    hashList.Add(amount > 0 ? settings.bones[source].targetHash : 0); ushort quantized = (ushort)Mathf.RoundToInt(amount * 65535); weightList.Add(quantized); sum += quantized;
                }
                weightList[first] = checked((ushort)(weightList[first] + 65535 - sum));
                if (skinTransforms != null) {
                    if (Mathf.Abs(skin.determinant) < 1e-10f) throw new InvalidDataException("FBX has a singular skin bind transform.");
                    point = skin.inverse.MultiplyPoint3x4(part.Positions[v]) * settings.scale;
                    normal = skinNormal.inverse.MultiplyVector(part.Normals[v]);
                }
                if (new[] { point.x, point.y, point.z, normal.x, normal.y, normal.z, part.Uv[v].x, part.Uv[v].y }.Any(value => float.IsNaN(value) || float.IsInfinity(value))) throw new InvalidDataException("FBX has non-finite geometry.");
                positions.Add(point); normals.Add(normal.normalized); uv.Add(new Vector2(part.Uv[v].x, settings.flipV ? 1 - part.Uv[v].y : part.Uv[v].y));
            }
        }
        if (positions.Count > ushort.MaxValue) throw new InvalidDataException("A target mesh exceeds 65,535 vertices. Split it between more target slots.");
        // ufbx preserves FBX face winding while converting to left-handed axes.
        // Unity's front faces use the opposite winding. Reverse each triangle
        // once here; the G4 encoder handles its own handedness conversion later.
        var indices = Enumerable.Range(0, positions.Count).ToArray();
        for (int i = 0; i < indices.Length; i += 3) { indices[i + 1] = i + 2; indices[i + 2] = i + 1; }
        mesh = new Mesh { name = "FBX_" + slot }; mesh.SetVertices(positions); mesh.SetNormals(normals); mesh.SetUVs(0, uv); mesh.triangles = indices; mesh.RecalculateBounds(); hashes = hashList.ToArray(); weights = weightList.ToArray();
    }
}
