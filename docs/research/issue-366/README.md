# Issue #366: a hair card turned about its strand under the screen probes

## The fault

Under the screen probes, a hair card turned about its strand read darker than the same card that faces the eye. With
the probes off, the two match. The test is `UnderTheProbesAHairCardTurnedAboutItsStrandShinesAsTheCardThatFacesTheEye`
in `HairRenderTests`: a uniform sky of 1, 48 settling frames, the mean of the 9 × 9 pixels at the card's center, and
the largest channel's difference as a share of the facing card's largest channel.

| Turn | Screen tracer | Main 6b1535c2c | Branch |
|---|---|---|---|
| 40° | off | 11.4 % darker (0.886) | 0.64 % |
| 40° | on | 5.7 % | 0.32 % |
| 69° | off | 28.5 % darker (0.715) | 1.18 % |
| 69° | on | 14.7 % | 0.27 % |

## The diagnosis

The probes' diffuse light at the card's center (`ReadScreenProbeDiffuse`, physical units, screen tracer off), and
`diffuseOwn`, the share of the cosine lobe around the stored fiber normal that lies above the card's stored geometric
normal:

| Card | diffuseOwn | Main, after the division | Main, before the division | Branch |
|---|---|---|---|---|
| hair, facing | 1.000 | 0.995 | 0.995 | 0.995 |
| hair, 40° | 0.881 | 0.870 | 0.870 | 0.988 |
| hair, 69° | 0.676 | 0.668 | 0.668 | 0.989 |
| standard, 40° | 1.000 | 0.999 | 0.999 | 0.999 |

"Before the division" is a temporary shader variant that multiplied the light back by the division's factor. The light
is the same before and after: for a probe on the pixel's plane, the known share over the share above that plane is 1.
So the probes' light at a turned card is the light above the card's plane alone, about diffuseOwn of the whole. That
division is right for a surface, whose body hides the light below its plane, and wrong for a fiber, which takes light
from every side of its card (`takesLight` in `lighting.glsl`).

## The fix

THE OWN BODY in `screen_probe_integrate.comp`: the diffuse light divides the probes' known share by the share of the
lobe that the pixel's own body leaves open, 1 for a fiber and the share above its plane for a surface. The probes'
weights still compare each probe with one on the pixel's plane, so hair's weights are main's.

## Pictures (main left or top, branch right or bottom)

The `hair-bent-cards` scene, settled 90 ticks per view (`bent.json`). The turned cards of each fan read a little
brighter: the pixels that change by more than 3 levels rise from about 76 to 80 of 255.

![bent cards](pictures/bent-pair.png)

![front view](pictures/front-pair.png)

The `skin-and-hair` scene's cutout hair (`hair.json`): 151 pixels change by more than 3 levels, and no rim appears.

![cutout hair](pictures/cutout-pair.png)

## Default scenes

The deck, the exit cabin and the orbit cabin (`docs/research/issue-256/scripts`) are bit-identical to main: 120 of 120
frames each. Two runs of main matched each other. The `skin-and-hair` head capture and its glass hair capture are
bit-identical too.

## Cost

`timing/deck.txt`: the deck at 2/3 render scale, 5 interleaved runs per tree, the GPU lock alone, on aleph. The branch
reads +0.006 ms against main, and the runs overlap.
