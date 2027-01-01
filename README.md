This project partially utilizes AI.

If I have spare time after get off work, I will refine the AI's code.

https://github.com/The-RealBobi/Viola

This tool does not provide game assets. You need to dump the game data from Inazuma Eleven: Victory Road using the Viola tool above. Select the dumped game assets to use.

Thanks to The-RealBobi and SuperTavorzura for providing the mod tools.

## Summary
Each editor operates in a separate scene and has its own save format:
* Character Maker → .charamaker
* Uniform Maker → .uniformmaker
* Hissatsu Maker → .hissatsumaker
* Merge Export → .infomaker
Hissatsu Maker is currently the most complex editor. It includes two additional tools:
* Motion Maker (.motionmaker) — edits character animations, ball movement, and camera movements.
* Effect Maker (.effectmaker) — edits visual effects, sound effects, and voice triggers.
These two tools are used to create and customize Hissatsu animations. Once applied and saved in Hissatsu Maker, their data is included in the .hissatsumaker file, so you don't need to include them separately in Merge Export.
.infomaker will store mod-related information, including custom series categories, mod details, and more.

How to export a mod
1. Create or edit your content in the corresponding editor.
2. Save your work as a Maker file.
3. Open Merge Export.
4. Add the Maker files you want to include in your mod.
5. Enter a mod name, select the export format, and export.
Hissatsu Maker currently requires the Inazuma Fantasy export format.
Linked content
Some features create references between different Maker files. For example, if a custom character uses a custom Hissatsu, both the .charamaker and .hissatsumaker files must be included in the same Merge Export.

The same applies to custom character references used for Miximax and Mode Change.
Important
Each newly created item receives a unique internal identifier. The exporter uses these identifiers and the mod namespace to generate the necessary references.

If you're updating an existing mod, keep the same mod name and continue editing your original Maker files to preserve their identities and references.

## Original Game
The original game currently only supports characters and team uniforms.
It is no longer being maintained, so there may be issues.

https://github.com/Adr1GR/IEVR_Mod_Manager
The exported mods can be installed and executed through IEVR Mod Manager.

The Viola.CLI-Portable.exe part can be done using The-RealBobi Viola v2.0.0.

## Inazuma Fantasy
<img width="956" height="537" alt="image" src="https://github.com/user-attachments/assets/d5d70f9c-a01f-4b46-bc33-543d86d389bb" />

Before you begin, you need to enter the path to your mods folder in Settings.
This ensures that the additional stats from Inazuma Fantasy are correctly applied.

<img width="959" height="532" alt="image" src="https://github.com/user-attachments/assets/c1be34cf-10b4-4699-931a-ecd387e7c945" />

Additionally, select "Inazuma Fantasy" as the "Export type" under "Merge Export" to export the Inazuma Fantasy mod.

## Supports Hissatsu Telop Maker
<img width="955" height="533" alt="image" src="https://github.com/user-attachments/assets/78c215da-7076-4914-86a1-e34ffee833a1" />

Install Hissatsu Telop Maker.

Extract HLM_CLI_Addons.zip into the same folder as HissatsuTelopMaker.exe.

Select the installation folder in the Mod Creator settings.

This feature uses the original application's presets and fonts. The CLI alone is not sufficient.

https://github.com/Enhanc3Aiden/HissatsuTelopMaker/

## Portable settings and translations

Desktop players read `setting.json` and the `Localization/` directory next to the executable (outside the `.app` bundle on macOS). They do not read or migrate files from the old persistent-data location.

The build postprocessor copies language JSON files to `Localization/` beside the player. `Assets/Localization` takes precedence over bundled `Assets/Resources/Localization` when both contain the same language. Existing output translations are preserved; only missing files are copied. To replace an older output translation with the project version, remove that output JSON before rebuilding.

`setting.json` is created with defaults on first launch. The developer's `Assets/setting.json` is never copied into a build. The Unity Editor continues to use `Assets/setting.json` and `Assets/Localization`.
