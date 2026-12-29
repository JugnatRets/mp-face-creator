# MP Face Creator

A Windows app for making GTA V multiplayer faces outside the game, with a live 3D preview. It opens and saves [Menyoo](https://github.com/itsjustcurtis/MenyooSP) outfit files.

![The app with an outfit open](docs/screenshot.png)

- All 46 parents, with separate parents for shape and skin, and the third parent
- All 20 face sliders and all 13 overlays, with colours and opacity
- Eye and hair colours
- **GTA Online** mode: the online creator's controls and colour lists. **Full** mode: everything Menyoo can set
- Random faces, undo, and a compare button

The app reads the faces, textures and names from your own copy of GTA V (Legacy) the first time it starts, and keeps a copy of about 170 MB in `%LOCALAPPDATA%\MpFaceCreator`. It never changes the game's own files. No game files are in this repository.

## Saving

**Save** replaces only the face in the outfit you opened. The first time, the original is kept next to it as `.xml.bak`. **Save as new** makes a copy of the open outfit with the new face, or an outfit with only a face if none is open.

## Known limits

- The preview has not been compared with the game side by side yet. The order overlays are drawn in is an assumption.
- Hair, body overlays and the body are not shown.
- Add-on heads (IDs above 45) are kept when saving, but the preview shows another head instead.
- Menyoo lets the chin dimple and neck sliders go below zero. The game ignores the chin dimple there (measured on a screenshot), and the preview does the same. The neck is treated the same way but has not been checked.
- Menyoo also saves a colour for makeup. The preview ignores it.
- GTA V Enhanced is not supported.

How it all works is in [FINDINGS.md](FINDINGS.md).

## Building

You need the .NET 10 SDK and a copy of [CodeWalker](https://github.com/dexyfex/CodeWalker), whose library reads the game archives.

```powershell
.\get-libs.ps1 -CodeWalker "C:\path\to\CodeWalker"
dotnet publish src\App\MpFaceCreator.csproj -c Release -o publish
.\publish\MpFaceCreator.exe
```

Tests, with an optional folder of real outfits to check against (they are only read):

```powershell
dotnet run --project tests -- "C:\path\to\menyooStuff\Outfit"
```

For work on the page itself, `MpFaceCreator.exe --serve 5178 --web src\App\web --data dev-cache` serves it at http://localhost:5178. Add `--outfits <folder>` to use test outfits instead of the ones in the game folder.

`CodeWalker.Core.dll` includes GPL code, so take its licence into account before you hand out a build.
