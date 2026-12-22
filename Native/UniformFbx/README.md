# Uniform FBX bridge

`Assets/Plugins/x86_64/UniformFbx.dll` is a Windows x86-64 runtime FBX reader. It is included in Editor and Win64 player imports, so players do not need Blender or a compiler.

The bridge vendors [ufbx](https://github.com/ufbx/ufbx) at the commit recorded in `ufbx/REVISION.txt`, distributed under the MIT alternative in `ufbx/LICENSE`. The same license accompanies the shipped DLL. Coordinate conversion and bind-data decoding follow the official [node](https://ufbx.github.io/elements/nodes/) and [skin deformer](https://ufbx.github.io/elements/deformers/) documentation.

To rebuild with a Windows x86-64 MinGW GCC toolchain available on PATH, run `build.ps1`. Equivalent command from the repository root:

```powershell
gcc -std=c99 -O2 -shared -static-libgcc -DUFBX_NO_SUBDIVISION -DUFBX_NO_TESSELLATION Native/UniformFbx/uniform_fbx.c Native/UniformFbx/ufbx/ufbx.c -o Assets/Plugins/x86_64/UniformFbx.dll -lm
```

The native ABI accepts FBX bytes in memory and returns a bounded packet containing weighted bone names/bind matrices and triangulated mesh positions, normals, UVs and up to eight influences. Managed code owns target skeleton selection, mapping, validation and conversion to G4. It releases the packet via `uniform_fbx_free()` even when decoding fails. The bridge does not execute scripts or load external scene files.

Effect imports use `effect_fbx_motion` to sample the first take with transform curves on the retained hierarchy at 60 FPS through the current clip end. For a single coordinated take in Blender, disable both All Actions and NLA Strips when exporting. The editor removes shared translation, stores joint tracks in the document and reloads geometry with a negative frame limit to avoid resampling. A take is limited to 36,001 frames and one million joint samples. After replacing the native plug-in, restart Unity.

Uniform material handling: each imported mesh is assigned to an existing native uniform mesh/material slot. Source UV layout is retained with optional V-coordinate conversion (enabled by default); textures and shader settings come from the selected uniform and remain editable through UniformMaker's existing texture controls. FBX material graphs, embedded textures, animation clips and blend shapes are not imported by UniformMaker. Multiple imported meshes can share a target slot, subject to G4's 65,535-vertex limit per mesh. Reduced LOD slots receive the same authored geometry; automatic mesh simplification is not performed.

FBX source data, bone mappings, slot assignments and scale are embedded in each body-specific `.uniformmaker` variant. No absolute input path or Unity Editor asset reference is required to reload or export.

Binding preserves normalized scene-space rest geometry. Source bone local axis rotations/rolls are not reapplied to vertices: Blender FBX bone frames can differ by 90 degrees from G4 even when all joint anchors coincide. Vertex influences are remapped to the G4 skeleton; differing joint positions are aligned by translating/scaling offsets around the joint anchors. The target native inverse binds then drive game animation. The supplied sample now preserves its rest positions within 0.000000254 meters, replacing the previous average displacement of about 0.096 meters.
