def edit(p, old, new):
    s=open(p).read(); assert s.count(old)==1, (p, old); open(p,'w').write(s.replace(old,new))
R='src/Tertius.Rendering/Shaders/screen_trace_resolve.comp'
edit(R, "void main()\n{", """// PROTOTYPE #255: whether the surface at the pixel nb lies in the receiver's plane and faces its way.
bool sameSurfaceAt(TracingPixel p, ivec2 nb)
{
    if (any(lessThan(nb, ivec2(0))) || any(greaterThanEqual(vec2(nb), frame.viewport.xy)) || !tracedSurface(nb))
        return false;
    float distanceToEye = texelFetch(gbufferDistance, nb, 0).r;
    vec3 point = normalize(viewRayThrough(vec2(nb) + 0.5)) * distanceToEye;
    vec3 normal = octDecode(texelFetch(gbufferNormal, nb, 0).ba);
    return dot(normal, p.s.geometricNormal) >= 0.9
        && abs(dot(point - p.point, p.s.geometricNormal)) <= 0.005 * length(p.point) + 0.01;
}

void main()
{""")
edit(R, """        RayRecord reflection = recordAt(pixel, plan);
        // The block guide holds the share that drew the block's ray while the reflection rays are guided.
        vec4 guide = trace.reflectionCeiling > 0.0 ? imageLoad(blockGuide, pixel / 2) : vec4(0.0);
        WeighedRay reflectionRay = weighedRayOf(p, reflection, guide, plan);
        if (reflectionRay.brings)
        {""", """        RayRecord reflection = recordAt(pixel, plan);
        // The block guide holds the share that drew the block's ray while the reflection rays are guided.
        vec4 guide = trace.reflectionCeiling > 0.0 ? imageLoad(blockGuide, pixel / 2) : vec4(0.0);
        WeighedRay reflectionRay = weighedRayOf(p, reflection, guide, plan);
        if ((plan & PlanOwnReflection) == 0u)
        {
            // PROTOTYPE #255: the mean of the four nearest blocks' rays, each weighed at this pixel.
            ivec2 block = pixel / 2;
            ivec2 side = ivec2(pixel.x % 2 == 0 ? -1 : 1, pixel.y % 2 == 0 ? -1 : 1);
            ivec2 blocks = ivec2(ceil(frame.viewport.xy * 0.5));
            vec3 sum = vec3(0.0);
            float count = 0.0;
            for (int k = 0; k < 4; k++)
            {
                ivec2 nblock = block + ivec2(k & 1, k >> 1) * side;
                if (any(lessThan(nblock, ivec2(0))) || any(greaterThanEqual(nblock, blocks)))
                    continue;
                if (k != 0 && !sameSurfaceAt(p, nblock * 2 + pixel % 2))
                    continue;
                RayRecord r = RayRecord(imageLoad(blockLight, nblock), imageLoad(blockRay, nblock));
                if ((r.ray.w & RayTraced) == 0u)
                    continue;
                vec4 g = trace.reflectionCeiling > 0.0 ? imageLoad(blockGuide, nblock) : vec4(0.0);
                WeighedRay w = weighedRayOf(p, r, g, plan);
                count += 1.0;
                if (w.brings)
                {
                    sum += r.light.rgb * specularWeightOf(p, lobes, factors, w);
#ifdef TERTIUS_PRECISE_SPECULAR_HISTORY
                    uint code = ageCodeOfRecord(r.ray);
                    if (code != 0u && (ageCode == 0u || code < ageCode))
                        ageCode = code;
                    moved = moved || movedHitOfRecord(r.ray);
#endif
                }
            }
            specularLight = count > 0.0 ? sum / count : vec3(0.0);
        }
        else if (reflectionRay.brings)
        {""")
