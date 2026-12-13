# v1edit.py <resolve.comp>: research variant V1 (#290/#323): the claimed spread by random groups. The own ray and each of
# the four nearest blocks' rays count as one group each, as before; the footprint's block rays count as one group, whose
# deviation is that of its weighted mean from the pixel's mean: Var(m) ~ sum_g W_g^2 (m_g - m)^2 / W^2.
import sys
p = sys.argv[1]; s = open(p).read()
def sub(a, b):
    global s
    assert s.count(a) == 1, a
    s = s.replace(a, b)
sub("""    ScaledSquares squares;  // the squares of ω' ℓ'
""", """    ScaledSquares squares;  // the squares of ω' ℓ'
    float footprintWeights; // V1: Σ ω' over the footprint's rays, which count as one group
    float footprintLight;   // V1: Σ ω' ℓ' over the footprint's rays
""")
sub("""        rays.squares.scale *= ratio;
        rays.scale = largest;""", """        rays.squares.scale *= ratio;
        rays.footprintWeights *= ratio;
        rays.footprintLight *= ratio;
        rays.scale = largest;""")
sub("""    rays.luminanceWeights += omega;
    rays.squaredWeights += omega * omega;
    rays.crossMoment += omega * omega * luminance(light);
    addSquare(rays.squares, omega * luminance(light));""", """    rays.luminanceWeights += omega;
    if (addingFootprint)
    {
        rays.footprintWeights += omega;
        rays.footprintLight += omega * luminance(light);
    }
    else
    {
        rays.squaredWeights += omega * omega;
        rays.crossMoment += omega * omega * luminance(light);
        addSquare(rays.squares, omega * luminance(light));
    }""")
sub("""    rays.squares = noSquares();
    rays.ageCode = 0u;""", """    rays.squares = noSquares();
    rays.footprintWeights = 0.0;
    rays.footprintLight = 0.0;
    rays.ageCode = 0u;""")
sub("""struct FittingRays
{""", """// V1: whether addRay adds a footprint ray (addFootprintRays).
bool addingFootprint = false;

struct FittingRays
{""")
sub("""    float unused = 0.0;
    for (int k = 0; k < FootprintBlocks; k++)""", """    float unused = 0.0;
    addingFootprint = true;
    for (int k = 0; k < FootprintBlocks; k++)""")
sub("""        addSenderRay(rays, unused, p, lobes, factors, c, RayRecord(imageLoad(blockLight, block), imageLoad(blockRay, block)));
    }
}""", """        addSenderRay(rays, unused, p, lobes, factors, c, RayRecord(imageLoad(blockLight, block), imageLoad(blockRay, block)));
    }
    addingFootprint = false;
}""")
sub("""float spreadOf(FittingRays rays, float m)
{
    float scale = rays.squares.scale;
    if (!(scale > 0.0) || !(rays.luminanceWeights > 0.0))
        return 0.0;
    float share = m / scale;
    float squares = rays.squares.sum - 2.0 * share * rays.crossMoment / scale + share * share * rays.squaredWeights;
    return scale * sqrt(max(squares, 0.0)) / rays.luminanceWeights;
}""", """float spreadOf(FittingRays rays, float m)
{
    if (!(rays.luminanceWeights > 0.0))
        return 0.0;
    // V1: the footprint's group term, W_fp^2 (m_fp - m)^2 in the units of ω'.
    float group = 0.0;
    if (rays.footprintWeights > 0.0)
    {
        float deviation = rays.footprintWeights * (rays.footprintLight / rays.footprintWeights - m);
        group = deviation * deviation;
    }
    float scale = rays.squares.scale;
    if (!(scale > 0.0))
        return sqrt(group) / rays.luminanceWeights;
    float share = m / scale;
    float squares = rays.squares.sum - 2.0 * share * rays.crossMoment / scale + share * share * rays.squaredWeights;
    return scale * sqrt(max(squares, 0.0) + group / (scale * scale)) / rays.luminanceWeights;
}""")
open(p, 'w').write(s); print('ok')
