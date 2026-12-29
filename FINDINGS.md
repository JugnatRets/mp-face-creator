# MP Face Creator: how GTA V builds an MP face, and how to rebuild it standalone

Researched 2026-12-29 against the installed Legacy game, its `Menyoo.asi`, and MenyooSP commit `97eb197`.

**Result:** it can be done. Every mesh, morph, texture, palette and blend formula is readable from the user's own game files. A test renderer rebuilds real saved Menyoo characters from them (`proof_outfits.png`, `proof_mix.png`).

## 1. What Menyoo does

Menyoo has no face-building code. It passes numbers to the game's native functions and the engine does the work. The installed `.asi` contains the same face menu labels as the source. Its machine code was not decompiled.

| Setting | Native | Range |
|---|---|---|
| 3 shape parents, 3 skin parents, 3 mixes | `SET_PED_HEAD_BLEND_DATA` | IDs 0-45, mixes 0-1 |
| 20 face sliders | `SET_PED_MICRO_MORPH` | -1 to 1 |
| 13 overlays (index, opacity) | `SET_PED_HEAD_OVERLAY` | 255 = off |
| Overlay colours (two each) | `SET_PED_HEAD_OVERLAY_TINT` | type 1 = hair palette, type 2 = makeup palette |
| Hair colour and streaks | `SET_PED_HAIR_TINT` | 0-63 |
| Eye colour | `SET_HEAD_BLEND_EYE_COLOR` | 0-31 |

GTA Online's creator uses the same engine system with fewer options, so one app can cover both.

Code: `PedComponentChanger.cpp:1303-1955` (menus), `FileManagement.cpp:176-223` (save), `FileManagement.cpp:532-588` (load). The loader reads sliders and overlays by order, not by tag name.

### Menyoo mistakes the app should not copy
- Overlay labels 0 and 7 are swapped. Engine order is 0 = blemishes (24), 7 = sun damage (11).
- Parent 45 (Misty) is in the male list of the face generator.
- The ID limit is 46, but the last stock head is 45.
- Name lists are short: 19 of 29 beards, 42 of 95 makeups, 7 of 33 blushers.
- Several slider names read backwards. For example +1 on "Lip Thickness" is thinner and +1 on "Eye Size" is squinted. Label both ends instead.

## 2. Where the data is

| Data | Location (last one loaded wins) |
|---|---|
| 46 parent heads `head_000-045_r.ydd` | `patchday4ng` > `mppatchesng` > `x64v.rpf`, in `mp_m_freemode_01` / `mp_f_freemode_01` |
| 46 skin textures `head_diff_*` | `mppatchesng` > `x64v.rpf` |
| 38 slider morphs `micro_*.ydr` | `mppatchesng` > `x64v.rpf` |
| Overlay list | `update.rpf\common\data\effects\peds\facial_overlays.meta` |
| Overlay textures | `patchday4ng` `ped_mp_overlay_txds.rpf`, plus `mphalloween`, `mpchristmas2017`, `mpheist4`, `mpsecurity`, `mpindependence` |
| `mp_hair_tint`, `mp_makeup_tint` (64 colours x 64 brightness) | `strm_peds_mpshare.ytd` |
| Eye atlas (8 x 4 = 32) | `mp_eye_colour.ytd` in `mpbusiness` |
| Colours each GTA Online menu allows | `tint_data.meta` |
| Blend shader | `update2.rpf` `skinblend.fxc` |

- Every head and morph has the same 1514 vertices, 8100 indices and UVs, in the same order.
- All 46 heads, 46 skin textures and 38 morphs are identical for both genders, so one set covers male and female.
- `mp_headtargets` (80 heads) is not slider data. They are blank output slots.

## 3. The maths

**Shape**
```
P = lerp(lerp(head[father], head[mother], shapeMix), head[ancestor], thirdMix)
P += |slider| * morph        (negative = first name of the pair, positive = second)
Sliders 18 and 19 have one morph each: P += max(0, slider) * morph
```

Morph order, from the name table in `GTA5.exe`:

| # | - / + | # | - / + |
|---|---|---|---|
| 0 | nose thin / wide | 10 | cheek puffed / gaunt |
| 1 | nose up / down | 11 | eyes wide / squinted |
| 2 | nose long / short | 12 | lips fat / thin |
| 3 | nose profile crooked / curved | 13 | jaw narrow / wide |
| 4 | nose tip up / down | 14 | jaw round / square |
| 5 | nose broken left / right | 15 | chin up / down |
| 6 | brow up / down | 16 | chin in / out |
| 7 | brow in / out | 17 | chin pointed / square |
| 8 | cheek up / down | 18 | chin bum (one morph only) |
| 9 | cheek in / out | 19 | neck male (one morph only) |

`micro_cheek_puffed` is empty in `mppatchesng` (7.07 mm in `x64v.rpf`, 0 mm now), so that half of slider 10 probably does nothing in the current game.

**Skin**
```
T = lerp(lerp(skin[father], skin[mother], skinMix), skin[ancestor], thirdMix)
```
Then each overlay, by texture kind:

| Kind | Used by | Formula (from `skinblend.fxc`) |
|---|---|---|
| Green mask | beard, eyebrows, blush, lipstick, chest hair | `lerp(palette[G, colour1], palette[G, colour2], R)`, alpha = A * opacity |
| Neutral grey | blemishes, ageing, complexion, sun damage, moles, body blemishes | standard "overlay" blend at A * opacity |
| Full colour | most makeup and face paint | plain alpha |

The shader also holds formulas for normal, specular and sharpening passes. The test renderer does not use them yet.

## 4. Not proven yet
- Negative values on slider 19 (neck). Treated as zero, like slider 18, but not checked. 297 of the 544 saved faces have one.
- Skin colour. The only in-game screenshot so far uses strong sunlight and graphics mods, so absolute colours can't be compared.
- The order overlays are stacked in, and which formula the engine picks per category. The formulas are exact; the matching was inferred from the textures.
- The exact rectangle where the eye texture is pasted. Fitted at x 401, y 404.5, 98.5 px square on the 512 px skin (`fit_eye.py`), good to 1-2 px.

## Checked against the game
One saved male face, front view, 1920 x 1080 screenshot. The camera was solved from 17 matching points on the face (average miss 1.3 px on a face 193 px wide).
- **Shape:** eyes, nose, mouth and ears line up within 3 px.
- **Slider 18 at -0.99:** the chin outline matches a dimple of zero (0.25 px average difference). The absolute value is off by 1.24 px and a reversed morph by 0.94 px. 269 of the 544 saved faces have a negative value here.
- **Hair colour blending:** brow and beard contrast fits blending on the stored colour values. Blending in linear light fits worse next to the lips and eyes.

## 5. Saved Menyoo faces
All 544 outfit files with face data parse. 39 use head IDs above 45 (up to 81), which come from add-on head packs in `mods`. The app shows them when a pack that has them is switched on.

## Add-on head packs
Checked on six packs, 524 head shapes in all.
- The number in the file name is the head ID: `mp_m_freemode_01\head_046_r.ydd` is the shape with its normal map inside, and `head_diff_046_a_whi.ytd` is the skin. Texture names inside the files often carry another head's number, so only the file name counts.
- Male and female heads are separate files, unlike the stock ones, and a pack can have different numbers for each. Shapes and skins are separate too: one pack has shapes 46-91 and no skins for them.
- Every head has the stock 1514 points in the stock order, 0 to 10 mm from the first stock head on average. Some have other triangles or texture coordinates, so those can't be used to tell whether a head fits. The same head with its points shuffled is 102 mm away, so the app accepts anything under 30 mm.
- The game loads the packs listed in `common\data\dlclist.xml` of `update.rpf` (the copy in `mods` first); commented-out lines are off. When packs share a file, the app uses the one with the highest `<order value>` in `setup2.xml`, then the later one in the list. This is how DLC loading is generally described; it has not been tested in the game with two head packs.

## 6. Proposed app
- **Windows desktop app**, C#/.NET, with a WebView2 window and a WebGL viewport.
- **Reads the user's own `GTA5.exe` and archives** on first launch and caches what it needs. No Rockstar files are shipped with it.
- **CodeWalker.Core** reads the archives. Its notice is permissive except for its FBX part, which is GPL, so its DLL is not committed here. Menyoo is GPLv3, so only its file format is reused, not its code.

Build order:
1. Extractor and cache.
2. Live viewport: parents, mixes, 20 sliders, skin, eyes, overlays, colours.
3. Two modes over the same data: "GTA Online" (its limited lists) and "Full" (everything Menyoo allows).
4. Menyoo XML open and save, changing only the face block when editing an existing outfit.
5. In-game comparison and corrections.
6. Hair meshes, normal and specular maps, randomiser, presets.
7. Add-on heads from `mods` (done). Optional: add-on makeup; export the finished head as a mesh and texture for Blender.

## Files
- `research/tools/GtaProbe` archive reader; `research/tools/*.py` analysis and test renderer
- `research/data` extracted game files, for local use only (do not share)
