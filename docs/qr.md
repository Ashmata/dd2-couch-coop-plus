# QR code generation

`src/Plugin/Qr/QrMatrix.cs` — `QrMatrix.TryEncode(string text, out bool[,] modules)`.

- Own implementation (no third-party code, so no notices file): byte mode with UTF-8, error correction level M,
  smallest fitting version from 1 to 10, best of the 8 masks by the standard's penalty score.
- `modules[row, column]`, `true` = dark, square, side = `17 + 4 * version`, **no quiet zone**. The caller must draw
  at least 4 light modules of border on every side, dark on light, with whole-pixel module sizes (no smoothing).
- Returns `false` (never throws) for null, empty, more than 213 UTF-8 bytes (`QrMatrix.MaxBytes`), or an
  unpaired surrogate.
- Sizes: up to 14 bytes → 21 modules, 26 → 25, 42 → 29, 62 → 33, 84 → 37, 106 → 41, 122 → 45, 152 → 49,
  180 → 53, 213 → 57. The join URL `http://<ip>:<port>/?t=<32 hex>` is at most 64 bytes, so it is always
  **37 × 37 modules** (45 × 45 with the quiet zone).

## Tests

`tests/Qr` (xunit) checks structure, limits, format bits and two golden matrices; it needs nothing but the SDK.

Independent proof (optional, needs Python with `numpy opencv-python-headless zxing-cpp qrcode` in a throwaway
virtual environment): run the tests with `QR_DUMP_DIR` set to dump sample matrices, then
`python tests/Qr/verify_qr.py <that directory>`. It renders each sample to a PNG (8 px modules, 4-module border),
decodes it with zxing-cpp and OpenCV, and compares the matrix bit for bit with python-qrcode. From WSL with the
Windows SDK, also set `WSLENV=QR_DUMP_DIR/p` so the variable reaches `dotnet.exe`.
