# PAT Pattern Browser

A small Windows desktop viewer for AutoCAD hatch pattern (`.pat`) files. The library displays one thumbnail per pattern definition, even when a file contains multiple definitions.

## Features

- Choose a folder and browse `.pat` files in it and its subfolders as preview cards. Cards show relative paths so same-named files remain distinguishable.
- Select files for deletion with the checkbox beside each preview filename. All pattern cards from the same file share one selection; deletion sends that file to the Recycle Bin only once.
- Use **Unselect all** to clear all selected files.
- Use **Find duplicates** to compare parsed hatch-line families across loaded `.pat` files. Duplicate cards get a colored border and an in-card label listing matching filenames; use **Show duplicates only** to filter the library. Names, descriptions, definition order, and comments are ignored; line direction, family spacing, and equivalent dash-cycle phases are normalized.
- Select a pattern to see its description and a larger, adjustable-scale preview.
- Each valid pattern card shows an A–E preview workload grade and measured vector-render time. Grades use actual line/dot primitives generated in a 172 × 100 px card preview requested at 8 px/u (the preview may increase scale to keep dense patterns legible), making ratings comparable across patterns; the time shows the current machine's render duration. A pattern stopped by the preview renderer's safety limits receives grade E. Parsing time is not included because parsing is measured for whole files, not individual definitions.
- Rename or move the selected file, or send it to the Recycle Bin. These actions apply to the entire `.pat` file; deleting selected files asks for confirmation.
- Invalid definitions remain visible with an explanation instead of being silently dropped.

The preview draws pattern line families using the PAT definition's rotated `delta-x`/`delta-y` frame, plus positive (draw), negative (gap), and zero-length (dot) dash entries. Dense patterns are automatically rendered at a larger effective scale when possible, rather than being thinned into a misleading discontinuous preview. It is a 2D visual preview, not a CAD renderer.

Choose vector or bitmap thumbnails with the switch at the right side of the status bar. Bitmap thumbnails are prerendered as frozen images on a dedicated STA worker and shared through a bounded cache; choose 1x–4x bitmap resolution beside the switch. The larger preview uses a separate bounded drawing cache and is generated on demand without blocking the UI. Refreshes reuse parsed patterns for unchanged files and only replace the entries for files whose size or modification time changed, so deleting one file does not invalidate the remaining previews.

## Build and run

Building from source requires the .NET 10 SDK. The published Release executable is self-contained and does not require the Windows Desktop runtime to be installed separately.
The application follows the Windows light/dark setting with WPF's Fluent theme and is marked Per-Monitor V2 DPI-aware for sharp rendering when Windows display scaling is enabled.

```powershell
dotnet run --project HatchPatternViewer.csproj
```

Debug builds open the included `samples` folder automatically. It is copied beside the executable so this also works when launching from the build output directory.

## Publish for distribution

Publish a self-contained, single-file Windows x64 executable (no installer or separate .NET runtime required):

```powershell
dotnet publish HatchPatternViewer.csproj -c Release
```

The executable is written to `bin\Release\net10.0-windows\win-x64\publish\HatchPatternViewer.exe`. Windows may extract native components to a temporary directory when the app starts. For ARM64, pass `-r win-arm64` to `dotnet publish`.

## GitHub releases

Push a version tag such as `v1.0.0` to publish the Windows x64 build and create a GitHub Release. The workflow uploads the packaged publish output as an artifact, then attaches that artifact to the release.

## Parser checks

Run the dependency-free focused checks with:

```powershell
dotnet run --project tests\ParserChecks\ParserChecks.csproj
```
