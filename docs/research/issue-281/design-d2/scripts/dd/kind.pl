# kind.pl <own|block> <screen_trace.glsl>: b3's mask source (angle from the radial byte, radius from a second read's radial
# byte) for one ray kind only; the other kind keeps the base source (research, #281).
my ($k, $f) = @ARGV; local $/; open my $h, '<', $f or die; my $s = <$h>; close $h;
my $add = "vec2 reflectionNumbersB3Of(ivec2 cell, uint drawIndex, uvec3 draw)\n{\n    uvec2 bytes = uvec2(blueNoiseBytesOf(cell, drawIndex).x, blueNoiseBytesOf(cell + ivec2(37, 71), drawIndex + 32u).x);\n    uvec2 numbers = (bytes << 16) | (draw.xy >> 16);\n    return vec2(numbers) * (1.0 / 16777216.0);\n}\n\n// A pixel that starts a ray";
$s =~ s/\/\/ A pixel that starts a ray/$add/ or die "anchor1";
my $cond = $k eq 'own' ? 'all(equal(cell, pixel))' : 'any(notEqual(cell, pixel))';
$s =~ s/    vec2 u = reflectionNumbersOf\(cell, trace.drawIndex, draw\);/    vec2 u = $cond ? reflectionNumbersB3Of(cell, trace.drawIndex, draw) : reflectionNumbersOf(cell, trace.drawIndex, draw);/ or die "anchor2";
open $h, '>', $f; print $h $s;
