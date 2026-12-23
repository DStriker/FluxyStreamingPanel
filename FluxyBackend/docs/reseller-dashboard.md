# The reseller dashboard: `GET /reseller/dashboard`

> Part of the FluxyBackend AGENTS.md instruction set — read on demand. Back to [AGENTS.md](../AGENTS.md).

One read that answers the reseller's whole screen: the account's balance, its live and issued
figures, the account's own latest events and the subscriptions that expire soonest.

| Endpoint | Auth | Answer |
| --- | --- | --- |
| `GET /reseller/dashboard` | Reseller role only (no permission requirement) | `{ generatedAt, credits, activeConnections, usersWithActiveConnections, activeSubscriptions, activity[], subscriptions[] }`, `Cache-Control: no-store` |

There is no other method on the route: the body composes four aggregates from four sources, so
there is no row to address, no collection to page, and nothing to write.

## The decisions this document records

### D1 — the gate is the Reseller role alone, with no permission requirement

The class carries `[Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]`, and
`ResellerPolicy` (`"ResellerOnly"`) is `RequireAuthenticatedUser()` plus one
`RoleRequirement(UserRole.Reseller)`. Nothing else.

A permission requirement is deliberately **absent**, and the reason is structural rather than a
preference: the base `Reseller` group holds **no permission at all**. `UserPermissionCatalog`
assigns every member of the catalog to `UserRole.Admin`, so a policy that stacked, say,
`viewSubscriptions` on the role would refuse the screen to its **only** legitimate caller — an
endpoint nobody can reach. The three per-role sign-in paths exist for the same reason the role is
the whole grant here: the entrance decides the audience, and the role inside the token is what the
dashboard re-checks.

No new `UserPermission` member, no catalog entry, no permission migration and no frontend
permission mirror. There is no `edit` counterpart because the endpoint reads nothing else and
writes nothing.

### D2 — the subject comes from the token, and the route takes no identifier

The dashboard is always "my dashboard". The reseller is read with `User.UserId()` off the JWT
`sub` claim, and the route has no `{id}` to name. That is the whole design: an endpoint that
accepted a reseller id would be a read oracle for another reseller's credit balance, live
connection count and subscription list, and no grant on this screen implies a right to see a
sibling's numbers.

A token without a subject is answered `401 auth_required` through `ApiResults.Anonymous()`
rather than guessed at. A subject the database no longer knows, or whose **effective** account
status is not `UserStatus.Registered`, is answered `403 account_not_active` (D7). Every figure in
the answer is therefore about the caller and only the caller — `OneResellerNeverSeesAnothersSubscriptionsOrFigures`
pins it with two signed-in resellers against one database.

### D3 — "active subscription" is exactly `SubscriptionStatus.Active`, one definition for both figures

`activeSubscriptions` and the `subscriptions[]` list are the **same** predicate: the repository's
status filter set to `SubscriptionStatus.Active`. Both come from one `GetPageAsync` call, so the
counted total and the drawn rows cannot disagree — the count is `page.Total` under the predicate
the rows were selected with.

`Active` is the *composed* state, not a stored flag:
`SubscriptionStatusComposition.Compose` walks `Expired > Blocked > Trial > Active` and answers
`Active` only when the subscription is **not** lapsed, its owner is **not** effectively blocked,
and it is **not** a trial. So a trial subscription is absent from this list (it is `Trial`, not
`Active`), a subscription whose owner is blocked is absent (`Blocked`), and a lapsed one is absent
(`Expired`). A null `expireAt` never lapses and can be `Active`.

The clock is `TimeProvider`, injected into both `SubscriptionRepository` and
`ResellerDashboardService`, so "now" is one decision a test can set rather than a
`DateTimeOffset.UtcNow` copied into three places. The repository asks its own `TimeProvider` for
the composition instant; the service takes the snapshot's `generatedAt` from its own. They are the
same clock from the same container.

The expiry list is ordered **soonest first** (`sortBy: ExpireAt`, ascending), with the
never-expiring subscription last — a null expiry sorts after every real date under the
repository's ordering. The list is a preview cut at `ResellerDashboardLimits.SubscriptionPageSize`
(8); the full list lives at `admin/subscriptions`.

### D4 — "live connection" is `connection_logs.ended_at IS NULL` for this reseller's subscriptions

`activeConnections` and `usersWithActiveConnections` come from **one** grouped read,
`IConnectionLogRepository.CountLiveForResellerAsync`:

```sql
-- shape, not literal SQL
SELECT COUNT(*), COUNT(DISTINCT subscriptions.user_id)
FROM connection_logs
JOIN subscriptions ON subscriptions.id = connection_logs.subscription_id
WHERE connection_logs.ended_at IS NULL
  AND subscriptions.reseller_id = @resellerId
GROUP BY subscriptions.reseller_id
```

- **`COUNT(*)`** is the number of running connections — one viewer watching two streams is two
  connections.
- **`COUNT(DISTINCT subscriptions.user_id)`** is the number of distinct owners behind them — the
  same viewer is one person however many streams they watch. `usersWithActiveConnections` counts
  **people**, `activeConnections` counts **streams**; they are different questions and are
  answered separately in the same statement.
- **The reseller predicate is `subscriptions.reseller_id = @subject`**, applied **before** the
  grouping, so the answer is one group (or none) rather than a count per subscription. It is the
  same live-tail join `ReadLiveServerCountsAsync` and `CountLiveUsersAsync` use, narrowed to one
  reseller so all three agree about what "a live connection" is.
- **N+1 is forbidden and does not exist here.** It is one query, not one query per subscription:
  a reseller with two hundred subscriptions still pays one round trip for both figures. An empty
  result is success with `{ 0, 0 }`, never an error — a reseller whose subscriptions have no
  running connection still has a dashboard to draw.

A connection whose subscription has no reseller (`reseller_id IS NULL`) belongs to no reseller and
is counted here for no one. That is the correct reading: the endpoint answers what this reseller
sold and what is running under it, not the installation's total.

### D5 — the activity list is the subject's own `user_logs`, and nothing else

`activity[]` is `user_logs` **where `user_id = subject`**, newest first
(`UserLogSortField.CreatedAt`, descending), cut at
`ResellerDashboardLimits.ActivityPageSize` (8). Every field the preview draws is passed straight
through: `recordType` as the snake_case wire name the admin user log already uses, `isSuccess`, the
stored English `description`, and `createdAt`.

**A reseller's actions on their clients are deliberately not written here and are not part of this
work.** This list is the account's own audit trail — its sign-ins, registrations, resets, changes
and sign-outs — because the log is a record of what *this account* did. An action the reseller
performs on a client is the client's event, not the reseller's, and surfacing it here would be a
second, differently-filtered reading of the same table appearing on two screens.

**The decision was taken later: the reseller reads two journals of its own.** `GET /reseller/credit-logs`
is `credit_logs` where `reseller_id = subject` and `GET /reseller/user-logs` is `user_logs` where
`user_id = subject` — the account's own events and its own balance movements, never a client's.
They are separate read screens rather than a widened dashboard preview; the predicate and the
reuse of the existing services are recorded in [reseller-logs.md](reseller-logs.md).

### D6 — credits are the stored column, not a sum of `credit_logs`

`credits` is `users.credits` read from the account's own profile row. It is a stored, maintained
balance — the column the account header's credit chip and the users table's reseller line already
read — not a `SUM(credit_logs.amount)` computed on the fly.

The stored column is the decision, not an optimisation. The credit log is an audit trail of
**movements**: a row may be deleted, cleared by the log's own erase, or written by a path that has
since changed, and the balance has to be the number the account can actually spend regardless of
what happened to the history. Recomputing it from the log would make the dashboard's figure drift
from the figure the rest of the application enforces the moment the log and the column disagree —
and the column is the one the spend path decrements. `CreditsMatchTheProfileOfTheSameAccount` pins
the dashboard's number to the same row `/auth/profile` answers.

### D7 — an account that may not sign in is refused, and the refusal code is shared

The account row is read **last**, after the two aggregates, and is the gate: a profile that is
missing, or whose **effective** status is not `UserStatus.Registered`, makes the service answer
`null` and the controller answer `403 account_not_active`. `StoredProfile.Status` is already the
composed status (`UserStatusComposition.Combine` of the row's own state and its group's), so a
blocked account or one in a blocked group is refused — nothing is read on behalf of an account
that could not sign in.

`account_not_active` is the code the profile-change flow already answers with, so a client that
branches on it behaves the same way here as on an edit: the account lost standing and the screen is
withheld rather than drawn against nothing.

### D8 — there is no server-side cache, and that is the decision

The admin dashboard's redis snapshot lives under **one global key** (`fluxy:dashboard:v1`) because
the installation has one dashboard. This endpoint does not, and it cannot reuse that key:

- a **per-account key** turns the cache into an unbounded key space — one Redis entry per reseller,
  with no expiry budget that fits a snapshot refreshed every thirty seconds per open tab;
- a **shared key** would hand one reseller another reseller's balance, connections and subscription
  list, which is the read oracle D2 exists to prevent, working through the cache instead of the
  route.

So the snapshot is assembled **per request** from four indexed lookups on one account and the
answer carries `Cache-Control: no-store`, like every other private read. The cost is four cheap
statements; the alternative's failure mode is one account reading another's numbers.

Note that the **frontend** still re-reads every thirty seconds: the cache decision is about server
state, not about how often the browser asks. `no-store` is what stops a shared proxy or the
browser's own HTTP cache from serving a stale balance.

### D9 — `/reseller` is a new top-level prefix, and production must reproduce the Accept split

The dashboard is not part of the account's own profile surface under `/auth`: it is a reseller area
of its own, and putting it beside `admin/dashboard` keeps one rule for "a controller lives in the
area its route starts with" (`Controllers/Reseller/`, route `reseller/dashboard`).

`/reseller` is one of the **three** top-level prefixes that name something on **both** sides —
the backend's reseller API here, and the SPA's own `/reseller/dashboard` screen (beside `/admin`
and the read-only `/client` cabinet). A proxy routes by prefix, so this strict path is the same
ambiguity `/admin` and `/client` carry.

**This is a deliberate deviation that a production reverse proxy must reproduce.** The dev server
(`FluxyFrontend/vite.config.js`) routes `/admin`, `/reseller` and `/client` through one `bypass` that
splits on `Accept`: `Accept: text/html` → the SPA document, anything else → the API. A production
proxy serving both from one origin has to make **the same split for all three prefixes**; forwarding
everything to the API breaks the SPA's reseller and client areas, and answering everything with the
SPA shell breaks `GET /reseller/dashboard` and `GET /client/dashboard`. The dev configuration is
the reference implementation, not a convenience — see [http-pipeline.md](http-pipeline.md),
[client-cabinet.md](client-cabinet.md) and the frontend's
[`docs/api-same-origin.md`](../../FluxyFrontend/docs/api-same-origin.md).

### D10 — the response is a rename of the Core snapshot, and every list is an array

`ResellerDashboardResponse` maps one-to-one onto `ResellerDashboardSnapshot`; there is no second
opinion in the transport. Both `activity` and `subscriptions` are always arrays, never null: the
client draws each list unconditionally and an empty answer is an empty list, not a missing field.
`generatedAt` is when the server assembled the snapshot, as an ISO 8601 string with an offset; the
page's "Updated at" line is driven by the query's own receipt time instead, because that is when
the browser received it.

`status` on each subscription carries the computed state in the subscription list's own lower-case
spelling (`active` / `trial` / `blocked` / `expired`), so the tag reuses the existing
`subscriptions.statuses.*` labels. Today every row is `active` — the list is filtered to it — but
the contract stays the four-value union so widening the filter later does not rewrite a wire shape
that should never have narrowed. `maxConnections` is the **effective** ceiling (the attached plan's
value while one is attached); null means unlimited, and `expireAt` null means "never expires".

## Layering

| Layer | Files |
| --- | --- |
| Core read models | `Fluxy.Core/Subscriptions/ReadModels/ResellerDashboardSnapshot.cs`, `ResellerDashboardActivityItem.cs`, `ResellerDashboardSubscriptionItem.cs` |
| Core rows | `Fluxy.Core/Subscriptions/Rows/ResellerConnectionCountRow.cs` |
| Core limits | `Fluxy.Core/Subscriptions/Utils/ResellerDashboardLimits.cs` |
| Core contract | `Fluxy.Core/Subscriptions/Interfaces/IResellerDashboardService.cs` |
| Core repository contract | `Fluxy.Core/Subscriptions/Repositories/IConnectionLogRepository.cs` — `CountLiveForResellerAsync` beside the existing live reads |
| Application service | `Fluxy.Application/Subscriptions/Services/ResellerDashboardService.cs` |
| DataAccess | `Fluxy.DataAccess/Repositories/ConnectionLogRepository.cs` — the grouped read, one statement |
| API contracts | `Fluxy.API/Contracts/ResellerDashboard/ResellerDashboardResponse.cs`, `ResellerDashboardActivityResponse.cs`, `ResellerDashboardSubscriptionResponse.cs` |
| API controller | `Fluxy.API/Controllers/Reseller/ResellerDashboardController.cs` |
| Integration tests | `tests/Fluxy.IntegrationTests/Reseller/ResellerDashboardTests.cs` |

`Fluxy.Application` gains no EF Core, redis or MaxMind reference: the service names Core interfaces
and Core read models, and the SQL shape lives in the repository. There is no migration — every
table and column this endpoint reads already existed.

## The four reads

`ResellerDashboardService.GetAsync` makes four queries, sequentially (one scoped `DbContext` is not
safe for concurrent commands — the same shape `DashboardService` uses):

1. `IConnectionLogRepository.CountLiveForResellerAsync` — the grouped `COUNT(*)` +
   `COUNT(DISTINCT user_id)` live read (D4).
2. `ISubscriptionRepository.GetPageAsync(..., status: Active, sortBy: ExpireAt, Ascending)` — the
   active count and the expiry preview from one query (D3).
3. `IUserRepository.GetProfileAsync` — the balance and the account-state gate (D6, D7).
4. `IUserLogRepository.GetPageAsync(..., userIds: [subject], sortBy: CreatedAt, Descending)` — the
   activity preview (D5).

No `SaveChanges`, no `ExecuteUpdate`, no write of any kind.

## Codes and refusals

| Case | Answer |
| --- | --- |
| No valid token | `401 auth_required` through the shared `{ code, message }` envelope |
| A client or admin session (the class-level role gate) | `403 auth_role_changed` |
| The token has no subject | `401 auth_required` through `ApiResults.Anonymous()` |
| The account is missing or not in the `Registered` state | `403 account_not_active` |
| Everything else | `200` with the snapshot, `Cache-Control: no-store` |

The permission refusal (`permission_denied`) cannot occur here: the policy stacks no permission
(D1). A reseller whose base group somehow gained a grant would still be admitted, because the role
is the whole gate.

## Verified by running

`dotnet build FluxyBackend.slnx` clean. Integration suite green: eleven tests in
`ResellerDashboardTests` drive the real pipeline and assert the whole-screen answer with
`Cache-Control: no-store` and both lists as arrays; the role refusal for a signed-in **client**
and for a signed-in **admin** (`auth_role_changed`); `401 auth_required` for an anonymous caller;
one reseller never seeing another's subscriptions or figures; the live counts by subscription and
by distinct owner with finished rows skipped; a subscription with no connections counting nowhere
live but staying in the expiry list; `activeSubscriptions` excluding expired, trial and
blocked-owner rows while keeping the never-expiring one; the expiry list soonest-first with the
never-expiring row last; the activity list being the subject's own newest eight with every field
present; and `credits` matching the same account's profile. `dotnet ef migrations
has-pending-model-changes` reports no changes.
