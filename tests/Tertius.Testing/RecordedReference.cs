using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace Tertius.Testing;

/// <summary>
/// The checked-in results that a test compares with, such as a pinned hash or a generated script, and the machines that
/// reproduce them. Determinism holds on one computer, not across computers or architectures (user, 2026-11-12, ticket
/// ter-zkdz): another kind of machine runs the same steps to other bits than the one that recorded them. So a test of
/// determinism compares two runs on its own machine first, and compares with the recorded result only on a machine of
/// the kind that recorded it. Elsewhere it skips that part with <see cref="SkipReason"/>.
/// </summary>
/// <remarks>
/// aleph recorded the results (issue #362). Its bits depend on the architecture and on the variant of glibc's libm, which
/// glibc picks at load by the CPU's features: with FMA and AVX2 it takes the FMA variants of functions such as exp and
/// sin. With those variants off (GLIBC_TUNABLES=glibc.cpu.hwcaps=-AVX2,-FMA,-AVX512F), the puffs' table hash changed. The
/// JIT's instruction sets did not change it: with AVX-512, AVX2 or every hardware intrinsic off, the hashes held. The dev
/// shell pins one glibc. So every x86-64 machine with FMA and AVX2 that runs in the dev shell, such as GitHub's
/// ubuntu-24.04 runners, should give aleph's bits.
/// </remarks>
public static class RecordedReference
{
    /// <summary>
    /// The architecture of the machine that recorded the checked-in results: aleph, an x86-64 Ryzen 9 9950X, where the
    /// development runs happen since the arm64 Mac was dropped on 2026-12-10 (issue #362).
    /// </summary>
    public const Architecture RecordedOn = Architecture.X64;

    /// <summary>
    /// True when this process runs on <see cref="RecordedOn"/> with FMA and AVX2, as aleph does, so the checked-in results
    /// are its reference.
    /// </summary>
    public static bool Applies =>
        RuntimeInformation.ProcessArchitecture == RecordedOn && Fma.IsSupported && Avx2.IsSupported;

    /// <summary>The reason of a skip on another kind of machine. It names both.</summary>
    public static string SkipReason =>
        $"The checked-in reference was recorded on {RecordedOn} with FMA and AVX2, and this process runs on "
        + $"{RuntimeInformation.ProcessArchitecture} (FMA {Fma.IsSupported}, AVX2 {Avx2.IsSupported}). "
        + "Determinism holds per kind of machine, so only the two runs on this machine were compared.";
}
