# bc7enc from Rich Geldreich's bc7enc_rdo: the block-compression encoder of the texture cook
# (tools/blue-danube-assets/textures.py, tools/README.md, "Block-compressed textures"). It encodes one PNG into BC7 with
# bc7e.ispc, or into BC5 with rgbcx. The repository's code is MIT or public domain, bc7e.ispc is Apache 2.0 and
# LodePNG is zlib. The ISPC build compiles bc7e for SSE2, SSE4, AVX and AVX2 and picks the best at run time, so one
# machine always runs the same code and writes the same blocks.
{
  lib,
  stdenv,
  fetchFromGitHub,
  cmake,
  ispc,
}:

stdenv.mkDerivation {
  pname = "bc7enc";
  version = "1.08-unstable-2026-07-31";

  src = fetchFromGitHub {
    owner = "richgel999";
    repo = "bc7enc_rdo";
    rev = "b9438627eef73a1157e84201b6fa6eb2ffd6d9f0";
    hash = "sha256-v2Qr34WU3gU3CbsJexovr1T8TV+5SSlt5ZF8+nW+RV8=";
  };

  # ert.h uses uint8_t and uint32_t without <cstdint>, which GCC 16 no longer includes by the way. The ISPC objects need
  # position-independent code to link into a PIE.
  postPatch = ''
    sed -i '1i #include <cstdint>' ert.h
    substituteInPlace CMakeLists.txt --replace-fail '--opt=fast-math' '--pic --opt=fast-math'
  '';

  nativeBuildInputs = [
    cmake
    ispc
  ];

  cmakeFlags = [
    "-DSUPPORT_BC7E=TRUE"
    # The CMakeLists.txt asks for CMake 2.8, which CMake 4 refuses without this.
    "-DCMAKE_POLICY_VERSION_MINIMUM=3.5"
  ];

  installPhase = ''
    runHook preInstall
    install -Dm755 bc7enc $out/bin/bc7enc
    install -Dm644 $src/LICENSE $out/share/doc/bc7enc/LICENSE
    runHook postInstall
  '';

  meta = {
    description = "BC1-5 and BC7 texture encoder with the bc7e.ispc BC7 encoder";
    homepage = "https://github.com/richgel999/bc7enc_rdo";
    license = with lib.licenses; [
      mit
      asl20
      zlib
    ];
    mainProgram = "bc7enc";
    platforms = lib.platforms.linux ++ lib.platforms.darwin;
  };
}
