> Part of the FluxyFrontend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

## Verifying: Vitest for pure logic, probes for the rest

`typecheck`, `lint` and `build` are not enough on their own, and this repo has the receipts: `AuthCard` accepted a `footer` prop that four pages passed and it silently rendered nothing. Lint passed, the build succeeded, and the link existed nowhere in the DOM. Reading the code did not catch it. Rendering it did.

Verification therefore has two layers. `npm test` (Vitest, `vitest.config.js`) covers the **pure logic** in the suite under `tests/` — the policy and status mirrors, the permission table, the URL rules, the display helpers — the half that needs neither a browser nor a backend and that a probe can only reach sideways or not at all. Nothing in it renders; a component, a router or a `fetch` in a test would be a second implementation of what the probes already exercise for real.

Everything else stays with the probes, which bundle the **real** `src/` modules with esbuild and print PASS/FAIL per check rather than stopping at the first failure. Every esbuild line in `package.json` carries `--jsx=automatic`, because the sources include `.tsx`: esbuild's own default emits `React.createElement`, which in a Node bundle is a bare reference to a `React` nothing there defines. The automatic runtime instead emits an import esbuild can resolve and bundle. `probe:paths` is the one exception to the bundling: it reads files from disk and is plain Node.

### `npm run probe` — against a running backend

`scripts/probe-registration.mjs` exercises the transport, the code→text lookup and the real endpoints.

```bash
# through the dev server (https, the certificate is trusted by scripts/run-probe.mjs)
set FLUXY_API=https://localhost:5173

# or straight at the backend - only with the `http` profile, since :5159 answers a
# 307 to :7221 under the `https` profile and Node does not trust that certificate
set FLUXY_API=http://localhost:5159

# the backend needs SMTP configured, otherwise step 1 answers 503
# and the confirmation step is never reachable
set FLUXY_MAIL_DIR=<dir an SMTP sink writes .eml into>   # optional; skips the full flow
npm run probe
```

`FLUXY_MAIL_DIR` is what lets it read the confirmation code out of a caught message and confirm for real; without it every error path still runs.

Two things about how it is written, both learned the hard way:

- **It drives the app's own `getCsrfToken`, not a hand-rolled fetch of `/auth/csrf`.** The earlier version fetched the token itself, which meant the request the probe made was correct while the request the browser made was not — `csrf.ts` was reaching for a relative path and every probe still passed. A probe that re-implements the code under test verifies the probe.
- **It emulates a cookie jar.** Node has none, so the script wraps `globalThis.fetch` to keep and replay cookies. That is not decoration — the antiforgery check needs both the cookie and the header token, and without it every POST comes back `csrf_invalid`. It also shims `document.cookie`, which `getCsrfToken` reads, left empty so the cookie short-circuit cannot answer and the real fetch is exercised.

The rate limits make repeated runs awkward, so the script reports a full window as a **SKIP** with the `redis-cli DEL` command to clear it, rather than as a failure. A 429 is the server working correctly and says nothing about the client; failing on it made the probe useless in an ordinary edit loop. Cleared windows: `fluxy:throttle:register:::1` and `fluxy:throttle:confirm:::1` (`::1` is the loopback client, and the colons belong to the IPv6 address).

An enforced reCAPTCHA is skipped for the same reason. A v3 token is minted by Google's JavaScript in a page, so the script cannot produce one: with `RECAPTCHA_SECRET_KEY` set in the backend `.env`, both `POST /auth/registrations` and `POST /auth/registrations/confirm` answer `captcha_invalid` before doing anything measurable. That is the server working correctly, so it is a SKIP with the hint to leave the key empty, not a FAIL. Without this the probe is permanently red on any machine that has the key set, which is exactly the machine where someone would stop trusting it.

### `npm run probe:session` — sign in, refresh, sign out

`scripts/probe-session.mjs` drives the real session flow with the seeded administrator through the app's own `submitAuth`, `signOut`, `currentSession` and `getCsrfToken`: sign-in and `GET /auth/me`, the sign-out the placeholder page performs (with and without an explicit token — and with no session at all, which the endpoint refuses with `auth_required`, since logout is for signed-in visitors only), refresh rotation with reuse detection — a replayed refresh token kills the whole family, current token included — the identical `invalid_credentials` refusal for a wrong password and an unknown account, and the translation of the session codes.

It needs credentials, because the seeded password is random and printed once:

```bash
set FLUXY_ADMIN_PASSWORD=<the "Password: ..." line from the backend log>
# optional: FLUXY_ADMIN_USER (default admin), FLUXY_TEST_LOGIN_LIMIT=1 (spends the whole
# 15-minute login window, so it runs last), FLUXY_PROBE_DEBUG=1
npm run probe:session
```

It also covers the guest pages' landing rule: `homeForRole` must name the same path the sign-in was answered with in `redirect`, and must fall back to a non-guest route for a role it does not know (see the guest-guard note in [gotchas.md](gotchas.md)).

Two checks exist for the sign-out bug this probe was written after: a token minted before sign-in is refused once signed in (the antiforgery claims binding — the server log names the reason), and sign-in and sign-out both drop the readable `XSRF-TOKEN` copy so nothing can read that refused token back. The third is the fix: `signOut()` mints at click time, under the session it is about to end. `FLUXY_PROBE_DEBUG=1` prints the cookies each request sent and each response set, which is how the `csrf_invalid` was traced to a specific response instead of inferred — the Node jar has no SameSite semantics, so, as with `probe`, a browser is still the only thing that can check those.

### `npm run probe:groups` — the user-group API and its permission gate

`scripts/probe-groups.mjs` exercises `GET/POST/PATCH/DELETE /admin/user-groups` and the accounts list's `groupId` filter through the app's own `getUserGroups` / `getUserGroup` / `createUserGroup` / `updateUserGroup` / `deleteUserGroup` / `getUsers`. It exists because groups are the first thing in this application behind **two independent gates at once** — a role and a permission — and a single-account probe cannot see a permission gate at all: everything it tries is allowed.

So it needs **two** accounts, and the difference between them is the point:

| Account | Group | Grants | Must |
| --- | --- | --- | --- |
| `historyadmin` | `Admins` (base) | all twelve | succeed at everything |
| `admintest` | `Limited admins` | `viewClients`, `editClients` only | read client rows (not administrator rows), be refused every group endpoint with `permission_denied` |

The second account is the check the whole probe is built around. Both take the same password, set directly on the two rows (`bcrypthash` via `dotnet fsi`, cost 11 — the same library the application verifies with). The login window is shared by role and address, so the two sign-ins spend two of the same five permits; a full window is reported as a **SKIP** with the `redis-cli DEL` command, not a failure.

```bash
set FLUXY_ADMIN_PASSWORD=<the password of both accounts>
# optional: FLUXY_GROUP_ADMIN_USER (default historyadmin), FLUXY_GROUP_LIMITED_USER (default admintest)
npm run probe:groups
```

What it asserts, all against a running backend:

- **The base groups.** All three present and only those marked `isBase`; the Admin one grants all twelve, the Client one grants **zero** — drawn as `0`, not as a gap.
- **The asymmetry in the permission catalog.** A permission name that does not exist (`viewEverything`) is **refused** with `validation_failed`; a *valid* one the chosen role does not own (`viewClients` on a Client group) is **dropped**, and the probe re-reads the row to prove it stored nothing.
- **A base group may be renamed and nothing else.** Role change and permission stripping each answer `409 user_group_immutable`; deletion of one answers the same.
- **`409 user_group_in_use`** on a group that still has a member, and `404 user_group_not_found` on an identifier nobody answers to.
- **`400 csrf_invalid`** on a write with no antiforgery token — checked before the rules above, so it must not come back as a 409 wearing a different hat.
- **`GET /admin/users?groupId=`** returns only that group's accounts, with `groupId` matching on every row.
- **The limited account**: signs in, still reads the client rows while an administrator's row is refused, and is refused the group list, the group detail, create, patch and delete - each `403 permission_denied`.
- **Every code it asserted by name is translated in both locale bundles**, by importing `en.ts` and `ru.ts` and looking each one up — a code that reaches the untranslated fallback is an English sentence on a Russian page.

**It cleans up both groups it creates** (including the wrong-role fixture, whose identifier is kept for that purpose). That is a correctness rule and not tidiness: a leftover `Probe client` would make the *next* run's "a second group with the same name is refused" check pass for the wrong reason, having caused its own 409.

### `npm run probe:i18n` — every literal `t()` key, in both bundles

`scripts/i18n-audit.mjs` walks every `.ts`/`.tsx` under `src/`, collects each literal
`t('a.b.c')` key, and resolves it against `en.ts` **and** `ru.ts`.

It exists because the `Translation` type cannot see the bug it was written for. `ru.ts`
declares itself `: Translation` where `Translation = typeof en`, so a key present in one file
and missing from the other is `TS2353` — but a key missing from **both** is absent from the
type itself, and a type cannot report what it does not contain. `t()` keys are deliberately
untyped on the call side (see [gotchas.md](gotchas.md)), so `tsc` has nothing to check there either; `lint`
does not, the build does not, and `probe:render` only walks the keys the shell renders.
`videoStreamsForm.namePlaceholder` shipped exactly that way and the form drew the raw key
into its input — in both languages, so it was invisible on the machine it was written on.

A key missing from both bundles is therefore invisible to **every** checker in this repo
except this one, which is the reason it is a probe of its own rather than a note.

No backend, no render, no credentials. It imports the two bundles directly (esbuild compiles
the `.ts`) and reads `src/` from disk, so it is the cheapest of the probes.

Two limits, both deliberate:

- **Only literal keys are collected.** `t(\`videoStreams.statuses.${value}\`)` is a real call
  whose key is built at runtime; the audit skips it rather than guessing an enum's members.
  Those keys are covered by `probe:render`, which renders the pages that build them.
- **The locale files themselves are skipped as sources.** They call no `t()`, and reading them
  would only re-report their own keys.

`probe:render` also asserts the *shape* of the failure over one render — the stream add form
must draw translated text rather than `videoStreamsForm.…` — so a key dropped from both
bundles still fails the probe most likely to be run.

### `npm run probe:paths` — API prefixes vs the dev-server proxy

`scripts/api-paths-audit.mjs` reads every feature's `api.ts`, plus `src/utils/csrf.ts` and `src/utils/http.ts`,
takes the first segment of every path a request is made with (`/auth`, `/admin`, `/reseller`), and
compares that set with `backendPaths` in `vite.config.js` — in **both** directions: a prefix
a request uses but the proxy does not know, and a prefix the proxy knows but nothing
requests.

It exists because the failure it catches is silent twice over. An endpoint outside every
proxied prefix is answered by Vite's HTML fallback with a **200**, so `res.ok` is true and
the JSON parse fails; and the one time this class of mismatch actually happened, it surfaced
much later as `csrf_invalid`, because `getCsrfToken` treats any failure as "no token".
Nothing in either symptom names the prefix — see the `apiUrl` note in [gotchas.md](gotchas.md).

No backend, no render, no credentials, and no esbuild step: it reads files from disk and
fails loudly when it finds no sources or no `backendPaths`, rather than passing over an
empty set (the same guard `probe:i18n` keeps).

**The owner-approved public allowlist.** `scripts/api-paths-audit-core.mjs` holds
`PUBLIC_PREFIX_ALLOWLIST` and a rationale per entry: `/epg`, `/player_api`, `/playlist`, `/live`,
`/audio`, `/vod`, `/series`, `/timeshift`, `/portal`. These are intentional public/public-media
prefixes with no SPA `apiFetch` consumer; media/download URLs built outside `apiFetch`
(anchor/`window.open`/video `src`) are covered by the allowlist rather than by new helpers. Both
directions stay strict: a prefix requested by an audited helper MUST be proxied - the allowlist
never exempts a missing proxy - and a proxied prefix MUST be used by an audited helper or be on
the allowlist. The pure `evaluateApiPaths` is tested by `tests/scripts/apiPathsAudit.test.ts`;
`probe:paths` runs the script. P0 adds `/epg` to `vite.config.js` `backendPaths` and allowlists
all planned public prefixes; each future phase adds only its own proxied prefix (`/player_api`
P1; `/playlist` P2; `/live`,`/audio`,`/vod`,`/series` P3a; `/timeshift` P3c; `/portal` P4) in the
same change as its controller and reruns `probe:paths`.

### `npm run probe:render` — no backend needed

`scripts/probe-render.jsx` renders each page with `renderToStaticMarkup` and asserts on the HTML: that the footer cross-link is present where one is meant to be, absent where it is not, that `ConfirmCodeForm` is not dead code, and that the guest guard still shows the form while its session check is in flight. Needs neither a backend nor a mail server, so run it first. Every page render is wrapped in `withQuery` — a **fresh** `QueryClientProvider` per render (`createQueryClient` from `src/utils/queryClient.ts`) — because the pages now read through `useQuery` and would render nothing at all without a client, and a shared one would let one render's cache paint the loaded state the next render is asserted not to show. It also calls two functions directly — `countryName` and `describeUserAgent` — and renders `RowActions` directly, because every render in it lands before the first answer arrives: no row is ever drawn, so neither helper nor the row-action cluster would otherwise be reachable from a probe. The visit history section is where both live, and where the resize handles and the sortable header's own keyboard access are asserted; the accounts table is where the address-borne table state is asserted — a render opened at `?search=…&status=…&sortBy=…` must draw the box, the filter and the header arrow it was opened with, since every one of those falls back to its default silently if the read is dropped. The streams section renders the import form as well: the playlist must be the first label, no name field or source-list editor may appear, and the rail must offer `videoStreamsAdd`, `videoStreamsImport` and `videoStreamsManage` in that order while the two content sections that have no importer stay without an import item. **The audio section is asserted the same way and against the same facts** — its own table, form and import, its own seven columns and their widths, and above all the *differences* from the video ones (no EPG column, no delay, no archive, no programme guide, and only the two audio kinds), because the only way to keep two resources from quietly becoming one is to assert what separates them. **The reseller content area is asserted the same way**: the rail order `overview, subscriptions, content, support, account`; the five ordered content group items with their keys, no-prefix paths, labels and page modules; all five page routes rendered with their own page card title, expected read-only headers, 1190 totals, own storage keys, no main-section tabs and no selection/source/write control; the `/reseller/content` redirect route plus legacy `?tab=` targets (and fallback to video streams), the `/reseller/content/<page>` wildcard legacy redirects, and that the old `/reseller/content/...` addresses never resolve to a page route; the group ownership of all five no-prefix pages and the two child routes (`/reseller/series/:id/episodes`, `/reseller/bouquets/:id/content`) with their titles, new back links, name-only episode search and member-only bouquet table; and source scans keeping every reseller content UI file, reseller API tail and reseller hook free of admin endpoints, mutation imports, pickers, DnD/bulk/row-action runners and forbidden source/availability fields.

**The client cabinet is asserted the same way.** The rail order is `overview, subscriptions, content, support, account`; the client subscriptions and content items are checked for order, keys, no-prefix paths, exact English labels in both locales and page modules; every menu route and the `subscriptions/:id` / `series/:id/episodes` children resolve inside `/client` while `/client/content`, `/client/bouquets/:id/content` and `/client/orders` land on the catch-all. The dashboard's card-less heading is checked in pending, failed, stale, ready and empty states — no fake zeros, Retry, Support link, relative expiry and no raw identifiers. The subscriptions list/settings, tariff plans and both connection-log modes are checked for the 1190 column sums, no user column, no separate Playlist column, clean single-line expiry cells, disabled kill stub via `RowActions`/`hinted`, activity-only body range picker, no owner/stream/server selectors or clear-all, and the settings page with present services, generated-playlist affordance, no playlist download control, preferred-server/provider-lock blocks and allowlists. The five active content pages and episodes child are checked for exact suggested widths, minimal fields, name-only search, no category/status/source/EPG/write controls, the `series_not_found` alert under the visible title and unpaged/searchless bouquets.
The client settings additions are checked too: the `identifierEditing` capability fixture renders the generated-playlist button only when editable, the localized `plan_not_supported`/`plan_missing` reasons with no manual playlist input where disabled and no playlist download control on the details card, the playlist service strips (admin/reseller direct `SubscriptionSubrows` renders with download after copy and before regenerate/delete, ungated live for view-only and capability-disabled hint; client `ClientServiceStrips` enabled/disabled states and read-only MAG; no separate Playlist column or expiry-cell download), the versioned `.v4` width storage keys (legacy `.v3`/`.v2`/pre-column saved widths ignored and defaults restored), the preferred-server and enforced provider-lock blocks with the first-resolved hint, no country/STB fields and no old owner-provider wording (`IsStbLock` is deferred to P4 and not exposed), and `clientDashboard.title` is asserted as "Home"/"Главная" while the admin/reseller headings stay "Dashboard". `ClientSubscriptionDetail`, `ClientSubscriptionUpdate`, `ClientServerOption`, capability/editing types and every response DTO are pinned to exact allowlists; the API tail allows exactly the `/client/subscriptions/{id}` PATCH, the `/client/subscriptions/playlist-id` POST and the `/client/servers/options` read, `useGenerateClientPlaylistId` and `useUpdateClientSubscription` are the only client mutation exports, and every other client UI/feature file is still scanned read-only against manual playlist input, country/STB locks and admin/reseller paths. The pure `clientSubscriptionEdit.ts` body builder and capability/validation helpers, including preferred-server set/clear and provider-lock body mapping, are covered by Vitest (`tests/features/subscriptions/clientSubscriptionEdit.test.ts`).

Two things it had to get right, both of which produced a false failure before being fixed:

- **React escapes `'` as `&#x27;`** even in text content, so "Don't" reaches the DOM escaped. Comparing rendered HTML against the source string fails on a correct page; the script decodes entities before matching.
- **The script is `.jsx`, not `.mjs`,** because `eslint.config.js` enables `jsx` for `**/*.{js,jsx}` only and `npm run lint` would otherwise reject its own JSX.

And one that produced a false **hang**: `main()` ends with an explicit `process.exit(failed === 0 ? 0 : 1)`, and that is load-bearing rather than tidy. Every query the pages create keeps its garbage-collection timer alive — TanStack Query's default `gcTime` is five minutes — and `renderToStaticMarkup` never unmounts anything, so nothing ever cancels those timers. Without the exit the probe prints its full verdict and then sits through the whole five minutes before the process dies, which reads as a hang (and did: the probe "hung" for a day before this was traced with `process.getActiveResourcesInfo()` to a lone `Timeout`).

### A browser check with Playwright, and a screenshot

`probe:render` proves the markup renders; it cannot see layout. A change that adds or moves a
**page, table, form, toolbar control or any other visible element** is therefore opened once in a
real browser through Playwright and captured as a screenshot, and the screenshot is read for
obvious defects: a missing or zero-width page title, controls overlapping or leaving the
viewport, a heading wrapped to a letter, an empty card head, a filter control in the wrong row, a
form field sharing its row with another, duplicated or explanatory text the rule forbids (see
[ui-rules.md](ui-rules.md)), and text in the wrong language.

- The browser runner is **not** a dependency of this package. Use the Playwright automation the
  agent has (its `playwright`/`browser` tools) against the running dev server; adding
  `@playwright/test` or another runner to `package.json` needs the owner's explicit approval.
- The screenshot is **in addition to** `probe:render`, `probe:i18n` and `probe:paths` — those
  stay the committed, CI-run checks and this one never replaces them.
- Captures go under `.tmp-runtime/` (gitignored) and are named in the report by path; they are
  not committed.
- If the automation is unavailable, the report says so and records the manual fallback. A
  missing check is a stated gap, not a silent pass.

### A throwaway account for a check that needs a sign-in

Do not go looking for the seeded administrator's password, and do not guess an existing one.
When a browser check needs a signed-in visitor, create a temporary account **directly in
PostgreSQL**, in the base group of the role the screen needs, and delete it when the check ends —
on success, on failure, and before reporting either.

The three base groups are fixed identifiers (`Fluxy.Core/Users/Utils/BaseUserGroups.cs`), so no
lookup is needed:

| Role | Base group id |
| --- | --- |
| Client | `00000000-0000-0000-0000-000000000001` |
| Reseller | `00000000-0000-0000-0000-000000000002` |
| Admin | `00000000-0000-0000-0000-000000000003` |

The password column holds a BCrypt hash, so the check needs one. Generate it with the same
library the application verifies with — the package is already in the local NuGet cache, and
loading the assembly directly means no restore and no network. An `.fsx` script is the simplest
way to load it (piping into `dotnet fsi` does not reliably pick the `#r` up):

```powershell
$dll = "$env:USERPROFILE\.nuget\packages\bcrypt.net-next\4.2.0\lib\net10.0\BCrypt-Net-Next.dll"
$fsx = Join-Path $env:TEMP 'fluxy-hash.fsx'
@"
#r @"$dll"
printfn "%s" (BCrypt.Net.BCrypt.HashPassword("probe-pass"))
"@ | Set-Content -Path $fsx -Encoding UTF8
dotnet fsi $fsx
Remove-Item $fsx
```

Then insert, use and delete (compose publishes postgres on 5432, and the socket inside the
container is `trust`, so `docker exec` needs no password):

```powershell
# hash = the line fsi printed; keep the $ of the salt fragment inside single quotes in SQL
docker exec -i postgres psql -U fluxy -d fluxy -c "
insert into users (id, username, email, password_hash, status, registered_at,
                   created_at, updated_at, group_id, geo_protection_enabled, bind_session_to_ip, credits)
values ('11111111-1111-1111-1111-111111111111', 'probe_temp', 'probe_temp@localhost',
        '<hash>', 1, now(), now(), now(),
        '00000000-0000-0000-0000-000000000003', false, false, 0);"

# ... run the Playwright check as probe_temp / probe-pass ...

docker exec -i postgres psql -U fluxy -d fluxy -c "
delete from users where id = '11111111-1111-1111-1111-111111111111';"
```

Signing in through a browser is the normal path; the signed-in shell then opens the address the
check needs directly. The antiforgery pair is the part that is easy to get wrong: mint with
`GET /auth/csrf`, then send the returned value as **`X-CSRF-Token`** (the name `csrfHeader`
uses; `X-XSRF-TOKEN` gets `csrf_invalid` on an otherwise perfect request). A Playwright context
needs `ignoreHTTPSErrors: true` for the dev server's self-signed certificate, and the sign-in
form's inputs carry `id="username"` and `id="password"`:

```js
const ctx = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1600, height: 1100 } })
const p = await ctx.newPage()
await p.goto('https://localhost:5173/admin/login', { waitUntil: 'networkidle' })
await p.locator('#username').fill('probe_temp')
await p.locator('#password').fill('probe-pass')
await p.getByRole('button', { name: 'Войти' }).click()   // 'Sign in' on the EN locale
await p.waitForURL(/\/admin\//)
```

Rules that make this safe and repeatable:

- **Always delete the row**, including when the check fails. Everything that references an
  account cascades or detaches by design: `refresh_tokens`, `pending_changes`,
  `user_login_guard_rules` and the account's own `subscriptions` rows cascade, while a
  subscription the account created as a reseller keeps its row with `reseller_id` set to null.
  A throwaway account therefore leaves nothing behind, but do not let one create content the
  check does not need — the cleanup is a delete of the account, not of the whole database.
- **Pick the narrowest role that can open the screen.** A client area does not need an
  administrator, and an administrator's group grants every permission — a permission refusal
  cannot be observed through it.
- **Do not create a group for the check.** The three base groups already exist and are
  reconciled by the startup seeder; an extra group is a row somebody has to remember to remove.
- The sign-in itself spends one of the five per-15-minute permits of its role and address. A
  `429` is the throttle working, not a defect in the page — the key is
  `fluxy:throttle:login:<Role>:<address>` (`fluxy:throttle:login:Admin:::1` on loopback, with
  the role spelled as the enum member). The application's redis user may `DEL` a key but may not
  run `KEYS`, so name the key you mean:
  `docker exec redis redis-cli --user fluxy -a <password> DEL fluxy:throttle:login:Admin:::1`.
  Wait out the window rather than reporting a failure.

All five guest pages have a footer, and what each one carries is a fact about the app rather than an oversight. `ClientLoginPage` and `RegisterPage` carry the cross-link between registration and sign-in; `ResellerLoginPage` and `AdminLoginPage` were extended to offer the password-reset link (they had no footer at all before that, which is what an earlier version of this note recorded); `ForgotPasswordPage` carries "back to sign in" in all three of its states. `probe-render.jsx` asserts `hasFooter: true` for all five, so a `footer` prop that silently renders nothing fails there — that is the check, and asserting a footer *absent* on any of them would now be the wrong expectation.


## P4 portal proxy checks

`npm run probe:paths` now also asserts the P4 plumbing invariants in `vite.config.js` and
`scripts/vite-proxy-core.mjs`: `/portal` is in `backendPaths` and `PLAIN_PASS_THROUGH_PATHS`,
`/c` is a dedicated proxy entry with `target` and no `bypass`, `/c` is not in `backendPaths` or
`PUBLIC_PREFIX_ALLOWLIST`, and the API prefix audit still passes. `tests/scripts/viteProxyCore.test.ts`
pins `/portal` pass-through, the `/c` exclusion/dedicated-entry helpers without reading the
filesystem, and the public-prefix backend-authority proxy rule (`changeOrigin: true` plus the
target scheme in `X-Forwarded-Proto` for `PUBLIC_PREFIX_ALLOWLIST` and `/c`; `/auth`, `/admin`,
`/reseller`, `/client` keep the frontend Host and `https` marker).

## P5 browser player checks

`npm run probe:render` now also covers the online player: imports and renders
`src/pages/{admin,reseller,client}/PlayerPage.tsx` in their loading state under a memory router
and asserts the visible `page-card` title (`Online player`), the subscription picker, channel
pane, video stage (`<video>`), EPG pane and archive panel without a raw key or an effect running
(so Node never loads hls.js). It pins the rail order `dashboard, player, ...` in all three
Overview groups, the three `/area/player` routes resolving inside their guarded area, the player
locale keys in both bundles, and that hls.js is type-imported at module scope and dynamically
imported only from the `VideoStage` playback effect. The admin streams checks now seed two rows
(Running/Stopped) and assert five row actions, the enabled Open player icon on Running, the
disabled one on Stopped, and unchanged column widths/totals; the reseller and client video-streams
renders assert the toolbar Open player button with unchanged widths and no other content page
carrying it. It also checks that uppercase UUID player URL parameters parse and write as
lowercase canonical values.

`npm run probe:paths` reports `/player_api` as a used proxied prefix: the audit's first-segment
parser accepts underscores (a `/player_api/...` path is one prefix, not `/player`), so the new
`src/features/player/api.ts` agrees with `backendPaths` without adding any proxy entry; `/live`
and `/timeshift` stay proxied and allowlisted. Browser verification of the player uses the
Playwright recipe above with throwaway accounts, screenshots under `.tmp-runtime/`, and reports
real decoded live/archive media honestly when no real HLS/TS fixture or FFmpeg 9.1 is available.
