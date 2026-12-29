# MP Face Creator

A Windows app for making GTA V multiplayer faces outside the game, with a live 3D preview. It opens and saves [Menyoo](https://github.com/itsjustcurtis/MenyooSP) outfit files.

![The app with a new face and one of the game's hairstyles](docs/screenshot.png)

- All 46 parents, with separate parents for shape and skin, and the third parent
- All 20 face sliders and all 13 overlays, with colours and opacity
- Hairstyles with colour and highlights: the game's own and those from your hair packs
- Makeup, lipstick, blush, eyebrows and beards from your mods, under the numbers your game gives them
- Hair fades, baby hairs and head tattoos from the game and your packs
- Eye colours
- Add-on heads (IDs 46 and up) from your own mods, in the parent lists and the preview
- **GTA Online** mode: the online creator's controls and colour lists. **Full** mode: everything Menyoo can set
- A reference picture next to the preview, to look at while you work
- Random faces, undo, and a compare button

The app reads the faces, textures and names from your own copy of GTA V (Legacy) the first time it starts, and keeps a copy of about 170 MB in `%LOCALAPPDATA%\MpFaceCreator`. It never changes the game's own files. No game files are in this repository.

## Reference picture

Drop a picture anywhere in the window, press Ctrl+V after copying one, or press **Reference** and choose a file. It opens to the left of the preview.

- Scroll to zoom, drag to move, and double-click or press **Fit** to see all of it. **Flip** mirrors it.
- Drag the line between the two to give either one more room. **Reference** hides the picture and brings it back.
- The picture is only shown. It isn't uploaded, copied or saved with the face, and it's gone when you close the app.

## Saving

**Save** replaces only the face, the hairstyle and the head tattoos in the outfit you opened; the clothes and body tattoos stay as they are. The first time, the original is kept next to it as `.xml.bak`. **Save as new** makes a copy of the open outfit with the new face, or an outfit with only a face if none is open.

## Add-on heads

The first time it starts, the app looks through `mods\update\x64\dlcpacks` for packs with MP heads. Packs that your game loads and that add new heads are switched on. **Settings** has the rest:

- **Use add-on heads** switches all of them on or off. Saved faces keep their head numbers either way.
- Each pack has its own switch. Packs that only change how the game's 46 parents look start switched off.
- **Detect installed packs** searches again after you install or remove one.
- **Add dlcpacks** lets you pick pack folders yourself, one or several, from anywhere.

If two packs have the same head number, the one the game would load last is used, and Settings says so. The app keeps its own copy of the heads it uses, about 30 to 130 MB for each pack.

## Hair

Hair is part of the clothes list in a Menyoo outfit, and its number depends on which packs the game loads. The app goes through the packs in the game's `dlclist.xml`, `mods` folder included, and counts the way the game does, so hair 211 in the app is hair 211 in Menyoo. It checks for changes each time it starts.

- **Styles from** picks the pack, and **Hair ID** takes a number directly. GTA Online mode shows only the game's own styles.
- If you add or remove a pack that comes before others, the numbers after it move. An outfit saved before that can then show another style or none, in the game as well as here. The app says so when a number is past the end or its slot is empty.
- Hair made to be coloured follows the two hair colours. Hair painted in its own colours keeps them.

## Makeup, beards and eyebrows

The game numbers these by a list called `facial_overlays.meta`, and mods often replace it to add their own. The app reads the list your game uses and the textures of every pack it loads, so makeup 60 in the app is makeup 60 in Menyoo. **Settings** says which packs they come from, and **Use the ones from your mods** switches back to Rockstar's originals.

- A number past the end of the list shows nothing. This happens with faces made on another PC or before the list changed. The number is kept when saving.
- When a mod puts its own picture under one of Rockstar's names, the pack's name follows in brackets.
- GTA Online mode leaves out what mods add.

## Tattoos and hair fades

The game saves hair fades and baby hairs as tattoos, and so does Menyoo. **Hair and eyes** has pictures of all the ones for the head, the game's own and those from your packs.

- A face can wear several. Pick one to put it on, and pick it again or press **Remove** to take it off. New ones go on top.
- **Hide hair** under the preview shows what is under the hair. It changes nothing in the outfit.
- Fades made to be coloured follow the hair colours.
- The names come from Menyoo's own list when it has one.
- Mods don't always say whether something is a fade, so ones that cover the whole head can be in both lists.
- **Also show the men's** (or women's) adds the ones made for the other character. Some saved outfits wear them, but how the game shows them has not been checked.
- Tattoos on the body are kept when saving. The app doesn't show them and can't change them.

## Known limits

- The preview has been compared with the game on two faces, one of them with an add-on head, makeup from mods and one of the game's hairstyles. The order overlays are drawn in is an assumption.
- Whether the game's hair colour also changes painted add-on hair is not known.
- The body is not shown, and neither are tattoos and overlays on it or clothing items such as 3D eyelashes.
- Hair casts no shadow on the head, so a fade right under the hair looks a little greyer than in the game.
- When several packs have the same makeup texture, the app takes the one loaded last. This was right for the one eyebrow that could be checked.
- A head that no switched-on pack has is shown as another head in the preview. Its number is kept when saving.
- Packs that number their heads their own way (folders like `mp_m_freemode_01_name`) are listed but can't be used yet. Neither can packs whose archives CodeWalker can't open.
- Menyoo lets the chin dimple and neck sliders go below zero. The game ignores the chin dimple there (measured on a screenshot), and the preview does the same. The neck is treated the same way but has not been checked.
- Menyoo also saves a colour for makeup. The preview uses it only for mod makeup stored as a mask, and ignores it for the rest. What the game does with it is not known yet.
- GTA V Enhanced is not supported.

How it all works is in [FINDINGS.md](FINDINGS.md).

## Building

You need the .NET 10 SDK and a copy of [CodeWalker](https://github.com/dexyfex/CodeWalker), whose library reads the game archives.

```powershell
.\get-libs.ps1 -CodeWalker "C:\path\to\CodeWalker"
dotnet publish src\App\MpFaceCreator.csproj -c Release -o publish
.\publish\MpFaceCreator.exe
```

Tests. The folder of real outfits is optional, and so are the game folder and the app's cache, which add a run with your real head packs. All are only read:

```powershell
dotnet run --project tests -- "C:\path\to\menyooStuff\Outfit" "C:\path\to\Grand Theft Auto V" "$env:LOCALAPPDATA\MpFaceCreator\cache"
```

For work on the page itself, `MpFaceCreator.exe --serve 5178 --web src\App\web --data dev-cache` serves it at http://localhost:5178. Add `--outfits <folder>` to use test outfits instead of the ones in the game folder.

`CodeWalker.Core.dll` includes GPL code, so take its licence into account before you hand out a build.
