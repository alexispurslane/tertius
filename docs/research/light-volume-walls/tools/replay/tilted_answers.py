"""Research tool code of #47, #59 and #63: the known answers of the tilted-emitter tests by quadrature.

The frame of ASmallEmitterAcrossOpenAirLightsAReceiverAsTheArithmeticSays (VolumeSurfaceReadTests), in cells of 0.25 m:
the white receiver's face at z = -4.32 cells, facing +z (toward the camera at the origin), read over |x|, |y| <= 2 cells.
The emitter is a square card of side 2 cells and radiance 8, with unit normal n, its center 8 cells from the receiver's
center R0 = (0, 0, -4.32), placed as VolumeSurfaceReadTests.Card places it:
  normal  : the cards tilted 30 degrees and at the nose lamp's tilt, the center at R0 - 8 n, so the receiver's center
            lies on the card's normal (ATiltedSmallEmitterLightsAReceiverOnItsNormalAsTheArithmeticSays);
  behind  : the same cards turned over (normal -n), so the whole receiver lies behind their plane
            (ATiltedSmallEmitterSendsNothingToAReceiverBehindItsPlane);
  78 deg  : the card tilted 60 degrees, the center at R0 + 8 w, w chosen so the line to R0 makes 78 degrees with n
            (ACardSeenNearlyEdgeOnSendsItsProjectedAreaAlongItsGrazingDirections).
The answer is the mean over the read square of E(p) / pi, with E(p) = L * integral over the card of
cos(card) cos(receiver) / r^2 dA: the HDR value of the white receiver. usage: tilted_answers.py"""
import numpy as np

R0 = np.array([0, 0, -4.32]); L = 8.0; SIDE = 2.0; H = 8.0


def card(center, n, fine=40):
    u = np.cross(n, [0, 1, 0] if abs(n[1]) < 0.9 else [1, 0, 0]); u /= np.linalg.norm(u); v = np.cross(n, u)
    g = (np.arange(fine) + 0.5) / fine * SIDE - SIDE / 2
    return np.array([center + a * u + b * v for a in g for b in g]), (SIDE / fine) ** 2


def mean_hdr(center, n, fine=33):
    pts, dA = card(center, n); g = np.linspace(-2, 2, fine); total = 0.0
    for x in g:
        for y in g:
            p = R0 + np.array([x, y, 0]); d = p - pts; r = np.linalg.norm(d, axis=1)
            ce = np.maximum(0, (d @ n) / r); cr = np.maximum(0, -d[:, 2] / r)
            total += L * np.sum(ce * cr / r ** 2) * dA / np.pi
    return total / fine ** 2


def away(n, degrees):
    """VolumeSurfaceReadTests.Card: the direction from R0 to the card's center whose line makes `degrees` with n."""
    up = np.array([0, 0, 1.0]) - n[2] * n; up /= np.linalg.norm(up); a = np.radians(degrees)
    return -(np.cos(a) * n - np.sin(a) * up)


CARDS = {"30 degrees": np.array([0.5, 0, -np.sqrt(3) / 2]), "lamp": np.array([0.41, 0.26, -0.87]),
         "60 degrees": np.array([np.sqrt(3) / 2, 0, -0.5])}
CASES = [("30 degrees", "normal", 0), ("30 degrees", "behind", 0), ("lamp", "normal", 0), ("lamp", "behind", 0),
         ("60 degrees", "78 deg", 78)]
for name, case, degrees in CASES:
    n = CARDS[name] / np.linalg.norm(CARDS[name])
    c = R0 + H * away(n, degrees); nn = -n if case == "behind" else n
    e2r = (R0 - c) / np.linalg.norm(R0 - c)
    print(f"{name} {case}: card center {np.round(c, 3)} cells, normal {np.round(nn, 3)}, angle at the card "
          f"{np.degrees(np.arccos(np.clip(e2r @ nn, -1, 1))):.1f} deg, at the receiver {np.degrees(np.arccos(-e2r[2])):.1f} deg; "
          f"known mean HDR {mean_hdr(c, nn):.5f}")
