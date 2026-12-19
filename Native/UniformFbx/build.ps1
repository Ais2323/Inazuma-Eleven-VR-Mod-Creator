$ErrorActionPreference = 'Stop'
$compiler = (Get-Command gcc -ErrorAction Stop).Source
$root = $PSScriptRoot
$output = Join-Path $root '..\..\Assets\Plugins\x86_64\UniformFbx.dll'
& $compiler -std=c99 -O2 -shared -static-libgcc -DUFBX_NO_SUBDIVISION -DUFBX_NO_TESSELLATION (Join-Path $root 'uniform_fbx.c') (Join-Path $root 'ufbx\ufbx.c') -o $output -lm
if ($LASTEXITCODE -ne 0) { throw 'UniformFbx build failed.' }
