# PAT Pattern Browser

A small Windows desktop viewer for AutoCAD hatch pattern (`.pat`) files. The library displays one thumbnail per pattern definition, even when a file contains multiple definitions.

## Features

- Choose a folder and browse its `.pat` files as preview cards.
- Select a pattern to see its description and a larger, adjustable-scale preview.
- Rename, copy, move, or delete the selected file. These actions apply to the entire `.pat` file; deleting asks for confirmation.
- Invalid definitions remain visible with an explanation instead of being silently dropped.

The preview draws pattern line families using the PAT definition's rotated `delta-x`/`delta-y` frame, plus positive (draw), negative (gap), and zero-length (dot) dash entries. Overly dense patterns show a notice rather than being thinned into a misleading discontinuous preview. It is a 2D visual preview, not a CAD renderer.

## Build and run

Requires the .NET 10 SDK and Windows Desktop runtime.

```powershell
dotnet run --project HatchPatternViewer.csproj
```

## Parser checks

Run the dependency-free focused checks with:

```powershell
dotnet run --project tests\ParserChecks\ParserChecks.csproj
```
