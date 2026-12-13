# xp5.pl <variant> <screen_trace.glsl>: the radius and angle sources of reflectionNumbersOf (#281 D2, round 3).
my ($v, $f) = @ARGV; local $/; open my $h, '<', $f or die; my $s = <$h>; close $h;
my $old = "    uvec2 bytes = blueNoiseBytesOf(cell, drawIndex);\n    uvec2 numbers = (bytes.yx << 16) | (draw.xy >> 16);\n    return vec2(numbers) * (1.0 / 16777216.0);\n";
my %new = (
  b2 => "    uvec2 bytes = uvec2(blueNoiseBytesOf(cell + ivec2(37, 71), drawIndex + 32u).x, blueNoiseBytesOf(cell, drawIndex).x);\n    uvec2 numbers = (bytes << 16) | (draw.xy >> 16);\n    return vec2(numbers) * (1.0 / 16777216.0);\n",
  b  => "    uvec2 bytes = uvec2(blueNoiseBytesOf(cell, drawIndex).y, blueNoiseBytesOf(cell + ivec2(37, 71), drawIndex + 32u).x);\n    uvec2 numbers = (bytes << 16) | (draw.xy >> 16);\n    return vec2(numbers) * (1.0 / 16777216.0);\n",
  a  => "    uvec2 bytes = blueNoiseBytesOf(cell, drawIndex);\n    uvec2 numbers = (bytes.yx << 16) | (draw.xy >> 16);\n    vec2 u = vec2(numbers) * (1.0 / 16777216.0);\n    u.y = fract(u.y + 0.618034 * float(drawIndex & 63u));\n    return u;\n",
  b3 => "    uvec2 bytes = uvec2(blueNoiseBytesOf(cell, drawIndex).x, blueNoiseBytesOf(cell + ivec2(37, 71), drawIndex + 32u).x);\n    uvec2 numbers = (bytes << 16) | (draw.xy >> 16);\n    return vec2(numbers) * (1.0 / 16777216.0);\n",
  c  => "    uvec2 numbers = draw.xy >> 8;\n    return vec2(numbers) * (1.0 / 16777216.0);\n",
);
index($s, $old) >= 0 or die "anchor"; substr($s, index($s, $old), length $old) = $new{$v}; open $h, '>', $f; print $h $s;
