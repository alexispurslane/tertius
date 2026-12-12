import pathlib
def edit(path, pairs):
    p = pathlib.Path(path); t = p.read_text()
    for old, new in pairs:
        assert t.count(old) == 1, (path, old)
        t = t.replace(old, new)
    p.write_text(t)
edit('Shaders/screen_trace.glsl', [
('''    if (!result.traced)
        return result;
    ScreenWalk walk =''', '''    if (!result.traced)
        return result;
#ifdef TERTIUS_HARDWARE_REFLECTIONS
    // RESEARCH #247, design U: every reflection ray is a hardware ray; the screen is only a cache of the hit's light.
    {
        vec3 origin = p.point + p.s.geometricNormal * originOffsetAt(p.point);
        RayHit h = traceRay(origin, result.direction, MissDistance);
        if (!h.hit)
        {
            result.density = mixtureDensity(share, result.lobeDensity, 0.0);
            if (!guided)
                result.light = min(environmentMapOn ? skyRadiance(result.direction)
                    : mix(frame.ambientGround.rgb, frame.ambientSky.rgb, p.s.lobeSkyFraction), vec3(GlossyRadianceLimit));
            return result;
        }
        vec3 hitPoint = origin + result.direction * h.t;
        ivec2 hitPixel = ivec2(-1);
        bool seen = false;
        if (dot(hitPoint, frame.cameraForward.xyz) > 0.0)
        {
            vec2 place = pixelOf(hitPoint);
            if (all(greaterThanEqual(place, vec2(0.0))) && all(lessThan(place, frame.viewport.xy)))
            {
                hitPixel = ivec2(place);
                float seenDistance = texelFetch(gbufferDistance, hitPixel, 0).r;
                float distanceToEye = length(hitPoint);
                seen = abs(seenDistance - distanceToEye) < 0.01 * distanceToEye + 0.02;
            }
        }
        if (findsGuidedDensity)
        {
            bool counts = false;
            if (seen)
                result.guidedDensity = guidedDensityOf(p.origin, result.direction, hitPixel, target, counts);
            result.density = mixtureDensity(share, result.lobeDensity, result.guidedDensity);
            if (guided && !counts)
                return result;
        }
        result.distance = h.t;
        if (seen)
        {
            vec4 leaving = imageLoad(hitLight, hitPixel);
            result.light = leaving.rgb;
#ifdef TERTIUS_PRECISE_SPECULAR_HISTORY
            result.age = imageLoad(lightAge, hitPixel).g;
            result.moved = leaving.a != 0.0;
#endif
        }
        else
        {
#ifdef TERTIUS_UNLIT_REFLECTION_HITS
            result.light = vec3(0.05);
#else
            result.light = min(hitRadiance(h, origin, result.direction, p.alpha, CacheNone), vec3(GlossyRadianceLimit));
#endif
        }
        return result;
    }
#endif
    ScreenWalk walk ='''),
])
edit('VulkanRenderer.cs', [
('''        string variant = rays is null ? "" : "_off_screen";''',
 '''        string variant = rays is null ? "" : Environment.GetEnvironmentVariable("TERTIUS_REFLECTION_DESIGN") switch // RESEARCH #247
        {
            "U" => "_hardware",
            "Uunlit" => "_hardware_unlit",
            _ => "_off_screen",
        };'''),
])
for kind in ['block', 'own']:
    for suffix, defines in [('_hardware', ['TERTIUS_OFF_SCREEN_RAYS', 'TERTIUS_HARDWARE_REFLECTIONS']),
                            ('_hardware_unlit', ['TERTIUS_OFF_SCREEN_RAYS', 'TERTIUS_HARDWARE_REFLECTIONS', 'TERTIUS_UNLIT_REFLECTION_HITS'])]:
        pathlib.Path(f'Shaders/screen_trace_{kind}_rays{suffix}.comp').write_text(
            '#version 460\n// RESEARCH #247\n' + ''.join(f'#define {d}\n' for d in defines) +
            f'#extension GL_GOOGLE_include_directive : require\n#include "screen_trace_{kind}_rays.glsl"\n')
