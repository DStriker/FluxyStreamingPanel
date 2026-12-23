# AGENTS.md — FluxyBackend

ASP.NET Core **10** (`net10.0`) backend of the `Refluxy` monorepo. Git root is **one level up** (`..\`). Sibling `..\FluxyFrontend` has its own `AGENTS.md` — read it before touching anything frontend-facing. Monorepo `README.md` is one line (`# Fluxy`) — no help there.

## Commands

```bash
dotnet build FluxyBackend.slnx                                 # 6 projects, ~5s, 0 warnings
dotnet test --project tests\Fluxy.UnitTests                     # 1413 tests, no Docker
dotnet test --project tests\Fluxy.IntegrationTests              # 459 tests, Docker required
dotnet test --solution FluxyBackend.slnx                        # both projects, 1872 tests
dotnet run --project Fluxy.API --launch-profile http          # http://localhost:5159
dotnet run --project Fluxy.API --launch-profile https         # https://localhost:7221 + http://localhost:5159, opens /swagger
dotnet run --project Fluxy.API --launch-profile lan           # http://0.0.0.0:5159, reachable from other machines
dotnet ef migrations add <Name> --project Fluxy.DataAccess    # scaffolds into Fluxy.DataAccess/Migrations
docker_run.bat                                                # generates .env if missing, then == docker compose up -d (run from FluxyBackend)
powershell -ExecutionPolicy Bypass -File scripts\init-secrets.ps1   # (re)generate secrets in .env; -Force regenerates all
```

- .NET 10 SDK required; `global.json` pins `10.0.401` with `rollForward: latestMajor`, so a newer major satisfies the pin — this machine has 11.0.100 installed and builds with it. CI still installs `10.0.401` because `actions/setup-dotnet` reads `sdk.version` from this file, so the local and CI toolchains can differ by major, which is intended and supported. Solution uses the XML `.slnx` format.
- Unit tests need only the SDK. Integration tests need Docker Desktop — Testcontainers starts `postgres:18.6` and `redis:8.6`. They drive the real composition root, migrations and HTTP pipeline, reset the database and Redis before each test, and run sequentially in one xUnit collection; the host runs in `Testing`, so the production error envelope is what is asserted.
- **No `.editorconfig`, no lint/format config, no `Directory.Build.props`/`Directory.Packages.props` (no central package management).** Verification is `dotnet build`, `dotnet test`, and hitting the endpoint. `dotnet format` is deliberately not a gate yet.
- `dotnet-ef` is pinned in `.config/dotnet-tools.json`; run `dotnet tool restore` once after cloning.
- All three launch profiles hardcode `ASPNETCORE_ENVIRONMENT=Development`, so dev-only middleware is on even outside Visual Studio — and `lan` therefore serves Swagger and the developer exception page to the whole network. Content root is `Fluxy.API/`, not the repo root — run docker from `FluxyBackend/`, not the project folder.
- Single branch, commit directly. No branches or PRs.
- `git` 2.43.0 on PATH via the **user** PATH entry `C:\Users\user\Tools\Git\cmd` (copy of the portable git inside `C:\Program Files\BeefLang\bin\Git`; `msys64` has no git). Works on the repo one level up. New shells pick it up; a shell started earlier needs a restart.

## Tests and CI

Two xUnit v3 projects (Microsoft Testing Platform) under `tests/`, part of the solution:

- **`Fluxy.UnitTests`** — pure unit tests for Core/Application rules (login guard, GeoIP address handling, status composition, permissions, registration, time zones, one-time codes, token signing) plus architecture checks keeping Application free of EF Core/DataAccess/Redis/MaxMind and Core free of project references. No Docker, no database, ~1 s.
- **`Fluxy.IntegrationTests`** — `WebApplicationFactory<Program>` drives the real composition root over HTTP. Testcontainers starts PostgreSQL 18.6 and Redis 8.6 once per run; Respawn truncates the database and Redis is flushed before every test, then the three base groups are recreated. Tests run sequentially in one `[Collection]`. `IEmailSender`, `IRecaptchaValidator`, `IGeoIpResolver`, `TimeProvider` and `IUserSeeder` are replaced with deterministic fakes; the host runs in `Testing`, so assertions see the production status-code/error-envelope pipeline. Docker Desktop must be running.
- **Tests never call internal persistence types.** Data is planted through Core repository interfaces (`TestDataSeeder`), except a few deliberate SQL fixtures (e.g. an expired registration code).
- **Do not change API behaviour to make a test pass.** If a scenario disagrees with the code, the test documents the actual contract or the code has a bug worth reporting separately.
- **A manual or browser check that needs a signed-in visitor does not hunt for a password.** Create a throwaway account directly in PostgreSQL, in the base group of the role the screen needs, use it, and delete it afterwards — success or failure. The recipe (base-group identifiers, the BCrypt hash, the SQL) is in `..\FluxyFrontend\docs\probes.md`, under "A throwaway account for a check that needs a sign-in".
- **CI**: `.github/workflows/backend.yml` runs on pushes/PRs touching `FluxyBackend/**` (and on demand). Restores, builds Release with `-warnaserror`, runs both projects separately with a minimum test count and their own Cobertura coverage file, verifies `dotnet ef migrations has-pending-model-changes`, and fails if `dotnet list package --vulnerable` reports any package. Test results and coverage upload as the `backend-test-results` artifact.
- Coverage has no threshold yet; the baseline is collected so one can be chosen deliberately later. `dotnet format` is not a gate because there is no `.editorconfig`.

## Architecture — the layers are isolated

`FluxyBackend.slnx` = **4 production projects + 2 test projects**. Dependency graph (confirmed by the owner — the contract, not a guess):

```
Fluxy.API ──┬──> Fluxy.Application ──┐
            │                        ├──> Fluxy.Core
            └──> Fluxy.DataAccess ───┘
```

- **Fluxy.API** — controllers, request/response DTOs (contracts), HTTP concerns: DI wiring, middleware, options, security handlers.
- **Fluxy.Application** — services and business logic. References Core **only**; no Entity Framework, StackExchange.Redis or MaxMind.GeoIP2 package, cannot see `Fluxy.DataAccess`.
- **Fluxy.Core** — immutable business models, contracts, shared rules. Depends on nothing.
- **Fluxy.DataAccess** — persistence: PostgreSQL via `Context/FluxyDbContext.cs` + `Context/FluxyDbContextFactory.cs`, `ServiceCollectionExtensions.cs` (`AddDataAccess`), `Entities/`, `Configurations/`, `Migrations/`, `Repositories/`; Redis via `Infrastructure/Redis/` (shared connection, attempt throttle, revoked-session store); MaxMind `.mmdb` reader via `Infrastructure/GeoIp/`. `Infrastructure/` also holds `UnitOfWork` and `DatabaseInitializer`. Empty folders are declared as `<Folder Include>` in the csproj — empty folders are invisible to git.

**The graph is wired in the csproj files** — a class added to a layer is visible to the consumers named by the arrows, not to the layer above. Adding `Application → DataAccess` back would defeat the isolation this split exists for.

## Intended architecture — the layers are isolated

`Fluxy.Core` holds `<Domain>/<Kind>/` (model, contracts, shared rules, domain first, kind second); `Fluxy.Application` mirrors it (`<Domain>/<Kind>/`, services + helpers + the configuration they read) plus its DI extension; `Fluxy.API` holds `Program.cs` wiring, top-level `Extensions`/`Middleware`/`Options`/`Security`, `Contracts/<Feature>/`, `Controllers/<Area>/`.

## The core layer is organised by domain, then by kind

Domain-first tree; namespace mirrors the folder exactly — `Fluxy.Core.<Domain>.<Kind>` — so a file's path is its namespace.

```
Fluxy.Core/
  Persistence/       Base 1 · Exceptions 1 · Interfaces 2 · Utils 1
  Security/          Models 1 · Interfaces 2 · Enums 1
  Email/             Commands 1 · Interfaces 1 · Enums 1
  GeoIp/             ReadModels 1 · Interfaces 1 · Utils 2
  Users/             Models 7 · Rows 4 · ReadModels 12 · Commands 11 · Outcomes 9 · Enums 23 · Utils 17 · Interfaces 10 · Repositories 6 · Exceptions 1
  Authentication/    Models 1 · Rows 5 · ReadModels 7 · Commands 1 · Outcomes 3 · Enums 5 · Utils 3 · Interfaces 7 · Repositories 1 · Options 1
  Content/           Models 2 · Commands 8 · Enums 7 · ReadModels 3 · Outcomes 3 · Rows 4 · Utils 2 · Interfaces 3 · Repositories 3
  Streams/           Models 3 · Rows 2 · ReadModels 6 · Commands 14 · Outcomes 11 · Enums 19 · Utils 13 · Interfaces 8 · Repositories 3
  Vod/               Models 1 · Rows 1 · ReadModels 3 · Commands 5 · Outcomes 6 · Enums 9 · Utils 4 · Interfaces 4 · Repositories 1
  Series/            Models 2 · ReadModels 7 · Commands 9 · Outcomes 8 · Enums 12 · Utils 7 · Interfaces 6 · Repositories 2
  Epg/               Models 2 · ReadModels 4 · Commands 3 · Outcomes 1 · Enums 5 · Utils 3 · Interfaces 1 · Repositories 1
  Blacklists/        Models 1 · ReadModels 2 · Commands 3 · Outcomes 1 · Enums 4 · Utils 2 · Interfaces 1 · Repositories 1
  Subscriptions/     Models 4 · Rows 8 · ReadModels 14 · Commands 11 · Outcomes 8 · Enums 20 · Utils 11 · Interfaces 9 · Repositories 4
  Requests/          Models 1 · ReadModels 2 · Commands 1 · Enums 3 · Utils 4 · Interfaces 2 · Repositories 1
  Tickets/           Models 2 · ReadModels 6 · Commands 2 · Outcomes 3 · Enums 4 · Utils 5 · Interfaces 1 · Repositories 1
  Transcoding/       Models 1 · ReadModels 3 · Commands 3 · Outcomes 1 · Enums 7 · Utils 3 · Interfaces 1 · Repositories 1
  Servers/           Models 2 · ReadModels 4 · Commands 3 · Outcomes 1 · Enums 4 · Utils 3 · Interfaces 3 · Repositories 1
  Backups/           Options 1 · ReadModels 1 · Enums 1 · Outcomes 1 · Interfaces 1 · Utils 3
```

**Domain is decided by what the type is about, not who reads it.** `IGeoIpResolver` is GeoIP (a question about an address); `ILoginGuardService` is Users (allow lists belong to an account; GeoIP is only where the answer comes from); `ITokenRevocationStore` is Authentication (it ends a session, not "security").

**Kind is decided by the role the type plays**; each kind answers one question:

| Kind | What it holds | The test |
| --- | --- | --- |
| `Models/` | the business model, the direct analogue of `Entities/` in DataAccess | a persisted business thing or its value object |
| `Rows/` | a projection shaped for one query | it never reaches a response |
| `ReadModels/` | the form the API answers with | it reaches the HTTP response as it is |
| `Commands/` | an intent to change something | `New*`, `*Patch`, `*Write`, `*Operation` |
| `Outcomes/` | how an operation ended | `*Outcome`, `*Result`, `IssuedTokens` |
| `Enums/` | the enumerations | |
| `Interfaces/` | the contracts of the business services | |
| `Repositories/` | the contracts of the data access | |
| `Exceptions/` | the exceptions | |
| `Utils/` | static helpers, limit tables, catalogs, constants | no state, no dependency on a layer |
| `Options/` | the configuration | `AuthenticationOptions` |
| `Base/` | base types to inherit from | `AuditableEntity` |

**`Models/` holds the business model and nothing else** — **thirty** types, one per persisted business thing: `User`, `UserGroup`, `LoginGuardRule`, `PendingChange`, `LoginGuardSettings`, `CreditLog` (Users), `UserLog` (Users), `RefreshToken` (Authentication), `ContentCategory`, `Bouquet` (Content), `VideoStream`, `AudioStream`, `StreamProblem` (Streams), `VodItem` (Vod), `SeriesItem`, `Episode` (Series), `EpgSource`, `EpgData` (Epg), `AttemptPolicy` (Security), `BlacklistEntry` (Blacklists), `TranscodingProfile` (Transcoding), `Server`, `ServerIdentity` (Servers), `Subscription`, `TariffPlan`, `ConnectionLog`, `MagEvent` (Subscriptions), `ApiRequestFailure` (Requests), `Ticket`, `TicketReply` (Tickets). Anything else is a projection, read model, command or result and lives in the folder that says so. The `Stored` prefix means exactly *a projection shaped for a single query* and survives only in `Rows/`.

**One type per file.** Twelve files once held two or three types each; they were split, so the file name is the type name and nothing else.

**The API layer is organised by area, not by file kind.** Tree and the rule for a new type:

```
Fluxy.API/
  Program.cs                  composition only: every interface meets its implementation here
  Extensions/                 DI wiring (authentication, CORS, rate limits, antiforgery, .env)
  Middleware/                 ApiAuthorizationResultHandler: 401/403 answered as { code, message }
  Options/                    RateLimitOptions; AuthenticationOptions lives in Core, under Authentication/Options/
  Security/                   cookies, role/permission handlers, RequestStandingReader
  Contracts/<Feature>/        request/response DTOs, namespace Fluxy.API.Contracts.<Feature>
  Contracts/Common/           types a second feature names (MessageResponse, bulk answers, ...)
  Controllers/
    ApiControllerBase.cs      the antiforgery pair and NoStore(), shared by every area
    Support/                  stateless helpers (text parsers, sort orders, list-query errors) plus the scoped AttemptLimiter and CaptchaGuard
    Auth/                     guest, profile and session controllers, and the account's own support tickets; AuthControllerBase adds ClientAddress
    Client/                   the client cabinet: dashboard, own subscriptions with bounded self-service controls, preferred-server picker, tariff plans, own connection logs and the active content catalogue
    Admin/                    accounts, groups, admin sessions, the user and credit logs, the refused-request log, the support tickets, the transcoding profiles, the servers, the settings and the database backups
    Content/                  content categories, video streams, audio streams
    Reseller/                 the reseller dashboard and its two own-history journals (the credit ledger and the audit log), the reseller's own subscriptions area (the rows it issued, their bulk writes, the read-only sellable plans, the server picker and the connection logs), and the read-only source-free content catalogue (video streams, audio streams, on-demand, series and episodes, bouquets, content categories)
    Subscriptions/            subscriptions, their bulk writes, tariff plans, the connection logs and the MAG event journal
```

**A controller lives in the area its route starts with** - `auth` in `Auth/`, `admin/users|user-groups|sessions|api-request-failures|stream-problems|tickets|transcoding-profiles|servers|settings|mag-settings|backups` in `Admin/`, `admin/content-categories|video-streams|audio-streams` in `Content/`, `client/dashboard|subscriptions|servers|tariff-plans|connection-logs|video-streams|audio-streams|video-on-demand|series|series/{seriesId}/episodes|bouquets` in `Client/`, `reseller/dashboard|credit-logs|user-logs|subscriptions|subscriptions/bulk|tariff-plans|servers|connection-logs|video-streams|audio-streams|video-on-demand|series|series/{seriesId}/episodes|bouquets|content-categories` in `Reseller/`, and `admin/mag-events` beside the other subscription routes it belongs to in `Subscriptions/` - namespace mirrors the folder (`Fluxy.API.Controllers.<Area>`). Split a file by a **seam** (separate resource or request shape), not by length: `ProfileController` gave session history to `SessionsController`; `UsersController`/`UserGroupsController` gave bulk endpoints their own controllers; one-resource controllers stay whole. `ApiControllerBase` carries only what every area needs (antiforgery, `NoStore`); `AuthControllerBase` adds only `ClientAddress`; the two guest checks compose as `AttemptLimiter`/`CaptchaGuard` into the four controllers that spend them (registration, authentication, password reset, profile), so `SessionsController`, `Admin`, `Content` and `Subscriptions` never inject an unused throttle. Contracts follow the same split in `Contracts/<Feature>/`; `Common/` is for a type a second feature names.

**The envelope is API-owned, including the framework's own refusals.** Every action answers `{ code, message }`; the two paths that never reach an action use the same shape: an unhandled exception is `500 server_error` through `ApiExceptionHandler`, a bodyless 404/405/415 is `not_found` / `method_not_allowed` / `unsupported_media_type` through `UseFluxyStatusCodePages()`. Both write `Cache-Control: no-store`; the exception is logged, never sent to the client. Development keeps `UseDeveloperExceptionPage` for 500s; the handler sits only on the other branch.

- **`AddFluxyExceptionHandling()` also calls `AddProblemDetails()`.** Parameterless `UseExceptionHandler()` refuses to start without a problem-details service even with an `IExceptionHandler` registered — found by booting in Production; the compiler says nothing. The handler returns `true` first, so problem details are a container dependency, not the answer.
- **`SuppressMapClientErrors = true` is what lets 415 reach the envelope.** With `[ApiController]`, MVC turns the bodyless `UnsupportedMediaTypeResult` into a `ProblemDetails` body before `UseStatusCodePages` sees it; suppressing leaves it bodyless, so the status pages describe 404/405/415 while a controller with something to say still returns its own `ObjectResult`.
- **The status filter is deliberate.** `UseStatusCodePages` only touches a body-less response; the explicit 404/405/415 mapping leaves every `auth_required`, `permission_denied` and feature-level `*_not_found` body as its owner wrote it. A 404 from a real action stays `user_not_found` / `session_not_found`, not the generic `not_found`.

## The application layer is organised by domain, then by kind

`Fluxy.Application` mirrors `Fluxy.Core` — domain senior, kind second, namespace mirrors folder exactly (`Fluxy.Application.<Domain>.<Kind>`). Difference is what it holds: Core holds model + contracts; Application holds the services that use them + helpers.

```
Fluxy.Application/
  ServiceCollectionExtensions.cs   the assembly's DI surface: AddApplicationServices
  Authentication/  Services 6 · Utils 2
  Blacklists/      Services 1 · Utils 1
  Content/         Services 3 · Utils 2
  Email/           Services 1 · Options 1
  Epg/             Services 1 · Utils 1
  Requests/        Services 2
  Security/        Services 1 · Options 1
  Series/          Services 6 · Utils 3
  Streams/         Services 8 · Utils 2
  Subscriptions/   Services 9 · Utils 6
  Tickets/         Services 1
  Transcoding/     Services 1 · Utils 1
  Servers/         Services 6 · Utils 6 · Options 1
  Users/           Services 11 · Utils 8 · Options 1
  Vod/             Services 4 · Utils 1
  Backups/         Services 2 · Utils 2
```

**The domain is the same domain as in Core.** A service that ends a session is Authentication even though the row is a refresh token; a service that replaces an account's allow lists is Users even though the answer is GeoIP. A type's domain never depends on the layer.

**Three kinds, each decided by what the type is for.**

| Kind | What it holds | The test |
| --- | --- | --- |
| `Services/` | the business services | it implements a contract of `Fluxy.Core/<Domain>/Interfaces/` |
| `Utils/` | the helpers the services share — a normalizer, a policy, a memo, the frame of a message | it is not a business operation: no contract, no outcome |
| `Options/` | the configuration the services read | it is bound from a configuration section |

**A service is a service because it implements a contract.** `ProfileService`, `RegistrationService`, `PasswordResetService`, `UserAdminService`, `UserGroupService`, `ContentCategoryService`, `VideoStreamService`, `VideoStreamBulkService`, `VideoStreamImportService`, `SourceReplacementService`, `CreditLogService`, `UserLogService`, `AuthenticationService`, `JwtTokenService`, `MagEventService`, `TicketService` and the three session readers implement a `Fluxy.Core` interface; the API names that interface, never the class. `AccessChecker` is the one service without its own — a helper the authorization handlers call, not an operation a client asks for — and sits beside them because it is a service in the ordinary sense.

**A file that is not a service does not live in `Services/`.** `CodeMessage` (the frame of a message carrying a code), `DevelopmentGuardBypass` (lets a local address past the login guard in Development), `GeoIpMemo` (the lookups of one request, one per address), `OneTimeCode`, `EmailNormalizer`, `RegistrationPolicy`, `LoginGuardPolicy`, `LoginGuardNormalizer`, `TimeZonePolicy` and `VideoStreamRules` are helpers; a helper in `Services/` is a service that answers nothing.

**Two Core domains have no folder here, on purpose.** `GeoIp` — the `.mmdb` reader is a mechanism, and mechanisms belong to the layer that owns data sources (`Fluxy.DataAccess/Infrastructure/GeoIp/`); Application knows only the `IGeoIpResolver` contract. `Persistence` — the transaction and database lifecycle are Core contracts implemented in DataAccess; Application calls `IUnitOfWork` without ever naming a `DbContext`. `Persistence` would also be the wrong word: a service does not persist, it asks for a change to be committed.

**`ServiceCollectionExtensions.cs` sits at the project root**, namespace `Fluxy.Application`: the assembly's DI surface, belonging to no domain. `Program.cs` calls `AddApplicationServices` and nothing else of this layer.

**The two internal collaborators stayed concrete.** `PendingChangeService` and `UserBulkService` are not in Core: same-layer callers only, no client to answer, so no contract and no reason for the API to know them. `UserBulkService` is the exception that proves the rule — the API *does* call it, so it has `IUserBulkService`, and `BulkAsync` is no longer a method of `IUserAdminService`. A bulk request names a set a table assembled on screen and answers one entry per row of that set — a different shape from one outcome per row of the single-account methods; a client asking for the second must not have to know which single-row method it is built on.

## The rules that are written once

Application had four rules written more than once; each now lives where the rule belongs:

| Rule | Was | Now |
| --- | --- | --- |
| the Development bypass of the login guard | three copies of `BypassesGuard` | `Users/Utils/DevelopmentGuardBypass.cs` |
| the frame of a message carrying a code | three copies of `BuildCodeBody` | `Users/Utils/CodeMessage.cs` |
| the memo of the GeoIP lookups of one request | three dictionaries, one per service | `Authentication/Utils/GeoIpMemo.cs` |
| the shape of a refused write | six `try`/`catch` blocks around `SaveChangesAsync` | `Core/Persistence/Utils/UnitOfWorkExtensions.cs` |

**`TrySaveAsync` is where the unique-violation rule lives.** The overload without an index list hands the violation back so the caller can ask `IsConstraint` about the index it knows; the overload that takes the list returns only a violation from one of them and **rethrows anything else** — the repository section's "a violation from an index the caller does not recognise is not a name conflict" rule, written once. It is why a bug in a list writer cannot be announced as "that name is already taken".

**Two seams came out of the deduplication.** `PendingChangeService` holds the machinery of a change that waits for a one-time code — staging the row, hashing the code, checking a code against the row that holds it, removing the spent row — because profile change and password reset each wrote their own copy of those three steps. The flows keep the wording of the message, where it is sent, and what happens after the code is accepted. `PendingCodeStatus` (in `Core/Users/Enums/`) is the verdict of a code — "wrong", "expired" and "valid" are the same three answers wherever a code is checked.

## Interfaces belong in Core, implementations in their layer

**Every interface lives in `Fluxy.Core`; the implementation lives in the layer that owns the mechanism.** Business services implement `Fluxy.Core/<Domain>/Interfaces/` and live in `Fluxy.Application/<Domain>/Services/`; persistence interfaces live in `Fluxy.Core/<Domain>/Repositories/` and are implemented in `Fluxy.DataAccess/Repositories/`. External data sources are the third case: `IGeoIpResolver` lives in `Fluxy.Core/GeoIp/Interfaces/`, its MaxMind implementation in `Fluxy.DataAccess/Infrastructure/GeoIp/` beside the redis stores. `IUnitOfWork` and `IDatabaseInitializer` live under `Fluxy.Core/Persistence/Interfaces/` and are implemented in `Fluxy.DataAccess/Infrastructure/` — a transaction and the database lifecycle, not a repository; the owner asked for that separation explicitly.

Practical rule: if the API needs to *call* something it references the `Fluxy.Core` interface, and `Program.cs` wires it. `Fluxy.API` also references `Fluxy.DataAccess` for `AddDataAccess`/`AddRedis`/`AddGeoIp`, but never names a repository class, a `DbContext` or any EF type.

Why: it keeps the graph honest — Core depends on nothing, Application on Core only, DataAccess on Core, API on Application and DataAccess. A repository interface leaked into DataAccess would let the API reach infrastructure abstractions directly and the layering would stop meaning anything.

### Repository rules

- **A repository speaks Core models.** Reads return Core models or page models (`AdminUserPage`, `VideoStreamDetail`, …); writes are intent methods (`SetStatusAsync`, `ReplaceSourcesAsync`, `RemoveAsync`). An `IQueryable` never leaves DataAccess.
- **Business rules stay in Application** — role visibility, status transitions, anti-lock, which permission a write needs, the meaning of a uniqueness conflict. The repository owns SQL shape, tracking, paging, row storage.
- **One `SaveChangesAsync` per business operation**, through `IUnitOfWork`. Repositories stage; the service calls the single save after every rule passed — so a new group and its permission rows, or an account and its guard rows, commit together.
- **`ExecuteUpdate`/`ExecuteDelete` are immediate** and not rolled back by the unit of work. Each says so in remarks; used only for token revocation and cleanup. Login-guard replacement loads old rules through the tracker, so deletion and new rows commit with the account in the same `SaveChanges`.
- **Unique violations are matched by exact constraint name** (`IX_user_groups_name`, `IX_content_categories_content_type_name`, `IX_video_streams_category_id_name`, …) and mapped to the feature's `already_exists`; any other violation is rethrown — a future bug must not be reported as a plausible name conflict.
- **Paging, search and sort are server side** in the repository because `total` must be counted under the same predicate; applying them after paging would make the pager lie.
- **`FluxyDbContext` is `internal`** — as are the repository classes and `DbContextExtensions`, so nothing outside DataAccess can name the persistence model. The design-time factory is internal too; `dotnet ef migrations list --no-connect` still discovers it (verified).

**MSB3277 trap.** Any project referencing `Fluxy.DataAccess` builds against EF Core 10.0.12 but receives Relational 10.0.4 transitively, because the 10.0.12 that `Microsoft.EntityFrameworkCore.Design` brings is `PrivateAssets=all`. Such a project must pin `Microsoft.EntityFrameworkCore.Relational` 10.0.12 explicitly (see the PostgreSQL section of `docs/data-and-infra.md`). `Fluxy.API` is that project and carries the pin; `Fluxy.Application` deliberately does not reference DataAccess, so it needs neither reference nor pin.

## Domain rules — every entity, every row

Two rules apply to **every** persisted entity, enforced by code:

1. The primary key is a **`uuid`**, generated on the client (`Guid.NewGuid()` in the `AuditableEntity` constructor, `ValueGenerated.Never` in the model convention). Never `gen_random_uuid()`, never an `int`.
2. The row stores **`created_at`** and **`updated_at`** (`timestamp with time zone`, mapped from `DateTimeOffset`), stamped by the context, never by the entity.

`Fluxy.Core/Persistence/Base/AuditableEntity.cs` supplies the three properties — public getters, **private** setters, so EF can write them and nothing else can. Two constructors: one generates the key, one rehydrates a row (used by `UserEntity.FromModel`).

`FluxyDbContext` does the rest:

- `ApplyAudit()` runs from **both** `SaveChanges` overloads. `Added` gets `CreatedAt = UpdatedAt = DateTimeOffset.UtcNow` (equal, so a fresh row is not born with a newer `UpdatedAt`); `Modified` gets a fresh `UpdatedAt`. One `now` per call, so reading `UpdatedAt` twice for one save is safe.
- `ApplyAuditableEntityConvention()` walks every entity type and **throws** `InvalidOperationException` when a non-owned, non-shared type lacks a single-column `Guid` primary key, or has a nullable `CreatedAt`/`UpdatedAt`. Columns come from the base class; the convention validates the shape.
- Column and table names are **explicit** (`.HasColumnName(...)` in each `IEntityTypeConfiguration`) — snake_case, plural table. `UseSnakeCaseNamingConvention` is **not available** in `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3; it lives in the separate `EFCore.NamingConventions` package, which this project does not reference.
- `HasDefaultValue` is used **nowhere**, on purpose: a value the database invents when the application forgot a column hides the mistake instead of surfacing it.

Verified by running: an insert leaves `created_at = updated_at`; a later update keeps `created_at` and moves `updated_at` forward.

## API design aims at REST; every deviation is agreed explicitly

Reach for REST first: **plural noun resources**; the method that describes the operation (`GET` read-only, `POST` create, `PATCH` partial update, `DELETE` remove); the status code that describes the outcome (`201` on create — with a `Location` naming the new resource when it has a URI the client can address right away — `204` where there is nothing to say back, `404` for a resource that is not there). A route that reads as a verb (`/do-something`) is a smell — check whether it is really an operation on a resource.

**Any departure is a decision, not an accident, and the owner signs off before it is written.** Existing departures are approved and carry their reason in the XML docs of the owning controller; a new one is agreed with the owner first, then recorded in the endpoint's remarks and in this file. Already agreed:

- **Three per-role sign-in paths** (`POST /auth/client-login|reseller-login|admin-login`) — one path per entrance, so a stale URL cannot point at an audience it was not built for.
- **RPC-style session actions** (`POST /auth/refresh`, `POST /auth/logout`, `GET /auth/csrf`, `GET /auth/me`) — no resource to name: refresh mints tokens, logout ends state across two stores, `csrf` and `me` are questions rather than things.
- **`GET /auth/me` beside `GET /auth/profile`** — two readings of "who am I": `me` is the cheap session identity the guest guard polls on every navigation; `profile` is the full account row with the login guard. Merging would put the guest guard's round trip behind a database read it does not need.
- **Three admin account actions as `POST {id}/…`** (`confirm-registration`, `block`, `unblock` under `admin/users`) — each is a state transition on an existing row; alternatives were worse: `PATCH {id}` with a status would carry all transition rules (restore `Unregistered` vs `Registered`, clear `registered_at`, revoke sessions) in the caller's payload, and `DELETE`/`PUT` cannot mean "confirm". Owned actions also let each answer its own code (`registration_confirmed`, `user_blocked`, `user_unblocked`) and refusal (`invalid_status`) instead of overloading `user_updated`. The rest of the surface is plain REST — see `docs/admin-users.md`.
- **`POST /admin/subscriptions/playlist-id`** mints a value rather than writing a resource (same reasoning as `POST /auth/csrf`); the form fills its read-only field from it. A `PATCH` flag meaning "generate something" would make a field write answer with a value the request did not name.
- **`GET`/`DELETE /admin/user-logs` share one permission** (`viewUserLogs`). There is no write permission for the audit log at all: a row is written by the flow it describes, never by an operator, and the only write this surface performs is the total erase. Reading the log and destroying it are the same evidence and therefore the same grant, plus a fresh antiforgery pair on the delete.
- **`DELETE /admin/user-logs` clears the whole collection regardless of the query string.** The button says "clear the user log", so a delete that obeyed a filter the caller did not send would wipe a different set from the one it named. It is the collection-level `DELETE` REST describes for "remove everything", not a filtered bulk delete wearing the same verb.
- **`GET`/`DELETE /admin/api-request-failures` share one permission** (`viewApiRequestFailures`) — the user-logs argument restated rather than assumed, because reusing it is a choice. There is no `editApiRequestFailures`: an operator never writes a row (the capability has no production write path at all), and the only write this surface performs is the total erase, so the grant that admits the read admits the clear, plus a fresh antiforgery pair on the delete.
- **`DELETE /admin/api-request-failures` clears the whole collection regardless of the query string.** Same reason as the user log's: the button says "clear the log", and a filtered delete would wipe a different set from the one it named.
- **`GET`/`DELETE /admin/stream-problems` use the parent resource's split grants** — `viewStreams` for the read and `editStreams` for the clear — and that is a deliberate departure from the two logs above, restated rather than assumed. This journal is not an audit trail with a grant of its own: it is a read of the streams' history and a change to what their surface holds, and the streams already have two grants. Reusing `viewStreams` for both would let a read-only grant destroy rows; a third permission would split one screen's access three ways. No new `UserPermission` member, no catalog change, no migration.
- **`DELETE /admin/stream-problems` clears the whole collection regardless of the query string.** Same reason as the user and refusal logs': the button says "clear the logs", and a filtered delete would wipe a different set from the one it named.
- **`admin/stream-problems` has no write route, and that absence is the fence.** A row is written by the future stream producer through `IStreamProblemService.RecordAsync` — trimmed, blank refused, cut to its column, committed with its own save, an exception never swallowed — and by the Development seeder; the collection answers `405` to every method it does not own, and no operator can type a journal line by hand. The refused-request log's fence, restated for a resource that does have a real parent to point at.
- **`GET`/`POST`/`DELETE /admin/mag-events` reuse the subscription grants** — `viewSubscriptions` for the read, `editSubscriptions` for the send and the clear, no new `UserPermission` member and no migration. The journal is the subscription surface's own record of what was sent to a device, so the grant that opens what a subscription holds opens its history, and the grant that changes it sends an event or wipes the record. Restated rather than assumed, like the stream problem journal's pair.
- **`DELETE /admin/mag-events` clears the whole collection regardless of the query string.** Same reason as the three logs' above: the button says "clear the journal", and a filtered delete would wipe a different set from the one it named.
- **`admin/mag-events` has no write route for a row, and that absence is the fence.** `PATCH`/`PUT`/`DELETE {id}` answer `405 method_not_allowed` because an event is a fact that was sent and rewriting the record of what happened is not a capability — those three verbs on a `{id}` path are answered by a fence action that reads neither the identifier nor the body, so an otherwise unknown path answers `405` rather than the generic `404`, and the collection answers the same for the methods it does not own. A send is the only write, and it is a `POST` on the collection because that is a create.
- **`POST /admin/source-replacements` is a `POST` on a verb-like collection.** The operation has no resource to name and no member of a collection to address: it scans *every* playback address in four tables - video stream sources, audio stream sources, on-demand sources and episode sources - and writes a replacement over every ordinal occurrence of a substring. `PATCH` requires a target, and no single target describes a run across four domains; per-domain endpoints would make the operator perform a client-side transaction with no server-side rule. The run itself is the thing created, so it is created with a `POST`, and the four-grant fence plus the antiforgery pair is what admits it. Scope, refusal codes and the in-place semantics are in `docs/admin-source-replacement.md`.
- **The support-ticket transitions are `POST {id}/read|unread|close|reopen`** under `admin/tickets` — each is a state transition with rules of its own (idempotency, which of the two unread flags it clears, whether the lifecycle admits it), and each answers its own code (`ticket_marked_read`, `ticket_marked_unread`, `ticket_closed`, `ticket_reopened`) instead of one `ticket_updated`. A `PATCH {id}` carrying a state would put those rules in the caller's payload, and `PUT`/`DELETE` cannot mean "mark read". The delete stays a plain `DELETE {id}`, which is the one verb that means what it says here.
- **The ticket surface has two fences, and both are absences.** There is no `POST /admin/tickets`: support is the account's door, so an operator answers conversations rather than opening one, and the collection answers `405 method_not_allowed` to that method through the shared status-page envelope. And `/auth/tickets` declares no close, reopen, delete or unread — declaring the end of a conversation and removing it are the operator's — so those four paths are answered by fence actions that read neither the identifier nor the body, because an undeclared `{id}` route would answer the generic `404`. Both surfaces answer the same `405`, proven at the wire by an integration test.
- **The ticket reads and writes reuse the account grants** — `viewClients|viewResellers|viewAdmins` for the reads, `editClients|editResellers|editAdmins` for every write, through the "any of" `PermissionAnyRequirement`, with no new `UserPermission` member, no catalog change and no migration. Reading a client's conversation is the same question as reading the client. A dedicated pair was rejected because the account grants already answer that question, and keeping it that way means a new screen does not duplicate a grant the operator already holds. **When the decision was taken the enum was `int`-based and only `1 << 30` was free; that part has since been reversed** — the enum is now `long` and the column `bigint`, because the transcoding-profile pair needed `1L << 30` and `1L << 31` (see `docs/admin-transcoding-profiles.md`). The ticket pair stays rejected on its own merits. The policies are coarse; the service narrows them to the row's role.
- **`GET /admin/backups` reuses `viewSettings` and its three writes reuse `editSettings`** — no new `UserPermission` member, no catalog change, no migration and no frontend permission-mirror change. The backup surface is the settings surface's own safety net: it reads and rotates what the installation's configuration produces, and it is configured from the same one-row resource, so the grants that open the settings open its backups. The two halves stay split - a group that may look at the configuration may look at the archives, and replacing the database is a change to what that surface holds, not a read of it. Restated rather than assumed, like the stream problem journal's pair.
- **`GET /reseller/dashboard` is a new top-level `reseller/` prefix, gated by the role alone.** A reseller area of its own rather than a route under `auth/`, where it would read as part of the account's own profile surface; the dashboard composes the balance, the live connections, the issued subscriptions and the account's log, so it belongs beside `admin/dashboard` and not under the account's door. The gate is `ResellerOnly` with **no permission requirement**, because the base `Reseller` group holds no permission at all (`UserPermissionCatalog` owns every member to `Admin`) - a stacked permission would deny the screen to its only legitimate caller. The subject is the token's `sub` and the route takes no identifier, so there is no reseller id to name and no oracle for another account's figures. There is no server-side cache: the admin dashboard's redis snapshot lives under one global key and cannot carry a per-reseller reading without a key per account or one value shared across them, so this one is assembled per request and marked `no-store`. No new `UserPermission` member, no catalog change, no migration.
- **`GET /reseller/credit-logs` and `GET /reseller/user-logs` are the same role-only gate, token subject and GET-only fence.** Two journals of the reseller's own history: the credit ledger scoped to `credit_logs.reseller_id = sub` and the audit log scoped to `user_logs.user_id = sub` - the reseller's own balance movements and events, never its clients'. Like the dashboard, the gate is `ResellerOnly` with **no permission requirement** (the base `Reseller` group holds none, so a stacked permission would refuse the only legitimate caller), the subject is the token's `sub` and the routes take no identifier, and a `resellerId`/`userIds`/`groupIds`/`ip`/`country`/`isp` in the query is ignored rather than honoured. Both reuse the admin surface's `ICreditLogService` / `IUserLogService` as-is - **no new Core/Application/DataAccess code, no migration, no new permission, no catalog change** - and both declare `GET` only: there is no clear command and no operator write, so every other method is `405 method_not_allowed`. The identity columns the admin contracts answer (reseller/issuer on the ledger, account/login name on the audit row) are deliberately omitted because the row is always about the caller. See `docs/reseller-logs.md`.
- **The reseller subscriptions area is the same role-only `reseller/` gate, narrowed per row with `404`.** `reseller/subscriptions`, `reseller/subscriptions/bulk`, `reseller/tariff-plans`, `reseller/servers/options` and `reseller/connection-logs` all carry `[Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]` with **no permission requirement**, for the reason the dashboard and the journals give (the base `Reseller` group holds none). The subject is the token's `sub`; no route takes a reseller identifier and a `creatorId`/`resellerId` in a query is ignored. Ownership is narrowed **per row** through one service gate, so a row that belongs to another reseller answers the **same** `404 subscription_not_found` as a row that does not exist - never a `403`, which would be the existence oracle the fence exists to prevent - and a foreign id in a bulk selection is that row's own `subscription_not_found` entry, not a whole-request `404`. An owner is resolved by **typed username** and found only when it is the caller itself or a `Client`; an `Admin`, another `Reseller` and an unknown name are indistinguishable (`{ found: false }`), and the create re-resolves the name so the lookup is UI state, not authority. A plan is **mandatory**, availability follows the resolved owner's group (`SubscriptionRules.IsAvailableToOwner`), the resolved owner/plan are **immutable** (the patch declares the plan/owner fields only to refuse a sent one by name), and every plan-owned value is derived from the plan. A charged create/prolong runs the **conditional decrement** (`credits >= cost`, one `credit_logs` row with `issued_by_id = null`, zero cost = no charge/log) inside the `IUnitOfWork` transaction seam, so parallel requests cannot overdraw and a failed insert rolls the money back. **402 Payment Required for `insufficient_credits` is a recorded departure** (the request is well-formed; the balance is the refusal). Bulk allows exactly `prolong|change-server|clear-server|delete-playlist|delete-mag|delete-enigma2` and refuses `change-tariff|change-creator|delete|block-owner` by name. The plans, servers and connection-log controllers declare **reads only** and answer every other method `405 method_not_allowed`; `PUT`/`DELETE /reseller/subscriptions/{id}` answer `404 subscription_not_found` (that operation does not exist). `POST /reseller/subscriptions/playlist-id` restates the recorded mint-a-value departure. The additive `tariffPlanCost` on the list row (and on `AdminSubscriptionItemResponse`) is a projection only. **No new `UserPermission`, no catalog change, no migration** - every table and column already existed. See `docs/reseller-subscriptions.md`.
- **The reseller content area is the same role-only `reseller/` gate over the global catalogue, source-free and read-only.** `reseller/video-streams`, `reseller/audio-streams`, `reseller/video-on-demand`, `reseller/series`, `reseller/series/{id}`, `reseller/series/{seriesId}/episodes`, `reseller/bouquets`, `reseller/bouquets/{id}/content` and `reseller/content-categories` carry `[Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]` with no permission requirement (the base `Reseller` group holds none) and read the whole installation's content rather than reseller-owned rows. Every response is an exact safe allowlist in `Contracts/ResellerContent/` that never carries a source, active source, file, restream setting, EPG source id/key, subtitle/playback/image address, transcoding/server/archive reference, admin series metadata, or bouquet `available` list; only `hasEpg` (the shared `VideoStreamEpg.Configured` rule) represents the guide. The source-free episode read is a dedicated path (`IResellerEpisodeService` -> `IEpisodeRepository.GetResellerPageAsync`) whose search matches the display name only, while the admin episode search (name or source, with source) is unchanged. Bouquet content answers `members` only. All controllers declare `GET` only and answer every admin write/bulk/import/transcode/state path and per-row/subresource path with explicit `405 method_not_allowed` fences that read no body or identifier and require no CSRF; every read is `no-store`. No new `UserPermission`, catalog change, migration or dependency; existing admin behavior is unchanged. See `docs/reseller-content.md`.
- **The client cabinet is the same role-only gate over caller-owned rows and the active catalogue, with bounded self-service controls.** `client/dashboard`, `client/subscriptions`, `client/servers/options`, `client/tariff-plans`, `client/connection-logs`, `client/video-streams`, `/audio-streams`, `/video-on-demand`, `/series`, `/series/{id}`, `/series/{seriesId}/episodes` and `/bouquets` carry `ClientOnly` with no new permission and narrow every read by the token's `sub`; a foreign or missing subscription answers the same `404 subscription_not_found` (a connection-log foreign/missing `subscriptionId` answers an empty page with `total: 0`). Every read is `no-store`, GET-only and fenced with `405 method_not_allowed` that reads no body or identifier; contracts are exact minimal allowlists, the content catalogue is active-only with name-only search and no content-categories or bouquet-content child, and the preferred-server picker answers only `{id, name}` from the ordered server options. The client writes are `PATCH /client/subscriptions/{id}` and `POST /client/subscriptions/playlist-id` (a no-write mint). The PATCH accepts exactly eight case-sensitive JSON keys: `playlistId`, `magMac`, `enigma2Mac`, `ipWhitelist`, `userAgentWhitelist`, `preferredServerId`, `clearPreferredServer` and `isIspLock`. Capability (`identifierEditing`) comes from the attached plan's support flags and whether the service is already present; existing identifiers may only be replaced (never added or cleared), and the UI mints playlist ids through POST rather than accepting free-form entry. Allowlists keep/clear/replace per `SubscriptionRules`; the preferred server set/clear vocabulary probes an existing server and refuses a contradictory set+clear in one body; `isIspLock` is a strict boolean stored admin-parity flag (no new enforcement, editable on any own row); every other JSON field including `isCountryLock`/`isStbLock` is refused by canonical camelCase name collision-safely. CSRF precedes ownership 404 precedes field rules; duplicates are 409 keyed by field; unchanged is a 200 no-op with no audit row; success and mint set no-store. See `docs/client-cabinet.md`.
- **The restore is `POST /admin/backups/{fileName}/restore`, and that is a REST departure.** A restore is a state transition of the whole database rather than a write to a resource: `PUT {fileName}` meaning "make the database this file" would dress destruction-and-replacement as an update, and the archive is never a client-editable resource. It is the same reasoning family as `POST {id}/confirm-registration|block|unblock` under `admin/users`. The interruption it causes is accepted and global, and sessions roll back to the backup instant because `refresh_tokens` is inside the dump; Redis is not restored. See `docs/admin-backups.md`.
- **There is no `PATCH /admin/backups/settings`, and the three backup settings are edited only on `/admin/settings`.** `PATCH /admin/settings` is a full write of the whole row, so a second editing surface on the backups screen would send seventeen values it never showed and clobber them. `/admin/backups` echoes the three values read-only and links back to the page that owns them.

The May 2026 REST pass collapsed five `POST /auth/profile/*` change endpoints into one `PATCH /auth/profile` and renamed `register`/`password` into `registrations`/`password-resets`. `POST /auth/registrations` answers **201 — deliberately without `Location`**: the row has no client-addressable URI yet — `/auth/profile` answers 401 for its own owner until the mailed code confirms it, and a pending-registration URI addressable by email would be the enumeration oracle the refusal policy exists to avoid (reasoning in the action's remarks; RFC 9110 makes the header a SHOULD and this is the case it leaves open).

Every private read (`me`, `profile`, `sessions`, `active-sessions`, `geo/lookup`, `csrf`) carries `Cache-Control: no-store` through `ApiControllerBase.NoStore()` — a shared cache keeping one of those bodies would hand one visitor's account to the next.

**Exactly one change kind per PATCH** — the staged-confirmation flow holds one pending change at a time, and the time zone (applied at once, no captcha, its own attempt window) must never share a request with a password change (mailed code, revokes sessions): the endpoint refuses a body naming two kinds with `validation_failed` rather than guessing an order. Contract shape: `{ currentPassword?, username? | email? | newPassword? | loginGuard? | timeZone? }`; absent means "leave it alone", an empty `timeZone` clears the preference.

## Conventions

- Block-scoped namespaces (`namespace X { ... }` with the type indented inside), `using` directives at the top — not file-scoped. Root namespace is `Fluxy.API`; the old `Refluxy.*` rename is complete.
- **API contracts are grouped by feature**: `Fluxy.API/Contracts/<Feature>/` holds the request/response types one controller speaks; the folder name is the namespace segment — `Fluxy.API.Contracts.Authentication`, `Fluxy.API.Contracts.Users`, and so on. Types more than one feature names — `MessageResponse`, the bulk answers, `FieldErrorKeys` — live in `Fluxy.API.Contracts.Common`. A contract belongs in `Common/` the moment a second feature needs it.
- `ImplicitUsings` and `Nullable` are enabled in all 6 projects.
- **One type per file**, in every layer: the file name is the type name. A type only one other type uses is still its own file.
- **Comments in project files are English** — code, config, and this rule. Russian stays where it belongs: this document and human prose, not source. Prefer XML doc comments (`///`) over inline.
- **Commit messages are English and short** — one-line subject, a few lines of body at most, only when the change genuinely needs it.
- Identifier naming is standard .NET (`FluxyDbContext`, not `FluxyContext`/`DBContext`); folder names are `Configurations/`, `Entities/`, `Context/`, `Migrations/`, `Repositories/`.

## Topic files — read on demand

Do not read these speculatively. Open exactly the file(s) whose trigger matches the task. Each lives in `docs\`; each links back here.

| File | Read when |
|---|---|
| [docs/auth.md](docs/auth.md) | auth, JWT/cookies/token rotation, Redis sessions, login guard/GeoIP allow lists, User entity/passwords, first admin |
| [docs/sessions-api.md](docs/sessions-api.md) | `GET /auth/sessions` or `GET /auth/active-sessions` (+ its two revokes), or their frontend pages |
| [docs/data-and-infra.md](docs/data-and-infra.md) | EF Core/DbContext/migrations, Redis, GeoIP databases, compose.yaml/services, `.env`/secrets, credential rotation, container verification |
| [docs/registration.md](docs/registration.md) | registration/confirm endpoints, registration error codes, reCAPTCHA, email/SMTP, "decisions worth not re-litigating" |
| [docs/http-pipeline.md](docs/http-pipeline.md) | middleware order/Program.cs, CSRF, CORS, HTTPS/forwarded-proto, clients off this machine, dev-mode behavior, rate limiting/throttling |
| [docs/admin-users.md](docs/admin-users.md) | `admin/users` endpoints, account CRUD, block/unblock/confirm-registration, admin-side login-guard edits |
| [docs/admin-user-groups.md](docs/admin-user-groups.md) | `admin/user-groups`, permissions/roles |
| [docs/admin-content-categories.md](docs/admin-content-categories.md) | `admin/content-categories` CRUD, `PUT /admin/content-categories/order`, category uniqueness per `ContentType` |
| [docs/admin-video-streams.md](docs/admin-video-streams.md) | `admin/video-streams`, stream bulk operations, M3U playlist import |
| [docs/admin-audio-streams.md](docs/admin-audio-streams.md) | `admin/audio-streams` (two kinds, bulk menu, import, its permissions) |
| [docs/admin-video-on-demand.md](docs/admin-video-on-demand.md) | `admin/video-on-demand` CRUD/metadata, `play` redirect vs relay, transcode stub, VOD M3U import |
| [docs/admin-series.md](docs/admin-series.md) | `admin/series` and `/episodes` CRUD, add-season folder scan (`series_season_created`), series/episode bulk |
| [docs/admin-epg-sources.md](docs/admin-epg-sources.md) | `admin/epg-sources` programme guide source CRUD, `/channels` stream join, `days_keep`/`epg_source_in_use` |
| [docs/admin-subscriptions.md](docs/admin-subscriptions.md) | `admin/subscriptions` CRUD, tariff-plan derivation and clearing, expiry/prolong arithmetic, subscription bulk |
| [docs/admin-connection-logs.md](docs/admin-connection-logs.md) | `admin/connection-logs` list/filters (including the inclusive `startedFrom`/`startedTo` range), clear-all `DELETE`, `activeConnectionCount` on subscriptions |
| [docs/admin-credit-logs.md](docs/admin-credit-logs.md) | `admin/credit-logs` list/filters (including the inclusive `dateFrom`/`dateTo` range), clear-all `DELETE`, `users.credits`, the create/update log row and its atomicity |
| [docs/user-logs.md](docs/user-logs.md) | the user audit log: `user_logs` shape, the ten record types, `ViewUserLogs`, the description convention, the fail-open write path and `admin/user-logs` |
| [docs/api-request-failures.md](docs/api-request-failures.md) | the refused public-API request log: `api_request_failures` shape, the six reasons and wire names, `ViewApiRequestFailures`, the query contract, the write-path fence, the Development seeder and `admin/api-request-failures` |
| [docs/stream-problems.md](docs/stream-problems.md) | the stream problem journal: `stream_problems` shape (FK CASCADE to `video_streams`, no name snapshot), the split `viewStreams`/`editStreams` grants, the query contract, the write-path fence (`RecordAsync`), the Development seeder and `admin/stream-problems` |
| [docs/mag-events.md](docs/mag-events.md) | the MAG event journal: `mag_events` shape (FK CASCADE to `subscriptions`, no MAC snapshot, defaults in the service), the reused `viewSubscriptions`/`editSubscriptions` grants, the query contract, the send rules per operation (`need_confirm` forced for `sendMessage`, payload dropped for four, `playChannel` uuid shape), the ratified `validation_failed`/`mag_device_missing` pair, the `event`/`eventType` asymmetry, the clear and the `405` row fence (`admin/mag-events`) |
| [docs/admin-source-replacement.md](docs/admin-source-replacement.md) | `admin/source-replacements`, the four-grant fence, the four playback columns it may write, the ordinal all-occurrence rule, the per-entity refusal codes, the in-place/one-save semantics, `active_source` staleness and the no-index scan |
| [docs/tickets.md](docs/tickets.md) | the support tickets: `tickets`/`ticket_replies` shape (cascades, `SET NULL` author), the derived status matrix (closed > viewer's flag > read), `read_at` receipts, the reused account grants and the rejected dedicated pair, the query contract, the full code list, the computed `lastReplyAt`, the `POST {id}/…` departure, the `405` fences and the frontend's polling note |
| [docs/admin-transcoding-profiles.md](docs/admin-transcoding-profiles.md) | `admin/transcoding-profiles`: the ffmpeg option table and its wire names, the create defaults, the guarded seed, the query contract, the four `transcoding_profile_id` references with the three-state PATCH, the in-use refusal, the permission pair that widened `UserPermission` to `long`, and the options endpoint's four-grant gate |
| [docs/admin-servers.md](docs/admin-servers.md) | `admin/servers`: the field and sentinel table, the full-write PATCH, the query contract, the seeded main row and its editable-but-not-deletable rule, the identity chain (`Servers:MainIp`, `Servers:MainPort`, `Urls`), the codes, and the `viewServers`/`editServers` pair |
| [docs/client-cabinet.md](docs/client-cabinet.md) | `client/dashboard`, `client/subscriptions`, `client/servers/options`, `client/tariff-plans`, `client/connection-logs`, `client/video-streams`, `/audio-streams`, `/video-on-demand`, `/series`, `/series/{id}`, `/series/{seriesId}/episodes`, `/bouquets`: the role-only gate with no permission, token-subject ownership and identical `404 subscription_not_found` (connection-log foreign/missing `subscriptionId` = empty page), GET-only `405` fences beside the bounded eight-field `PATCH` self-service edit and `POST /client/subscriptions/playlist-id` mint (capability derivation, generated-only playlist replacement, allowlists, preferred server, stored `isIspLock` without new enforcement, forbidden-field refusal, CSRF/404/409/400 order, no status gate, no audit), the minimal `{id,name}` client server picker, exact minimal allowlists, active-only catalogue scope, name-only search, no content categories or bouquet content child, and the `/client` production Accept split |
| [docs/reseller-dashboard.md](docs/reseller-dashboard.md) | `reseller/dashboard`: the role-only gate with no permission (the base Reseller group holds none), the subject from the JWT `sub` and no identifier on the route, `active subscription` = exactly `SubscriptionStatus.Active` (composed over `TimeProvider`) as one definition for the count and the list, the live connection as `ended_at IS NULL` joined to `subscriptions.reseller_id` in one grouped read (`COUNT(*)` + `COUNT(DISTINCT user_id)`), the activity as the subject's own `user_logs`, credits as the stored `users.credits` column, the absent server cache (`fluxy:dashboard:v1` is global), the no-store answer, the `401`/`403` refusal table, and the new `/reseller` prefix and its production Accept split |
| [docs/reseller-logs.md](docs/reseller-logs.md) | `reseller/credit-logs` and `reseller/user-logs`: the endpoint/query/refusal table, the role-only gate and why (no permission on the base Reseller group), the token subject and the no-identifier rule, the GET-only fence (no clear, no operator write, `405` on every other method), the reuse of `ICreditLogService`/`IUserLogService` with no Core/DataAccess change or migration, and the omitted identity columns |
| [docs/reseller-subscriptions.md](docs/reseller-subscriptions.md) | `reseller/subscriptions`, `/bulk`, `/tariff-plans`, `/servers/options`, `/connection-logs`: the endpoint/query/refusal table, the role-only gate and why, the token subject and the no-identifier rule, the ownership-`404`-not-`403` rule, owner resolution (self or `Client` only; admin/other reseller = not found), plan-mandatory and owner-group availability, resolved owner/plan immutability, the atomic conditional credit spend (`402 insufficient_credits`, one `credit_logs` row with a null issuer, zero cost = no charge/log, the transaction seam), the six-action bulk allowlist and per-row verdicts, the read-only `405` fences, the additive `tariffPlanCost`, and the departure list |
| [docs/reseller-content.md](docs/reseller-content.md) | `reseller/video-streams`, `/audio-streams`, `/video-on-demand`, `/series`, `/series/{id}`, `/series/{seriesId}/episodes`, `/bouquets`, `/bouquets/{id}/content`, `/content-categories`: the endpoint/query/refusal table, the role-only gate with no permission, global catalogue scope, the GET-only `405` fence matrix, exact source-free allowlists and forbidden fields, the `hasEpg` rule, the dedicated source-free episode read with name-only search (admin search unchanged), members-only bouquet content (`available` omitted), and no migration/dependency/permission change |
| [docs/admin-dashboard.md](docs/admin-dashboard.md) | `admin/dashboard`: the D1 stats contract assumption (A1, plain HTTP, one adapter), D2 attribution by the real `server_id` and the unattributed tail, D3 the all-three-grants gate on one policy, D4 stream definitions, D8 `serversUnavailable`, D9 every row including disabled ones, D10 no new dependency, D11–D13 the main row measured in-process (process uptime, process-vs-budget RAM, reachable-volume disk, whole-interface network, the bounded 250 ms–60 s window, the answering cold start and the one-wait memo), D14 Disabled+Available, and the 10-second fail-open redis snapshot cache |
| [docs/admin-settings.md](docs/admin-settings.md) | `admin/settings`, `admin/mag-settings` and `auth/public-settings`: the two one-row tables and their defaults, the full-write PATCH and the write-only reCAPTCHA secret, the `viewSettings`/`editSettings` pair, the three settings enforced in this pass (reCAPTCHA, trials, email service name) and the deferred list, the bootstrap-copy-once rule and the snapshot cache |
| [docs/admin-backups.md](docs/admin-backups.md) | `admin/backups`: the directory of archives and the no-metadata-on-disk rule, the naming/rotation rules, the Docker-exec `pg_dump`/`pg_restore` mechanism and its version constraint, the six excluded log tables, the restore sequence and its accepted outage, the scheduler's period buckets, the reused settings grants, the 405 fences and the thin `scripts/backup-db.ps1` caller |
