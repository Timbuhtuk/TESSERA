# Using Tessera

Read the [workspace guide](WORKSPACE_PROTOTYPE.md) for the File/Tools/View menus, projects, shared assets, themes, language settings and portable storage. The processing descriptions below document the tools available through those menus.

Download `Tessera.exe` or `Tessera-win-x64.zip` from [GitHub Releases](https://github.com/Timbuhtuk/TESSERA/releases/latest). These Windows x64 builds run offline without installing .NET. Earlier releases used the Pixelizator name.

Choose Russian or English in Settings. This guide describes the actions in English.

Each new version opens **What's new in Tessera** on its first launch. Close it with **Continue**, the close button or Escape. The app remembers versions whose notes have been displayed, so the same version does not reopen them on later launches. **Settings → Patch notes** always offers the current notes and a version selector for earlier releases. The notes are bundled with the executable and work offline, including after skipping several updates. Each entry names the affected tools and explains how their behavior changed. Theme, language and update controls are under **Settings → General**.

The viewed-version record is `WorkspaceData/Library/release-notes-state.json`. Keep `WorkspaceData` when moving the portable app to preserve this record and your library. A failed state write does not block startup; the notes show a warning and may reappear next time.

The interface includes Cascadia Code and Science Gothic fonts. Icon, background-removal and Aseprite workspaces place settings beside the preview on wide windows; narrow windows place scrollable settings above the preview.

Image size fields accept dimensions above 4K. Available memory and image codec support determine the practical maximum, in both the desktop editor and CLI.

## Library and editor

In the paired comparison, the image with fewer pixels is enlarged into the displayed bounds of the larger image while preserving its proportions. This keeps source and result visually comparable at Fit and fixed zoom.

### RGBA channels

Open **Tools → Color → RGBA channels…**. Choose R, G, B or A, select **Add** or **Subtract**, and enter a number or a percentage of each pixel's current channel value. Decimal amounts accept a dot or comma. For example, a value of 100 plus 20% becomes 120. Results round to the nearest integer (halves away from zero) and stay within 0–255.

Only the selected channel changes; image dimensions and the other three channels stay intact. Adding a fixed amount to A also affects fully transparent pixels and can reveal their stored RGB. A percentage of zero remains zero. Use the processing basis selector to adjust the source or a selected result. Applying creates a history result with saved settings, supports macro replay, and exports as PNG.

For bidirectional PNG texture and material-map exchange with the Unreal Editor, see [Unreal Engine 5 texture sync](UNREAL_SYNC.md).

### Height, Normal and ambient occlusion maps

Right-click an image asset in the library and choose **Material maps…**, or open the asset, select its source or a saved result, and use **Tools → Materials and atlases → Height / Normal / AO maps…**. The first generation uses the selected image at its full dimensions. Height and Normal occupy the top row of a 2×2 grid; AO and the lighting preview occupy the bottom row. All four panes share zoom, fit scale and horizontal/vertical scrolling. The mouse wheel zooms over any pane, including the lighting preview.

Initial Height uses image luminance; Normal follows its gradient, and AO estimates occlusion from neighboring heights. These are editable starting points rather than recovered 3D geometry. An atlas is processed as one image; cell boundaries are not inferred. Transparent pixels are excluded from relief sampling, and every exported map retains the source alpha.

Paint directly on **Height**, **Normal** or **AO**. Height edits recalculate both generated maps when the stroke ends. Normal and AO each keep a separate manual layer above their generated base. Changing Height or generation settings preserves both layers. **Reset Normal edits** and **Reset AO edits** clear only their respective layer and can be undone independently. The eraser removes a manual override to expose the current generated value; on Height it restores the original luminance. The eyedropper samples the selected map, not the source overlay or pixel grid.

Brush controls include pixel size, strength and softness (zero is a hard square pixel brush). A grayscale value drives Height/AO; the hemisphere sets normal direction and tilt. Arrow keys fine-tune the hemisphere and Home selects a flat surface. **Ctrl+Z / Ctrl+Y** undo/redo complete strokes, generation-setting changes and layer resets. Choose fit or 100–3200% zoom. The pixel grid and source-overlay opacity affect viewing only.

Move the mouse over the preview image to move the light. **Normal** and **AO** toggle their contribution; **Source** shows the original colors for comparison. Normal/AO editing leaves Height unchanged. Normal convention can be **DirectX −Y** or **OpenGL +Y** and applies to PNG output; normals are normalized when composited. When importing exported maps into a material system, use its non-color/data texture setting for Normal, AO and Height (see the [Blender normal-map manual](https://docs.blender.org/manual/en/latest/render/shader_nodes/vector/normal_map.html)).

Each image asset has one active map set shared across its projects and processing results. The asset tooltip shows map availability, and the map editor shows the source or saved result used as the basis. To change the basis, select a source or result in the image editor and choose **Tools → Materials and atlases → Rebuild maps from the current version…**. Confirming replaces the active set and its manual edits. Completed edits are saved automatically after a short idle period. **Return to asset**, closing the tool, and **File → Save project / Ctrl+S** also save pending work.

Individual **PNG** buttons export one current map; **Export maps…** writes all three maps to an external location. PNGs contain the flattened result. Export remains optional and cannot overwrite an imported source or the internal Tessera library.

Open images from **File → Open**, with Ctrl+O or by drag and drop. The home screen shows your library, image dimensions and result counts. Open a card to edit its source. The back arrow returns to the library; the layout adapts to narrower windows.

The editor keeps image previews in the main window. Select a source or result card as the processing input. Open tools from **Tools**: **Size and grid** contains Size and frame, Grid and TCR; **Color** contains Palette, Smoothing, RGBA channels and Info. Macros is a direct Tools item. **View → Lenses** contains Contours and Preview grid. Several tools can stay open as tabs in the right dock. The top of the Tools menu lists open tools and marks their menu items. Select an open tool again to float it at the center of the screen; drag its tab handle out or use the floating window dock button to move it back. On narrow windows the dock sits above the previews. Zoom and preview background do not change exported images. **File → Export → PNG** saves the selected image, and **All results PNG** exports every result for the current source. Saving one result to an existing external image path, including its imported source path, replaces that file after the save dialog confirms overwrite; Tessera's internal library copy remains protected.

### Editing result history

Result cards split the image and a large operation icon along a diagonal. Hover for the full operation name, dimensions, time and details. Results without a dedicated icon use a generic result symbol.

Select a result in the middle of a chain and enable **Insert and recompute** at the upper right of the result tree. The next applied tool inserts its result after that card, then recomputes every later result, including forks, from the saved operation settings. The checkbox turns off after a successful application. If an operation cannot be replayed, Tessera restores the previous tree and shows a modal naming the failed result, operation and cause. The checkbox remains enabled so you can choose another action or switch it off.

Drag a final result card onto the final card of a different visible branch to **merge** them. The context menu offers the same operation under **Merge into branch**. Tessera copies the operations from the dragged branch's visible root through the selected leaf onto the target tail; the source branch stays in place. If the source forks, choose the leaf of the path you want. A merge is saved only when every copied operation succeeds.

Click a result card's **×**, press **Delete** with the card selected, or choose **Delete result** from its right-click menu. Hold **Shift** with any of these actions to remove the card and all later cards in its visible branch. The diagonal card shows the image and operation icon; every result hint shows the operation, dimensions, creation time and details in the same order, with branch information when relevant. **Ctrl+Z** restores the last change to the result tree, including adding, deleting, inserting, merging and moving branches. Saved manual edits count as one result card. The undo buffer persists across restarts; set its length from **1 to 64** in **Settings → General → Undo history** (default **5**).

With the result tree focused, select a result and press **Ctrl+C** to copy its full image to the clipboard as PNG. Press **Ctrl+V** to insert a clipboard image as a new, independent branch of the current source's history. PNG transparency is preserved, and **Ctrl+Z** can undo the insertion.

The editor can run size and palette work independently. In **Size and frame**, choose **Size, px** to enter dimensions or **Scale** to enter a factor such as 0.5 or 1.5; the tool shows the resulting dimensions before processing. The factor applies to both sides of the selected source or result, rounding each to at least one pixel. A macro recorded from **Scale** keeps the factor and calculates new dimensions from each new input; **Size, px** records fixed dimensions. **Change size** enlarges or reduces the chosen input using its pixel colors. Enlargement copies pixels and their alpha without smoothing; reduction uses the selected frame, transparency and pixel selection settings under **Additional settings**. With full-frame sprite processing disabled, an outline on the input preview shows the exact retained crop and follows the horizontal/vertical alignment. The outline is hidden when the whole image is used. **Palette** offers **By color count** and **By palette** as starting choices. Enable **Consider color connectivity** to select the final colors using connected areas and local context; the target color count then also applies to a fixed palette. Its controls include connectivity, local areas, color difference, replacement neighbors and color space. If connected selection receives more than 4096 candidate RGB colors, it quantizes before selecting the final colors. Fixed DB16, DB32, NES and GameBoy palettes support error-diffusion dithering, including when the frame settings use sprite mode. RGB-step rounding does not use dithering. Hover a palette or quantization method to see a rectangular reference image split diagonally between its original and processed versions; examples follow the current step, color count and dithering settings. Settings that are disabled do not affect the operation; dimensions and alpha stay unchanged. You can chain these operations in either order; each adds a separate result to the history. Checkboxes explain their effects in hover hints, including when disabled.

Use **Change size** to enlarge. **Smoothing** combines nearby shades using a local 3×3 consensus, with 1–100 passes and an early stop when the image becomes stable. **Color similarity** limits how different merged shades may be; **Strength** controls neighbor influence, while the **Detail protection** switch retains thin lines and their ends and **Edge protection** retains supported region boundaries. Detail protection starts enabled; turn it off to remove more fine color noise. Its on/off state is saved in history and macros. Older nonzero protection settings open with the switch enabled; subsequent operations use the normal protection level. A zero similarity or strength leaves the image unchanged. The tool selects existing visible RGB colors, preserves canvas and each pixel's alpha, and ignores size, palette, quantization and dithering settings. Its own controls are saved with each result. Grid alignment offers **Global** and **Local** modes. Global uses one shared grid across the canvas. Local cleans nearby shades and restores separate contrast regions on independent grid origins, retaining their positions and small contrast details; complex bends can remain partly distorted. Both support manual or automatic cell size. The selected mode is retained in history and macros. Local cells support sizes 2–64. Local mode also offers **Snap to shared grid**, off by default. Enable it to let restored figures move onto the common canvas grid. Figure patterns move as units and vacated areas are filled from the background. Very close figures can compete for a cell, so inspect the result before saving. This setting is retained in history and macros. **Reduce grid cells to one pixel** is available for global results and snapped local results; local results without snapping retain independent origins.

**Tools → Color → Info** reads the image currently open in the editor and its selected history result, including in the docked workspace. It shows dimensions, pixel count, aspect ratio, visible RGB color count, whether visible pixels are grayscale, the working buffer format/bit depth, DPI, library PNG size, and transparent/translucent/opaque pixel counts and percentages. Buffer format describes the decoded working image; the PNG size describes the stored library copy. The chosen input's visible RGB colors appear as a treemap: each rectangle's area reflects that color's pixel count. Hover to see the count and share; click a color to open the replacement window. Up to 1024 colors have individual rectangles; any remaining colors share one grouped rectangle. The replacement palette starts with that color selected, and exact matching visible pixels receive an animated black-and-white dashed outline in the editor. The eyedropper in the information tool or replacement window selects the color to replace directly from the current processing input; Escape cancels picking. Choose any new color with the hue strip and saturation/brightness square, pick an existing image color, or enter #RRGGBB; these controls stay synchronized. Then select **Replace color**. Images with more colors still show the full count and offer manual HEX replacement and the eyedropper. This creates a saved result without changing the source, dimensions, or transparency. Changing the processing input/result or closing the panel clears the temporary selection and closes any replacement dialog tied to the previous image.

Previews preserve aspect ratio and enlarge pixels without smoothing. Use the wheel to zoom, drag with the middle button to pan, use Ctrl+wheel to scroll vertically, or Alt+wheel to scroll horizontally. Source and result scrolling stay synchronized. **View → Preview background** offers dark and light checkerboards plus dark and light solid backgrounds, using the active theme's colors. **View → Alternative preview** gives the whole comparison area to the selected result. Hold **Space** to see the original and release it to return to the result. You can rebind this key under **Settings → General → Alternative preview key**. **View → Zoom** also works in the alternative view. Both images use a shared displayed scale, including at Fit, while retaining their proportions. Preview backgrounds, crop outlines and color highlights do not affect exports.

**View → Lenses → Preview grid** draws a movable grid over the source and result previews. Set the horizontal and vertical spacing in image pixels, adjust the offsets numerically or drag the grid directly on an image, and choose its color. The Show grid switch hides it temporarily; closing the lens removes it. Grid lines affect only the preview and do not enter saved results or PNG exports. **Contours** is in the same Lenses menu; its analysis preview and Create map result action keep their existing behavior. Only one lens can stay open at a time. Alternative preview closes the active lens; trying to open a lens there shows an explanation.

**Palette** and **Smoothing** show live previews for images up to 65,536 pixels. Larger images ask for confirmation when you enable **Live preview**. Changes to their settings update the main result pane, marked by a high-contrast border and a **Preview** label. Switching tools restores the saved result. A preview does not enter history; use the tool's action button to save one. The crop outline appears only while the size/frame tool is active. **Tools → Size and grid → Size and frame → Trim transparent edges** creates a new result bounded by the outermost pixels with alpha above zero, including translucent pixels. A fully transparent image produces a transparent 1 × 1 result. The selected input remains intact.

The history tree above the previews starts with the source and shows its saved results. One mouse-wheel notch advances by one card row, or by one card column when the strip has only horizontal overflow; Shift+wheel advances horizontally. Expand **Asset library** below the previews to browse other sources. Drag a result to that library to turn it into an independent source. Removing a library item leaves external originals and exported files intact. Use PNG when saving transparency.

## Tile atlas

Open the tile atlas from the image editor. Slice a source or saved result by tile size or by columns and rows, with optional margins and gaps. Select a tile to see its repeated preview, compare seam differences and paint or smooth it. Apply an edited tile to asset history or export it as PNG.

## Filters

**Filters** uses the source or result selected on the editor toolbar. **Monochrome** converts visible colors to grayscale, preserves dimensions and alpha, and saves a new result in the history.

**Sharpen** uses a 3×3 local contrast filter on the selected source or saved result. **Strength** controls the effect from 0–200%; **Threshold** leaves weaker color changes alone to avoid amplifying small noise. **Live preview** shows the effect in the result pane before saving. **Sharpen image** creates a history result with the exact settings for macro replay and turns off that preview so it does not immediately apply the effect again. The filter limits new channel values to the local color range, ignores fully transparent neighbors, and preserves every pixel's alpha and the image size. It can strengthen blurred transitions after downscaling, but it cannot restore details already lost during reduction.

### ASCII

Open **Tools → Filters and background → ASCII**. The panel names the input, shows the actual columns and rows, and reports the output size in pixels. At width 0, the editor picks a column count close to the source width measured in 16 px font cells. A 128 × 192 image may fit 13 × 10 characters. For more detail, set **Width** to 80. The image is sized to the grid, and each rectangular character cell keeps its native proportions.

Pick **Standard**, **Detailed**, **Minimal** or **Blocks**, or type your own characters. Automatic selection compares ink density and shape to 8 × 8 samples of each cell. **From source** samples the colors under each glyph. Auto contrast brightens dark ink on black and reverses the density scale for dark ink on light backgrounds. Turn it off for unadjusted sampled colors.

Turn on **Use manual thresholds** to show the ramp. Drag a character on the vertical grayscale strip or enter its first brightness level. The first character starts at 0. For example, with `@.` and a second threshold of 160, values 0–159 use `@` and 160–255 use `.` before any optional dithering. Turn off manual thresholds to hide the ramp and resume automatic shape matching. Click a character’s color to override it with the picker. The reset button restores the default for that character. The same character always shares its override, even when repeated in the ramp.

- **Invert source colors** changes the brightness before character selection. In the example above, 40 becomes 215 and `@` changes to `.` in both outputs.
- **Invert render colors** swaps the ink and background in the image. A white `@` on black becomes a black `@` on white. The TXT character stays the same.
- **Ordered dithering** distributes character choices across neighboring cells. Fully transparent cells produce a space.

**Save TXT** writes the same character grid as the image in UTF-8 without colors. **Render image** saves a history result with its ramp, palette and settings. Selecting it restores those settings. Further ASCII previews, exports and renders use its input stage. Rendering again creates a sibling in history. If the input is missing, select another stage.

Use the mouse wheel over the preview to zoom. Choose **Alternative preview** and hold the displayed key (Space by default) to compare the result with the original. Selecting a previous stage below the preview opens this view with that stage for comparison, without changing the processing input. Release the key to return to the result. A label near the preview indicates when an update is pending.

## Icons

The icon banner opens a separate ICO workspace. Open or drop an image, or hover over **From editor** to choose any saved source or result from its thumbnail. Select several standard sizes from 16 to 256 pixels, or add a custom size from 1 to 256. Choose the resizing and fitting modes, inspect the previews and save all selected sizes into one ICO file.

Optional background removal makes a solid color transparent. It can infer the color from the edges or use white or black; tolerance ranges from 0 to 100%. Choose global removal to remove matching colors everywhere, or edge-connected removal to preserve enclosed matching areas inside the foreground. An open passage to the border can still expose an area to removal. The preview and saved ICO show the same transparency, and the original stays unchanged. Both modes remove a solid color rather than segmenting a complex photographic background.

Ctrl+O opens an image for the currently active workspace.

## Aseprite animations

The animation banner opens a separate workspace. Open or drop several `.ase` or `.aseprite` files to convert them automatically into PNG sprite sheets with JSON frame timings. Choose horizontal, vertical or grid layout and adjust columns and transparent gaps. Save one ready result or the whole batch; conflicting output names receive numeric suffixes. A failed file does not stop other files in the batch.

The converter combines all visible RGBA image layers in Aseprite order. Hidden layers and layers inside hidden groups do not appear in the preview or exported PNG. Unsupported features produce an error rather than an incomplete export; see the [supported subset](../Tessera.Aseprite/README.md). Animation imports are temporary session data, so save results before closing the app.

## Image boards

Open **Image board** from the home screen and choose a canvas size from 128 to 16384 pixels per dimension. Add or drop images to create separate layers. Choose a solid background color, move layers on the canvas, rotate or scale them, and change their stacking order. Use Ctrl or Shift to select several layers and transform them together. Zoom with the mouse wheel or the zoom selector. Use **Fit** to see the whole board.

**Save board** writes a `.tboard` project containing the images, background color, layer order and transforms. Open it later to continue editing without needing the original image files. Boards are saved explicitly, separately from the image library. **Export PNG** produces a flattened image with the selected opaque background; export does not replace saving the editable project. Large imports, project saves and PNG exports run in the background, and editor previews use reduced-size copies while export uses the original image data.

## Storage and updates

The workspace library is saved automatically in `%LOCALAPPDATA%/Tessera/Library`.

Tessera checks the latest GitHub release in the background at startup and every six hours while running. When a newer version is available, a modal offers **Update** or **Later**. It waits for processing/import to finish, other windows (including first-launch patch notes) to close, and the main window to become active. **Later**, Escape or closing the offer suppresses that version for the rest of the session; another newer version can still be offered. Offline checks and checks with no new release stay silent.

Open the title-bar gear and use **Settings → General → Updates** to check or retry manually, including after choosing Later. Only after confirmation does Tessera download the standalone executable, verify its SHA-256 digest, close, replace the executable and restart. The install is available when running the published `Tessera.exe` from a writable folder; development builds offer to open the release page instead.

For more detail, see [grid alignment](../Tessera.Core/Alignment/README.md), [ICO export](../Tessera.Core/Imaging/Export/ICO.md) and the [CLI reference](CLI.md).

## Standalone background removal

Open **Remove background** from the home screen, drop or open an image, and compare the source with the live transparent preview. Choose global color removal or edge-connected removal and a 0–100% tolerance. The background color can be inferred from the edges, set to white/black, selected with the HSV/HEX picker, or sampled with the eyedropper on the source.

Enable **Eraser on result**, choose its diameter in image pixels, and drag over unwanted edges. Zoom up to 1600% and scroll for precise corrections. **Undo stroke** / Ctrl+Z restores the last stroke; **Reset edits** clears the manual mask. Changing the removal color, tolerance or mode keeps the mask; loading another source clears it. Both PNG export and **To asset history** include the manual corrections, while the source remains unchanged. Hover over **From editor** to inspect and choose a saved source or result by thumbnail. The ICO workflow keeps its optional background removal setting.


## Contours

Open **Tools → Color → Contours…**. Choose an odd analysis window from **3×3 to 15×15** and adjust each threshold independently: LAB color tolerance, minimum pixel/neighbor gradients, minimum similar-neighbor count, agreement and opposition percentages. The old desktop strictness selector is replaced by these controls. Fine-detail protection remains separate.

The main preview uses white-to-light-red for color-change strength and red for pixels whose gradient opposes the common direction of similar neighbors. Small color differences have less influence than large ones. Some pixels selected by the earlier boundary heuristic are no longer candidates. Small images update automatically; refresh large images manually. **Create map result** adds an exportable history card with the settings used, dimensions and alpha intact. Source/result selection chooses the input, and switching tools clears the temporary map.

The map marks candidates independently of the safe replacement stage. The CLI can leave a candidate unchanged if it cannot choose a suitable replacement; its candidate mask and change count therefore describe different things. Existing saved images remain available.
