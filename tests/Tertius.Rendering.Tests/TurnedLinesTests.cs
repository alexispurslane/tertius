using System.Numerics;
using Tertius.Testing;

namespace Tertius.Rendering.Tests;

/// <summary>
/// THE TURNED LINES (#205, volume.glsl): each cone of the far light splits into parts, and in each frame the sweeps carry
/// one part of each cone along the part's own mean direction. A cell's far lobes are the mean of the last frames, one
/// per part (THE FAR WINDOW). The layout is #205's: a band of far light from 2° to 9.7° of elevation, 40 times as far
/// out as #204's, over a black floor and under a black roof 2.5 m up that reaches 10 m out. The cones that hold the band
/// differ part by part there, so a frame's own estimate differs from the mean.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class TurnedLinesTests
{
    /// <summary>The draws of one turn of a single map's faces at one face per draw.</summary>
    private const int Turn = 6;

    private const string Roof = "low band under roof 2.5 over floor";
    private const float FarOut = 40;

    /// <summary>A renderer at the demo's pace of the far store, one face per draw, with no warm-up draws.</summary>
    private static VulkanRenderer Renderer(int parts) =>
        Gpu.Headless(
            width: 96,
            height: 64,
            environmentMap: new SceneEnvironmentMap(FaceSize: SceneEnvironmentMap.Default.FaceSize, FacesPerFrame: 1),
            warmUpFrames: 0,
            lightVolume: true,
            farLightParts: parts
        );

    /// <summary>Draws the next frame of a running clock, 1/60 s later.</summary>
    private static void Draw(VulkanRenderer renderer, RenderSnapshot snapshot, int draws = 1)
    {
        for (int draw = 0; draw < draws; draw++)
        {
            snapshot.Time += 1.0 / 60;
            renderer.Render(snapshot, 1f);
        }
    }

    /// <summary>The red of the eye cell's reader light toward +Y.</summary>
    private static float EyeUp(VulkanRenderer renderer) =>
        FarLightByDirectionTests.ReaderRed(FarLightByDirectionTests.EyeLobes(renderer), Vector3.UnitY);

    /// <summary>
    /// Everything is still and settled: the far store redraws the same faces, and the places read the same light. With
    /// one part per frame, a cell's own estimate jumps from frame to frame, and the ease of the places would show the
    /// jumps. The window of one frame per part shows their mean, so no lobe of any cell changes.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ASettledStillCellShowsTheSameLobesInEveryFrame(int parts)
    {
        VulkanRenderer renderer = Renderer(parts);
        try
        {
            RenderSnapshot snapshot = FarLightByDirectionTests.Layout(renderer, Roof, FarOut);
            Draw(renderer, snapshot, draws: 4 * Turn + parts * parts);
            Vector4[] last = renderer.ReadVolumeFiltered();
            float brightest = last.Max(lobe => lobe.X);
            brightest.Should().BeGreaterThan(0, "the band lights the volume");

            float largest = 0;
            for (int frame = 0; frame < 2 * parts * parts; frame++)
            {
                Draw(renderer, snapshot);
                Vector4[] shown = renderer.ReadVolumeFiltered();
                for (int i = 0; i < shown.Length; i++)
                    largest = MathF.Max(largest, MathF.Abs(shown[i].X - last[i].X));
                last = shown;
            }

            VolumeTestReport.Write(
                FormattableString.Invariant(
                    $"[{parts} parts per axis] settled and still: largest change of a lobe between frames {largest / brightest:G3} of the brightest lobe"
                )
            );
            (largest / brightest).Should().BeLessThan(1e-3f, "a settled cell shows the mean of every part in every frame");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// The frames from the band's first frame until the eye's upward light reaches nine tenths of its settled value.
    /// </summary>
    private static int FramesToNineTenths(int parts)
    {
        VulkanRenderer renderer = Renderer(parts);
        try
        {
            RenderSnapshot dark = FarLightByDirectionTests.Layout(renderer, "dark under roof 2.5 over floor", FarOut);
            Draw(renderer, dark, draws: 4 * Turn + parts * parts);
            RenderSnapshot lit = FarLightByDirectionTests.Layout(renderer, Roof, FarOut);
            lit.Time = dark.Time;
            var up = new List<float>();
            for (int frame = 0; frame < 6 * Turn + 2 * parts * parts; frame++)
            {
                Draw(renderer, lit);
                up.Add(EyeUp(renderer));
            }
            float settled = up[^1];
            settled.Should().BeGreaterThan(0, "the band lights the eye");
            return up.FindIndex(value => value >= 0.9f * settled) + 1;
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }
    }

    /// <summary>
    /// A far light that switches on reaches a cell after the far store redraws its face and the place reads it, and it
    /// moves in over a turn (THE BORDER'S PLACES). The window adds one frame per part at most: each part enters the mean
    /// in its own frame.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void AFarLightThatSwitchesOnTakesAtMostOneFramePerPartMoreToReachNineTenthsOfItsLight(int parts)
    {
        int whole = FramesToNineTenths(1);
        int turned = FramesToNineTenths(parts);

        VolumeTestReport.Write(
            FormattableString.Invariant(
                $"[{parts} parts per axis] frames to nine tenths of the eye's upward light after the band switches on: {turned}, with whole cones {whole}"
            )
        );
        turned.Should().BeLessThanOrEqualTo(whole + parts * parts, "the window adds at most one frame per part");
    }

    /// <summary>
    /// The largest change of any cell's red lobes from one frame to the next while the eye moves 0.01 m per frame along
    /// +X from 0.40 to 0.80 m: every grid moves by one cell on the way. A cell compares with the same cell of the lattice
    /// in the frame before, and a cell that the frame before did not hold does not count. Returns it and the brightest lobe.
    /// </summary>
    /// <summary>
    /// The largest change of a cell's lobe from one frame to the next while the eye moves 1 cm a frame along x, and the
    /// brightest lobe. A cell that stays in its grid compares with itself in the last frame. With `broughtIn`, only the
    /// cells that a move brings in count, each against the cell next to it inside the last frame's grid.
    /// </summary>
    private static (float Step, float Brightest) LargestStepWhileTheGridsMove(int parts, bool broughtIn = false)
    {
        VulkanRenderer renderer = Renderer(parts);
        try
        {
            RenderSnapshot snapshot = FarLightByDirectionTests.Layout(renderer, Roof, FarOut);
            MoveTo(snapshot, 0.40f);
            Draw(renderer, snapshot, draws: 4 * Turn + parts * parts);
            Vector4[] lastGrids = renderer.ReadVolumeGrids();
            Vector4[] last = renderer.ReadVolumeFiltered();
            float lastX = 0.40f;
            float brightest = last.Max(lobe => lobe.X);
            float largest = 0;
            for (int frame = 1; frame <= 40; frame++)
            {
                float x = 0.40f + 0.01f * frame;
                MoveTo(snapshot, x);
                Draw(renderer, snapshot);
                Vector4[] grids = renderer.ReadVolumeGrids();
                Vector4[] shown = renderer.ReadVolumeFiltered();
                for (int level = 0; level < VolumeSweepLayout.Levels; level++)
                {
                    int side = VolumeSweepLayout.SideOf(level);
                    // The lattice cell of each grid's low corner, from the corner's place in world meters.
                    (int X, int Y, int Z) low = LowCell(grids[level], x),
                        lastLow = LowCell(lastGrids[level], lastX);
                    for (int z = 0; z < side; z++)
                    for (int y = 0; y < side; y++)
                    for (int cx = 0; cx < side; cx++)
                    {
                        (int X, int Y, int Z) before = (cx + low.X - lastLow.X, y + low.Y - lastLow.Y, z + low.Z - lastLow.Z);
                        bool inside = before.X >= 0 && before.Y >= 0 && before.Z >= 0 && before.X < side && before.Y < side && before.Z < side;
                        if (inside == broughtIn)
                            continue;
                        before = (Math.Clamp(before.X, 0, side - 1), Math.Clamp(before.Y, 0, side - 1), Math.Clamp(before.Z, 0, side - 1));
                        int now = (VolumeSweepLayout.FirstCellOf(level) + VolumeSweepLayout.CellIndex(level, (cx, y, z))) * 12;
                        int then = (VolumeSweepLayout.FirstCellOf(level) + VolumeSweepLayout.CellIndex(level, before)) * 12;
                        for (int lobe = 0; lobe < 12; lobe++)
                            largest = MathF.Max(largest, MathF.Abs(shown[now + lobe].X - last[then + lobe].X));
                    }
                }
                last = shown;
                lastGrids = grids;
                lastX = x;
            }
            return (largest, brightest);
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }

        static (int X, int Y, int Z) LowCell(Vector4 grid, float eye) =>
            (
                (int)MathF.Round((grid.X + eye) / grid.W),
                (int)MathF.Round(grid.Y / grid.W),
                (int)MathF.Round(grid.Z / grid.W)
            );
    }

    private static void MoveTo(RenderSnapshot snapshot, float x)
    {
        snapshot.Camera.PreviousPosition = snapshot.Camera.Position;
        snapshot.Camera.Position = new(x, 0, 0);
    }

    /// <summary>
    /// The window of a cell moves with the cell's place in the lattice when its grid moves (THE FAR WINDOW), and a cell
    /// that a move brings in starts from the window of its neighbor inside the grid. A window that stayed with the grid's
    /// slots would show the parts of another place for a part's frames, and a cell that started empty would show one
    /// part's estimate alone.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void WhileTheGridsMoveNoCellsLobesStepMoreThanWithWholeCones(int parts)
    {
        (float whole, float brightest) = LargestStepWhileTheGridsMove(1);
        (float turned, _) = LargestStepWhileTheGridsMove(parts);

        VolumeTestReport.Write(
            FormattableString.Invariant(
                $"[{parts} parts per axis] largest step of a cell's lobe while the grids move: {turned / brightest:G3} of the brightest lobe, with whole cones {whole / brightest:G3}"
            )
        );
        turned.Should().BeLessThanOrEqualTo(1.25f * whole + 0.01f * brightest, "the window moves with its cell");
    }

    /// <summary>
    /// A cell that a move brings in takes the window of the cell next to it inside the grid, and the sum of that window
    /// (THE FAR WINDOW), so it shows about the lobes of its neighbor at once. A window sum that held the frame's own
    /// estimate alone would show a part's share of the light for the next frames.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ACellThatAMoveBringsInShowsAboutTheLobesOfTheCellBesideIt(int parts)
    {
        (float whole, float brightest) = LargestStepWhileTheGridsMove(1, broughtIn: true);
        (float turned, _) = LargestStepWhileTheGridsMove(parts, broughtIn: true);

        VolumeTestReport.Write(
            FormattableString.Invariant(
                $"[{parts} parts per axis] largest step of a brought-in cell's lobe from its neighbor's: {turned / brightest:G3} of the brightest lobe, with whole cones {whole / brightest:G3}"
            )
        );
        turned.Should().BeLessThanOrEqualTo(1.25f * whole + 0.01f * brightest, "the cell starts from its neighbor's window");
    }

    /// <summary>
    /// The far lobes of each part of each cone at the eye are the far store's sums over the part's own directions: every
    /// texel goes into the part of its center's direction (FarLightParts.PartOf), at its exact solid angle and its own
    /// cosine to each lobe's axis, divided by π. The parts of a cone then add up to the cone. The far light is the low
    /// band in open space and one square overhead.
    /// </summary>
    [Theory]
    [InlineData("low band", 2)]
    [InlineData("low band", 3)]
    [InlineData("overhead", 3)]
    public void EachPartsFarLobesAreTheFarStoresSumsOverThePartsDirections(string layout, int parts)
    {
        VulkanRenderer renderer = Gpu.Headless(
            width: 96,
            height: 64,
            environmentMap: SceneEnvironmentMap.Default with
            {
                FaceSize = EnvironmentScenes.FaceSize,
                FacesPerFrame = CubeFaces.Count,
            },
            lightVolume: true,
            farLightParts: parts
        );
        try
        {
            RenderSnapshot snapshot = FarLightByDirectionTests.Layout(renderer, layout, FarOut);
            EnvironmentScenes.Still(renderer, snapshot, time: 1);
            Vector3[] shown = renderer.ReadVolumeBorderLobeParts();
            float[] expected = new float[VolumeSweepLayout.Directions * FarLightParts.MaxParts * 6];
            float pixelAngle = 2 * MathF.Tan(Gpu.Fov / 2) / 90;
            for (int face = 0; face < CubeFaces.Count; face++)
            {
                Half[] data = renderer.ReadFarLightFace((CubeFace)face);
                int size = (int)MathF.Sqrt(data.Length / 4);
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Vector3 unit = Vector3.Normalize(
                        CubeFaces.Direction((CubeFace)face, (x + 0.5f) / size, (y + 0.5f) / size)
                    );
                    Vector4 texel = EnvironmentScenes.Texel(face: data, size: size, x: x, y: y);
                    float red = texel.X + (texel.W == 0 ? StarField.MeanRadiance(unit, pixelAngle).X : 0);
                    int d = FarLightParts.DirectionFrom(unit);
                    int part = FarLightParts.PartOf(d, unit, parts);
                    float weight = (float)CubeFaces.TexelSolidAngle(x, y, size) * red / MathF.PI;
                    for (int side = 0; side < 6; side++)
                    {
                        float cosine = Vector3.Dot(unit, Axis(side));
                        if (cosine > 0)
                            expected[(d * FarLightParts.MaxParts + part) * 6 + side] += cosine * weight;
                    }
                }
            }

            float largest = expected.Max();
            largest.Should().BeGreaterThan(0, "the far light lies in the far store");
            int lit = 0;
            for (int d = 0; d < VolumeSweepLayout.Directions; d++)
            for (int part = 0; part < FarLightParts.MaxParts; part++)
            for (int side = 0; side < 6; side++)
            {
                int entry = d * FarLightParts.MaxParts + part;
                float want = expected[entry * 6 + side];
                if (want > 0.02f * largest)
                    lit++;
                shown[entry * 12 + side]
                    .X.Should()
                    .BeApproximately(want, 0.01f * largest, $"direction {d}'s part {part} on lobe {side}");
            }
            lit.Should().BeGreaterThan(VolumeSweepLayout.Directions / 8, "the far light lies in many parts");
        }
        finally
        {
            Gpu.DisposeAndAssertClean(renderer);
        }

        static Vector3 Axis(int side)
        {
            var n = Vector3.Zero;
            n[side / 2] = side % 2 == 0 ? 1 : -1;
            return n;
        }
    }
}
