"""Tool code. The texture cook: it block-compresses each material map of a cooked model into the format of its role,
with every mip level, so the renderer uploads the levels as they are (tools/README.md, "Block-compressed textures";
ARCHITECTURE.md, "Material textures").

| Role              | Format             | Why |
|-------------------|--------------------|-----|
| baseColor         | BC7 sRGB           | Color and coverage alpha. BC7 keeps four channels at 8 bits per texel. |
| metallicRoughness | BC7 UNORM          | The engine reads G (roughness) and B (metallic). The cook clears R and A, so the encoder spends no bits there. |
| normal            | BC5 UNORM          | Two independent channels: x and y of the unit normal. The shader rebuilds z. On the content's 28 normal maps BC5's error is 0.27 deg on average and 2.5 deg at the 99th percentile, BC7's 0.43 and 3.3. |

The cook makes the mip chain itself, as the renderer's blits made it before: each side halved and rounded down to at
least 1, each texel the bilinear mean of the level above at its center. A base color averages in linear light, as a
blit of an sRGB image does. A normal level holds the unit mean direction of its texels. bc7enc (native/bc7enc.nix)
encodes each level: BC7 with bc7e.ispc at its best level, perceptual for color, BC5 with rgbcx.

A cooked model keeps each source image and adds one DDS image per texture, named by Microsoft's glTF extension
MSFT_texture_dds, so a reader without the extension still draws the source. The DDS has the DX10 header and the levels
one after another, each a row-major grid of 16-byte blocks of 4 x 4 texels."""

import io
import json
import os
import shutil
import struct
import subprocess
import sys
import tempfile
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image

BC5_UNORM, BC7_UNORM, BC7_UNORM_SRGB = 83, 98, 99

# The DXGI format and bc7enc's options of each role.
ROLES = {
    "baseColor": (BC7_UNORM_SRGB, ["-u6", "-s"]),
    "metallicRoughness": (BC7_UNORM, ["-u6"]),
    "normal": (BC5_UNORM, ["-5", "-f"]),
}

DDS_EXTENSION = "MSFT_texture_dds"
DDS_MIME = "image/vnd-ms.dds"
_HEADER = 4 + 124 + 20


class CookError(Exception):
    """A map that the cook cannot write: an unknown role, a texture in two formats, or a failed encode."""


@dataclass(frozen=True)
class Dds:
    format: int
    width: int
    height: int
    levels: list


def mip_chain(rgba, role):
    """The levels of an RGBA8 image of `role`, from its own size down to 1 x 1, as RGBA8 arrays. The cook's own
    changes, such as the unit normals and the cleared channels of a metallic-roughness map, are in level 0 too."""
    if role not in ROLES:
        raise CookError(f"no block format for the role {role!r}")
    values = _to_linear(np.asarray(rgba, dtype=np.uint8), role)
    chain = [_to_bytes(values, role)]
    while values.shape[0] > 1 or values.shape[1] > 1:
        values = _half(_half(values, axis=0), axis=1)
        if role == "normal":
            values = _unit(values)
        chain.append(_to_bytes(values, role))
    return chain


def _to_linear(rgba, role):
    values = rgba.astype(np.float64) / 255
    if role == "baseColor":
        rgb = values[..., :3]
        values[..., :3] = np.where(rgb <= 0.04045, rgb / 12.92, ((rgb + 0.055) / 1.055) ** 2.4)
    elif role == "normal":
        values[..., :3] = values[..., :3] * 2 - 1
        values = _unit(values)
    else:
        values[..., 0] = 0
        values[..., 3] = 1
    return values


def _unit(values):
    """The normals of `values` at unit length. A texel without a direction faces straight out."""
    xyz = values[..., :3]
    length = np.linalg.norm(xyz, axis=-1, keepdims=True)
    flat = np.broadcast_to(np.array([0.0, 0.0, 1.0]), xyz.shape)
    values = values.copy()
    values[..., :3] = np.where(length > 1e-9, xyz / np.maximum(length, 1e-9), flat)
    return values


def _to_bytes(values, role):
    out = values.copy()
    if role == "baseColor":
        rgb = np.clip(out[..., :3], 0, 1)
        out[..., :3] = np.where(rgb <= 0.0031308, rgb * 12.92, 1.055 * rgb ** (1 / 2.4) - 0.055)
    elif role == "normal":
        out[..., :3] = out[..., :3] * 0.5 + 0.5
        out[..., 3] = 1
    return np.rint(np.clip(out, 0, 1) * 255).astype(np.uint8)


def _half(values, axis):
    """`values` at half its size along `axis`, rounded down to at least 1, as a linear blit makes the next level: each
    texel samples the level above at its center with clamped bilinear filtering."""
    n = values.shape[axis]
    m = max(1, n // 2)
    at = (np.arange(m) + 0.5) * n / m - 0.5
    lower = np.floor(at).astype(int)
    weight = at - lower
    first = np.take(values, np.clip(lower, 0, n - 1), axis=axis)
    second = np.take(values, np.clip(lower + 1, 0, n - 1), axis=axis)
    shape = [1] * values.ndim
    shape[axis] = m
    weight = weight.reshape(shape)
    return first * (1 - weight) + second * weight


def cook_image(rgba, role, encoder="bc7enc"):
    """The DDS file of an RGBA8 image of `role`: its block format with every mip level."""
    chain = mip_chain(rgba, role)
    dxgi, options = ROLES[role]
    with tempfile.TemporaryDirectory(prefix="texture-cook-") as folder:
        levels = [_encode(level, options, Path(folder), encoder) for level in chain]
    height, width = chain[0].shape[:2]
    return _dds(dxgi, width, height, levels)


def _encode(level, options, folder, encoder):
    """The blocks of one level. The level is first padded to whole blocks with copies of its last row and column, so
    the blocks at its right and bottom edges hold only texels of the level."""
    height, width = level.shape[:2]
    padded = np.pad(level, ((0, -height % 4), (0, -width % 4), (0, 0)), mode="edge")
    source, target = folder / "level.png", folder / "level.dds"
    Image.fromarray(padded, "RGBA").save(source)
    result = subprocess.run([encoder, "-q", "-g", *options, str(source), str(target)],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, check=False)
    if result.returncode != 0 or not target.exists():
        raise CookError(f"{encoder} failed on a {width} x {height} level: {result.stdout.decode(errors='replace')}")
    blocks = target.read_bytes()[_HEADER:]
    expected = ((width + 3) // 4) * ((height + 3) // 4) * 16
    if len(blocks) != expected:
        raise CookError(f"{encoder} wrote {len(blocks)} bytes for a {width} x {height} level, not {expected}")
    return blocks


def _dds(dxgi, width, height, levels):
    """A DDS file with the DX10 header: a 2D texture of `levels`, each the blocks of one mip level."""
    flags = 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000  # caps, height, width, pixel format, mip count, linear size
    pixel_format = struct.pack("<II4s5I", 32, 0x4, b"DX10", 0, 0, 0, 0, 0)
    caps = 0x1000 | 0x400000 | 0x8  # texture, mip map, complex
    header = struct.pack("<7I", 124, flags, height, width, len(levels[0]), 0, len(levels))
    header += b"\0" * 44 + pixel_format + struct.pack("<5I", caps, 0, 0, 0, 0)
    dx10 = struct.pack("<5I", dxgi, 3, 0, 1, 0)  # 2D, no flags, one layer, alpha mode unknown
    return b"DDS " + header + dx10 + b"".join(levels)


def read_dds(data):
    """The format, the size and the levels of a DDS file that `_dds` wrote."""
    if data[:4] != b"DDS " or data[84:88] != b"DX10":
        raise CookError("not a DDS file with the DX10 header")
    height, width = struct.unpack_from("<II", data, 12)
    count = struct.unpack_from("<I", data, 28)[0]
    dxgi = struct.unpack_from("<I", data, 128)[0]
    levels, at = [], _HEADER
    for level in range(count):
        size = (((max(1, width >> level) + 3) // 4) * ((max(1, height >> level) + 3) // 4)) * 16
        levels.append(data[at: at + size])
        at += size
    if at != len(data):
        raise CookError(f"the DDS file has {len(data)} bytes, and its levels need {at}")
    return Dds(format=dxgi, width=width, height=height, levels=levels)


def encoder_identity(encoder="bc7enc"):
    """The resolved path of the encoder, which names its build in the Nix store: a new build cooks again."""
    found = shutil.which(encoder)
    return os.path.realpath(found) if found else "missing"


def cook_glb(path, encoder="bc7enc"):
    """Adds a DDS image of its role's format to every texture that a material of the .glb at `path` uses, and gives
    the number of DDS images. The file is replaced, not written in place, so its other hard links keep the old bytes."""
    path = Path(path)
    data = path.read_bytes()
    json_length = struct.unpack_from("<I", data, 12)[0]
    gltf = json.loads(data[20:20 + json_length])
    blob = bytearray(data[20 + json_length + 8:])
    roles = _texture_roles(gltf)
    if any(DDS_EXTENSION in texture.get("extensions", {}) for texture in gltf.get("textures", [])):
        raise CookError(f"{path} is cooked already")

    cooked = {}
    for texture_index, role in sorted(roles.items()):
        texture = gltf["textures"][texture_index]
        source = texture["source"]
        if (source, role) not in cooked:
            image = gltf["images"][source]
            view = gltf["bufferViews"][image["bufferView"]]
            start = view.get("byteOffset", 0)
            pixels = Image.open(io.BytesIO(bytes(blob[start:start + view["byteLength"]]))).convert("RGBA")
            dds = cook_image(np.asarray(pixels), role, encoder)
            while len(blob) % 4:
                blob.append(0)
            gltf["bufferViews"].append({"buffer": 0, "byteOffset": len(blob), "byteLength": len(dds)})
            blob += dds
            gltf["images"].append({"bufferView": len(gltf["bufferViews"]) - 1, "mimeType": DDS_MIME})
            cooked[(source, role)] = len(gltf["images"]) - 1
        texture.setdefault("extensions", {})[DDS_EXTENSION] = {"source": cooked[(source, role)]}

    if cooked:
        used = gltf.setdefault("extensionsUsed", [])
        if DDS_EXTENSION not in used:
            used.append(DDS_EXTENSION)
    while len(blob) % 4:
        blob.append(0)
    gltf["buffers"][0]["byteLength"] = len(blob)
    text = json.dumps(gltf, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    total = 12 + 8 + len(text) + 8 + len(blob)
    out = (struct.pack("<III", 0x46546C67, 2, total) + struct.pack("<II", len(text), 0x4E4F534A) + text
           + struct.pack("<II", len(blob), 0x004E4942) + bytes(blob))
    with tempfile.NamedTemporaryFile(dir=path.parent, prefix=path.name, suffix=".cook", delete=False) as temporary:
        temporary.write(out)
    os.replace(temporary.name, path)
    return len(cooked)


def _texture_roles(gltf):
    """The role of each texture that a material uses. A texture that two roles of different formats use is refused:
    one DDS image cannot hold both."""
    roles = {}
    for index, material in enumerate(gltf.get("materials", [])):
        pbr = material.get("pbrMetallicRoughness", {})
        for role, reference in (("baseColor", pbr.get("baseColorTexture")),
                                ("metallicRoughness", pbr.get("metallicRoughnessTexture")),
                                ("normal", material.get("normalTexture"))):
            if reference is None:
                continue
            texture = reference["index"]
            known = roles.setdefault(texture, role)
            if known != role:
                raise CookError(f"texture {texture} serves as {known} and, in material {index}, as {role}")
    return roles


def main(argv):
    """Cooks one image: textures.py <source image> <role> <output .dds>. The rendering tests' cooked maps come from it."""
    if len(argv) != 3 or argv[1] not in ROLES:
        print(f"usage: textures.py <source image> <{'|'.join(ROLES)}> <output .dds>", file=sys.stderr)
        return 1
    rgba = np.asarray(Image.open(argv[0]).convert("RGBA"))
    Path(argv[2]).write_bytes(cook_image(rgba, argv[1]))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
