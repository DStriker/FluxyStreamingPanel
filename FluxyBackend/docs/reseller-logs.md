> Part of the FluxyBackend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

## The reseller logs: `reseller/credit-logs` and `reseller/user-logs`

Two reads that let a reseller see its own history: the credit ledger of its balance and the audit
log of what its account did. Both are the admin logs narrowed to the subject of the presented token,
and nothing else — the reseller's clients' events are out of scope, and its own balance movements
are read from the existing tables rather than a new one.

| Endpoint | Auth | Query | Answer |
| --- | --- | --- | --- |
| `GET /reseller/credit-logs` | Reseller role only (no permission requirement) | `page`, `pageSize`, `search`, `dateFrom`, `dateTo`, `sortBy` (`createdAt` \| `amount`), `sortOrder` (`asc` \| `desc`) | `{ items: [{ id, amount, description, createdAt }], total, page, pageSize }`, `Cache-Control: no-store` |
| `GET /reseller/user-logs` | Reseller role only (no permission requirement) | `page`, `pageSize`, `search`, repeated `recordTypes`, `dateFrom`, `dateTo`, `sortBy` (`createdAt` \| `recordType`), `sortOrder` (`asc` \| `desc`) | `{ items: [{ id, recordType, isSuccess, description, ip, isp, countryCode, createdAt }], total, page, pageSize }`, `Cache-Control: no-store` |

| Case | Answer |
| --- | --- |
| No valid token | `401 auth_required` through the shared `{ code, message }` envelope |
| A client or admin session (the class-level role gate) | `403 auth_role_changed` |
| The token has no subject | `401 auth_required` through `ApiResults.Anonymous()` |
| A broken query parameter (`page`, `pageSize`, `search`, `dateFrom`, `dateTo`, `sortBy`, `sortOrder`, `recordTypes`) | `400 validation_failed`, keyed by the parameter's own name |
| Any method other than `GET` on the collection | `405 method_not_allowed` through the status-page envelope |
| Everything else | `200` with the page, `Cache-Control: no-store` |

### The gate is the role alone, with no permission requirement

Both controllers carry `[Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]`, and
`ResellerPolicy` (`"ResellerOnly"`) is `RequireAuthenticatedUser()` plus one
`RoleRequirement(UserRole.Reseller)`. Nothing else.

A permission requirement is deliberately **absent**, and the reason is structural rather than a
preference: the base `Reseller` group holds **no permission at all**. `UserPermissionCatalog`
assigns every member of the catalog to `UserRole.Admin`, so a policy that stacked any permission on
the role would refuse the screen to its **only** legitimate caller — an endpoint nobody can reach.
The role is the whole grant here, exactly as it is for [the dashboard](reseller-dashboard.md).

No new `UserPermission` member, no catalog entry, no permission migration and no frontend
permission mirror. There is no `edit` counterpart: neither journal is written by an operator, so
there is nothing on these routes to gate for a write.

### The subject comes from the token, and the route takes no identifier

Both reads are always "my history". The reseller is read with `User.UserId()` off the JWT `sub`
claim, and neither route has an `{id}` to name. `resellerId`, `userIds`, `groupIds`, `ip`, `country`
and `isp` are **not** parameters of these actions, so a request that sends one is ignored rather
than obeyed — there is no reseller id to name and no oracle for another account's ledger or audit
trail. `recordTypes` on the audit read is a property of the event rather than of another account, so
it stays a filter.

A token without a subject is answered `401 auth_required` through `ApiResults.Anonymous()` rather
than guessed at. An admin query parameter that leaks into the address changes neither the rows nor
the `total`: the subject below it is the only scope the endpoint has. Every row in the answer is
therefore about the caller and only the caller.

### The GET-only fence

Neither collection declares a write route. The credit ledger is written by the admin account flows,
in the same save as the balance they describe; the audit log is written by the flow that performed
the action it records, through the single fail-open `IUserLogService.RecordAsync`. There is no
reseller-side path to type a line into either table, and no clear command: a row belongs to the
same evidence the admin surface keeps. So each controller declares `HttpGet` only, and every other
method — `POST`, `PUT`, `PATCH`, `DELETE` — answers `405 method_not_allowed` through the shared
status-page envelope (proven at the wire by an integration test that also checks the row counts did
not move).

### Reused services, no Core/DataAccess change and no migration

Both reads reuse the admin surface's `ICreditLogService` / `IUserLogService` (and the repositories
behind them) as-is:

- the credit log is `ICreditLogService.GetPageAsync(..., resellerId: subject, ...)` — the same
  service and the same optional `resellerId` filter the admin endpoint already uses, pointed at the
  subject;
- the audit log is `IUserLogService.GetPageAsync(..., userIds: [subject], ...)` — the same service
  and the same repeated `userIds` filter the admin endpoint already uses, pointed at the subject.

So there is no new Core contract, no Application service, no DataAccess change and **no migration**:
every table and column these endpoints read already existed. The only new code is the two
controllers and their response contracts in `Fluxy.API`. `CreditLogQuery` / `UserLogQuery` in Core
resolve the values, so every rule about a broken parameter is testable without a host; each action
keeps the HTTP half.

### The identity columns are deliberately omitted

The admin contracts answer identity: the credit row names its reseller and its issuer, and the user
row names its account and its resolved login name. **None of that is here**, because the row is
always read for the subject of the token:

- `ResellerCreditLogItemResponse` is `{ id, amount, description, createdAt }` — no `resellerId`
  (it would repeat the caller's own identity) and no `issuedById`/issuer name (an operator this
  panel has no other way to name);
- `ResellerUserLogItemResponse` is `{ id, recordType, isSuccess, description, ip, isp, countryCode,
  createdAt }` — no `accountId` and no `username`.

The network facts stay on the audit row (the screen draws them read-only), but the network filters
that could narrow by another account are absent. `recordType` is the snake_case wire name, the same
vocabulary the filter accepts and the admin user log answers with.

## Layering

| Layer | Files |
| --- | --- |
| API contracts | `Fluxy.API/Contracts/ResellerLogs/ResellerCreditLogItemResponse.cs`, `ResellerCreditLogPageResponse.cs`, `ResellerUserLogItemResponse.cs`, `ResellerUserLogPageResponse.cs` |
| API controllers | `Fluxy.API/Controllers/Reseller/ResellerCreditLogsController.cs`, `ResellerUserLogsController.cs` |
| Integration tests | `tests/Fluxy.IntegrationTests/Reseller/ResellerLogsTests.cs` |
| Reused, unchanged | `ICreditLogService` / `IUserLogService` in Core, their Application services, the DataAccess repositories |

## Verified by running

`dotnet build FluxyBackend.slnx` clean. The ten tests in `ResellerLogsTests` drive the real pipeline
and assert the page envelope with `Cache-Control: no-store` on both collections; the role refusal
for a signed-in **client** and a signed-in **admin** (`auth_role_changed`); `401 auth_required` for
an anonymous caller; one reseller never seeing another's rows on either collection, with the admin
query parameters (`resellerId`, `userIds`, `groupIds`, `ip`, `country`, `isp`) ignored rather than
honoured; the page bounds and the joined-username sort field refused rather than clamped; the
identifier tie-break keeping pages disjoint under the subject; the inclusive date bounds with an
inverted range as a valid empty query; the `recordTypes` filter keeping only its type and refusing
an unknown one under its own name; and every other method answering `405 method_not_allowed` with
the row counts unchanged. `dotnet ef migrations has-pending-model-changes` reports no changes.
