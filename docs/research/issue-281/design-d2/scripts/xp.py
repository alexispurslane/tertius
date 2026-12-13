# xp.py <tree> <experiment>: applies one screening experiment's shader edit to <tree> (research only).
import sys, re
tree, x = sys.argv[1], sys.argv[2]
S = tree + '/src/Tertius.Rendering/Shaders/'
def edit(f, old, new):
    p = S + f; s = open(p).read(); assert s.count(old) == 1, (f, old); open(p, 'w').write(s.replace(old, new))
if x == 'n':
    pass
elif x == 'clamp0':
    edit('accumulate_temporal.comp', 'const float ClampPull = 0.5;', 'const float ClampPull = 0.0;')
elif x == 'filter2':
    edit('accumulate_temporal.comp', 'const int FilterRadius = 1;', 'const int FilterRadius = 2;')
elif x.startswith('blocks'):
    R = int(x[6:])
    edit('screen_trace_resolve.comp', 'const int MostSenders = 5;', 'const int BlockRadius = %d;\nconst int MostSenders = 1 + (2 * BlockRadius + 1) * (2 * BlockRadius + 1);' % R)
    edit('screen_trace_resolve.comp', '''    ivec2 side = ivec2(pixel.x % 2 == 0 ? -1 : 1, pixel.y % 2 == 0 ? -1 : 1);
    ivec2 blocks = ivec2(ceil(frame.viewport.xy * 0.5));
    for (int k = 0; k < 4; k++)
    {
        ivec2 block = pixel / 2 + ivec2(k & 1, k >> 1) * side;''', '''    ivec2 blocks = ivec2(ceil(frame.viewport.xy * 0.5));
    for (int k = 0; k < (2 * BlockRadius + 1) * (2 * BlockRadius + 1); k++)
    {
        ivec2 block = pixel / 2 + ivec2(k % (2 * BlockRadius + 1), k / (2 * BlockRadius + 1)) - BlockRadius;''')
elif x.startswith('foot'):
    # footK_S: K extra blocks drawn in the lobe's footprint ellipse of share S (default 0.5) around the pixel.
    parts = x[4:].split('_'); K = int(parts[0]); share = parts[1] if len(parts) > 1 else '0.5'
    edit('screen_trace_resolve.comp', 'const int MostSenders = 5;', '''// Research (#281, design D2): the extra blocks that a pixel takes from its lobe's footprint, and the share of the
// footprint's half widths over which they lie.
const int FootprintBlocks = %d;
const float FootprintShare = %s;
const int MostSenders = 5 + FootprintBlocks;''' % (K, share))
    edit('screen_trace_resolve.comp', '''    FittingRays rays;
    rays.scale = 0.0;''', '''    // The lobe's footprint on the screen (research, #281 design D2): an ellipse around the pixel whose long axis follows
    // the screen's image of the plane of incidence. A half vector off the normal by δ turns the reflection by 2δ in that
    // plane and by 2δ cos θi across it, and a pixel's step turns the view, and so the mirror direction, by the pixel's
    // angle. So the neighbors whose mirror directions lie within FootprintShare of the lobe's width lie in this ellipse.
    float delta = min(atan(p.alpha), 0.1256637);
    float cosIncidence = clamp(dot(p.V, p.normal), 0.0, 1.0);
    vec3 along = -p.V - dot(-p.V, p.normal) * p.normal;
    along = dot(along, along) > 1e-12 ? normalize(along) : vec3(1.0, 0.0, 0.0);
    vec2 here = pixelOf(p.point);
    vec2 axis = pixelOf(p.point + along * (0.01 * p.viewDepth)) - here;
    axis = dot(axis, axis) > 1e-12 ? normalize(axis) : vec2(0.0, 1.0);
    vec2 across = vec2(-axis.y, axis.x);
    float reach = FootprintShare * 2.0 * delta / frame.params.z;
    float reachAcross = reach * cosIncidence;
    uvec3 draw = drawOf(pixel, trace.drawIndex, 0x4650u);
    float turn = 6.2831853 * unitOf(draw.x);
    for (int k = 0; k < FootprintBlocks; k++)
    {
        // A Vogel disk of FootprintBlocks points, turned per pixel and frame.
        float radius = sqrt((float(k) + 0.5) / float(FootprintBlocks));
        float angle = turn + 2.3999632 * float(k);
        vec2 offset = radius * (cos(angle) * reach * axis + sin(angle) * reachAcross * across);
        ivec2 block = ivec2(floor((vec2(pixel) + 0.5 + offset) * 0.5));
        ivec2 nearest = pixel / 2;
        if (all(lessThanEqual(abs(block - nearest), ivec2(1))) || any(lessThan(block, ivec2(0)))
            || any(greaterThanEqual(block, blocks)))
            continue;
        ivec2 chosen;
        TracingPixel c;
        if (!chosenPixelOf(block, chosen, c) || !fits(p, c))
            continue;
        senders[count++] = senderOf(c, RayRecord(imageLoad(blockLight, block), imageLoad(blockRay, block)));
    }

    FittingRays rays;
    rays.scale = 0.0;''')
elif x.startswith('sig'):
    v = x[3:]
    p = tree + '/src/Tertius.Rendering/Frame/SignalParameters.cs'; t = open(p).read()
    assert t.count('Confidence: new SpreadBox(SpreadSigmas: 1.5f)') == 1
    open(p, 'w').write(t.replace('Confidence: new SpreadBox(SpreadSigmas: 1.5f)', 'Confidence: new SpreadBox(SpreadSigmas: %sf)' % v))
elif x == 'coregate':
    # The receiver's core gate (research, #281 design D2): a borrowed ray counts only where its direction from the
    # receiver turns about a half vector inside the receiver's own core, where the receiver's own draw has density.
    edit('screen_trace_resolve.comp', '''    for (int i = 0; i < count; i++)
    {
        Sender ray = senders[i];
        vec3 weight''', '''    ReflectionCore receiverCore = reflectionCoreOf(p.normal, p.V, p.alpha);
    for (int i = 0; i < count; i++)
    {
        Sender ray = senders[i];
        vec3 toward = ray.record.light.a > 0.0
            ? normalize(ray.origin + ray.direction * ray.record.light.a - p.origin) : ray.direction;
        if (!insideCore(receiverCore, halfVectorOf(toward, p.V, p.normal)))
            continue;
        vec3 weight''')
elif x == 'hreach':
    # The footprint's reach on the screen scaled by h / (d + h) (research, #281 design D2): on a plane, a turn of the
    # reflection by an angle moves the reflected image by that angle times h / (d + h), h the hit distance and d the view
    # depth. h is the nearest hit of the pixel's own and nearest blocks' rays; with no hit the factor is 1.
    edit('screen_trace_resolve.comp', '''    float reach = FootprintShare * 2.0 * delta / frame.params.z;''', '''    float nearestHit = 0.0;
    for (int i = 0; i < count; i++)
    {
        float h = senders[i].record.light.a;
        if (h > 0.0 && (nearestHit == 0.0 || h < nearestHit))
            nearestHit = h;
    }
    float imageShare = nearestHit > 0.0 ? nearestHit / (p.viewDepth + nearestHit) : 1.0;
    float reach = FootprintShare * 2.0 * delta * imageShare / frame.params.z;''')
elif x.startswith('pull'):
    edit('accumulate_temporal.comp', 'const float ClampPull = 0.5;', 'const float ClampPull = %s;' % x[4:])
else:
    raise SystemExit('unknown ' + x)
print('applied', x)
