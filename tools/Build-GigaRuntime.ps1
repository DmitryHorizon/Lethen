param(
    [Parameter(Mandatory)][string]$SourceDirectory,
    [Parameter(Mandatory)][string]$BuildDirectory,
    [string]$CMake = 'C:/BuildTools/Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe'
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $SourceDirectory).Path
$build = [IO.Path]::GetFullPath($BuildDirectory)
$commit = & git -C $source rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $commit -ne '11afbd009a7f8c08f4bcf2fc1b265d0df4670fbf') {
    throw 'Expected sherpa-onnx v1.13.8 commit 11afbd009a7f8c08f4bcf2fc1b265d0df4670fbf.'
}
if (& git -C $source status --porcelain) { throw 'Source checkout must be clean.' }
$maps = "/pathmap:$source=sherpa-source /pathmap:$build=sherpa-build"
& $CMake -S $source -B $build -G 'Visual Studio 17 2022' -A x64 `
    -DBUILD_SHARED_LIBS=ON -DSHERPA_ONNX_ENABLE_TTS=OFF `
    -DSHERPA_ONNX_ENABLE_SPEAKER_DIARIZATION=OFF -DSHERPA_ONNX_ENABLE_PORTAUDIO=OFF `
    -DSHERPA_ONNX_ENABLE_WEBSOCKET=OFF -DSHERPA_ONNX_ENABLE_BINARY=OFF `
    -DSHERPA_ONNX_BUILD_C_API_EXAMPLES=OFF -DSHERPA_ONNX_ENABLE_TESTS=OFF `
    -DSHERPA_ONNX_ENABLE_C_API=ON `
    "-DCMAKE_CXX_FLAGS=/DWIN32 /D_WINDOWS /GR /EHsc /experimental:deterministic $maps" `
    "-DCMAKE_C_FLAGS=/DWIN32 /D_WINDOWS /experimental:deterministic $maps" `
    '-DCMAKE_SHARED_LINKER_FLAGS=/PDBALTPATH:%_PDB%'
if ($LASTEXITCODE -ne 0) { throw 'CMake configuration failed.' }
& $CMake --build $build --config Release --target sherpa-onnx-c-api --parallel 4
if ($LASTEXITCODE -ne 0) { throw 'Native build failed.' }
Get-FileHash (Join-Path $build 'bin/Release/sherpa-onnx-c-api.dll') -Algorithm SHA256
