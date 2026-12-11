"""Independent check of QrMatrix output. Not run by the xunit tests.

Usage (from the project root, see docs/qr.md):
    python tests/Qr/verify_qr.py <dump-dir>
<dump-dir> holds the sampleN.txt files written by QrDumpTests when QR_DUMP_DIR is set.
Needs: numpy, opencv-python-headless, zxing-cpp, qrcode (throwaway virtual environment).
"""
import base64, glob, os, sys

import cv2
import numpy as np
import qrcode
import zxingcpp


def make_ref(text, version, mask):
    q = qrcode.QRCode(version=version, error_correction=qrcode.constants.ERROR_CORRECT_M,
                      mask_pattern=mask, border=0)
    q.add_data(qrcode.util.QRData(text.encode("utf-8"), mode=qrcode.util.MODE_8BIT_BYTE))
    q.make(fit=version is None)
    return q


SCALE, QUIET = 8, 4
failed = False
for path in sorted(glob.glob(os.path.join(sys.argv[1], "sample*.txt"))):
    lines = open(path, encoding="ascii").read().split()
    text = base64.b64decode(lines[0]).decode("utf-8")
    rows = lines[1:]
    n = len(rows)
    assert all(len(r) == n for r in rows), "not square"
    m = np.array([[c == "1" for c in r] for r in rows])

    img = np.full((n + 2 * QUIET, n + 2 * QUIET), 255, np.uint8)
    img[QUIET:QUIET + n, QUIET:QUIET + n][m] = 0
    img = np.kron(img, np.ones((SCALE, SCALE), np.uint8))
    png = path[:-4] + ".png"
    cv2.imwrite(png, img)
    img = cv2.imread(png, cv2.IMREAD_GRAYSCALE)

    z = zxingcpp.read_barcodes(img)
    ztext = z[0].text if z else None
    ctext = cv2.QRCodeDetector().detectAndDecode(img)[0]

    # Bit-for-bit against python-qrcode (byte mode, level M, same version, each mask forced in turn).
    # The format bits differ per mask, so at most one mask can match.
    # (segno is not used: in byte mode it emits an extra zero codeword after the terminator, so its
    # padding differs from the standard's example and from python-qrcode unless the symbol is full.)
    version = (n - 17) // 4
    match = None
    for mask in range(8):
        ref = make_ref(text, version, mask)
        if np.array_equal(np.array(ref.modules, dtype=bool), m):
            match = mask
    auto = make_ref(text, None, None)

    ok = ztext == text and ctext == text and match is not None and auto.version == version
    failed |= not ok
    print(f"{'OK  ' if ok else 'FAIL'} {os.path.basename(path)} bytes={len(text.encode())} "
          f"version={version} modules={n} qrcode-identical-with-mask={match} "
          f"qrcode-auto-version={auto.version}")
    print(f"     input : {text!r}\n     zxing : {ztext!r}\n     opencv: {ctext!r}")
sys.exit(1 if failed else 0)
