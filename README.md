# PAT Pattern Browser

A small Windows desktop viewer for AutoCAD hatch pattern (`.pat`) files. The library displays one thumbnail per pattern definition, even when a file contains multiple definitions.

## Features

- Choose a folder and browse its `.pat` files as preview cards.
- Select one or more files with the checkbox on a preview; every pattern card from the same file shares its selection.
- Select a pattern to see its description and a larger, adjustable-scale preview.
- Rename, copy, move, or delete the selected file. These actions apply to the entire `.pat` file; deleting selected files asks for confirmation.
- Invalid definitions remain visible with an explanation instead of being silently dropped.

The preview draws pattern line families using the PAT definition's rotated `delta-x`/`delta-y` frame, plus positive (draw), negative (gap), and zero-length (dot) dash entries. Dense patterns are automatically rendered at a larger effective scale when possible, rather than being thinned into a misleading discontinuous preview. It is a 2D visual preview, not a CAD renderer.

Choose vector or bitmap thumbnails with the toolbar switch. Bitmap thumbnails are prerendered as frozen images on a dedicated STA worker and shared through a bounded cache; choose 1x–4x bitmap resolution in the toolbar. The larger preview uses a separate bounded drawing cache and is generated on demand without blocking the UI. Refreshes reuse parsed patterns for unchanged files and only replace the entries for files whose size or modification time changed, so deleting one file does not invalidate the remaining previews.

## Build and run

Requires the .NET 10 SDK and Windows Desktop runtime.

```powershell
dotnet run --project HatchPatternViewer.csproj
```

Debug builds open the included `samples` folder automatically. It is copied beside the executable so this also works when launching from the build output directory.

## Parser checks

Run the dependency-free focused checks with:

```powershell
dotnet run --project tests\ParserChecks\ParserChecks.csproj
```
