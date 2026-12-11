# Third-party notices

Code in this project that follows or is ported from other people's work. Recorded even where the licence
does not ask for it.

## TweetNaCl.js (`nacl-fast.js`)

X25519 in `Curve25519.cs` and `sealed.js` is ported from TweetNaCl / TweetNaCl.js (public domain).

- **Used in:** `src/Plugin/Web/page-parts/sealed.js`: the Salsa20 round function layout and the Poly1305
  arithmetic (13-bit limbs, two-half limb sums, final reduction). Rewritten from that design rather than
  copied verbatim: the Poly1305 multiply is a loop instead of unrolled, and only the pieces secretbox needs
  are present.
- **Source:** https://github.com/dchest/tweetnacl-js (Dmitry Chestnykh, Devi Mandiri, and contributors),
  itself a port of TweetNaCl / NaCl by Daniel J. Bernstein, Tanja Lange, Peter Schwabe and others.
- **Licence:** public domain (The Unlicense). No attribution required.

## poly1305-donna

- **Used in:** `src/Plugin/Crypto/SecretBox.cs` (`Poly1305`: five 26-bit limbs with 64-bit products, the
  `poly1305-donna-32` arrangement) and, through TweetNaCl.js, `sealed.js` (the `poly1305-donna-16` arrangement).
- **Source:** https://github.com/floodyberry/poly1305-donna (Andrew Moon).
- **Licence:** public domain or MIT, at the user's choice. No attribution required under the public-domain option.

## Algorithms and test vectors

- Salsa20, HSalsa20, XSalsa20, Poly1305 and the secretbox construction are by Daniel J. Bernstein (NaCl,
  public domain). The worked example used as a test vector is from "Cryptography in NaCl".
- Poly1305 test vectors are from RFC 8439 (section 2.5.2 and Appendix A.3). SHA-256 follows FIPS 180-4.
- `tools/crypto-vectors/vectors.json` was produced with PyNaCl (Apache-2.0) / libsodium (ISC) as an independent
  reference. Neither is shipped or required at run time; PyNaCl is only needed to regenerate that file.

## Versilian Community Sample Library (VCSL)

- **Used in:** `src/Plugin/Coop/Panel/dice/drumroll.wav`, the drum roll for the dice. Mixed from `Timpani2_Roll_v3_rr1_Sum`,
  `Timpani2_Roll_v5_rr1_Sum` and `bassdrum_roll_mp`.
- **Source:** https://github.com/sgossner/VCSL (Versilian Studios and contributors).
- **Licence:** CC0 1.0 (public domain). No attribution required.

## In the download package only

- **BepInEx 5** (MIT), unchanged, with its own parts: Unity Doorstop (LGPL-2.1), HarmonyX (MIT), MonoMod (MIT), Mono.Cecil (MIT).
  Source: https://github.com/BepInEx/BepInEx

Not in the package any more: **cloudflared** (Apache-2.0, https://github.com/cloudflare/cloudflared) was bundled
until 2026-12-08, when the relay replaced it. The optional "Tunnel only" mode can still run a copy the player
installs themselves; the mod does not ship it.
