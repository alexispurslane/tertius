#version 460
// The transparent pass's vertex stage: mesh.vert with the slot of the instance's own light (issue #261) and motion
// clip positions for causal reactive masking (#401).
#extension GL_GOOGLE_include_directive : require
#define TERTIUS_MOTION
#define TERTIUS_FORWARD_LIGHT
#include "mesh_vertex.glsl"
