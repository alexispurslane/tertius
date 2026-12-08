// RESEARCH (#155, #156), never for merge: the sample pixels of screen_trace_diag.comp, in pixels of an output image of
// the given size. 0 to 5 the seat still, 6 to 11 the cabin's roof frame, 12 to 15 the cockpit.
const int Samples = 16;
const vec2 SamplePixel[Samples] = vec2[](
    vec2(1150, 790), vec2(1190, 775), vec2(1230, 760), vec2(1200, 800), vec2(1140, 805), vec2(1260, 860),
    vec2(940, 110), vec2(960, 135), vec2(925, 95), vec2(980, 200), vec2(1000, 230), vec2(1020, 180),
    vec2(400, 350), vec2(440, 380), vec2(480, 290), vec2(575, 375));
const vec2 SampleSize[Samples] = vec2[](
    vec2(1920, 1080), vec2(1920, 1080), vec2(1920, 1080), vec2(1920, 1080), vec2(1920, 1080), vec2(1920, 1080),
    vec2(1280, 720), vec2(1280, 720), vec2(1280, 720), vec2(1280, 720), vec2(1280, 720), vec2(1280, 720),
    vec2(1280, 720), vec2(1280, 720), vec2(1280, 720), vec2(1280, 720));
