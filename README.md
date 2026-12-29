# MP Face Creator

Make your GTA V multiplayer character's face outside the game, see it in 3D while you work, and load it in-game with [Menyoo](https://github.com/itsjustcurtis/MenyooSP).

![The app with a new face and one of the game's hairstyles](docs/screenshot.png)

Making a face in Menyoo means scrolling through long lists while your character stands around in bad light. This gives you the same settings in a normal window, with pictures, undo, and a head you can turn around. It reads and writes Menyoo's own outfit files, so you can also open the characters you already have and fix that one thing that always bothered you.

**This is v0.1, the first public version.** It works, but it has mostly been tested on one PC. Expect a few rough edges, and please [open an issue](https://github.com/JugnatRets/mp-face-creator/issues) when you hit one.

## Getting it

1. Download the zip from [Releases](https://github.com/JugnatRets/mp-face-creator/releases).
2. Unzip it anywhere, just not inside the game folder.
3. Run `MpFaceCreator.exe`.

You need 64-bit Windows 10 or 11 and GTA V Legacy. Enhanced doesn't work. To use your faces in the game you also need Menyoo. The window uses Microsoft's WebView2, which Windows 11 and nearly every Windows 10 PC already has; the app tells you if yours doesn't.

Windows will probably warn you the first time, because the app isn't signed. If you got it from this page, click **More info**, then **Run anyway**.

On the first start it finds your game and copies the heads, skins and textures it needs, about 170 MB, to `%LOCALAPPDATA%\MpFaceCreator`. That can take a minute and only happens once. It never changes the game's own files, and it doesn't upload anything.

## Using it

Pick two parents, mix them, then go through the tabs. Everything Menyoo can do to a face is there: all 46 parents and the third one, the 20 sliders, skin details, makeup, beards, eyebrows, eye colours, hair, hair fades and head tattoos. If you want a face you could also make in GTA Online, switch to **GTA Online** at the top and you only get what the online creator allows.

A few things that are easy to miss:

- Drag the head to turn it, and right-drag to move the light.
- Drop a photo or screenshot onto the window to keep it next to the face while you work.
- Hold **Hold to compare** to see what the face looked like when you opened it.
- Double-click a face slider to put it back to zero.

**Save** writes the face, hair and head tattoos into the outfit you opened and leaves the clothes alone. The first time, it keeps the original next to it as `.xml.bak`. **Save as new** makes a separate outfit. Either way, you'll find it in Menyoo's outfit menu.

## Your mods

The app looks at the packs your game loads and numbers everything the way the game does. Hair 211 here is hair 211 in Menyoo, and the same goes for makeup, eyebrows and beards. Head tattoos and hair fades from your packs are in there too.

It finds add-on heads (46 and up) by itself too. You can switch each pack on or off in **Settings**, or add a dlcpack from somewhere else. If a saved face uses a head, hairstyle or makeup you don't have, the app tells you or leaves it out of the preview, and keeps the number when you save.

Keep in mind that adding or removing a hair pack can shift the numbers of the packs after it. If an old character suddenly has different hair, that's why, and it happens in the game as well.

## What doesn't work yet

- You only see the head. No body, no clothes, no body tattoos, and no lashes that are a clothing item. They stay in the file when you save.
- The preview is close to the game, not identical. I've compared it with in-game screenshots of two characters: the shapes matched very well, the colours less exactly.
- Some head packs number their files in their own way, or are locked so they can't be read. Those show up in Settings but can't be used.
- Menyoo lets the chin dimple and neck go below zero. The game ignores that for the chin, so the preview does too. I haven't checked the neck.
- A hair fade under short hair looks a bit greyer than in the game.

## Building it yourself

You need the .NET 10 SDK and a copy of [CodeWalker](https://github.com/dexyfex/CodeWalker).

```powershell
.\get-libs.ps1 -CodeWalker "C:\path\to\CodeWalker"
dotnet publish src\App\MpFaceCreator.csproj -c Release -o publish
```

To work on the interface, run a debug build. It serves the page at http://localhost:5178, so you can edit and refresh:

```powershell
dotnet run --project src\App -- --serve 5178 --web src\App\web --data dev-cache
```

`dotnet run --project tests` runs the tests. You can give it a folder of outfits to try as well; it only reads them.

If you're curious how the game builds a face, I wrote down everything I found in [FINDINGS.md](FINDINGS.md).

## Thanks

- [dexyfex](https://github.com/dexyfex) for CodeWalker. Its library does all the reading of game archives, and none of this would exist without it.
- Everyone who has worked on [Menyoo](https://github.com/itsjustcurtis/MenyooSP).

## Licence

[GPL-3.0](LICENSE). The parts made by others are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

This is a fan project and has nothing to do with Rockstar Games or Take-Two. There are no game files in this repository or in the download.
