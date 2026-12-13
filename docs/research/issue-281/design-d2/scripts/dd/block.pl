# block.pl <source> <screen_trace.glsl>: a mask source for the block rays only; own rays keep the base (research, #281).
# swap: angle from the radial byte, radius from the angle byte. b3: angle from the radial byte, radius from a second
# read's radial byte 32 frames on. b3same: the same second read in the same frame.
my ($k, $f) = @ARGV; local $/; open my $h, '<', $f or die; my $s = <$h>; close $h;
my %b = (
  swap => "uvec2 bytes = blueNoiseBytesOf(cell, drawIndex);",
  b3 => "uvec2 bytes = uvec2(blueNoiseBytesOf(cell, drawIndex).x, blueNoiseBytesOf(cell + ivec2(37, 71), drawIndex + 32u).x);",
  b3same => "uvec2 bytes = uvec2(blueNoiseBytesOf(cell, drawIndex).x, blueNoiseBytesOf(cell + ivec2(37, 71), drawIndex).x);",
);
my $add = "vec2 blockNumbersOf(ivec2 cell, uint drawIndex, uvec3 draw)\n{\n    $b{$k}\n    uvec2 numbers = (bytes << 16) | (draw.xy >> 16);\n    return vec2(numbers) * (1.0 / 16777216.0);\n}\n\n// A pixel that starts a ray";
$s =~ s/\/\/ A pixel that starts a ray/$add/ or die "anchor1";
$s =~ s/    vec2 u = reflectionNumbersOf\(cell, trace.drawIndex, draw\);/    vec2 u = any(notEqual(cell, pixel)) ? blockNumbersOf(cell, trace.drawIndex, draw) : reflectionNumbersOf(cell, trace.drawIndex, draw);/ or die "anchor2";
open $h, '>', $f; print $h $s;
