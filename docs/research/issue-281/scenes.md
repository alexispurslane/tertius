# #281 edge-width scenes (for the path trace)

Tree: /home/alexis/.t3/worktrees/tertius/research-281-edge-widths (branch research-281-edge-widths).
Probe: `Tertius.Rendering.Tests.ReflectionEdgeWidthProbes.ThePanelsReflectedEdge(roughness255)`
(tests/Tertius.Rendering.Tests/ReflectionEdgeWidthProbes.cs, scene builder `PanelOverAFloor`).
Run with TERTIUS_R281_OUT=<dir>; it writes <dir>/edge/<kind>-<roughness255>.f32 (raw float32 luminance,
row 0 = top, 640 x 360) and <dir>/edge/geometry.json.

## One scene, five roughnesses

The same scene gives the far edge and the contact: a glowing panel that stands on the floor. The "edge" band
reads the reflection of the panel's left edge at mirror heights 1.2 to 2.0 m, the "contact" band at 0.02 to
0.20 m, just below the contact line.

| roughness255 | perceptual roughness (8-bit, as the G-buffer holds it) | alpha = r^2 |
|---|---|---|
| 64  | 0.2510 | 0.0630 |
| 77  | 0.3020 | 0.0912 |
| 97  | 0.3804 | 0.1447 |
| 115 | 0.4510 | 0.2034 |
| 128 | 0.5020 | 0.2520 |

- Render size: 640 x 360, vertical field of view 60° (Gpu.Fov = pi/3), aspect 16:9. Pixel (x, y) covers
  [x, x+1) x [y, y+1); Gpu.Project maps NDC to ((ndc.x*0.5+0.5)*640, (0.5-ndc.y*0.5)*360).
- Camera: at the origin (camera-relative coordinates, +Y up, looking down -Z), rotation
  Gpu.PitchDown(15°) = Quaternion.CreateFromAxisAngle(+X, -15°): pitched 15° down. Still: the camera and
  the scene never move. No upscaling, no FSR jitter (NoUpscaling).
- Frame: the image is the HDR target after 64 still frames (frame index 63, scene.Time = 64 film steps of
  1/60 s). The ray mean ("truth" column) averages the resolved reflection samples of frames 4 to 63.
- Floor: ReflectionTesting.Floor: Primitives.Plane(halfSize 1) scaled (30, 1, 30) at (0, -1.5, -20): a
  60 m x 60 m plane, top at y = -1.5, from z = +10 to z = -50. Material Mirror(r): base color (1,1,1),
  metallic 1 (white metal, F0 = 1, not 0.04), roughness r, flat 8-bit normal map (128,128,255), whose
  decoded normal leans 0.3°: normalize(128/255*2-1, 1, -(128/255*2-1)) = normalize(0.0039, 1, -0.0039).
  The renderer's GGX uses multiple-scattering energy compensation, so a white metal's albedo is 1.
- Panel: a box, center (4.5, 0.0, -5.05), size (10, 3, 0.1): x from -0.5 to 9.5, y from -1.5 (on the
  floor) to 1.5, front face at z = -5.0. Material Glow((4,4,4)): reflectance 0, emits radiance 4 per channel.
- Lights: none. No sun, star irradiance 0, ambient intensity 0 (ReflectionTesting.Dark()). Only the
  panel's emission lights the floor. No environment map.
- Exposure: FixedExposure(0): the dumps are linear HDR luminance (0.2126 R + 0.7152 G + 0.0722 B).

## Pose check

From geometry.json (Gpu.Project of the panel's left edge and its mirror image):

- contact line (edge foot, (-0.5, -1.5, -5.0)): column 290.12, row 189.25.
- mirror of edge height 1.2 m: row 255; 2.0 m: row 293. Mirror of 0.02 m: row 190.4; 0.20 m: row 200.6.

In the renderer's images the panel's foot lies on row 189 and its left edge on column 290. A path trace of
the same pose must put them there too.

## What the path trace should produce

For each roughness255 above: a 640 x 360 float32 luminance image (or RGB) of the floor's reflection of the
panel, with enough samples per pixel that the edge profile is clean (the measure averages the rows of each
band, so a few hundred spp suffice). The panel itself may be drawn as its emission. The floor needs GGX with
alpha = r^2, F0 = 1 (white metal) if the tool allows it; with F0 = 0.04 the profile's shape changes a
little at grazing angles, which the report must then name.

## The walk (grain only, no path trace needed)

`ReflectionEdgeWidthProbes.TheWalksGrainOffTheEdges(roughness255)` runs GlossyFloorRenderTests' doorway walk
(640 x 360, measured frames 48, 52, 56) under each renderer and writes <dir>/walk/grain-<roughness255>.json.
