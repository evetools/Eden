# ESI Character Import Tool

[Documentation index](../README.md)

The ESI Character Import Tool (`src/Eden.Tools/EsiCharacterImport`) is a standalone .NET console
application that imports EVE Online characters from the [ESI](https://developers.eveonline.com/docs/services/esi/overview/)
API into an existing Eden server world.

Unlike the game client or the launcher API, this tool runs offline (no server listeners) and
writes directly into the world SQLite database. It is intended for operators who want to
bootstrap an Eden world with characters from a live ESI endpoint.

## Architecture

The tool is a separate project (`EsiCharacterImport`) under `src/Eden.Tools/`. It references
`Eden.Data`, `Eden.Gameplay`, `Eden.Infrastructure`, and `Eden.World`, but **not** `Eden.Server`
or `Eden.Protocol`. This keeps the import tool independent of the server runtime and safe to
run while the server is stopped.

```
EsiCharacterImport (net10.0 console app)
├── Program.cs            — CLI entry point, argument parsing, orchestration
├── EsiAuth.cs            — ESI OAuth 2.0 client (auth code + refresh token, PKCE)
├── EsiClient.cs          — HTTP client to esi.evetech.net (ETag + rate-limit aware)
├── EsiModels.cs          — ESI JSON response DTOs
├── EsiMapper.cs          — ESI DTO → Eden entity model mapping
├── WorldImporter.cs      — Transactional EF Core writes into WorldDbContext
└── ImportReport.cs       — Per-character import summary (counts, skips, warnings)
```

### Data flow

1. **Auth** — Obtain an ESI access token via OAuth 2.0 authorization code (interactive) or
   refresh token (non-interactive).
2. **Fetch** — Query ESI endpoints for the target character: info, attributes, wallet,
   skills, skill queue, assets, implants/jump clones, loyalty points, contacts, bookmarks,
   contracts, industry jobs, mail, and notifications.
3. **Validate** — Check the target account exists, enforce the 3-character-per-account limit,
   validate type IDs against the installed catalog, and check for pilot-ID collisions.
4. **Import** — Write all entities in a single `WorldDbContext` transaction per character.
   On any failure, the transaction rolls back and the next character continues.

### Auth model

ESI OAuth tokens are bound to a single character. Because ESI has no "list all characters"
endpoint, the tool requires `--esi-character-id` to specify which character to import.

Two auth modes:

| Mode | Option | Use case |
|------|--------|----------|
| Interactive | `--esi-interactive` | Opens a local HTTP listener and a browser URL; the user signs in and grants scopes. |
| Refresh token | `--esi-refresh-token <token>` | Non-interactive; uses a previously obtained refresh token. |

Both modes require `--esi-client-id` and `--esi-client-secret` for the interactive flow;
the refresh-token flow needs them too if the client credentials are required by the SSO
token endpoint.

## Usage

Run from the repository root:

```powershell
dotnet run --project src/Eden.Tools/EsiCharacterImport -- --esi-import --world <path> --account-id <id> --esi-character-id <esi-id> [options]
```

### Required options

| Option | Description |
|--------|-------------|
| `--world <path>` | Path to the target `world.sqlite` file. |
| `--account-id <id>` | Existing Eden account ID to associate the imported character with. |
| `--esi-character-id <id>` | ESI character ID to import. |

### Authentication (choose one)

| Option | Description |
|--------|-------------|
| `--esi-interactive` | OAuth 2.0 authorization code flow (browser-based). |
| `--esi-refresh-token <token>` | Use a refresh token for non-interactive import. |

### Auth client options

| Option | Description |
|--------|-------------|
| `--esi-client-id <id>` | ESI OAuth client ID (required for interactive). |
| `--esi-client-secret <secret>` | ESI OAuth client secret. |

### Optional options

| Option | Description |
|--------|-------------|
| `--dry-run` | Validate the import (account, slot limit, catalog IDs) without writing to the database. |
| `--esi-report-output <path>` | Write the per-character JSON import report to this file. |
| `--esi-target-pilot-id <id>` | **Collision remapping:** use this Eden pilot ID instead of the ESI character ID. See [Collision remapping](#collision-remapping). |

### Examples

**Non-interactive import:**

```powershell
dotnet run --project src/Eden.Tools/EsiCharacterImport -- `
  --esi-import `
  --world 'C:\Eden\world.sqlite' `
  --account-id 1000001 `
  --esi-character-id 90000006 `
  --esi-refresh-token 'REFRESH_TOKEN_HERE'
```

**Interactive import:**

```powershell
dotnet run --project src/Eden.Tools/EsiCharacterImport -- `
  --esi-import `
  --world 'C:\Eden\world.sqlite' `
  --account-id 1000001 `
  --esi-client-id 'CLIENT_ID' `
  --esi-client-secret 'CLIENT_SECRET' `
  --esi-character-id 90000006 `
  --esi-interactive
```

**Dry run (validate only):**

```powershell
dotnet run --project src/Eden.Tools/EsiCharacterImport -- `
  --esi-import `
  --world 'C:\Eden\world.sqlite' `
  --account-id 1000001 `
  --esi-character-id 90000006 `
  --esi-refresh-token 'REFRESH_TOKEN_HERE' `
  --dry-run
```

**Import with pilot-ID remapping (collision avoidance):**

```powershell
dotnet run --project src/Eden.Tools/EsiCharacterImport -- `
  --esi-import `
  --world 'C:\Eden\world.sqlite' `
  --account-id 1000001 `
  --esi-character-id 90000006 `
  --esi-target-pilot-id 90000050 `
  --esi-refresh-token 'REFRESH_TOKEN_HERE'
```

## Collision remapping

Eden stores pilots with unique IDs in the `WorldPilot` table, and each account is limited to
3 characters (`ICharacterCreation.Slots`). An ESI character ID can collide with an existing
Eden pilot in two ways:

1. **Same ID, different account** — the ESI character ID already exists as a pilot under a
   different Eden account.
2. **Account full** — the target account already has 3 characters, so no new pilot can be
   created under it.

### `--esi-target-pilot-id`

This option lets you remap the ESI character ID to a different Eden pilot ID, avoiding both
collisions:

```powershell
--esi-target-pilot-id 90000050
```

Behavior:

- If the target pilot ID is **not** already in use, the imported character is created with
  that ID (associated with `--account-id`).
- If the target pilot ID **is** already in use, the import fails with a clear error.
- The ESI character ID is recorded only as the source identity; Eden's pilot table uses the
  target ID as the canonical key.

### Automatic remapping (planned)

If `--esi-target-pilot-id` is omitted and a collision is detected, the tool currently fails
with an error. Future work could auto-generate the next available pilot ID (following
Eden's `Max(Id) + 1` convention used by `CharacterCreation`).

## Data mapping

| ESI domain | Eden entity | Notes |
|------------|-------------|-------|
| `/characters/{id}/` | `Pilot` + `SavedCharacterSheet` | Name, race, bloodline, gender, ancestry, corporation, birthday, neural attributes. |
| `/characters/{id}/wallet/` | `PilotWallet` | ISK balance stored as cents. |
| `/characters/{id}/skills/` | `PilotSkill` | Skill points per type ID. |
| `/characters/{id}/skillqueue/` | `QueuedLevel` | Training queue levels and deadlines. |
| `/characters/{id}/assets/` | `Ship` + `OwnedItem` | Ships (category 6) → `Ship`; other items → `OwnedItem`. Type IDs validated against catalog. |
| `/characters/{id}/implants/` | `SavedJumpClone` + `SavedPilotImplant` | Jump clones and implanted implants. |
| `/characters/{id}/loyalty/points/` | `SavedLoyaltyBalance` | LP per corporation. |
| `/characters/{id}/contacts/` | `SavedContact` | Contact book with standings and watchlist. |
| `/characters/{id}/bookmarks/` | `SavedBookmarkFolder` + `SavedBookmark` | Personal places in a default "ESI Import" folder. |
| `/characters/{id}/contracts/` | `SavedContract` | Item exchange, auction, courier contracts. |
| `/characters/{id}/industry/jobs/` | `IndustryJob` | Active industry jobs. |
| `/characters/{id}/mails/` | `SavedMail` + `SavedMailEntry` | Personal EVE mail. |
| `/characters/{id}/notifications/` | `SavedInboxNotification` | Inbox notifications. |

### Unmapped domains

The following ESI data is **not** imported in this release (no direct Eden equivalent or
deferred):

- Corporation roles (`esi-characters.read_corporationroles.v1`)
- Fittings (`esi-characters.read_fittings.v1`) → `SavedFittingRecord` not yet wired
- Wallet journal (high volume; optional future pass)
- Killmails

## Limitations

- The tool runs against a **stopped** Eden server. Do not run it while the server host is
  active (it takes the world file directly).
- ESI OAuth tokens are bound to one character; there is no character-list endpoint, so
  `--esi-character-id` is always required.
- Each account is limited to 3 characters (Eden's `ICharacterCreation.Slots`).
- Type IDs from ESI are validated against the installed catalog (`CatalogData.Client.Types`);
  items with unknown type IDs are skipped and reported.
- Character names must be unique in the world (`Pilot.Name` has a unique index).
- Imported characters start with no active ship unless one is present in their ESI assets;
  the first ship asset becomes the pilot's active ship.

## Related documentation

- [World configuration](world-configuration.md) — world setup, accounts, and settings.
- [Character creation](protocol/characters.md#character-creation-and-first-spawn-november-2-2026) — Eden character model and slot rules.
- [Catalog adoption](catalog-adoption.md) — typed catalog access used for type-ID validation.
