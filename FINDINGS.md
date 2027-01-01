# MP Face Creator: how GTA V builds an MP face, and how to rebuild it standalone

Researched 2026-12-29 against the installed Legacy game, its `Menyoo.asi`, and MenyooSP commit `97eb197`.

**Result:** it can be done. Every mesh, morph, texture, palette and blend formula is readable from the user's own game files.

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
- The exact rectangle where the eye texture is pasted. Fitted at x 401, y 404.5, 98.5 px square on the 512 px skin, good to 1-2 px.

## Checked against the game
One saved male face, front view, 1920 x 1080 screenshot. The camera was solved from 17 matching points on the face (average miss 1.3 px on a face 193 px wide).
- **Shape:** eyes, nose, mouth and ears line up within 3 px.
- **Slider 18 at -0.99:** the chin outline matches a dimple of zero (0.25 px average difference). The absolute value is off by 1.24 px and a reversed morph by 0.94 px. 269 of the 544 saved faces have a negative value here.
- **Hair colour blending:** brow and beard contrast fits blending on the stored colour values. Blending in linear light fits worse next to the lips and eyes.

One saved female face, front view, 1080 x 1920: an add-on head mixed with two of the game's, makeup and eyebrows from mods, one of the game's hairstyles. The camera was solved from 19 points, mostly moles and the corners of the eyes and mouth.
- **Shape:** average miss 1.2 px on a head 349 px wide. With another pack's head under the same ID it is 2.5 px, so the head comes from the pack in `dlclist.xml`, as assumed.
- **Makeup numbers:** the face was drawn with each of the 83 makeups and 17 lipsticks on the `update.rpf` list. The saved number fits best both times. The blush is too faint to tell.
- **Strength:** the saved opacity (0.37 and 0.41) is at or next to the best fit for makeup and lipstick, so opacity is a plain linear mix.
- **Which copy of a texture:** the eyebrow is the mod's (order 31), not the copy in patchday1ng, patchday4ng or `x64v.rpf`.
- **Hair:** the outline and strands match the hairstyle at that number. White shine spread evenly made dark hair grey, so the app now puts it only on the light strands: 30, 24, 23 against 26, 19, 17 in the game, where it was 41, 38, 39.
- **Pores:** the shine map has a dark dot for each pore. Drawn sharply they look like freckles, which the game doesn't show, so the app softens that map.
- **Skin colours** in matching spots differ by about 10 of 255, with the light set by eye.
- **Not settled:** whether the makeup's saved colour tints it. Tinting fits the eyelids and hides a mole in the texture that the game doesn't show either; no tint fits the nose and cheeks better. Two faint marks on the forehead and cheek are not in any texture checked.
- **Not makeup:** the baby hairs are a head tattoo (see Tattoos), and the lashes a clothing item (component 10).

## 5. Saved Menyoo faces
All 544 outfit files with face data parse. 39 use head IDs above 45 (up to 81), which come from add-on head packs in `mods`. The app shows them when a pack that has them is switched on.

## Add-on head packs
Checked on six packs, 524 head shapes in all.
- The number in the file name is the head ID: `mp_m_freemode_01\head_046_r.ydd` is the shape with its normal map inside, and `head_diff_046_a_whi.ytd` is the skin. Texture names inside the files often carry another head's number, so only the file name counts.
- Male and female heads are separate files, unlike the stock ones, and a pack can have different numbers for each. Shapes and skins are separate too: one pack has shapes 46-91 and no skins for them.
- Every head has the stock 1514 points in the stock order, 0 to 10 mm from the first stock head on average. Some have other triangles or texture coordinates, so those can't be used to tell whether a head fits. The same head with its points shuffled is 102 mm away, so the app accepts anything under 30 mm.
- The game loads the packs listed in `common\data\dlclist.xml` of `update.rpf` (the copy in `mods` first); commented-out lines are off. When packs share a file, the app uses the one with the highest `<order value>` in `setup2.xml`, then the later one in the list. This is how DLC loading is generally described; it has not been tested in the game with two head packs.

## Hair
Checked on every slot of the test game: 756 male and 640 female numbers.
- **Where it is saved:** hair is clothing component 2. Menyoo reads the third child of `<PedComps>` by position, whatever its tag, as `style,texture`.
- **Numbering:** the 16 styles of `mp_m_freemode_01` / `mp_f_freemode_01` first, then every pack's own set, in the order of `<order value>` in `setup2.xml` and then the position in `dlclist.xml`. Empty slots count too. Confirmed with clothes of a saved outfit whose pack is known.
- **Colour:** `PS_PaletteBlend` gives `lerp(palette[G, hair colour], palette[G, highlights], R)`. Alpha is kept and blue is ignored. In Rockstar's textures pure blue marks ties, scarves and feathers.
- **Painted hair:** many add-on styles have ordinary colour textures (about 19 in 20 for women in the test game's packs). Nothing in the files marks them, so the app looks for the green and red of a colourable texture. It shows painted hair as it is; what the game does with it has not been checked.
- **Both sides:** in Rockstar's styles every triangle has a twin facing the other way, so back faces have to be hidden. Without that, the two fight and leave black patches.
- **Outer shell:** a part whose `orderNumber` is exactly 1 is a coarse cap around the whole style, and its layout doesn't match the texture. 115 of Rockstar's 163 hair meshes end with one. The app leaves it out. 8 or no value is ordinary hair.
- **See-through:** `ped_hair_spiked` and `ped_hair_cutout_alpha` are cut out with a soft edge, `ped_alpha` is blended, and `ped` and `ped_default` are solid.
- **Broken files:** some add-on textures have mip levels of the wrong size or are a few rows short, and some meshes have more than 65,536 points, of which 16-bit indices reach only the first 65,536. One style in the test game has mostly invalid points and can't be shown.

## Masks
Checked on every mask of the test game: 421 male and 486 female numbers, 712 of them with a real mesh.
- **Where they are:** clothing component 1, files `berd_NNN_u.ydd` and `berd_diff_NNN_a_uni.ytd`. Numbered like hair. Menyoo reads the second child of `<PedComps>`. Beards, glasses and hats from mods can sit in this slot too.
- **Empty numbers:** 0, 73 and 120 hold a tiny mesh that shows nothing. Files of 497 bytes (pack `mpsum2_g9ec`) are placeholders for the new consoles.
- **Standard head:** in Rockstar's shop files (`shop_*.meta`) a mask can carry the tag `SHRINK_HEAD`, sometimes only for some of its textures: 123 mask numbers for each gender. GTA Online then shows head 0 (men) or 21 (women) with all sliders at zero and keeps the skin. That part comes from the public FiveM script [mask-fix](https://github.com/FuTTiiZ/mask-fix), which does the same, and has not been checked in the game. Menyoo doesn't do it.
- **Does it fit:** `fit.js` sends a short ray out of each of the head's 1,514 points. If the mask's outside is over it, the point is covered. If it is under it instead, the face may be through.
  - Many masks have a lining behind their holes, so that alone marks every eye. Only areas that start where the skin passes through the mask's outside count.
  - The standard head shows where the holes are: where it is in front of a surface without passing through, or more than 10 mm in front of one.
  - Areas that no camera around the head can see are left out. They are under an outer layer.
- **How good it is:** on the standard head, 421 of Rockstar's 433 masks show nothing or less than 1 mm. With random faces, the red was compared with the pixels where skin newly shows: it covers 83 to 90 % of them, and 1 to 5 % of the red is wrong, mostly at the edges of eye holes. Sparse beards from mods do worse, as skin shows between the hairs anyway. Tried against the game by the app's author in January 2027: it matched.

## Makeup lists
- **What a number means:** an overlay's number is its position in `common\data\effects\peds\facial_overlays.meta`, one list for each of the 13 categories. The names in it are texture files. `<Item>` and `<item>` both occur and both count.
- **Which copy counts:** the one in `update.rpf` (the `mods` copy if there is one). Copies inside add-on packs do nothing unless the pack's `content.xml` registers them. In the test game two packs carry one and neither registers it. The numbers in recently saved faces match the `update.rpf` list and no other.
- **How much it matters:** the test game's list is shorter in some categories and longer or reordered in others. 336 of its 544 saved faces have at least one number that means something else than in Rockstar's list, most of them (238) in complexion, where the list has 4 entries instead of 12.
- **Past the end:** saved faces also hold numbers no list has, such as makeup 216. They come from other PCs or older lists. The app shows nothing for them; the game has not been checked.
- **Which texture is used:** for a name in several packs, the app takes the pack with the highest order in `setup2.xml`, then the later one in `dlclist.xml`, as for heads and hair. `strm_` archives hold small copies of the same names and are skipped.
- **Colour:** the kind goes by category, as in section 3. Menyoo tints makeup from the hair palette (type 1). One mod makeup in the test game is a pure green mask and is drawn with that tint. Makeup painted green, such as camouflage, is not a mask: only a texture that is more than 90% mask colours counts.

## Tattoos
Hair fades and baby hairs are tattoos too. Lists are the `*_overlays.xml` files in `common\data\effects\peds`, one for each pack: 477 tattoos on the head and 3,230 on the body in the test game.
- **Where they are saved:** `<TattooLogoDecals>` has a `<Decal>` for each, with the hash of the list's `nameHash` as `collection` and the hash of the tattoo's `nameHash` as `value`. Menyoo passes both to `ADD_PED_DECORATION_FROM_HASHES`.
- **Older files:** Menyoo used to write `<:anonymous>` where it now writes `<Decal>`, without the `name` label. It ignores the tag when loading, so both work. 360 of the 374 test outfits with tattoos have the old form. 98 files have an empty `<TattooLogoDecals/>` after `</PedProperties>`, where Menyoo doesn't look, so a new list must go inside.
- **Order:** Menyoo puts them on from first to last, and adds new ones at the end.
- **Whose they are:** the list has a `gender` for each. Of the tattoos in the test outfits, 19 were made for the other character.
- **Alpha-only textures:** 8 of the head's textures are `D3DFMT_A8`. A graphics card reads those as black with the value as alpha. CodeWalker unpacks them as solid grey, which draws a black block.
- **Place:** `ped.fxc` reads the tattoos through the head's second texture layout, which is the first one moved by whole numbers and flipped, so `uvPos` is a point on the head's texture with Y counted from the bottom.
- **Size:** `scale` 0.6 x 0.5 covers the whole texture. Fitted to the baby hairs in the second picture with the middle fixed: 1.007 x 0.991 of the texture. All 200 head tattoos with that scale sit exactly in the middle, unturned. Other sizes are taken as proportional.
- **Edges:** tattoos wrap around the back of the head. Rockstar's own ones there have their middle at 0, on the seam, and are cut in half otherwise.
- **Turn:** `rotation` is in degrees, anticlockwise. Chosen by looking: lettering above the ear follows the ear this way and runs through it the other way.
- **Colour** (`PS_DecorationBlit` in `damage_blits.fxc`): with `usesTintColor` the texture is a mask like hair, `lerp(palette[G, hair colour], palette[G, highlights], R)`. Without it, the texture's own colours are used.
- **On the skin:** the game multiplies the skin by the tattoo, `skin * (tattoo * a + 1 - a)`. Tattoos cover each other first, like paint. In the second picture the red under the baby hairs is 136, 108 and 74 at 30, 50 and 70 % cover, and 137, 110 and 78 in the app. The darkest parts come out greyer in the app (55, 44, 41 against 40, 26, 20), because the hair casts no shadow there.
- **First picture:** that face has no hair mesh, so its whole haircut is tattoos. The hairline, its corners and the fade at the temples look the same.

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
6. Hair meshes (done), normal and specular maps, randomiser (done), presets.
7. Add-on heads, hair and makeup from `mods` (done). Optional: export the finished head as a mesh and texture for Blender.

## Files
- `research/tools/GtaProbe` archive reader; `research/tools/*.py` analysis and test renderer
- `research/data` extracted game files, for local use only (do not share)
