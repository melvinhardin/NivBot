# NivBot: notes for AI coding agents (and humans)

A Discord bot for an Old School RuneScape clan: skill/boss tasks, points, achievement roles, competitions.
C# / .NET 10, NetCord (Discord), EF Core + PostgreSQL. User docs are in README.md.

## Commands

```
dotnet build NivBot.slnx -p:TreatWarningsAsErrors=true   # CI fails on any warning
dotnet test --solution NivBot.slnx                         # unit tests; integration tests need Docker running
dotnet ef migrations add <Name> --project NivBot           # after ANY change in NivBot.DataLayer
docker compose up -d                                       # local PostgreSQL + pgAdmin (localhost:5050)
```

Integration tests (NivBot.Tests/Integration) start a PostgreSQL container with Testcontainers and are skipped
without Docker. CI sets NIVBOT_REQUIRE_DOCKER=true, so there they must pass.

## Layout

- `NivBot.DataLayer/`: EF Core models (`Models/`), their configuration (`TypeConfiguration/`), seed data (`Seed/`).
- `NivBot/Features/<Feature>/`: one folder per feature. `*Module.cs` = Discord commands (thin: defer, call the
  service, render the reply), `*Service.cs` = logic and database work, `*Result.cs` = outcome enums/records.
- `NivBot/Features/Shared/`: helpers used by several features (stats refresh, locks, formatting, autocomplete).
- `NivBot/ExternalServicesLayer/`: typed HttpClients for the OSRS hiscores, TempleOSRS and Wise Old Man.
- `NivBot/Hosting/ServiceRegistration.cs`: every DI registration. A new service goes here.
- `NivBot/Migrations/`: generated, never edit by hand.
- `NivBot.Tests/Unit` (pure logic, fake HTTP), `NivBot.Tests/Integration` (real PostgreSQL).

## Rules that keep the bot correct

- **Pay out only with `GoodplaceContext.AddToWalletAsync`**, never by changing `Wallet` properties. It is an
  atomic SQL add; read-modify-write loses payouts when two features pay at once. Use a transaction when the
  payout belongs with other changes (see `GoodplaceTaskService.CompleteTaskAsync`). Take points away only with
  `GoodplaceContext.TryRemovePointsAsync` and currency with `TryRemoveCurrencyAsync`: they check the balance in the same
  statement so it never goes below 0.
- **Task actions hold the user's lock** (`LockRegistry.ForUser(discordId)`): Discord delivers double clicks, and
  without the lock a finished task is paid twice. Collection log syncs hold `LockRegistry.CollectionSync`.
  The locks are in-process: only one instance of the bot may run.
- **Every command defers first** (`RespondAsync(InteractionCallback.DeferredMessage(...))`) and always answers,
  catching and logging exceptions. Discord gives 3 seconds for the first response, external calls take longer.
- **External API failures** are checked with `ExternalFailure.IsExpected(ex)`; it includes the Polly exceptions
  from the resilience handlers configured in `ServiceRegistration`. Never retry POST requests.
- **OSRS names** go through `OsrsNames.Normalize` before they are stored or compared.
- **XP and kill counts come from TempleOSRS**, then Wise Old Man when Temple is behind the database
  (`OsrsAccountStatsService`). Only `/addcharacter` and `/syncactivities` call the hiscores; don't add other callers.
  Stats that are behind (`IsBehind`) are never applied, the member is told to update Temple instead.
- **Jagex blocks IPs that call the hiscores too often.** Call them only through `IOsrsHighscoreService`: its
  `HiscoresThrottle` sends one request per `Osrs:MinimumRequestInterval` (30 s), reuses a recent answer and pauses
  after a 403/429/503. Never add retries to the hiscores client, never call it in parallel, and never lower the interval below 5 s.
- Unranked values are -1 (Temple and Wise Old Man also write 0, `TrackedStats` turns that into -1); never overwrite a known value with -1 (see `ApplyStats`).
- Messages never ping: set `AllowedMentions = AllowedMentionsProperties.None` when a message contains mentions.
- New settings: a class implementing `IValidatedOptions`, bound with `BindValidated` in `ServiceRegistration`,
  documented in `NivBot/appsettings.example.json`, and added to `compose.yaml` when production needs it.
- Secrets (Discord token, group keys) only in `appsettings.json` (gitignored) or `.env`. Never commit them.

## Style

File-scoped namespaces, primary constructors, `async` all the way, comments that say *why*. Keep the existing
comment voice: short, plain sentences. Pure decision logic goes in static methods (e.g. `RoleDecisions`) so it can
be unit tested without Discord or a database. Add a test with every behaviour change.

## Pipeline

`.github/workflows/ci-cd.yml`: build + tests + docker image on every PR; on main it also pushes
`ghcr.io/melvinhardin/nivbot` and deploys when the deploy variables are set. Dependabot opens weekly update PRs;
merge them when CI is green. Stay on .NET 10 (LTS) unless an upgrade is planned on purpose.
