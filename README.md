<p align="center"><img src="docs/banner.png" alt="MP Face Creator" width="100%"></p>

<p align="center">
  <b>Make your GTA V multiplayer character's face outside the game, see it in 3D while you work, and load it in-game with <a href="https://github.com/itsjustcurtis/MenyooSP">Menyoo</a>.</b><br>
  Free, and nothing to install.
</p>

<p align="center">
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4">
  <img alt="GTA V Legacy" src="https://img.shields.io/badge/GTA%20V-Legacy-3fb950">
  <img alt="Works with Menyoo outfits" src="https://img.shields.io/badge/works%20with-Menyoo%20outfits-e8806c">
  <img alt="Your game files are only read" src="https://img.shields.io/badge/your%20game-read%20only-58a6ff">
</p>

<p align="center"><img src="docs/parents.jpg" alt="The app with a face open: the head in 3D on the left, its parents on the right" width="90%"></p>

## What is it?

Making a face in Menyoo means scrolling through long lists while your character stands around in bad light. This gives you the same settings in a normal window, with pictures, undo, and a head you can turn around. It reads and writes Menyoo's own outfit files, so you can also open the characters you already have and fix that one thing that always bothered you.

**This is v0.2, and it's still early.** It works, but it has mostly been tested on one PC. Expect a few rough edges, and please [open an issue](https://github.com/JugnatRets/mp-face-creator/issues) when you hit one.

## What can it do?

| | |
|---|---|
| **Parents** | All 46 of them and the third one. Mix the face shape and the skin separately. |
| **Features** | The 20 sliders for nose, brow, eyes, cheeks, lips, jaw, chin and neck. |
| **Skin and makeup** | Wrinkles, freckles, blemishes, beards, eyebrows, makeup, blush and lipstick, with the game's own colours. |
| **Hair** | Every hairstyle as a picture, plus hair fades and head tattoos. |
| **Masks** | Try one on and see where your face pokes through it. |
| **Random** | Roll a new face, or only its shape, skin or features. |
| **Reference picture** | Drop a photo or screenshot onto the window and keep it next to the face while you work. |
| **Your mods** | Add-on heads, hair, masks, makeup and head tattoos show up by themselves, with the same numbers as in Menyoo. |
| **GTA Online mode** | One switch, and you only get what the online creator allows. |

## A look around

<p align="center"><img src="docs/features.jpg" alt="The Features tab with the nose and brow sliders" width="90%"></p>
<p align="center"><sub><b>Features.</b> Drag a slider and the head follows. Double-click it to put it back to zero.</sub></p>

<p align="center"><img src="docs/hair.jpg" alt="The Hair tab with a grid of hairstyles and the hair colours" width="90%"></p>
<p align="center"><sub><b>Hair.</b> Pick by picture instead of by number. Hair packs you've installed have their own lists.</sub></p>

<p align="center"><img src="docs/mask.jpg" alt="A balaclava on a face, with the cheeks marked red where they stick out" width="90%"></p>
<p align="center"><sub><b>Masks.</b> Red is where the face comes through, and the note says by how much.</sub></p>

## Download

1. Get the zip from [Releases](https://github.com/JugnatRets/mp-face-creator/releases).
2. Unzip it anywhere, just not inside the game folder.
3. Run `MpFaceCreator.exe`.

You need 64-bit Windows 10 or 11 and GTA V Legacy. Enhanced doesn't work. To use your faces in the game you also need Menyoo. The window uses Microsoft's WebView2, which Windows 11 and nearly every Windows 10 PC already has; the app tells you if yours doesn't.

Windows will probably warn you the first time, because the app isn't signed. If you got it from this page, click **More info**, then **Run anyway**.

On the first start it finds your game and copies the heads, skins and textures it needs, about 170 MB, to `%LOCALAPPDATA%\MpFaceCreator`. That can take a minute and only happens once.

## Is it safe for my game?

- The game's own files are only read, never changed.
- It writes to the game folder only when you save, and then only to Menyoo's outfits.
- The first time you save over an outfit, the original stays next to it as `.xml.bak`.
- It doesn't upload anything.

## Good to know

- Drag the head to turn it, and right-drag to move the light.
- Hold **Hold to compare** to see what the face looked like when you opened it.
- **Save** writes the face, hair and head tattoos into the outfit you opened and leaves the clothes alone. **Save as new** makes a separate outfit. Either way, you'll find it in Menyoo's outfit menu.

### Trying on masks

Made a face with a big nose and now it pokes through every mask? The **Mask** tab lets you check before you go in-game. Pick a mask, and anything that sticks out of it turns red. Leave it on and go back to the sliders, and you can watch the red disappear while you fix the face.

Masks are only there to look at. Saving doesn't put one on your character or change the one it's wearing.

GTA Online cheats a little here: for about half of its masks it swaps your head for a standard one, so nothing can poke through. Menyoo doesn't, which is why the same character can look fine online and broken in single player. The app shows your real head, unless you switch to **GTA Online** at the top.

### Your mods

The app looks at the packs your game loads and numbers everything the way the game does. Hair 211 here is hair 211 in Menyoo, and the same goes for masks, makeup, eyebrows and beards. Head tattoos and hair fades from your packs are in there too.

It finds add-on heads (46 and up) by itself too. You can switch each pack on or off in **Settings**, or add a dlcpack from somewhere else. If a saved face uses a head, hairstyle or makeup you don't have, the app tells you or leaves it out of the preview, and keeps the number when you save.

Keep in mind that adding or removing a hair pack can shift the numbers of the packs after it. If an old character suddenly has different hair, that's why, and it happens in the game as well.

## What doesn't work yet

- You only see the head. No body, no clothes except masks, no body tattoos, and no lashes that are a clothing item. They stay in the file when you save.
- The preview is close to the game, not identical. I've compared it with in-game screenshots of two characters: the shapes matched very well, the colours less exactly.
- Some head packs number their files in their own way, or are locked so they can't be read. Those show up in Settings but can't be used.
- Menyoo lets the chin dimple and neck go below zero. The game ignores that for the chin, so the preview does too. I haven't checked the neck.
- The mask check looks at a face at rest. Talking and expressions move the face a little, so leave some room. Hair isn't checked, and it isn't tucked under the mask either.
- A hair fade under short hair looks a bit greyer than in the game.

## Build it yourself

You need the .NET 10 SDK and a copy of [CodeWalker](https://github.com/dexyfex/CodeWalker).

```powershell
.\get-libs.ps1 -CodeWalker "C:\path\to\CodeWalker"
dotnet publish src\App\MpFaceCreator.csproj -c Release -o publish
```

To work on the interface, run a debug build. It serves the page at http://localhost:5178, so you can edit and refresh:

```powershell
dotnet run --project src\App -- --serve 5178 --web src\App\web --data dev-cache
```

`dotnet run --project tests` runs the tests. You can give it a folder of outfits to try as well; it only reads them. `node tests/fit.mjs` tests the mask check.

If you're curious how the game builds a face, I wrote down everything I found in [FINDINGS.md](FINDINGS.md).

## Thanks

- [dexyfex](https://github.com/dexyfex) for CodeWalker. Its library does all the reading of game archives, and none of this would exist without it.
- Everyone who has worked on [Menyoo](https://github.com/itsjustcurtis/MenyooSP).

## Licence

[GPL-3.0](LICENSE). The parts made by others are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

This is a fan project and has nothing to do with Rockstar Games or Take-Two. There are no game files in this repository or in the download.
