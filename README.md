# NivBot
Personal project for discord, osrs and other things

## Setup

1. Copy `NivBot/appsettings.example.json` to `NivBot/appsettings.json` and fill in the Discord token and connection string
   (and the Temple / Wise Old Man group settings if you use them).
2. Start the database: `docker compose up -d`
3. Run the bot (from Visual Studio or `dotnet run --project NivBot`). Pending migrations are applied on startup.
4. In Discord, run `/syncactivities` once (and again after Jagex adds bosses), then `/syncitems`.
5. Give the bot the **Manage Roles** permission and drag its role above every role it should hand out.

The bot refuses to start with a missing token or connection string, or an invalid setting, and says which one.

## Development

Requires the .NET 10 SDK (or newer) and Docker. `CLAUDE.md` has the conventions, also for AI coding agents.

```
dotnet build NivBot.slnx
dotnet test --solution NivBot.slnx
```

The tests in `NivBot.Tests/Unit` need nothing; the ones in `NivBot.Tests/Integration` start a throwaway PostgreSQL
container and are skipped when Docker isn't running. A test also fails when the model has changes without a migration.
After changing anything in `NivBot.DataLayer`, add a migration:

```
dotnet ef migrations add <Name> --project NivBot
```

Work on a branch and open a pull request: CI builds it (warnings are errors), runs all tests and builds the docker
image. Dependabot opens weekly pull requests for package updates; merge them when CI is green.

## Running in docker

Put the settings in a `.env` file next to `compose.yaml` (gitignored):

```
DISCORD_TOKEN=...
POSTGRES_PASSWORD=...
TEMPLE_GROUP_ID=...
TEMPLE_GROUP_KEY=...
WOM_GROUP_ID=...
WOM_GROUP_VERIFICATION_CODE=...
LEADERBOARD_CHANNEL_ID=...
# Optional
POSTGRES_VERSION=18
BACKUP_KEEP_DAYS=14
NIVBOT_TAG=latest
```

Then `docker compose --profile bot up -d` (add `--build` to build from your checkout instead of pulling the image).
`POSTGRES_PASSWORD` only takes effect when the database volume is created; an existing volume keeps its password.
Container logs are rotated (5 × 10 MB per container): `docker compose logs -f nivbot`.

## Deployment (CI/CD)

`.github/workflows/ci-cd.yml` runs on every pull request and push. On a push to `main` it also publishes the image
to `ghcr.io/melvinhardin/nivbot` (tags `latest` and `sha-<commit>`) and, once configured, deploys it:

1. On the server: install Docker, clone this repository, create `.env` (see above) and log in to the registry once
   with a GitHub token that has `read:packages`: `docker login ghcr.io -u <github user>`.
2. Create an SSH key pair for deploys and add the public key to the server's `~/.ssh/authorized_keys`.
3. In GitHub, Settings → Secrets and variables → Actions:
   - variables `DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_PATH` (the clone on the server)
   - secrets `DEPLOY_SSH_KEY` (the private key) and `DEPLOY_KNOWN_HOSTS` (output of `ssh-keyscan <host>`)
4. Optional: Settings → Environments → `production` → required reviewers, to approve every deploy by hand.

The deploy runs `git pull`, `docker compose --profile bot pull nivbot` and `up -d` on the server. Without
`DEPLOY_HOST` the job is skipped and you update by hand with the same commands.
To roll back, set `NIVBOT_TAG=sha-<older commit>` in the server's `.env` and run `docker compose --profile bot up -d`.

## Backups

With the `bot` profile, the `backup` service writes `backups/nivbot-<date>.dump` every day and deletes dumps older
than `BACKUP_KEEP_DAYS`. Copy that folder somewhere else now and then. To restore a dump (stop the bot first):

```
docker compose --profile bot stop nivbot
docker compose exec -T postgres pg_restore -U postgres -d postgres --clean --if-exists < backups/nivbot-<date>.dump
docker compose --profile bot start nivbot
```

## Upgrading PostgreSQL

The database image is pinned to a major version (`POSTGRES_VERSION`, default 18) because a new major can't read
the old data directory. To move to a new major: make a fresh dump, stop everything, remove the volume
(`docker volume rm <project>_postgres_data`), set the new `POSTGRES_VERSION`, start postgres and restore the dump
as above. If your database was created by the old `postgres:latest` image, check its version first:
`docker compose exec postgres psql -U postgres -c "show server_version"` and set `POSTGRES_VERSION` to match.

## Commands

| Command | Who | What |
|---|---|---|
| `/register` | everyone | Register with the bot |
| `/addcharacter` | everyone | Link an OSRS account (can link several) |
| `/removecharacter` | everyone | Unlink one of your own OSRS accounts |
| `/removemembercharacter` | admins | Unlink an OSRS account from a member |
| `/skilltask`, `/bosstask` | everyone | Show the current task, get a new one when it's done. Buttons to skip (one free per day, then 5 currency) or block (capped) |
| `/taskblocks` | everyone | Remove blocked tasks |
| `/synccollection` | everyone | Update your collection log from TempleOSRS (points for new items) |
| `/points` | everyone | Your points and rank |
| `/leaderboard` | everyone | The top 10; also reads the newest items and updates the leaderboard channel |
| `/updateroles` | everyone | Check your achievements, update your roles right away and see which badges you are close to (only you see it) |
| `/syncactivities`, `/syncitems`, `/syncgroupitems` | admins | Sync activities, collection log items, group collection logs |
| `/givepoints` | admins | Give a registered member points (no currency), 1 to 10,000 at a time |
| `/removepoints` | admins | Take points (no currency) from a member, never below 0 |
| `/items edit`, `list`, `import` | admins | Change and show the points collection log items give |
| `/setbosspoints` | admins | Bonus points for a boss task of that boss |
| `/roles add`, `remove`, `list`, `import`, `sync` | admins | Manage the roles the bot hands out |
| `/competition create`, `list`, `delete` | admins | Skill / boss competitions on Wise Old Man or TempleOSRS |

## Daily leaderboard

Set `Leaderboard:ChannelId` (`LEADERBOARD_CHANNEL_ID` in `.env`) to a channel id (Discord developer mode:
right-click the channel, Copy Channel ID) and restart the bot. It posts the top 25 there shortly after starting and
updates it every day at `Leaderboard:RefreshTime` (UTC, default midnight). The bot edits the same message each day
instead of posting a new one, so give the leaderboard a channel of its own; read-only for members works well.
The bot needs View Channel, Read Message History and Send Messages there. If the message is deleted, the next
refresh posts a new one.

`/leaderboard` does the same refresh right away. When `Temple:GroupId` is set, both first read the group's new collection
log items from TempleOSRS (at most once a minute), so their points count. Members outside the Temple group use
`/synccollection` for that. In the leaderboard channel itself only you see the answer.

A second message under it shows the last 10 items that gave points, with the account and member that found them. It is
updated together with the leaderboard. The time shown is when the bot saw the item on TempleOSRS, not when it dropped.

## Item points

New collection log items pay points and the same amount of currency. Finds come from TempleOSRS: `/synccollection` for
your own accounts, and every `Roles:SyncInterval` for the whole Temple group when `Temple:GroupId` is set. The first
sync of an account only records what it already has and pays nothing. It only counts once the bot knows every item in
the log, so run `/syncitems` before members sync, and again when Jagex releases new items.

Manage the items with `/items`, like `/roles`. `items-import.csv` holds the clan's baseline: run `/syncitems`, then
upload it with `/items import`. Pets give 100 points, jars 75, the four megarares (Twisted bow, Tumeken's shadow, Scythe of
vitur, Obligator) 50 and the other listed items 10. Items that aren't in the file keep their points.

Items are never deleted: `/items edit` with 0 points stops one from paying. The first `/syncitems` adds the whole
collection log at 0 points, so the baseline decides what pays. Items that later syncs add (new releases) start with 10
points. A sync never changes the points of items that are already there. The list of pets is TempleOSRS's `all_pets` category.

## Tasks

Task progress is summed over all linked accounts and read whenever a task command is used, see
[Where XP and kill counts come from](#where-xp-and-kill-counts-come-from).
Goals are sized to `Tasks:MinHours`–`Tasks:MaxHours` using the rates in the `SkillRates` and `Bosses` tables,
seeded from [Wise Old Man](https://github.com/wise-old-man/wise-old-man)'s efficiency rates and scaled by
`Tasks:SkillRateMultiplier` / `Tasks:BossRateMultiplier`. Tune rates in pgAdmin; a skill or boss without a rate is never assigned.
A skill task that rolls more than `Tasks:MaxSkillXp` (300,000) XP uses the same roll on that maximum instead, which gives
180,000 to 300,000 XP.
One skip per task type is free every `Tasks:SkipCooldown` (24 hours). Until the next free one, a skip costs `Tasks:SkipCost`
(5) currency, as often as the member can pay; the price is on the button. Points are never used for this, and a bought skip
doesn't move the free one. Set `Tasks:SkipCost` to 0 to allow only the free skip.
A Nightmare task counts Phosani's Nightmare too; a Phosani's Nightmare task counts only Phosani's (`BossVariants`).
Bosses nobody should get (e.g. Mimic, Hespori, Skotizo) go in the `GlobalActivityBlockLists` table.

### Where XP and kill counts come from

Tasks and roles read each linked account from TempleOSRS. XP and kill counts never go down, so when any of them is lower
than what the bot already knows, Temple is behind and the bot asks Wise Old Man. If that is behind too (or neither site
tracks the account), the last known stats are used and the member is told to update their TempleOSRS, with a link.
A sync that is only a few hours old isn't "behind", so a running task also shows how old the stats are.

Only `/addcharacter` (the starting stats of a new character) and `/syncactivities` (the list of bosses) read the OSRS
hiscores. Jagex blocks IPs that ask those too often, so the bot sends at most one request every
`Osrs:MinimumRequestInterval` (30 seconds), and stops for 15 minutes when the hiscores answer "too many requests".

After a name change in the game, or when XP was rolled back, the account stays "out of date". Remove the character and
add it again to start from the current hiscores.

### When Jagex adds a boss

1. Run `/syncactivities`. It adds the new hiscores entry and lists the ones that aren't bosses for the bot yet.
2. For a new boss, add a row to `WiseOldManRates.Bosses` in `NivBot.DataLayer/Seed` (kills per hour and metric key
   from Wise Old Man's `main.ehb.ts` and `metric.enum.ts`, the Temple key from templeosrs.com/js/skill_data.js;
   `IsRaid = true` for a raid) and run `dotnet ef migrations add <BossName> --project NivBot`. After the deploy it
   counts for boss tasks, total boss KC and (for raids) raids completed.
3. Optionally add a badge for it to `roles-import.csv` and import that again.

Don't add the row by hand in pgAdmin: the migration would then fail on the existing row.
Removing a character (`/removecharacter`, `/removemembercharacter`) deletes its stats, collection log and found items.
Running tasks keep the progress made so far; a skill task that none of the remaining characters can finish (all at 200m XP)
is replaced. Points and roles stay with the member. A removed character can be linked again, by anyone, and starts with a
first collection log sync that pays nothing.

Completing a boss task pays `Tasks:PointsPerTask` plus the boss's own points (`/setbosspoints`).

## Roles

Each role rule is a metric, a threshold and a Discord role:

| Metric | Measures | Over linked accounts |
|---|---|---|
| `ActivityScore` | KC / score of one boss or activity (e.g. Vorkath, Clue Scrolls (all)), or of several added up: `Dagannoth Prime + Dagannoth Rex + Dagannoth Supreme` | added up |
| `TotalBossKc` | KC of all bosses in the `Bosses` table | added up |
| `RaidsCompleted` | CoX, ToB and ToA (all modes) | added up |
| `CollectionLogItem` | an item in the TempleOSRS collection log (e.g. Fire cape) | added up |
| `TotalLevel`, `TotalXp` | overall level and XP | best account |
| `SkillsAt99`, `SkillsAt200m` | number of skills at 99 / 200m XP | best account |
| `SkillLevel` | level in one skill | best account |

- Roles with the same **tier group** are tiers of one badge: a member keeps only the highest tier, lower tiers are removed.
  Otherwise the bot never removes roles, and never touches roles without a rule (manual badges like CA tiers or the quest cape).
- Nothing about roles is posted publicly. The sync adds badges silently; a member sees their new badges, and the
  badges they are close to (past the rule's **close trigger**), only in their own private `/updateroles` reply.
- Every `Roles:SyncInterval` the bot syncs the Temple group collection logs (if `Temple:GroupId` is set) and checks every member.

Two files hold the roles of the clan's Discord server (the role ids only exist there); import both with `/roles import`:

- `roles-import.csv`: the boss Expert badges. Each takes about 50 hours of kills at the boss's rate in the `Bosses`
  table (Wise Old Man's kills per hour), with the close trigger at 90%. Badges over several bosses (DK's, CoX, ToB, ToA,
  Gauntlet, Nightmare) add up the KC of all of them and count the hours at the first boss's rate. Hespori, Mimic,
  Wintertodt, Tempoross and Zalcano keep the old bot's numbers: the first two can't be fought at will and the others
  have no kills per hour.
- `roles-badges.csv`: total level, total XP, total boss KC, raids, clues, 99s, 200m, max cape, fire and infernal cape.
  The 100k Total Boss KC row has no role id yet: fill it in (Developer Mode → right click the role → Copy Role ID).

Importing again replaces the rules of the roles in the file. Role ids that don't exist in the server are rejected,
so check the report; on a test server every row is rejected. Badges without a hiscores source (combat achievements,
quest cape, pet hunter) are given by hand.

## Competitions

`/competition create` creates a competition for your Wise Old Man or TempleOSRS group (set the group settings first).
Shortly before a WOM competition ends the bot asks WOM to update everyone. `Competitions:ResultsDelay` after the end it posts
the top places in the channel where the competition was created and gives them `Competitions:Rewards` points; winners who
aren't linked to the bot get no points.
