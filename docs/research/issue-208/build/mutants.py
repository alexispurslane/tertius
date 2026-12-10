# Each mutant: name, shader file, the exact text, its replacement.
SH='src/Tertius.Rendering/Shaders/'
M=[
('keep-no-strip', SH+'environment_face.frag', 'return abs(dot(n, p)) * (1.0 - exit) <= farStripLimit(farStoreSize) * length(n) * length(p);', 'return false;'),
('keep-all', SH+'environment_face.frag', 'return abs(dot(n, p)) * (1.0 - exit) <= farStripLimit(farStoreSize) * length(n) * length(p);', 'return true;'),
('inset-0', SH+'volume_layout.glsl', 'const float FarBoxInset = 1.0;', 'const float FarBoxInset = 0.0;'),
('inset-2', SH+'volume_layout.glsl', 'const float FarBoxInset = 1.0;', 'const float FarBoxInset = 2.0;'),
('strip-x2', SH+'volume_layout.glsl', 'return 1.4142136 * 3.14159265 / float(size);', 'return 2.8284272 * 3.14159265 / float(size);'),
('strip-half', SH+'volume_layout.glsl', 'return 1.4142136 * 3.14159265 / float(size);', 'return 0.7071068 * 3.14159265 / float(size);'),
('line-ends-strict', SH+'far_light.glsl', 'return line.x * at.y >= line.y * (at.x - inverse * reach);', 'return line.x * at.y > line.y * (at.x - inverse * reach);'),
('line-never-ends', SH+'far_light.glsl', 'return line.x * at.y >= line.y * (at.x - inverse * reach);', 'return line.x * at.y >= line.y * at.x;'),
('arc-floor', SH+'volume_far_border.comp', 'int lines = int(ceil(atan(outward * u[axis], -outward * e[axis]) / angle - shift));', 'int lines = int(floor(atan(outward * u[axis], -outward * e[axis]) / angle - shift));'),
('arc-into-box', SH+'volume_far_border.comp', 'int lines = int(ceil(atan(outward * u[axis], -outward * e[axis]) / angle - shift));', 'int lines = farArcSteps() - 1;'),
('behind-ignored', SH+'volume_far_border.comp', 'if (farTexel(toPlace).a * reach <= 1.0)', 'if (true)'),
('no-shift', SH+'volume_far_border.comp', 'float shift = fract(0.5 + 0.6180340 * float(arc));', 'float shift = 0.5;'),
('sine-weight-off', SH+'volume_far_border.comp', 'sum += line.y * vec4(light, 1.0);', 'sum += vec4(light, 1.0);'),
('arc-weight-off', SH+'volume_far_border.comp', 'sum += part.w * vec4(part.rgb, 1.0);', 'sum += vec4(part.rgb, 1.0) * float(part.w > 0.0);'),
('new-on-axis-ignored', SH+'volume_far_border.comp', 'bool isNew = far.turnDraws <= 1u || last[axis] != c[axis] ||', 'bool isNew = far.turnDraws <= 1u ||'),
('turn-same', SH+'volume_far_border.comp', 'return (h ^ (h >> 15u)) >> 8u;', 'return 0u;'),
('no-ease', SH+'volume_far_border.comp', 'farPlaces.shown[at] = packHalf4(easedPart(unpackHalf4(farPlaces.shown[at]), target, easeDrawsLeft(end, far.draw)));', 'farPlaces.shown[at] = packHalf4(target);'),
('stars-off', SH+'far_light.glsl', 'return texel.a == 0.0 ? texel.rgb + starMeanRadianceInRoot(root) : texel.rgb;', 'return texel.rgb;'),
('sweep-border-off', SH+'volume_sweep.comp', 'far += weight * borderFarLight(c, direction, axis);', 'far += 0.0 * weight * borderFarLight(c, direction, axis);'),
('sweep-parent-off', SH+'volume_sweep.comp', 'far += weight * unpackHalf4(volume.farField[index]).rgb;', 'far += 0.0 * weight * unpackHalf4(volume.farField[index]).rgb;'),
('sweep-tap-off', SH+'volume_sweep.comp', 'far += weight * unpackHalf4(farPlane[last][at]).rgb;', 'far += 0.0 * unpackHalf4(farPlane[last][at]).rgb;'),
('store-size-32', 'src/Tertius.Rendering/Passes/EnvironmentFacePass.cs', 'FarStoreSize = clip == FaceClip.FarStore ? map.Setting.FaceSize : 0,', 'FarStoreSize = clip == FaceClip.FarStore ? 32 : 0,'),
('places-not-held', 'src/Tertius.Rendering/Passes/LightVolumePass.cs', 'TurnDraws = held ? map.BlendFrames(context.Scene.CameraMap) : 1,', 'TurnDraws = held || moved.X >= int.MinValue ? map.BlendFrames(context.Scene.CameraMap) : 1,'),
('ring-not-moved', 'src/Tertius.Rendering/Passes/LightVolumePass.cs', 'farRing = (Ring(farRing.X + moved.X), Ring(farRing.Y + moved.Y), Ring(farRing.Z + moved.Z));', 'farRing = (Ring(farRing.X), Ring(farRing.Y), Ring(farRing.Z));'),
]
import sys,os
if __name__=='__main__':
    name,root=sys.argv[1:3]
    for n,f,a,b in M:
        if n==name:
            p=os.path.join(root,f); s=open(p).read(); assert s.count(a)==1,(n,s.count(a)); open(p,'w').write(s.replace(a,b)); print('applied',n)
    if name=='list': print(' '.join(m[0] for m in M))
