# The dice

Original art made for this mod. Nothing from the game is used or copied.

The tie-break die is one real d20, drawn live on the phone and on the Shared Screen (docs/group-decisions.md, "How the
dice are drawn"). This folder makes its only art: the twenty numbered faces.

| File | What it is |
|---|---|
| `d20_layout.py` | Which number is on which face and which way each numeral points: opposite faces add up to 21, 20 is surrounded by 2, 8 and 14. Plain Python; run it to check the layout and print the table that `script/dice.js` (`D20_FACES`) and `DiceTrack.cs` (`FaceCorners`) carry. |
| `bake_dice.py` | Blender script: builds the die (aged bone, rounded and chipped edges, ink in the edges, each numeral cut and inked into its face; 6 and 9 underlined), photographs every face straight on, and packs the sheets. |
| `preview/faces.png` | Written by `bake_dice.py`: the sheet on the page's dark panel colour, to look at. Not kept in the public repository. |
| `out/` | Raw renders (not in Git). |

## Making the sheets

Needs Blender 4.2 or newer (4.5 was used) and the Windows font Palatino Linotype Bold (`palab.ttf`; `--font` takes
another one with lining figures). The font is only rendered from, never shipped.

```bash
"/mnt/c/Program Files/Blender Foundation/Blender 4.5/blender.exe" -b -P "$(wslpath -w art/dice/bake_dice.py)"
# only pack again from the raw renders:  ... -P bake_dice.py -- --pack-only
```

About two minutes on a graphics card. It writes:

- `src/Plugin/Web/page/assets/dice-faces.webp`: 5 x 4 faces of 192 px, number 1 first (about 40 KB). Served as `icon/dice/faces.png`.
- `src/Plugin/Coop/Panel/dice/faces.png`: the same at 256 px a face (about 680 KB), for the Shared Screen (Unity cannot read WebP).

A face picture covers a square of 1.26 die radii around the middle of its triangle, numeral upright. Outside the
triangle it is see-through; the see-through pixels keep a dark ink colour and the picture reaches a hair past the
triangle's edges, so neighbouring faces overlap without a gap and no light fringe can appear when a face is scaled or
turned. `SPAN`, `LIFT` and `RIM` in `bake_dice.py` must equal `DIE_SPAN`, `DIE_LIFT`, `DIE_RIM` in `dice.js` and
`Span`, `Lift`, `Rim` in `DiceTrack.cs`.

If the layout table ever changes, change it in all three places (`d20_layout.py` prints it) and bake again.
