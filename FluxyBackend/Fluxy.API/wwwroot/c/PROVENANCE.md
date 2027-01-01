# PROVENANCE — `/c/` Xtream_main portal frontend

- **Owner decision date:** 2027-01-01
- **Source repository:** `https://github.com/dbuentello/Xtream_main`
- **Pinned commit:** `e39f9e085e73318d5e3208063889e63ac332efa1` (commit dated 2024-02-05,
  subject "refactor")
- **Copied source paths:**
  - `wwwdir/c` → `FluxyBackend/Fluxy.API/wwwroot/c/`
    (4,673 files: 86 root files including `index.html` and JS modules, `template/` themes
    `default`, `digital`, `emerald`, `cappuccino`, `ocean_blue`, and `external/` assets;
    159 subdirectories)
  - repository root `LICENSE` → `FluxyBackend/Fluxy.API/wwwroot/c/LICENSE`
    (GPL-3.0, 35,281 bytes, SHA-256
    `EB5C8A6507AE3B4D9B36E5028348AEB475E752FA851CC29769EE2217EF5B1AE6`)
- **Not copied:** no Xtream_main PHP or backend files, no other Xtream_main directories or
  `wwwdir/*.php` scripts.
- **Modifications:** exactly one line in `wwwroot/c/xpcom.common.js` (line 399): the API base
  `this.portal_protocol+'://'+this.portal_ip+'/portal.php'` was replaced with
  `this.ajax_loader = '/portal'` so the portal talks to Fluxy's same-origin `/portal` endpoint.
  No other JS, HTML or CSS file was changed.
- **Files added beside the copied tree:** `LICENSE` (upstream verbatim), `NOTICE`,
  `PROVENANCE.md` (this file).
- **Licence and legal-review warning:** the upstream portal frontend is **GPL-3.0**. Fluxy's
  repository root is **Apache-2.0**. GPL-3.0 is copyleft and incompatible with treating the
  combined distribution as Apache-2.0-only; legal review must resolve this before distribution.
  The upstream `LICENSE` was observed to contain conflict-marker / Unlicense-looking fragments;
  the file is preserved verbatim and the exact licence text must be confirmed by legal review.
- **Runtime note:** `/c/` is served by the API from `wwwroot/c` as static files (no auth, no
  directory listing, no SPA fallback). It is never listed in the Vite `backendPaths` or the
  `PUBLIC_PREFIX_ALLOWLIST`.
