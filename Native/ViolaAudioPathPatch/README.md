# Viola custom audio member path patch

For the official The-RealBobi/Viola viola2 source downloaded 2026-11-01.
Preserve data/ in GetCpkInternalPath. Verified against original Victory Road
CPK member names and the local Voci_Editor implementation. The unpatched code
strips the prefix although cpk_list still uses full data/common/... paths.

Apply audio-path.patch to a separate Viola checkout. Ensure the checkout also
contains upstream f30f7bc7982ab007524e4ed17eee45a035149ab0, which fixes closing
the encrypted output stream before File.Move on Windows.

Build the CLI as a framework-dependent .NET 8 single-file win-x64 application:

    dotnet publish Viola.CLI/Viola.CLI.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish

The reviewable diagnostic executable and validation report are in
Diagnostics/ViolaAudioPathFix. Do not automatically replace the mod manager's
installed executable or leave multiple executables in its viola directory.
The user confirmed that ordinary custom-character voice returns with this
path fix. Uploaded clips still require separate playback investigation.
