> Part of the FluxyBackend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

## The reseller subscriptions API: `reseller/subscriptions`

The reseller sells, renews and inspects **its own** subscriptions: the rows it issued, priced
against its own balance, narrowed to itself by construction. A subscription is issued to the
reseller itself or to a `Client`-role account by typed username, under a **mandatory** tariff plan
that owns everything the plan decides; the reseller may edit only the fields a plan does not own,
and it reads the plans it may sell and the connections under its own rows. The area is a
role-gated `reseller/*` surface beside [the dashboard](reseller-dashboard.md) and [the two
journals](reseller-logs.md).

| Endpoint | Auth | Query / body | Answer |
| --- | --- | --- | --- |
| `GET /reseller/subscriptions` | Reseller role only (no permission requirement) | `page`, `pageSize`, `search` (playlist id or either MAC), `status` (`active` \| `trial` \| `blocked` \| `expired`), `ownerId`, `sortBy` (`createdAt` \| `expireAt`), `sortOrder` (`asc` \| `desc`) | `{ items: [{ id, userId, username, ownerBlocked, tariffPlanId, tariffPlanName, tariffPlanDurationValue, tariffPlanDurationUnit, tariffPlanCost, createdAt, expireAt, isTrial, status, maxConnections, activeConnectionCount, playlistId, magMac, enigma2Mac, supportsPlaylist, supportsMag, supportsEnigma2, outputFormats }], total, page, pageSize }`, `Cache-Control: no-store` |
| `GET /reseller/subscriptions/{id}` | Reseller only | — | the detail below, or `404 subscription_not_found`; `no-store` |
| `GET /reseller/subscriptions/owners` | Reseller only | — | distinct `[{ id, username }]` of the owners of the caller's own rows; `no-store` |
| `GET /reseller/subscriptions/owners/lookup` | Reseller only | `username` | `{ found, userId?, username?, role? }`; every miss is `{ found: false }`; `no-store` |
| `POST /reseller/subscriptions` | Reseller + CSRF | `ownerUsername`, `tariffPlanId` (required), `playlistId?`, `magMac?`, `enigma2Mac?`, `ipWhitelist?`, `userAgentWhitelist?`, `preferredServerId?` | `201 subscription_created` + `Location: /reseller/subscriptions/{id}`; `402 insufficient_credits`; `409 subscription_already_exists` |
| `PATCH /reseller/subscriptions/{id}` | Reseller + CSRF | only `playlistId`, `magMac`, `enigma2Mac`, `ipWhitelist`, `userAgentWhitelist`, `preferredServerId`, `clearPreferredServer` | `200 subscription_updated`; a sent plan/owner field is `400 validation_failed` naming it; `409` on a duplicate; `404` on a foreign row |
| `POST /reseller/subscriptions/{id}/prolong` | Reseller + CSRF | — | `200 subscription_prolonged`; `400` keyed `tariffPlanId` without a plan; `402 insufficient_credits`; `404` |
| `POST /reseller/subscriptions/{id}/reset-connections` | Reseller + CSRF, role-only, row `ResellerId == subject` | — | `200 { code: "connections_reset", message, resetCount }`; cancels in-process relays and stamps `ended_at` on every live row of the own subscription; `404 subscription_not_found` for foreign/missing; idempotent; no-store |
| `POST /reseller/subscriptions/playlist-id` | Reseller + CSRF | — | `200 { playlistId }`, a fresh 32-hex id, writes nothing |
| `POST /reseller/subscriptions/bulk` | Reseller + CSRF | `action`, `ids` (1..1000 uuids, duplicates collapse), `serverId?` | `200 subscriptions_bulk_completed`, one entry per identifier |
| `GET /reseller/tariff-plans` | Reseller only | `page`, `pageSize`, `search`, `ownerId?`, `sortBy` (`name` \| `cost` \| `createdAt`), `sortOrder` | `{ items: [plan row with cost], total, page, pageSize }`; `404 owner_not_found` for an `ownerId` this reseller cannot resolve; `no-store` |
| `GET /reseller/tariff-plans/{id}` | Reseller only | — | one plan in full for the form's summary, `404 tariff_plan_not_found`; `no-store` |
| `GET /reseller/servers/options` | Reseller only | — | bare `[{ id, name, timeshiftOnly }]` for the preferred-server picker; `no-store` |
| `GET /reseller/connection-logs` | Reseller only | `page`, `pageSize`, `search`, `kind` (`video` \| `audio` \| `vod` \| `series` \| `timeshift`, default `video`), `state` (default `all`), `subscriptionId`, `ownerId`, `streamId`, `serverId`, `ip`, `country`, `isp`, `userAgent`, `startedFrom`, `startedTo`, `sortBy` (`startedAt` \| `endedAt`), `sortOrder` | the existing page shape, forced to the caller's own subscriptions; `no-store` |

The subscription detail is `{ id, userId, username, playlistId, expireAt, tariffPlanId,
tariffPlanName, preferredServerId, preferredServerName, status, maxConnections, isRestreamer,
ipWhitelist, userAgentWhitelist, isIspLock, isCountryLock, isTrial, outputFormats, magMac,
isStbLock, enigma2Mac, bouquetIds, createdAt, derived }`, where `derived` is the plan's read-only
answer `{ maxConnections, isRestreamer, outputFormats, isStbLock, isCountryLock, isTrial,
supportsPlaylist, supportsMag, supportsEnigma2, bouquetIds }` or `null` when no plan is attached.

The bulk answer is `{ code: "subscriptions_bulk_completed", message: "<succeeded> of <total>
subscriptions changed.", succeeded, failed, items: [{ id, ok, code, message, errors,
creditsCharged }] }`. The item declares `warnings` alongside `errors` for symmetry with the admin
report, but no reseller action produces one today, so it is always absent; `creditsCharged` is the
number a `prolong` row paid (`0` for every other action and for a zero-cost plan).

| Case | Answer |
| --- | --- |
| No valid token | `401 auth_required` through the shared `{ code, message }` envelope |
| A client or admin session (the class-level role gate) | `403 auth_role_changed` |
| The token has no subject | `401 auth_required` through `ApiResults.Anonymous()` |
| A broken query or body field (`page`, `pageSize`, `search`, `status`, `ownerId`, `sortBy`, `sortOrder`, `tariffPlanId`, `preferredServerId`, `ids`, an unknown action) | `400 validation_failed`, keyed by the field's camelCase name |
| A missing antiforgery pair on a write | `400 csrf_invalid` |
| A subscription that does not exist **or** belongs to another reseller | `404 subscription_not_found` (the two are indistinguishable) |
| A balance below the plan's cost | `402 insufficient_credits`, nothing written |
| Another subscription already holds the playlist id or MAC | `409 subscription_already_exists`, keyed by the field |
| An `ownerId` on the plans read that this reseller cannot resolve | `404 owner_not_found` |
| A method a read-only surface does not declare | `405 method_not_allowed` through the status-page envelope |
| `PUT`/`DELETE /reseller/subscriptions/{id}` | `404 subscription_not_found` — the operation does not exist on the resource |
| Everything else | `200` (or `201` on create) with the answer, `Cache-Control: no-store` on every read |

### The gate is the role alone, with no permission requirement

Every controller in `Controllers/Reseller/` carries
`[Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]`. `ResellerPolicy`
(`"ResellerOnly"`) is `RequireAuthenticatedUser()` plus one
`RoleRequirement(UserRole.Reseller)` and nothing else.

A permission requirement is deliberately **absent**, and the reason is structural: the base
`Reseller` group holds **no permission at all**. `UserPermissionCatalog` assigns every member of
the catalog to `UserRole.Admin`, so a policy that stacked, say, `viewSubscriptions` on the role
would refuse the screen to its **only** legitimate caller. The role is the whole grant, exactly as
it is for [the dashboard](reseller-dashboard.md) and [the journals](reseller-logs.md).

No new `UserPermission` member, no catalog entry, no permission migration and no frontend
permission mirror. The admin policies are not loosened: they each stack a permission on an `Admin`
role requirement, so a reseller is refused by every `admin/subscriptions`, `admin/tariff-plans`,
`admin/connection-logs` and `admin/servers/options` route exactly as before (`403
auth_role_changed`).

### The subject comes from the token, and the row is narrowed to it — 404, never 403

Every action reads the caller with `User.UserId()` off the JWT `sub` claim. No route takes a
reseller identifier, and a `creatorId` or `resellerId` in a query is **not a parameter** and is
ignored rather than obeyed — there is no issuer id to name and no oracle for another account's
rows.

Ownership is then narrowed **per row, in the service, for every verb and every bulk id** through
one method:

```
RequireOwnedAsync(subject, subscriptionId, ct) -> SubscriptionDetail
    // null                       -> 404 subscription_not_found
    // detail.ResellerId != subject -> the same 404
```

A row that belongs to another reseller answers the **same** `404 subscription_not_found` as a row
that does not exist, so the endpoint is not an oracle for "does subscription X exist". The list
forces `reseller_id = subject` into the repository predicate, so `total` counts only the caller's
rows; an `ownerId` can only narrow within that set and can never widen it. The owners read is the
same predicate joined to `users` — the distinct owners of the caller's own rows, never another
reseller's.

A foreign id inside a bulk selection is **not** a whole-request `404`: that row's entry carries
`subscription_not_found` and the rest of the run continues (see the bulk section).

### Owner resolution: a typed username, found only for the caller itself or a Client

`GET /reseller/subscriptions/owners/lookup?username=` answers `{ found, userId?, username?,
role? }`. `found` is true **only** when the account is the caller itself or an account whose role
is `Client`. An `Admin`, another `Reseller` and an unknown name all answer `{ found: false }` with
the same status and the same shape — no identifier, no name, no role — so the endpoint is not an
existence oracle for accounts the caller may not sell to.

The rule is the role, not a relation: any `Client`-role account may be sold to, blocked or not
(blocking is a status, not a fact about who owns a subscription). Resolution lives in
`ResellerSubscriptionRules.ResolveOwner` / `CanBeOwnedBy`, so the lookup and the create share one
implementation.

The lookup only drives the form's found / not-found state. **The create re-resolves
`ownerUsername` and that is the authority** — a stale found state in the browser cannot create a
subscription for an account the rule refuses.

### The plan is mandatory, availability follows the owner, and the plan list can be owner-scoped

`tariffPlanId` is **required** on a reseller create. Absent, blank or malformed is
`validation_failed` keyed `tariffPlanId` before the service is asked anything. A plan that does not
exist is the same refusal under the same field, and a plan whose `tariff_plan_user_groups` do not
include the **resolved owner's** group is refused under `tariffPlanId` too
(`SubscriptionRules.IsAvailableToOwner` — the same predicate the admin create uses, not a second
copy).

`GET /reseller/tariff-plans` is read-only and scoped:

- without `ownerId`, the answer is the plans available to the **caller's own group(s)**;
- with `ownerId`, it is the plans available to that **resolved owner's** group — resolution is the
  same self-or-`Client` rule, so an admin, another reseller or an unknown id answers
  `404 owner_not_found`;
- every row carries `cost` and the plan's **bouquet names** (additive beside the existing
  `bouquetCount`), ordered by the bouquets' own position; the detail read carries the same names
  beside `bouquetIds`, so the form's summary can list them rather than their count.

The group predicate is translated into SQL over `tariff_plan_user_groups` through the
`availableToGroupId` parameter the plan page read gained; there is no second filter. The
`GET /reseller/tariff-plans/{id}` read is what the form's summary draws: it answers the identified
plan (and `404 tariff_plan_not_found` when none does) — it is not re-scoped by group, because the
form asks it only about a plan it already holds or one the owner-scoped list just offered.

### The resolved owner and plan are immutable; every plan-owned field is derived

The owner is fixed at creation and the plan cannot be reassigned.

- **Create** names `ownerUsername` and `tariffPlanId`; the issuer is stamped from the session and
  never from the body. Every plan-owned field is derived with `SubscriptionRules.Derive`:
  `expireAt`, `maxConnections`, `isRestreamer`, `outputFormats`, `isStbLock`, `isCountryLock`,
  `isTrial` and the services the plan supports. `isIspLock` has no plan counterpart and is stored
  `false`. The create contract declares none of those fields, so a body that sends one (`expireAt`,
  `maxConnections`, `isTrial`, …) is ignored by model binding rather than obeyed. A service the
  plan does not support is cleared on creation, and a plan whose services leave no playlist, MAG or
  Enigma2 at all is refused under those three fields. A trial plan is also refused while the
  installation's trials switch is off, keyed `isTrial`.
- **PATCH** reaches only `playlistId`, `magMac`, `enigma2Mac`, `ipWhitelist`,
  `userAgentWhitelist`, `preferredServerId` and `clearPreferredServer`; absent means "keep", an
  empty string clears a playlist/MAC, `[]` clears a whitelist, and `clearPreferredServer` nulls the
  server reference.
- The patch request **declares** the fields the reseller may not set, all nullable, so a body that
  *sends* one is refused **by its camelCase name** instead of being silently dropped:
  `tariffPlanId`, `clearTariffPlan`, `expireAt`, `maxConnections`, `clearMaxConnections`,
  `outputFormats`, `bouquetIds`, `isRestreamer`, `isStbLock`, `isCountryLock`, `isTrial`,
  `isIspLock`, `resellerId`, `ownerId`, `ownerUsername`. The two owner fields answer the
  owner-immutable sentence; the rest answer the plan-owned sentence.
- That transport refusal runs **before** the service is asked, so a foreign row carrying a sent
  forbidden field answers `400` naming the field. Every field the contract allows reaches the
  service, which checks ownership first and answers `404` for a foreign row before judging any of
  them.

There is no delete, no owner transfer and no plan change: the patch command has no member for any
of them, so the absence of a route is the fence rather than a hidden button.

### Credits are spent inside one transaction: a conditional decrement and one ledger line

The price is `TariffPlan.Cost`, read from the same plan projection that answers availability and
duration (`SubscriptionPlanContext.Cost`) — no second plan lookup. A charged create or prolong is
one atomic unit, run through `IUnitOfWork.ExecuteInTransactionAsync`:

1. `IUserRepository.TryDecrementCreditsAsync(subject, cost)` runs a **conditional** update —
   `UPDATE users SET credits = credits - @cost WHERE id = @subject AND credits >= @cost` through
   `ExecuteUpdateAsync` — and returns the affected-row count.
2. `0` rows means the balance cannot pay: the service answers `402 insufficient_credits` and the
   transaction rolls back, so nothing is staged and nothing is written.
3. Otherwise the subscription write is staged, and exactly one `credit_logs` row is added with
   `reseller_id = subject`, `issued_by_id = null`, `amount = -cost` and the description from
   `CreditLogDescriptions.SubscriptionIssued(planName, cost, ownerUsername)` (or
   `SubscriptionProlonged(...)` on a renewal). Then the single `SaveChangesAsync` and the commit.
4. A charged write that did not land after the decrement (the row vanished between the gate and the
   write) throws out of the transaction, so the money is not kept without the subscription.

A **zero-cost** plan charges nothing and writes no ledger row — a `0` line would be noise — but
the subscription is still created. Issuing to the caller's **own** account charges the same
balance; the create path does not special-case `subject == owner`.

Why conditional and why a transaction: there is no concurrency token, so a read-then-write
`SetCreditsAsync` overdraws under two parallel creates against a balance of one; the `WHERE`
predicate makes the database decide. `ExecuteUpdateAsync` is immediate and is not rolled back by
the unit of work, so the decrement, the insert and the ledger line must share one transaction — a
failed insert (a duplicate playlist id, say) rolls the money back with everything else.

`402 Payment Required` with `insufficient_credits` is a **recorded departure**: the request is
well-formed and the refusal is about the account's balance, not a malformed field, so a client can
branch on "top up and retry" without parsing a field error. It belongs to the
`validation_failed`/`subscription_*` family and is listed under departures below.

### Prolong is the same charge on the same rule

`POST /reseller/subscriptions/{id}/prolong` resolves ownership first (`404` for a foreign row), then
refuses a row with no plan under `tariffPlanId`, then computes
`SubscriptionRules.ProlongedExpiry(now, currentExpiry, plan)` — `max(now, current expiry) + plan
duration`, so remaining time is kept and an expired row is revived from now — stages the new expiry
and runs the same decrement + write + ledger unit as create. **The row is re-read inside the
transaction** (the `ChargeAndWriteAsync` write delegate calls `FindForUpdateAsync`, which a
pre-transaction read would replace) because a read taken before the transaction lets two charged
prolongations both compute the next expiry from the same stored value: the conditional decrement takes
the balance row's lock, so the second caller's read runs after the first commit and sees the expiry
that charge wrote, and each charge buys exactly one extension. Bulk `prolong` calls the same per-row
path in a loop, so a selection has one charge and one verdict per row.

### The bulk allowlist is exactly six actions, answered per row

`POST /reseller/subscriptions/bulk` carries `action`, `ids` and `serverId?`, and allows exactly:

`prolong`, `change-server`, `clear-server`, `delete-playlist`, `delete-mag`, `delete-enigma2`.

`change-tariff`, `change-creator`, `delete` and `block-owner` are **refused by name** with
`400 validation_failed` under `action`, before any row is read — a client that sent one asked for a
real operation it may not run, and the answer says so rather than pretending the word was a typo.
The body is validated first: 1..1000 identifiers (`SubscriptionBulkLimits.MaxItems`, one page),
duplicates collapse, a malformed id is refused under `ids`, and `change-server` without a server is
refused under `serverId`.

Every identifier is then ownership-checked through the single-row path, and the answer is
`200` partial success with one entry per identifier: the code each addressed endpoint would give,
plus `creditsCharged`. A row the caller cannot pay for is `insufficient_credits` **in that entry**;
a foreign id is `subscription_not_found` **in that entry**; the rest continue. Clearing an
already-empty playlist or MAC succeeds as a no-op. The reseller item is its own shape rather than
the admin one because an admin row never spends credit and the admin `SubscriptionAction` must not
grow an `InsufficientCredits` member.

### Read-only is the absence of a routing method, and the status page is the fence

`ResellerTariffPlansController`, `ResellerServersController` and `ResellerConnectionLogsController`
declare only the reads they own and nothing else:

| Surface | Declared | Everything else |
| --- | --- | --- |
| `reseller/tariff-plans` and `/{id}` | `GET` | `POST`/`PUT`/`PATCH`/`DELETE` → `405 method_not_allowed` |
| `reseller/servers` | `GET options` | `POST`/`PUT`/`PATCH`/`DELETE` on the collection or on `options` → `405` |
| `reseller/connection-logs` | `GET` (collection) | any other method on the collection → `405`; **every** method on `{id}`, `GET` included, → `405` (there is no per-row read) |
| `reseller/subscriptions/bulk` | `POST` | `GET`/`PUT`/`PATCH`/`DELETE` → `405` |

There is no plan write, no server write, no clear-all and no capture on these routes because there
is no route to have them; a disabled button would be a button the server would honour if typed.
The connection log's read forces `subscriptions.reseller_id = subject` into the existing paged read
— the join the dashboard's live count already uses — so both the page and its `total` describe only
connections under the caller's subscriptions. The `{id}` fence on the connection log answers `405`
for **every** method, including `GET`, because that resource has no per-row read.

`ResellerSubscriptionsController` is the one exception to the `405` shape, and deliberately:
`PUT`/`DELETE /reseller/subscriptions/{id}` are answered by a fence action with `404
subscription_not_found` — deleting or replacing a subscription is not a capability this surface
has, and a `{id}` that is not one of the caller's rows should not learn that it exists. Nothing in
that fence reads the identifier or the body.

### The additive `tariffPlanCost` on the list row

The prolong confirmation must name the projected date **and** the credit it charges, so
`SubscriptionListItem` gained `int? TariffPlanCost`, filled from the same anonymous projection that
already answers the plan's duration. `AdminSubscriptionItemResponse` carries the same additive
field (the admin page renders nothing from it), and the reseller row answers `tariffPlanCost` so
the dialog costs no request. Both are projections only: no schema change, no migration.

### The departures, recorded

- **`402 Payment Required` for `insufficient_credits`** — the request is well-formed and the
  refusal is the balance; see the credit section above.
- **`POST /reseller/subscriptions/playlist-id` mints a value rather than writing a resource.** The
  same recorded departure as `POST /admin/subscriptions/playlist-id`: the form has to show the
  identifier it is about to store and may regenerate it before saving. There is no noun to `GET` —
  the identifier does not exist until the save stores it — and a `GET` that minted one would be a
  cacheable request with a different answer every time.
- **The read-only fences are `405` responses, not hidden controls** — a method the surface does not
  declare is answered through `UseFluxyStatusCodePages()`, the `admin/stream-problems` and
  `admin/mag-events` fence restated. The subscription resource's `PUT`/`DELETE {id}` answers `404`
  instead, for the reason in the section above.

`POST /reseller/subscriptions/{id}/prolong` is a state transition with rules of its own — it reads
the current expiry, keeps the remainder, refuses a plan-less row and charges the caller — and is
the same shape the admin prolongation records; a `PATCH` would make the caller compute the new
date.

## Layering

| Layer | Files |
| --- | --- |
| Core enums | `Fluxy.Core/Subscriptions/Enums/ResellerSubscriptionAction.cs`, `ResellerBulkAction.cs` |
| Core commands | `Fluxy.Core/Subscriptions/Commands/NewResellerSubscription.cs`, `ResellerSubscriptionPatch.cs`, `ResellerBulkSubscriptionOperation.cs` |
| Core outcomes | `Fluxy.Core/Subscriptions/Outcomes/ResellerSubscriptionOutcome.cs`, `BulkResellerSubscriptionOutcome.cs`, `BulkResellerSubscriptionItemResult.cs` |
| Core rows | `Fluxy.Core/Subscriptions/Rows/SubscriptionOwnerRow.cs`, `OwnerResolution.cs`, `ResellerOwnerScope.cs`; `SubscriptionPlanContext` gains `Cost` |
| Core interfaces | `Fluxy.Core/Subscriptions/Interfaces/IResellerSubscriptionService.cs`, `IResellerSubscriptionBulkService.cs` |
| Core contracts changed (additive, null-defaulted) | `IUserRepository.TryDecrementCreditsAsync`, `IUnitOfWork.ExecuteInTransactionAsync`, `ISubscriptionRepository.ReadOwnersAsync`, `ITariffPlanService`/`ITariffPlanRepository` `availableToGroupId`, `IConnectionLogService`/`IConnectionLogRepository` `resellerId`, `SubscriptionListItem.TariffPlanCost`, `CreditLogDescriptions.SubscriptionIssued`/`SubscriptionProlonged` |
| Application | `Fluxy.Application/Subscriptions/Services/ResellerSubscriptionService.cs`, `ResellerSubscriptionBulkService.cs`; `Subscriptions/Utils/ResellerSubscriptionRules.cs` |
| DataAccess | `UserRepository` (the conditional decrement), `Infrastructure/UnitOfWork` (the transaction seam), `SubscriptionRepository` (`ReadOwnersAsync`, `TariffPlanCost`, the plan/connection-log parameters), `TariffPlanRepository` (`availableToGroupId`), `ConnectionLogRepository` (`resellerId`) |
| API contracts | `Fluxy.API/Contracts/ResellerSubscriptions/*`; `Contracts/Subscriptions/AdminSubscriptionResponses.cs` gains `tariffPlanCost` |
| API controllers | `Controllers/Reseller/ResellerSubscriptionsController.cs`, `ResellerSubscriptionsBulkController.cs`, `ResellerTariffPlansController.cs`, `ResellerServersController.cs`, `ResellerConnectionLogsController.cs`; `Controllers/Support/ResellerSubscriptionTextParser.cs` |
| Integration tests | `tests/Fluxy.IntegrationTests/Reseller/ResellerSubscriptionsTests.cs` |
| Unit tests | `tests/Fluxy.UnitTests/Subscriptions/ResellerSubscriptionRulesTests.cs`, `Users/CreditLogDescriptionsTests.cs` |

Application names no EF type: the decrement is a repository intent, the transaction is
`IUnitOfWork`, and the SQL shape stays in DataAccess. The only schema-shaped question is a
projection (`TariffPlanCost`, `availableToGroupId`, `resellerId`), so `dotnet ef migrations
has-pending-model-changes` has nothing to report — a diff there would be a bug.

## Tests that pin it

`ResellerSubscriptionsTests` (twenty-six facts) drives the real pipeline and asserts: a create for
self under a plan that owns the row; self and a `Client` resolving while an admin and another
reseller resolve to an identical not-found; the missing and unavailable plan refused under
`tariffPlanId`; a charged create moving the balance and writing one ledger line with a null issuer;
a zero-cost plan charging nothing and writing no line; `402 insufficient_credits` writing nothing;
a failed insert rolling the decrement back; a prolong extending an active row from its end and
reviving an expired one; a foreign row answering `subscription_not_found` on detail, patch and
prolong; a sent plan/owner field refused by name; a patch writing only the allowed fields; a second
reseller never seeing the first's rows with `ownerId` unable to widen; the four admin-only bulk
actions refused by name; a mixed bulk selection reporting per-row charge, `insufficient_credits` and
`subscription_not_found`; a clear on an already-empty field succeeding; the scoped plan read with
cost and `owner_not_found`; the connection log scoped to the caller's own subscriptions; the server
picker answering while the admin options still refuse; two parallel creates unable to overdraw; two
parallel prolongs of one row leaving exactly two extensions and two charges; an administrator and
another reseller refused as an owner on the create path with nothing written and nothing charged; the
read-only surfaces answering `405` to every write; the playlist generator minting an unused id and
requiring CSRF; and every admin surface still refusing a reseller. `ResellerSubscriptionRulesTests`
pins the owner matrix, the patch allow/refuse table, the six-action allowlist, the four refusals and
the 1..1000 bound without a host.

This documentation pass read the controllers, services, contracts and those tests; it did not
execute the build or the suites.


## P4 note

`Subscription.StbDeviceId` is admin-API-only in P4. Reseller create/patch/list/detail contracts
and permissions are unchanged and never expose or edit `stbDeviceId`; `AddPortalState` adds only
the nullable column, two portal tables and indexes.
