using System;
using System.Collections;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using G4Composition;
using SFB;
using UnityEngine;
using UnityEngine.Networking;

// Store interleaved little-endian PCM16 so preview and offline export share
// one decoder and saved documents never depend on the original file path.
internal static class ExternalEffectSound {
    internal const string Bank = "cm_external";
    internal const int MaxSeconds = 30;

    internal static bool Supported(int frames, int rate, int channels) =>
        channels >= 1 && channels <= 2 && rate >= 8000 && rate <= 192000 &&
        frames > 0 && frames <= MaxSeconds * rate;

    internal static EffectAudioLayer Create(string name, float[] samples, int rate, int channels) {
        if (channels < 1 || samples.Length % channels != 0 || !Supported(samples.Length / channels, rate, channels))
            throw new InvalidDataException("Invalid external sound format.");
        var bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) {
            if (!float.IsFinite(samples[i])) throw new InvalidDataException("Invalid audio sample.");
            int value = (int)Math.Round(Math.Max(-1, Math.Min(1, samples[i])) * 32767);
            bytes[2*i] = (byte)value;
            bytes[2*i+1] = (byte)(value >> 8);
        }
        return new EffectAudioLayer {
            bank = Bank, cue = "pcm_" + Guid.NewGuid().ToString("N"),
            externalFileName = Path.GetFileName(name), externalRate = rate,
            externalChannels = channels, externalPcm = Convert.ToBase64String(bytes)
        };
    }

    internal static void Validate(EffectAudioLayer layer) {
        var data = layer.externalPcm;
        if (layer.shout || string.IsNullOrEmpty(data) || data.Length % 4 != 0 ||
            data.Length > 30720000 || layer.externalChannels < 1 || layer.externalChannels > 2)
            throw new InvalidDataException("Invalid external sound.");
        int padding = data.EndsWith("==", StringComparison.Ordinal) ? 2 :
            data.EndsWith("=", StringComparison.Ordinal) ? 1 : 0;
        // Check the complete payload without allocating a decoded sound on every validation.
        for (int i = 0; i < data.Length - padding; i++) {
            char c = data[i];
            if ((uint)(c-'A') >= 26 && (uint)(c-'a') >= 26 && (uint)(c-'0') >= 10 && c != '+' && c != '/')
                throw new InvalidDataException("Invalid external sound encoding.");
        }
        int size = data.Length / 4 * 3 - padding;
        int stride = 2 * layer.externalChannels;
        if (size % stride != 0 || !Supported(size / stride, layer.externalRate, layer.externalChannels))
            throw new InvalidDataException("Invalid external sound length.");
    }

    internal static VoicePreviewAudio.Result Decode(EffectAudioLayer layer, CancellationToken token) {
        Validate(layer);
        token.ThrowIfCancellationRequested();
        var bytes = Convert.FromBase64String(layer.externalPcm);
        if (bytes.Length == 0 || bytes.Length % (2 * layer.externalChannels) != 0)
            throw new InvalidDataException("Incomplete external sound.");
        var samples = new float[bytes.Length / 2];
        for (int i = 0; i < samples.Length; i++) {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            samples[i] = (short)(bytes[2*i] | bytes[2*i+1] << 8) / 32768f;
        }
        return new VoicePreviewAudio.Result {
            Bank = Bank, Samples = samples, SampleRate = layer.externalRate, Channels = layer.externalChannels
        };
    }
}

public sealed partial class EffectSceneController {
    void ImportExternalAudio() {
        if (Loading.IsRunning) return;
        var files = StandaloneFileBrowser.OpenFilePanel(T("AudioImportExternal"), "",
            new[] { new ExtensionFilter("Audio", "wav", "mp3", "ogg", "aiff", "aif") }, false);
        if (files == null || files.Length == 0 || string.IsNullOrWhiteSpace(files[0])) return;
        var document = editor.Document;
        var target = replaceAudioId;
        Loading.Run(() => ImportChecked(files[0], layer => {
            if (this != null && editor != null && document == editor.Document && audioBrowsing && target == replaceAudioId)
                AddAudio(layer, layer.externalFileName);
        }));
    }

    static IEnumerator ImportChecked(string path, Action<EffectAudioLayer> commit) {
        EffectAudioLayer candidate = null;
        var read = ReadExternalAudio(path, layer => candidate = layer);
        while (true) {
            try {
                if (!read.MoveNext()) break;
            } catch (Exception error) {
                AppLog.Error(string.Format(T("AudioImportError"), Path.GetFileName(path), error.Message));
                yield break;
            }
            yield return read.Current;
        }
        if (candidate != null) commit(candidate);
    }

    internal static IEnumerator ReadExternalAudio(string path, Action<EffectAudioLayer> loaded) {
        Loading.UpdateText(Path.GetFileName(path));
        long size = new FileInfo(path).Length;
        if (size == 0 || size > 32L * 1024 * 1024) throw new InvalidDataException(T("AudioImportLimit"));
        var type = Path.GetExtension(path).ToLowerInvariant() switch {
            ".mp3" => AudioType.MPEG, ".ogg" => AudioType.OGGVORBIS,
            ".wav" => AudioType.WAV, ".aif" or ".aiff" => AudioType.AIFF,
            _ => throw new InvalidDataException("Unsupported audio format.")
        };
        float[] samples;
        int rate, channels;
        using (var request = UnityWebRequestMultimedia.GetAudioClip(new Uri(Path.GetFullPath(path)).AbsoluteUri, type)) {
            var operation = request.SendWebRequest();
            while (!operation.isDone) yield return null;
            if (request.result != UnityWebRequest.Result.Success) throw new InvalidDataException(request.error);
            var clip = DownloadHandlerAudioClip.GetContent(request);
            if (clip == null) throw new InvalidDataException("Cannot decode " + Path.GetFileName(path));
            try {
                if (clip.loadState != AudioDataLoadState.Loaded)
                    throw new InvalidDataException("Audio decoding failed.");
                rate = clip.frequency;
                channels = clip.channels;
                if (!ExternalEffectSound.Supported(clip.samples, rate, channels))
                    throw new InvalidDataException(T("AudioImportLimit"));
                samples = new float[clip.samples * channels];
                if (!clip.GetData(samples, 0)) throw new InvalidDataException("Cannot read " + Path.GetFileName(path));
            } finally { CharacterManager.DestroyRuntimeObject(clip); }
        }
        var task = Task.Run(() => {
            var layer = ExternalEffectSound.Create(path, samples, rate, channels);
            ExternalEffectSound.Validate(layer);
            return layer;
        });
        while (!task.IsCompleted) yield return null;
        loaded(task.GetAwaiter().GetResult());
    }
}
