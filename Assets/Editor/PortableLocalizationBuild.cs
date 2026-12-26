using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Loose translations are user-editable and are not emitted by Unity's Resources packer.
public sealed class PortableLocalizationBuild : IPostprocessBuildWithReport
{
    public int callbackOrder => 100;
    public void OnPostprocessBuild(BuildReport report)
    {
        switch (report.summary.platform)
        {
            case BuildTarget.StandaloneWindows:
            case BuildTarget.StandaloneWindows64:
            case BuildTarget.StandaloneLinux64:
            case BuildTarget.StandaloneOSX:
                break;
            default:
                return;
        }
        string output = Path.GetDirectoryName(Path.GetFullPath(report.summary.outputPath));
        string target = Path.Combine(output, "Localization");
        string source = Path.Combine(Application.dataPath, "Localization");
        string[] files = Directory.GetFiles(source, "*.json");
        Directory.CreateDirectory(target);
        foreach (var file in files)
        {
            string destination = Path.Combine(target, Path.GetFileName(file));
            File.Copy(file, destination, overwrite: true);
        }
        Debug.Log($"[Build] Synchronized {files.Length} localization file(s) to {target}");
        // Never ship Assets/setting.json: it contains this developer's personal paths.
        // SettingManager creates setting.json next to the executable on first use.
    }
}
