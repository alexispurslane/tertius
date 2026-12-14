#version 460
// The transparent pass's vertex stage: mesh_nomotion.vert with the slot of the instance's own light (issue #261).
#extension GL_GOOGLE_include_directive : require
#define TERTIUS_FORWARD_LIGHT
#include "mesh_vertex.glsl"
