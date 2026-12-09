# Text to Outline for AutoCAD

**An AutoCAD plugin that explodes text into polylines with one command: `TX`.**

`TX` reads each text's own **text style** and its font, then draws the letters as polylines:

- **TrueType fonts** (Arial, Calibri…): **closed polylines that trace only the outer edges of the letters**.
  No overlapping lines, no internal lines, and holes (o, a, e, B, 8…) kept as their own closed polylines.
- **SHX fonts** (txt, romans, simplex, isocp…): the letters are single lines, so `TX` explodes them into
  **polylines along the letter strokes**, with real arcs where the font has arcs. That's the same lines AutoCAD draws.

**New: `TXSCAN` for text in point clouds.** Draw a window around text in a scan (painted markings, signs,
engraved plates). `TXSCAN` reads the letters and finds the closest matching fonts among those AutoCAD can use.
You pick one of the five best, and it draws the text as polylines exactly over the scan.
[How to use it ↓](#text-in-point-clouds-txscan)

![Before and after TX](docs/before-after.png)

---

## Why use it

Doing this by hand takes four steps, and they don't always give a clean result:

> **EXPLODE** the text → **OVERKILL** the duplicate lines → **delete** the internal lines by hand → **JOIN** the outer lines into polylines

`TX` does all four at once. It reads the exact letter shapes from the font and merges any overlapping
parts, which gives one closed polyline per edge:

![Exploded text vs. TX result](docs/manual-vs-plugin.png)

### Features

- ✅ Works with **TEXT** and **MTEXT** (multi-line text too). Press **Enter** at the prompt to convert all text.
- ✅ Uses each text's **own text style**: the font file, bold/italic, width factor and oblique angle
- ✅ Any **TrueType font**: Arial, Times New Roman, Calibri, script fonts, bold and italic styles…
- ✅ Any **SHX font** (txt.shx, romans.shx, simplex.shx…, unifont SHX too), found the way AutoCAD finds it: support paths, then `FONTALT`
- ✅ Any **height, rotation, width factor, oblique angle, justification**, mirrored or upside-down text, any UCS
- ✅ Removes **overlaps and internal lines**, so touching letters become one shape
- ✅ Keeps **holes** as separate closed polylines (O = 2 polylines, B = 3)
- ✅ Outlines keep the text's **layer, color, linetype and lineweight**
- ✅ Choose to **keep or delete** the original text
- ✅ One **`U`** (undo) reverses the whole command
- ✅ No Express Tools needed

---

## Requirements

| | |
|---|---|
| AutoCAD | **AutoCAD 2019 or newer** (full version, 64-bit), including 2020. Not AutoCAD LT. |
| Windows | Windows 10 or 11 |
| Fonts | TrueType fonts must be installed in Windows. SHX fonts must be where AutoCAD finds them (its `Fonts` folder or a support path). |

---

## Step-by-step: install and use

### Step 1 — Download the plugin

Pick the file for your AutoCAD version. Click it and the download starts:

| Your AutoCAD | Download |
|---|---|
| **2019 – 2024** (including 2020) | **👉 [TextOutline.dll](https://github.com/lumidren/autocad-text-to-outline/releases/download/v1.4.0/TextOutline.dll)** |
| **2025 – 2026** | **👉 [TextOutline-AutoCAD-2025-2026.dll](https://github.com/lumidren/autocad-text-to-outline/releases/download/v1.4.0/TextOutline-AutoCAD-2025-2026.dll)** |
| **2027 and newer** | **👉 [TextOutline-AutoCAD-2027.dll](https://github.com/lumidren/autocad-text-to-outline/releases/download/v1.4.0/TextOutline-AutoCAD-2027.dll)** |

If a link doesn't start a download, open the [v1.4.0 release](https://github.com/lumidren/autocad-text-to-outline/releases/tag/v1.4.0)
and click the file name under **Assets**. The steps below call the file `TextOutline.dll`. If you downloaded
one of the other two, use that name instead.

> **Browser warning?** Browsers often warn about `.dll` files ("TextOutline.dll isn't commonly downloaded").
> In **Edge**: open Downloads (**Ctrl+J**) → hover the file → **⋯** → **Keep** → **Show more** → **Keep anyway**.
> In **Chrome**: open Downloads (**Ctrl+J**) → **Keep** / **Download suspicious file**.
>
> The file is the plugin built from the source code in this repository's `src` folder.

The file goes to your **Downloads** folder.

### Step 2 — Put it in a folder

1. Create a folder, for example:
   ```
   C:\AutoCAD Plugins\TextOutline
   ```
2. Move **`TextOutline.dll`** into that folder.

### Step 3 — Unblock the file (important!)

Windows blocks DLLs downloaded from the internet, and AutoCAD won't load a blocked file.

1. Right-click **`TextOutline.dll`** → **Properties**.
2. On the **General** tab, at the bottom, tick **☑ Unblock**.
3. Click **OK**.

> If you don't see an **Unblock** box, the file is already unblocked.

### Step 4 — Trust the folder in AutoCAD (recommended)

This stops the security warning from appearing every time the plugin loads.

1. Open AutoCAD and type **`OPTIONS`** → **Enter**.
2. Go to the **Files** tab.
3. Expand **Trusted Locations** → click **Add…** → **Browse…**.
4. Pick `C:\AutoCAD Plugins\TextOutline` → **OK** → **OK**.

### Step 5 — Load the plugin

1. Type **`NETLOAD`** → **Enter**.
2. Select **`TextOutline.dll`** → **Open**.
3. If a security dialog appears, click **Load**.
4. The command line confirms:
   ```
   Text to Outline loaded. Type TEXTOUTLINE (or TX) and select text.
   ```

> `NETLOAD` lasts until you close AutoCAD. To load the plugin automatically every time, see
> [Load automatically at startup](#load-automatically-at-startup).

### Step 6 — Convert your text

1. Write your text as usual with **`TEXT`** or **`MTEXT`**, in any text style (TrueType or SHX font).
2. Type **`TX`** → **Enter**.
3. **Select the text.** Click it or drag a window around it, then press **Enter**. To convert **all** text, just press **Enter** without selecting anything.
4. Answer the question:
   ```
   Delete original text? [Yes/No] <No>:
   ```
   - **Enter** or **N**: keep the text; the outlines are drawn on top of it.
   - **Y**: delete the text and keep only the outlines.
5. Done. The command line tells you what was made.

**What it looks like on the command line:**
```
Command: TX
Select text to convert to polylines [Enter = all text]: Specify opposite corner: 3 found
Select text to convert to polylines [Enter = all text]:
Delete original text? [Yes/No] <No>: Y
Created 31 polyline(s) from 3 text line(s): 2 in TrueType fonts (closed outlines), 1 in SHX fonts (letter strokes).
```

> **Tip:** you can also select the text first and then type `TX`.
>
> **Undo:** type **`U`** once to remove the outlines and bring back the deleted text.

### Step 7 — Check the result

- Move the original text away (or choose **Y** to delete it) to see the outlines on their own.
- **TrueType text:** click an outline. It is one **polyline**, and `LIST` shows it as **Closed**.
  The letter **H** gives 1 polyline, **O** gives 2 (outside + inside), **B** and **8** give 3.
- **SHX text:** each pen stroke of a letter is one polyline, exactly on the lines AutoCAD drew. An **O** is one
  closed polyline made of arcs, and an **E** in `txt.shx` is a few open polylines.

---

## Commands

| Command | What it does |
|---|---|
| **`TX`** | Convert selected text (or all text: press Enter) to polylines, using each text's style (short name) |
| **`TEXTOUTLINE`** | Same as `TX` (full name) |
| **`TXQUALITY`** | Set how smooth curved letters are: **Draft**, **Normal** (default), **Fine** |
| **`TXSCAN`** | Read text in a point cloud, identify its font, and draw it as polylines ([below](#text-in-point-clouds-txscan)) |

### `TXQUALITY` — curve smoothness

Curved edges (o, s, c…) of TrueType letters are made of many short straight segments. Run `TXQUALITY` *before* `TX`:

| Option | Accuracy | Best for |
|---|---|---|
| **Draft** | 0.1 % of font size | Small text, light drawings |
| **Normal** | 0.02 % of font size | Everyday use (default) |
| **Fine** | 0.005 % of font size | Large signs, CNC / laser / plasma cutting |

SHX arcs stay true arcs. They are only split into segments when the text is stretched (width factor, Fit) or slanted. Then **Draft**, **Normal** and **Fine** use 4, 8 and 16 segments per 90°.

---

## Text in point clouds: `TXSCAN`

Use this for letters that exist only as scan points: road and floor markings, signs, painted labels,
engraved or raised lettering on plates, stone or metal.

**One window is enough.** Draw one window around all the text, even several lines: `TXSCAN` splits it into
lines, reads each one, and everything else happens in one dialog.

![TXSCAN dialog on a simulated scan with two lines of text](docs/txscan-dialog.png)

1. **Show the letters clearly.** Look at the surface straight on (`PLAN`, or a view facing it). Turn perspective
   off and zoom so the text fills a good part of the screen.
   - **Painted text:** colour the point cloud by **intensity** or true colour, so the paint stands out.
   - **Engraved or raised text:** colour it by **elevation** with a narrow range around the surface, so the
     letters' depth shows as a different colour.
2. Type **`TXSCAN`** and draw **one window around the text**, one line or several. Leave a little space
   around it. **Click both corners with the mouse** and keep the AutoCAD window uncovered: `TXSCAN` reads the screen
   itself inside that window, so it sees the point cloud exactly as you do. (Object snap is off while you pick.)
3. `TXSCAN` grabs that window as shown on screen. It compares every point with the surface **around it**, so
   letters are found even when they differ only a little in colour, in dense noisy scans, across a colour
   ramp, or where the scan fades from one side to the other. Engraved letters that show only as a shadow
   edge and a lit edge are found too. CAD lines and the scan's own edge in the window are ignored. It joins
   the points into solid letters, straightens them and **splits them into lines of text**. Windows' built-in
   text recognition then reads every line, with nothing to install.
4. The dialog lists **every line it found**. Select a line to see its letters and its text. **Correct the text
   if needed**, and untick a line to leave it out.
   - **Letters look wrong?** Choose another way under **Letters found by** (lighter points, darker points,
     engraving edges...). The same window is read again; you do not pick it again.
5. **The font.** It compares the scan with **every font AutoCAD can use**: all TrueType fonts installed in
   Windows, and every SHX font in AutoCAD's Fonts folder and support paths. The **five best** are listed
   with a score, and the best one is taken.
   - **Not the right font?** Choose any other under **Font**. The list holds every font AutoCAD can use.
   - **Bold** and **Italic**: tick to apply, untick to remove. They start as detected.
   - The preview shows the font over the scan: **black** = font and scan agree, **grey** = scan only,
     **red** = font only.
   - **Same font for all lines** is ticked by default. Untick it and each line gets its own best match
     (and its own Font, Bold and Italic).
6. Click **Draw polylines**. For every ticked line `TXSCAN` creates a text style for its font and places text
   exactly over the scanned letters: same box, direction and plane. It then explodes the text to polylines
   like `TX`: closed outlines for TrueType, strokes for SHX. Tick **Keep the text object as well** to keep
   the TEXT too.

If nothing at all is found in the window, the prompt for the window comes straight back (Esc stops).

Bold and Italic, edge cases:
- **A family without a bold style** (or one that only comes in bold): the Bold box is greyed out.
- **A family without an italic face:** Italic slants the letters 15° instead (AutoCAD's obliquing angle).
- **SHX fonts** have no bold. Italic is a 15° slant.
- If the best match was found **slanted**, Italic starts ticked; untick it to draw the letters upright.

Good to know:
- **Only fonts on this PC can be found.** If the real font isn't installed, you get the closest look-alike.
- Some fonts share the same letter shapes, so they score alike. For example, Verdana and MS Reference Sans
  Serif, or Times New Roman and the Latin letters of Microsoft Himalaya.
- Lines must be parallel and have a clear gap between them. A line under a quarter of the tallest line's
  height counts as marks (dots, accents), not as a line: give very small text its own window.
- A full stop or comma next to much bigger letters can be lost as a speck: add it to the text yourself.
- Straight text on a flat surface works best. Curved text, or text seen at an angle, doesn't fit one font well.
- Upside-down text is detected. It takes a few seconds to compare about 1,300 font styles.
- If nothing is found or read, `TXSCAN` saves what it saw to `%TEMP%\TextOutline\` (the capture, the letters,
  and `txscan-log.txt` with every way it tried) so you can check the colours.
- Engraved capitals in a dense scan are often found but not read: type the text and font matching still runs.

---

## Load automatically at startup

1. In AutoCAD type `(findfile "acaddoc.lsp")` → **Enter**.
   - If it shows a file path, open that file with Notepad.
   - If it shows `nil`, create a new file **`acaddoc.lsp`** in `C:\AutoCAD Plugins\TextOutline`, and add
     that folder in **OPTIONS → Files → Support File Search Path → Add… → Browse…**.
2. Add this line to `acaddoc.lsp` (use **forward slashes** `/`):
   ```lisp
   (command "_.NETLOAD" "C:/AutoCAD Plugins/TextOutline/TextOutline.dll")
   ```
3. Save the file and restart AutoCAD. `TX` is now ready in every drawing.

---

## Tips

| You want to… | Do this |
|---|---|
| Fill the letters | `HATCH` → pattern **SOLID** → click inside each letter. Holes stay empty. |
| Cut letters on CNC / laser | `TXQUALITY` → **Fine**, then `TX`. TrueType outlines are all closed. |
| Engrave or pen-plot single-line text | Use an SHX style (e.g. `romans.shx`), then `TX`: one polyline per stroke, no outline |
| Make a border around letters | `OFFSET` the outline polylines |
| Make 3D letters | `EXTRUDE` the outer outlines, `EXTRUDE` the holes, then `SUBTRACT` the holes |
| Convert all text in a drawing | `TX` → **Enter** (nothing selected) |

---

## Limitations

| Can't convert | What to do |
|---|---|
| SHX **big fonts** (Asian double-byte `.shx`) | Characters only in the big font are left out, and the command line counts them. Use a TrueType or unifont style. |
| SHX text as **closed outlines** | SHX letters are single lines with no thickness, so `TX` gives the strokes. For outlines, change the style to a TrueType font (`STYLE`) first. |
| Text inside **blocks** | `EXPLODE` the block first |
| **Attributes, dimensions, tables, leaders** | Explode them to TEXT/MTEXT first |
| **AutoCAD LT** | LT cannot load plugins |

---

## Troubleshooting

| Problem | Fix |
|---|---|
| `NETLOAD` fails / *"Cannot load assembly"* | The DLL is still blocked. Do [Step 3](#step-3--unblock-the-file-important), then restart AutoCAD. |
| *"Unknown command TX"* | The plugin isn't loaded. Run `NETLOAD` again ([Step 5](#step-5--load-the-plugin)). |
| `TX` runs a different command | Something else on your PC already uses `TX` (e.g. an alias in `acad.pgp`). Use **`TEXTOUTLINE`** instead. |
| *"font file not found (romans.shx)"* | AutoCAD can't find that SHX file either. Add its folder in **OPTIONS → Files → Support File Search Path**, or set `FONTALT` to a font you have. |
| *"N character(s) are not in their SHX font"* | The font has no letter for those characters (AutoCAD shows them as `?` or blank). Use a font that has them. |
| Curves look jagged on big text | `TXQUALITY` → **Fine**, then convert again. |
| `TXSCAN`: *"No letters found"* | Check the first line says `TXSCAN 1.4.0` or newer: after replacing the DLL, **restart AutoCAD** before `NETLOAD` (AutoCAD keeps the old one loaded). Click both corners with the mouse. Zoom in closer and change the point cloud colours so the letters stand out (intensity for paint, elevation for engraving). Look at the pictures and `txscan-log.txt` saved in `%TEMP%\TextOutline\`. |
| `TXSCAN`: *"The screen itself was not used"* | The corners were typed or snapped, so the mouse was not on them. Run it again and click both corners. |
| `TXSCAN`: *"Windows OCR could not read it"* | Type the text in the dialog yourself. Font matching still works. To have it read automatically, add a language with text recognition in Windows **Settings → Time & language → Language**. |
| `TXSCAN` polylines are slightly off the scan | Use a window that holds only the text line, with no other markings, then try again. |
| Outline doesn't sit exactly on the text, or a *"proportions differ"* message | Please [open an issue](../../issues) with the font name, height, width factor and a screenshot. |

More detail: **[full user manual](docs/USER-MANUAL.md)**.

---

## For developers

<details>
<summary>How it works, building, and project layout</summary>

### How it works
1. Each text line is read with its own text style. A TrueType style goes through steps 2-5. An SHX style goes to step 6.
2. Letter outlines come straight from the font (GDI+ `GraphicsPath.AddString`) and curves become short segments.
3. Contours are marked **solid** or **hole** from their winding direction.
4. AutoCAD **regions** merge them, largest first: solids united, holes subtracted. This removes overlaps
   and internal lines and keeps islands inside holes (like the R in ®).
5. The merged boundary is joined into closed loops, then fitted onto the text's real position, size, rotation,
   width factor, slant and plane, and written as closed `LWPOLYLINE`s.
6. **SHX fonts:** `src/ShxFont.cs` reads the compiled `.shx` file (classic shapes and unifont) and runs its shape
   codes: vectors, pen up/down, scale, push/pop, subshapes, displacements, octant, fractional and bulge arcs.
   Each pen-down stroke becomes one `LWPOLYLINE` with bulges for arcs. It is scaled so the font's cap height
   equals the text height, then gets the width factor, oblique angle, mirroring, Fit/Aligned stretch,
   rotation and plane. The font file is found like AutoCAD does it, through the support paths and then `FONTALT`.
7. **`TXSCAN`** (`src/Scan*.cs`, `src/FontMatcher.cs`, `src/WindowsOcr.cs`):
   - **Capture** (`src/ScanScreen.cs`): the screen itself is grabbed inside the picked window, because a fresh
     off-screen render of the view may hold few or none of a point cloud's points (AutoCAD draws them in
     steps). The pixels are tied to the drawing from the mouse positions of the two picks alone: in a
     parallel view one unit across and one unit up cover the same number of pixels, so the two picks give
     that scale twice, and when both agree the mouse was truly on the picked points. Snaps and dynamic input
     are off while picking. The grab is taken at once and again after a redraw without the grid;
     `GraphicsSystem.View.GetSnapshot` with `WorldToDeviceMatrix` is the third try. The picture whose letters
     look most like text is used.
   - **Letter points, several ways** (`src/ScanSurface.cs`), because no single split works on every scan:
     - *threshold*: the plain view background between points is the most common colour. Only real points
       are split into letter and surface by median and spread (letters are the clear outliers; Otsu fails
       because letters are only a few percent of the points). Gap pixels take the class of the nearest point.
     - *points*: when the scan holds only the letters, every point is a letter.
     - *lighter / darker*: each pixel's colour minus the surface colour in a wide box around it, measured
       twice so the letters do not pull the surface colour toward them. This follows colour ramps and
       shading. The differences are projected on the colour direction that best separates letters from
       surface (refined toward the outliers), and the cut follows the letter strength nearby, so a scan that
       fades across the window keeps all its letters. Each side is cut halfway (true stroke width) and closer
       to the letters (`-thin`, keeps letters apart where the scan bleeds around them).
     - *edges*: lighter and darker together, joined: engraved letters lit from one side.
   - **Clean-up and straightening:** pieces touching the window edge, the empty view beyond the scan's edge,
     long thin pieces (CAD lines) and specks are dropped. The line is straightened by the sharpest row profile.
   - **Lines:** the straightened ink is split where its rows are empty. A run of ink rows is a line when it
     is at least a quarter as tall as the tallest and holds a fair share of ink; shorter runs are dots and
     accents. Each gap between lines is shared half and half, so dots and descenders stay with their line.
     Every line then carries its own letters, box and direction, so each is placed on its own.
   - **Picking the right way:** each result is scored on how much it looks like lines of letters (each line
     weighted by its ink): ink in pieces as tall as their line, about two stroke crossings per letter along
     the middle rows, few specks, and a fair share of the window. The other results stay available in the
     dialog, so a wrong pick is corrected without a new window.
   - **Reading:** Windows OCR, through Windows PowerShell 5.1, reads every line of the three best results
     both ways up in one run, each line as its own picture (a small line next to a big one is otherwise
     skipped). Readings with stray marks, or far too short for the line's length, are ignored. Lowercase
     text is bottom-heavy (little ink above x-height), which settles which way up it is when the readings
     disagree. A `-thin` winner gets its strokes back from the halfway cut for font matching.
   - **Font by hand:** a font chosen in the dialog is resolved to the nearest style the family really has
     (`FontChoice`): real bold and italic faces where they exist, a 15° slant in place of a missing italic,
     no bold for SHX. It is fitted and scored against the scan exactly like a ranked font.
   - **Font ranking:** each candidate font is drawn and lined up with the scan by the centre and spread of
     its ink, then scored by overlap plus a distance score that tolerates thicker or thinner strokes.
     A quick pass covers every font; the best 60 are redone at full size with and without slant; the top 12 get
     a fine search over stretch and offset.
   - **Output:** the chosen font becomes a text style. The text is fitted to the scanned box with AutoCAD's own
     extents, then exploded by the `TX` code.

### Building
**All versions, no AutoCAD needed** (needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)). The AutoCAD API comes from
Autodesk's official [`AutoCAD.NET`](https://www.nuget.org/packages/AutoCAD.NET) NuGet packages:
```
dotnet build TextOutline.csproj -c Release
```
This creates `bin\x64\Release\net48\` (AutoCAD 2019-2024), `net8.0-windows\` (2025-2026) and `net10.0-windows\` (2027+).
CI ([build.yml](.github/workflows/build.yml)) runs this on every push and publishes the three DLLs as a release for each `v*` tag.

**AutoCAD 2019-2024 only, no SDK:** on a PC with AutoCAD installed, run:
```
build.bat
```
or pass the folder that contains `AcDbMgd.dll`, `AcCoreMgd.dll` and `AcMgd.dll`:
```
build.bat "D:\Autodesk\AutoCAD 2020"
```
The output is `bin\TextOutline.dll`.

### Testing without AutoCAD
`test\ShxTest.cs` builds small `.shx` files byte by byte (classic and unifont) and checks the strokes that every
shape code draws, including arcs, subshapes and flattening. CI runs it on every push.

`test\ScanTest.cs` fakes point-cloud captures and runs them through the `TXSCAN` pipeline. Each fake is text in a
known font, turned to an angle, broken into scattered points with intensity noise and stray points: painted
light-on-dark, engraved dark-on-light, upside down, and a solid capture. It checks the straightening angle,
the OCR text and that the right font ranks first. Locally, against all 1,280 installed font styles, the true font
ranked in the top 3 in all four cases. Times New Roman tied with two fonts that copy its letters.

Three more fakes copy real scans that a single threshold could not split: letters a different colour in dense
noisy points that fade across the window, letters as the only points with white CAD lines above them, and
engraved capitals in elevation colours that show only as shadow and highlight edges. These check that the
letters are found with the right box and direction, and the font where the strokes are complete.

One fake holds **two lines of different sizes and fonts in one tilted window**: both lines must come back
with their own box, direction, text and font. Further checks cover a font set by hand (Bold and Italic
applied, removed, or replaced by a slant where the family has no italic) and the screen-to-drawing map.
CI runs the image part (`--no-ocr`).

`test\OutlineTest.cs` renders several fonts and checks, pixel by pixel, that the merged outline matches the
font's real shape ([result](docs/outline-test.png)). `test\MakeDocImages.cs` generates the pictures in `docs/`.

### Project layout
```
src/Commands.cs         AutoCAD commands, merging and polyline output
src/GlyphOutline.cs     reads letter outlines from TrueType fonts
src/ShxFont.cs          reads SHX fonts and draws their letter strokes
src/ScanCommands.cs     TXSCAN: view capture, placement over the scan, text style
src/ScanDialog.cs       TXSCAN dialog: lines, detection method, top 5 fonts, any font, Bold/Italic, preview
src/ScanImage.cs        letter image clean-up: point classification, gap fill, straightening
src/ScanScreen.cs       screen grab of the picked window, tied to the drawing by the two mouse picks
src/ScanSurface.cs      letters vs the surface around them: colour ramps, noise, fading, engraving
src/ScanText.cs         scan pipeline: try each way, score it, straighten, split into lines, read both ways up
src/WindowsOcr.cs       Windows' built-in OCR through Windows PowerShell 5.1
src/FontMatcher.cs      ranks fonts against the scanned letters
test/                   geometry test and doc image generator
docs/USER-MANUAL.md     full user manual
TextOutline.csproj      builds all three AutoCAD versions
build.bat               build script (AutoCAD 2019-2024, no SDK)
```
</details>
