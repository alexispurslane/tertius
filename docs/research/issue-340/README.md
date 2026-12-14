# #340: one origin for a reflection ray and its rebuilt hit

The screen tracer now starts each reflection ray at `TracingPixel.origin`. That origin is the surface point moved off
the surface by `originOffsetAt` (`ray_origin.glsl`), along the geometric normal. The resolve rebuilds a borrowed ray's
hit from the same origin. Before this change, the resolve rebuilt the hit from a second origin, offset by two pixel
footprints (`originOffset(viewDepth)`), so the rebuilt hit lay off the surface that the ray hit.

## Images

All takes ran on aleph (RX 9060 XT, RADV) with Release builds. "Before" is #339's head 5cb97efa1. "After" is this
branch.

- `media/halo-before-after.png`: the lamp's reflection on the mirror floor of the `reflections` scene, still
  `front-settled` (front camera after 130 ticks), pixels (470, 200) to (690, 450) of 1280 × 720, shown at 2×.
  Before left, after right.
- `media/halo-difference-x16.png`: the largest channel difference of the same crop, times 16.

| Take | Largest difference (of 255) | Mean difference | Pixels that differ by more than 2 |
|---|---|---|---|
| `reflections` still `front` | 24 | 0.009 | 224 of 921,600 |
| `reflections` still `low` | 35 | 0.039 | 710 |
| `reflections` still `edge` | 18 | 0.022 | 305 |
| `reflections` still `front-settled` | 29 | 0.035 | 747 |
| `front-settled`, halo crop | 23 | 0.166 | 436 of 55,000 |

The deck film (`scripts/temporal-upscale-timing.json`, 120 frames) has a mean PSNR of 79.2 dB between before and after,
and 76.7 dB in its worst frame.

The changed pixels lie at the edges of glossy reflections: the lamp's reflection and the floor's border. A borrowed
ray's weight depends on the direction from the receiving pixel to the rebuilt hit. The rebuilt hit moves by a few
millimeters near the eye and by decimeters far away. That changes the direction a little, and the change shows most
where the reflected light changes fastest.

The script for the stills is the first nine steps of `scripts/reflections.json`, then 120 more ticks at the front
camera and the capture `front-settled`.
