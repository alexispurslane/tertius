// RESEARCH #197, never for merge: the switches of the prototypes, as specialization constants that ShaderConstants reads
// from the environment (Research197.cs).
#ifndef TERTIUS_RESEARCH_197_GLSL
#define TERTIUS_RESEARCH_197_GLSL

// TERTIUS_RESEARCH_READ: 0 draws the picture. Another value makes the composite write a readout (composite_pass.glsl).
layout(constant_id = 15) const int researchRead = 0;
// TERTIUS_RESEARCH_P, up to seven floats separated by ';'.
layout(constant_id = 16) const float researchP0 = 0.0;
layout(constant_id = 17) const float researchP1 = 0.0;
layout(constant_id = 18) const float researchP2 = 0.0;
layout(constant_id = 19) const float researchP3 = 0.0;
// P4 to P6: the normal of the surface that the reference lights (read 7).
layout(constant_id = 20) const float researchNx = 0.0;
layout(constant_id = 21) const float researchNy = 1.0;
layout(constant_id = 22) const float researchNz = 0.0;

#endif
