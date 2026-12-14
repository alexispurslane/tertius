#version 460
// The vertex stage of the transparent pass and of the impostor captures: mesh_nomotion.vert with the slot of the
// instance's own light (issues #261 and #375).
#extension GL_GOOGLE_include_directive : require
#define TERTIUS_FORWARD_LIGHT
#include "mesh_vertex.glsl"
