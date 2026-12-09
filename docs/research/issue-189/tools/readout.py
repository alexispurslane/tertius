# Tool code (#189): decodes the readout (TERTIUS_FAR_READOUT=1 at --exposure 0, bloom off): the inverse of the sRGB
# curve, of ACES fitted (tonemap.glsl: acesOutput, the rational fit per channel, acesInput) and of the exposure's scale.
import numpy as np
from PIL import Image
A_IN = np.array([[0.59719, 0.35458, 0.04823], [0.07600, 0.90834, 0.01566], [0.02840, 0.13383, 0.83777]])
A_OUT = np.array([[1.60475, -0.53108, -0.07367], [-0.10208, 1.10813, -0.00605], [-0.00327, -0.07276, 1.07602]])
def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
def inverse_fit(y):
    # y = (v² + 0.0245786 v − 0.000090537) / (0.983729 v² + 0.4329510 v + 0.238081), solved for v ≥ 0.
    a = 1 - 0.983729 * y; b = 0.0245786 - 0.4329510 * y; c = -0.000090537 - 0.238081 * y
    return (-b + np.sqrt(np.maximum(b * b - 4 * a * c, 0))) / (2 * a)
def decode(path):
    rgb = np.asarray(Image.open(path).convert('RGB'), dtype=np.float64) / 255
    ldr = srgb_to_linear(rgb)
    fit = ldr @ np.linalg.inv(A_OUT).T
    v = inverse_fit(fit)
    return v @ np.linalg.inv(A_IN).T
