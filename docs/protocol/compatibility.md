# Compatibility and route audits

[Documentation](../README.md) / [Protocol index](../protocol.md)

RPC inventory, placeholder routes, localization settings and native rejection dialogs.

These records preserve milestone evidence and historical observations. Dates, schema versions, test results and live acceptance apply to the recorded change; they do not establish acceptance of later changes.

## Contents

- [Legacy directory, sovereignty and account reads](#legacy-directory-sovereignty-and-account-reads)
- [Fleet, facility and QA state reads](#fleet-facility-and-qa-state-reads)
- [Routes backed by existing Eden operations](#routes-backed-by-existing-eden-operations)
- [Pinned client route recognition, November 29, 2026](#pinned-client-route-recognition-november-29-2026)
- [Faction warfare map zone information, November 29, 2026](#faction-warfare-map-zone-information-november-29-2026)
- [Corporation goal creation and persistence, November 29, 2026](#corporation-goal-creation-and-persistence-november-29-2026)
- [Pirate suppression threshold reads, November 29, 2026](#pirate-suppression-threshold-reads-november-29-2026)
- [Structure paintwork solar-system read, November 29, 2026](#structure-paintwork-solar-system-read-november-29-2026)
- [Restricted stargate system list, November 29, 2026](#restricted-stargate-system-list-november-29-2026)
- [Ping service keepalive reply, November 29, 2026](#ping-service-keepalive-reply-november-29-2026)
- [Module, fitting and combat audit](#module-fitting-and-combat-audit)
- [Third emulator bug audit](#third-emulator-bug-audit)
- [Second emulator bug audit](#second-emulator-bug-audit)
- [Emulator bug audit](#emulator-bug-audit)
- [EVE.js comparison for account and station clone reads](#evejs-comparison-for-account-and-station-clone-reads)
- [EVE.js comparison for map, character and dungeon routes](#evejs-comparison-for-map-character-and-dungeon-routes)
- [In-game text for routine rejections](#in-game-text-for-routine-rejections)
- [Client RPC backlog inventory (November 5, 2026)](#client-rpc-backlog-inventory-november-5-2026)
- [Localization QA wrap compatibility (November 5, 2026)](#localization-qa-wrap-compatibility-november-5-2026)
- [Console logging cleanup (November 5, 2026)](#console-logging-cleanup-november-5-2026)
- [Placeholder route implementation (November 4, 2026)](#placeholder-route-implementation-november-4-2026)
- [Gameplay rejection dialogs, November 2, 2026](#gameplay-rejection-dialogs-november-2-2026)

## Legacy directory, sovereignty and account reads

| Feature | Pinned routes |
| --- | --- |
| Legacy lookup | `lookupSvc.LookupOwners`, `LookupCorporations`, `LookupFactions` and the solar-system group of `LookupLocationsByGroup` |
| Sovereignty map | `map.GetCurrentSovData` and its `GetConstellationLPData` companion |
| Character appearance | `paperDollServer.GetMyPaperDollData` and `charMgr.GetPaperdollState` |
| Account and session | `vaultManager.get_account_balance`, `userSvc.GetSessionPlaytimeMinutes` and QA self-lookup through `userSvc.GetUserName` |

Build 3662168's `regionalui/utils.pyj`, `get_session_playtime` at offset 15, requests a scalar number of minutes and
passes it to the regional duration formatter. The reply now reports whole elapsed minutes since the authenticated
MachoNet session began. The clock is monotonic and scoped to the connection. Selecting or logging off a pilot keeps the
same account session, and reconnecting starts a new one. The EVE.js 261108.1 `userService.js` reference
(SHA-256 prefix `ef2e6cded872`) exposes the same zero-argument route.

The [legacy lookup notes](characters.md#legacy-owner-and-solar-system-lookups),
[sovereignty map notes](sovereignty.md#current-sovereignty-map-data),
[appearance and account notes](characters.md#own-appearance-and-qa-account-name), and
[vault notes](industry.md#account-plex-vault-and-market-sale) record the other wire contracts.
The [refreshed MachoNet comparison](../client-routes/README.md) records 902 handler candidates, 36 compatibility-only
candidates, and 426 pairs with no handler candidate. The QA account-name read is owned by the account compatibility handler.

**Automated validation**

- Tool and solution restore passed. The isolated solution build took 1.46 seconds with zero warnings or errors.
- Five exact regressions passed in the 20.87-second shared run. The legacy lookup regression then passed in 23.10 seconds
  after its ticker assertions were corrected for the native byte-string representation.
- The 119.02-second scan decoded all 12,789 modules without failures and reproduced the embedded route catalog byte for
  byte. All 20 route audit, eight catalog policy and nine formatting policy tests passed.
- The focused filter below ran in 81.42 seconds with **107 passed**, one skipped and zero failures. The optional
  headless portrait adapter test was skipped because `EDEN_TEST_CLIENT_ROOT` was unset.
- Style, CSharpier and line-width checks passed with the pre-existing `.artifacts` scratch tree excluded.

```text
FullyQualifiedName~PlexVaultTests|FullyQualifiedName~PilotServicesTests|FullyQualifiedName~CharacterLogoffTests|FullyQualifiedName~UniversalSearchTests|FullyQualifiedName~CharacterSearchTests|FullyQualifiedName~CharacterSheetServiceTests|FullyQualifiedName~CharacterPortraitTests|FullyQualifiedName~Eden.Protocol.Tests.Maps.SovereigntyTests|FullyQualifiedName~SovereigntyProtocolTests
```

**Live acceptance**

Not performed; agent client testing is disabled.

**Optional maintainer checks**

None.

## Fleet, facility and QA state reads

Four more pinned routes now use Eden's existing state and rules:

| Route | Existing state |
| --- | --- |
| `beyonce.GetFleetState` | Current target tags visible to the fleet member in space |
| `facilityManager.GetFacilityTaxes` | The effective tax rate for an accessible industry facility |
| `planetMgr.GMGetSynchedServerState` | The QA pilot's synchronized colony on the planet bound to that connection |
| `agentMgr.GetPlausibleMissionIDs` | Mission IDs from the existing offer catalog for the agent in the QA picker |

The mission picker lookup ends at the list of eligible templates. The separate offer command remains a follow-up.
The [refreshed route inventory](../client-routes/README.md) records 892 handler candidates, 35 compatibility-only candidates,
and 437 pairs without a handler candidate.

Build-specific wire evidence is in the [fleet tag notes](fleets.md#fleet-target-tags-november-14-2026),
[facility tax notes](industry.md#facility-tax-reads), [planetary QA notes](planetary.md#qa-planetary-simulation-verification),
and [mission picker notes](agents.md#qa-mission-picker).

**Automated validation**

- Tool and solution restore passed. The isolated solution build passed in 1.00 second with zero warnings and errors.
- The exact methods passed all six cases across three runs of 10.20, 10.03 and 10.04 seconds.
- The focused filter below passed all **120 tests** in **81.62 seconds**.
- The pinned client scan took 62.00 seconds, decoded all 12,789 modules without failures and reproduced the runtime
  route registry byte for byte. All 20 route audit, eight catalog policy and nine formatting policy tests passed.
  Style, CSharpier and line-width checks passed with the pre-existing `.artifacts` scratch tree excluded.

```text
FullyQualifiedName~CooperativeFleetTests|FullyQualifiedName~SpatialModuleOperationTests|FullyQualifiedName~IndustryFacilityLookupTests|FullyQualifiedName~PlanetaryProtocolTests|FullyQualifiedName~MissionCatalogLookupTests|FullyQualifiedName~AgencyAgentTests
```

**Live acceptance**

Not performed; agent client testing is disabled.

**Optional maintainer checks**

None.

## Routes backed by existing Eden operations

The follow-up to the pinned client audit adds dispatch for eleven MachoNet calls and two public gateway request types:

| Existing capability | Routes |
| --- | --- |
| Flight and targeting | `beyonce.CmdSteerDirection`, `dogmaIM.RemoveTargets` |
| Fitting and inventory | `dogmaIM.GetRequiredSkillLevels`, `dogmaIM.ShipOnlineModules`, `invbroker.IsMyItemAtDockableLocation`, bound asset safety `GetPriceForItems` |
| Catalog geography | `stationSvc.GetSolarSystem` |
| Corporation and character lookup | `corpmgr.GetAggressionSettingsForCorps`, `lookupSvc.LookupCharacters`, `lookupSvc.LookupEvePlayerCharacters`, `lookupSvc.LookupNoneNPCAccountOwners` |
| Public gateway | `eve_public.achievement.reward.api.GetUnclaimedRequest`, `eve_public.user.license.api.GetRequest` |

The [refreshed MachoNet comparison](../client-routes/README.md) identifies 888 handler candidates, 35 compatibility-only
candidates and 441 pairs with no handler candidate. The [gateway comparison](../client-routes/gateway.md) identifies
57 handler candidates and 238 request types without one. The same pinned archive supplies both runtime registries.

**Automated validation**

- Tool and solution restores passed. The solution build passed in 7.95 seconds with zero warnings or errors.
- Exact route tests passed after correcting fixture assumptions about target limits, item ownership and starter fitting state.
  The combined filter below passed all **195 tests** in **53.43 seconds**, including the corrected cases.
- The 49.80-second MachoNet scan confirmed all eleven candidate changes, zero decode failures and an identical runtime
  route registry. The gateway scan confirmed both adapter matches. All 20 route audit, 8 catalog policy and 9 formatting
  policy tests passed. Style, CSharpier and line-width checks passed with the pre-existing `.artifacts` scratch tree excluded.

```text
FullyQualifiedName~FlightSessionTests|FullyQualifiedName~TargetingTests|FullyQualifiedName~PilotTrainingTests|FullyQualifiedName~GatewayRequestsTests|FullyQualifiedName~DockedServicesTests|FullyQualifiedName~StationDirectoryTests|FullyQualifiedName~CargoContainerAssemblyTests|FullyQualifiedName~AssetSafetyTests|FullyQualifiedName~CorporationMembershipTests|FullyQualifiedName~CharacterSearchTests|FullyQualifiedName~TypedCallResultTests
```

**Live acceptance**

Not performed; agent client testing is disabled.

**Optional maintainer checks**

None.

## Pinned client route recognition, November 29, 2026

Eden embeds the audited MachoNet service/method pairs from pinned Windows build **3662168** in
[`PilotSessions/client-routes.tsv`](../../src/Eden.Protocol/PilotSessions/client-routes.tsv). If account or selected-pilot
dispatch falls through, an exact match produces a `Known client route not handled` diagnostic under `EDEN_VERBOSE_LOGGING=1`.
This applies to named calls and resolved object references, including first calls bundled into a bind request. The
placeholder ends the request with the native unsupported-destination error before issuing a binding.
Implemented handlers and existing compatibility replies retain precedence. Some handlers own validation for a whole service,
so a route rejected by an existing guard can still return that handler's usual error.

The [MachoNet inventory](../client-routes/README.md) covers 12,789 modules, 171,678 code objects and 1,364 route pairs.
The Eden source comparison found 452 pairs without a handler candidate and 35 pairs with compatibility-only candidates. The
[`routes.json`](../client-routes/routes.json) records client module, function and bytecode offsets for every discovered pair.
`no-handler-found` is a source comparison result. A handler candidate can still cover only some locations, arguments or pilot
roles. The audit includes QA, developer and feature-flagged call sites. The [unresolved selectors](../client-routes/unresolved.csv)
record 30 dynamic dispatch sites where the receiver or method could not be established statically.

The [public gateway inventory](../client-routes/gateway.md) separately records 295 protobuf request types, with 240 lacking
a matching Eden adapter. The gateway logs a known unimplemented request when that type produces status 501. Native-only
callers and external HTTP services require separate evidence.

The existing compatibility replies include acknowledgments for activity status, milestone logon and client statistics.
Those routes already have dispatch owners. Their behavioral limits are tracked separately from missing dispatch entries.

The staged client copy contains Eden add-ons and module changes. The scanners use the original archive with SHA-256
`37fb2af4fa0ec5c8fa320f34cd28c8b7dbf4917418336b38cba20a7860db0368`. EVE.js **261108.1** service registration and bound object
dispatch were checked against the local `serviceManager.js` snapshot (SHA-256 prefix `7e4dbeeb079a`). The pinned client supplies
the route names. Carbon Blue remains the serialization reference for the existing native error response.
[EVE.js reference](https://github.com/evejs-emu/evejs) ·
[Carbon Blue Marshal.cpp, fcbf0c2e](https://github.com/carbonengine/blue/blob/fcbf0c2e7f092568adb82edb7b8fb97df75ad4ae/src/Marshal.cpp) ·
[EVE University Neocom feature context](https://wiki.eveuniversity.org/Neocom)

Refresh the MachoNet evidence and runtime registry together from the repository root with xdis 6.3.0 installed:

```powershell
python tools/Audit-ClientRoutes.py `
  --archive 'E:\EdenDev\downpatch-3662168\tq\code.ccp' `
  --output docs/client-routes `
  --registry-output src/Eden.Protocol/PilotSessions/client-routes.tsv
```

**Automated validation**

- The pinned MachoNet scan completed in 60.43 seconds with zero decode or analysis failures. The gateway scan reproduced its
  CSV and runtime registry byte for byte in 6.37 seconds. All 20 Python audit tests and both Python policy suites passed.
- Tool and solution restore passed. The isolated solution build took 14.18 seconds with zero warnings or errors.
- Style, CSharpier and line-width checks passed with the pre-existing `.artifacts` scratch tree excluded. The standard
  formatting command also scans that scratch tree and reported unrelated generated files.
- The exact placeholder tests passed all 3 cases in 8.01 seconds. The focused filter
  `FullyQualifiedName~Eden.Protocol.Tests.PilotSessions.TypedCallResultTests|FullyQualifiedName~Eden.Protocol.Tests.PilotSessions.PilotServicesTests|FullyQualifiedName~PilotBindingsTests|FullyQualifiedName~CharacterLogoffTests|FullyQualifiedName~Eden.Protocol.Tests.Gateway`
  passed all 94 cases in 20.88 seconds. This covers exact matching, handler precedence, bound failures, selection and
  logoff, the native MachoNet destination error, and the gateway 501 envelope.

**Live acceptance**

Not performed; agent client testing is disabled.

**Optional maintainer checks**

None.

## Faction warfare map zone information, November 29, 2026

The factional warfare info panel calls `map.GetFacWarZoneInfo(factionID)` to look up `systemUpgradeLevel` by solar system ID.
The pinned client also reads `factionPoints` and `maxWarZonePoints` when calculating the LP donation tax. The map service
returns a `util.KeyVal` with the faction ID and zero upgrade levels for every system in its warzone. It counts one point per
occupied system toward the faction score and six possible points per warzone system.

**References.** Build 3662168 `code.ccp` (SHA-256 `37fb2af4fa0ec5c8fa320f34cd28c8b7dbf4917418336b38cba20a7860db0368`)
reads the upgrade map in `facWarSvc.pyj` (`GetSolarSystemUpgradeLevel`, offset 86) and the points in
`facwarCommon.pyj` (`GetDonationTax`, offsets 64 and 73).
The point totals follow the EVE.js `buildZoneInfo` implementation in `fwQueryPayloads.js` (SHA-256 prefix `fb504cd7b163`).
The `util.KeyVal` map shape is also used by [EVE.rs `GetFacWarZoneInfo`](https://github.com/Fokiiiiiii/eve.rs/blob/b18848f1d55adbb80bd6733f5d5e71c5ef41c0fb/dotnet/src/Eve.Services.Station/StationService.cs#L372-L378).

**Automated validation.** `FactionWarzoneProtocolTests.MapFactionWarzoneInfoIncludesUpgradeLevelsAndDonationTaxInputs`
covers the map shape, both sides of the warzone, the point totals and malformed arguments.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** Open the factional-warfare info panel in an occupied warzone system and confirm its upgrade level loads.

## Corporation goal creation and persistence, November 29, 2026

The pinned client sends `eve_public.goal.api.CreateRequest` when a Project Manager creates a corporation goal. Eden
now saves goal definitions, progress and lifecycle state in the resident world, with a ten-active-goal limit.
Authenticated corporation members can read their corporation's goals; active/inactive reads are paged, and goal
details survive checkpoints. A successful creation publishes the pinned `eve_public.goal.api.CreatedNotice` to the
creator's character with the committed goal snapshot. Project Managers can manually set progress, close goals and
delete them; committed changes publish the pinned `ProgressedNotice`, `CompletedNotice`, `ClosedNotice` and
`DeletedNotice` lifecycle messages so connected clients can refresh goal state. Unlimited `MineOre` and `HarvestGas`
goals advance atomically with mining settlement; collected yield includes critical bonus and excludes residue. Eden saves
per-character contribution totals and returns them through the corporation goal contributor summary requests. Mining
queues `ProgressedNotice`, `ContributedNotice`, and, on completion, `CompletedNotice` for the account's gateway notice
stream. The bounded transient queue delivers them on the existing one-second notice stream; goal reads remain the
recovery path after disconnect or notice-buffer overflow. `GetMineWithRewardsRequest` remains empty and requests that
include reward pools are rejected with 501 rather than silently discarding promised payouts.
Create requests require a contribution selector the pinned client can display. Goals saved with an empty or unreadable
selector appear as manual goals so members can still access them.

The pinned public-gateway client normally replaces its game-login ticket with a development token when the user
identity arrives. Eden's signed login adapter keeps the game-login ticket in use. Gateway access starts after the
game login challenge succeeds and ends with that game connection. The gateway derives account identity from the
registered ticket, and account-scoped handlers verify that the selected pilot belongs to the account. The gateway
envelope preserves the client's tenant, authenticated-user and active-pilot fields.
Goal-request 401 responses distinguish an unrecognized or missing bearer from a missing active character without
exposing token values.

**Reference.** [EVE.js `corpGoalsProto.js`](https://github.com/evejs-emu/evejs/blob/a57aa32437710af8e2eb2e1360fbc88b8b65c42f/server/src/_secondary/express/gatewayServices/corpGoalsProto.js). The create request, response, goal attributes, and `CreatedNotice` (`id=1`, `goal=2`), `DeletedNotice` (`goal=1`), `ClosedNotice` (`goal=1`, `closer=2`), `CompletedNotice` (`goal=1`) and `ProgressedNotice` (`goal=1`, `current_progress=2`) fields were verified against pinned client build **3662168**, including the `goalMessenger` subscription and corporation goal form.

**Automated validation.** `GatewayRequestsTests` covers creation and lifecycle notices, palette account ownership, malformed inactive timespans, manager authorization, native response shapes, state filters, checkpoint persistence, empty corporation reads, capacity and reward-request rejection. `GatewayTransportTests.LocalDevelopmentGatewayUsesBearerAccountForGoalAccess` covers the production HTTP/2 request and notice streams, including rejection of client context without a gateway credential; `ProofBoundGatewayCredentialExpiresWithItsGameConnectionLease` covers session expiry.

After syncing with `main`, the focused `GatewayRequestsTests` and `LocalDevelopmentGatewayUsesBearerAccountForGoalAccess` filter matched 43 tests; all passed. Build took 31.71 seconds and tests took 28.21 seconds. `Format.ps1 -Check` passed, including the 140-character line-width check.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** Create a no-reward goal in Corporation Goals, verify it appears after relog, update its progress, and close it.

### Mining contribution notices, December 1, 2026

Mining settlement now queues gateway notices after the mining transaction commits. The existing gateway notice stream
delivers `ProgressedNotice` for the corporation-wide total and `ContributedNotice` for the miner's personal contribution;
completion also queues `CompletedNotice`. These notices target the corporation, not only the miner's character. Mining
captures distinct member account IDs in the same world transaction as the progress update, then queues the notice for the
contributing account and other corporation members with an active gateway notice stream. Stream registration is released
when the authenticated subscription ends. This keeps fan-out bounded to connected members; an offline member reads the
current saved contributor summaries when opening or refreshing the page. The bridge retains its per-account queue limits
and ordering, uses notice types handled by the pinned client, and avoids sending goal payloads over the game-connection
notification channel. Build **3662168**'s generated `eve_public.public.proto` descriptor defines
`Notice.TargetGroup.corporation` as field 5 (`uint32`), which is now represented in Eden's envelope schema.

**Automated validation (December 1 follow-up).** The solution built with zero warnings or errors in 32.49 seconds.
The filter `FullyQualifiedName~Eden.Protocol.Tests.Gateway.GatewayRequestsTests|FullyQualifiedName~Eden.Protocol.Tests.Mining.MiningTests`
passed 106 cases in 66 seconds. The exact
`FullyQualifiedName=Eden.Protocol.Tests.Gateway.GatewayTransportTests.LocalDevelopmentGatewayUsesBearerAccountForGoalAccess`
test passed in 6 seconds. These verify the different-account mining notification, corporation audience, active-stream
filtering, progress payload, gateway registration lifecycle, existing notice behavior and mining persistence.
`Format.ps1 -Check` passed in 12.38 seconds.

**Automated validation (November 29 milestone).** The full solution build passed with zero warnings or errors. The exact focused selection
`FullyQualifiedName=Eden.Protocol.Tests.Gateway.GatewayRequestsTests.GameConnectionGoalNoticesReachTheAuthenticatedGatewayNoticeStream|FullyQualifiedName~Eden.Protocol.Tests.Sovereignty.SovereigntyActivityBoundaryTests|FullyQualifiedName~Eden.Protocol.Tests.Mining.MiningTests`
passed 144 tests with zero skips. It verifies account-targeted notice enqueue/drain, payloads, ordering and queue clearing,
alongside the affected mining and corporation-goal behavior.

**Live acceptance:** Not performed; agent client testing is disabled.

**Optional maintainer check:** Open a corporation goal's Participants page in a second account with an active notice
stream, mine toward that goal from another member account, and verify that both the overall progress and participant
list update without reopening the page.

## Freelance project manager reads, November 29, 2026

The pinned client requests `GetAllActiveRequest`, `GetCreationLimitsRequest` and `GetCreationPricesRequest` while updating the corporation project manager. Eden does not persist freelance projects, so it returns an empty active-project list, typed zero-capacity limits and a typed empty prices message instead of 501. No project capacity or fee values are advertised; creation and other freelance mutations remain unsupported.

**Reference.** Build **3662168** `freelanceprojects.client.messenger.get_all_managed`, `get_creation_limits` and `get_creation_prices`; response fields are verified against `eve_public.freelance.project.api.requests_pb2` and `eve_public.freelance.project.project_pb2`.

**Automated validation.** `Eden.Protocol.Tests.Gateway.GatewayRequestsTests.FreelanceManagerReadsReturnEmptyProjectsAndDisabledCreationLimits` covers all three native response types and malformed limits requests.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** Open the Corporation Projects panel and verify its active count and capacity summary load without an exception.

## Pirate suppression threshold reads, November 29, 2026

The Insurgency client requests stage thresholds before reading suppression progress. Eden returns five thresholds
in equal fifths for both corruption and suppression, following the EVE.js `insurgencyGatewayService.js` baseline
(SHA-256 prefix `4af0d0c6798b`). In pinned build 3662168, `corruptionSuppressionSvc.pyj` compares the current stage
to `len(thresholds) - 1` in `IsCurrentSystemFullyCorrupted` (offsets 58–77), so an empty list marks stage zero
as fully corrupted. System-info reads return stage zero and zero progress. Eden does not simulate Insurgency progression.

**Automated validation.** `GatewayRequestsTests.CorruptionAndSuppressionThresholdRequestsReturnFiveStages`
and `SuppressionSystemInfoUsesTheZeroStageBaseline` cover response shapes and malformed input.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** Open a station in an insurgency region and confirm corruption/suppression state loads without an exception.

## Structure paintwork solar-system read, November 29, 2026

The client polls `eve_public.cosmetic.structure.paintwork.api.GetAllInSolarSystemRequest` and expects a
`GetAllInSolarSystemResponse` containing `paintworks`. Corporation structure-design panels also request
`GetAllOwnedByCorporationRequest` and expect a `GetAllOwnedByCorporationResponse` containing `licenses`.
Eden does not persist structure paintwork or corporation paintwork licenses, so both reads return correctly
typed empty collections instead of HTTP 501. License issue/revoke operations remain unsupported.

**Automated validation.** `Eden.Protocol.Tests.Gateway.GatewayRequestsTests.StructurePaintworkReadReturnsAnEmptySolarSystemCollection`
covers the solar-system response and `StructurePaintworkCorporationLicenseReadReturnsAnEmptyCollection` covers
the corporation response; both validate malformed payload handling.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** Open a structure in the client and confirm the cosmetic-state poll completes without an exception.

## Restricted stargate system list, November 29, 2026

The client's Emanation Lock read calls `eve_public.stargate.lock.api.GetRestrictedSystemsRequest` and expects
a response containing `solarsystems`. The unsupported gateway response left the client with `None`, causing
`get_restricted_systems_request` to fail when it accessed that field. Eden does not persist stargate locks, so
the gateway now returns a valid empty `GetRestrictedSystemsResponse`. Other stargate-lock operations remain
unsupported.

**Automated validation.** `Eden.Protocol.Tests.Gateway.GatewayRequestsTests.RestrictedStargateSystemsReadReturnsAnEmptyNativeList`
covers the empty response, malformed payload and unsupported sibling request.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** Open the Emanation Lock panel and confirm its restricted-system list loads without a client exception.

## Ping service keepalive reply, November 29, 2026

The client periodically calls `pingService.Ping` with no arguments to keep its MachoNet connection alive. Eden's
account compatibility handler now answers this exact call with Python `None`; the router removes the native
`machoVersion` keyword before dispatch. Unsupported ping methods and calls with arguments remain unsupported.

**Automated validation.** `Eden.Protocol.Tests.PilotSessions.AccountCompatibilityTests.PingServiceAcceptsKeepaliveCallsBeforeAndAfterPilotSelection`
checks the native call shape both before and after pilot selection. The session-stall replay expects the ping to
complete with a normal call response.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** None.

## Module, fitting and combat audit

The audit started at Eden `7ac09a13` and fixed 13 defects. The topic records include the client call sites and
reference implementation evidence.

- [Capacitor booster cycle and reload HUD](fitting.md#capacitor-booster-cycle-and-reload-hud)
- [Remote fit preview and fitting receipts](fitting.md#remote-fit-preview-and-fitting-receipts)
- [Weapon bank grouping and ammunition holds](fitting.md#weapon-bank-grouping-and-ammunition-holds)
- [Target cancellation, assistance and encounter damage accounting](combat.md#target-cancellation-assistance-and-encounter-damage-accounting)

### Automated validation

The focused selection matched 17 cases. On baseline `7ac09a13`, 16 cases reproduced the defects and the
unmatched-engagement control passed in 13.33 seconds. All 17 cases passed with the fixes in 18.16 seconds.
The adjacent selection recorded 447 passes in 299.23 seconds and exposed two outdated logistics-hull assertions.
Both assertions also failed at `7ac09a13`. They now check the current admission policy while retaining the
remote-assistance effect checks. The two corrected cases and 37 cargo-container cases passed in 20.50 seconds,
bringing the combined adjacent coverage to 486 passing cases. The full suite was outside the selected filters.

The final solution build took 51.32 seconds and finished with zero warnings or errors. `Format.ps1 -Check`
passed in 88.64 seconds in the isolated verification worktree. The catalog setup and formatting policies
passed 8 and 9 cases respectively.

<details>
<summary>Test filters</summary>

Prefix each suffix with `Eden.Protocol.Tests.` and join the `FullyQualifiedName` selectors with `|`.
The focused selection uses `=`.

```text
Ammunition.CapacitorBoosterTests.NativeBoosterReloadKeepsTheChargeHiddenUntilItsPaidWindowCompletes
Ammunition.CapacitorBoosterTests.NativeBoosterCyclePublishesThePaidDurationWhenOverloadChanges
Combat.WeaponBankTests.NativeWeaponGroupingChecksTheLoadedChargeTypeAndQuantity
Combat.WeaponBankTests.LinkAllRetainsTheExistingWeaponBankMaster
Combat.WeaponBankTests.NativePartialBankUnloadTreatsQuantityAsOneTotal
Ammunition.AmmunitionTests.NativeManualReloadUsesTheNamedAmmunitionHoldAndPreservesItsCapacity
Targeting.TargetingTests.RemovedSharedScanCannotTurnIntoALockWhileTheTargetIsStillVisible
Combat.RemoteAssistanceTests.HighSecurityAssistanceToASuspectAppliesTheCriminalTimerAndSchedulesConcord
Combat.RemoteAssistanceTests.OnlyLiveSharedEngagementsAllowAssistanceUnderFullSafety
Exploration.AbyssalTests.ThreeRoomsRequireKillsAndReturnWithCheckpointedRewards
Fittings.ApplyFittingTests.NativeGhostFittingReadsTheOwnedRemoteShipAndItsLoadedCharges
Fittings.ApplyFittingTests.AvailableTurretSlotsReflectOccupiedHardpointsEvenWhenTheTurretIsOffline
Fittings.ApplyFittingTests.FittingAUnitFromACustomVolumeStackPreservesItsVolumeAndReceipt
```

The adjacent selection uses `~`.

```text
Ammunition.
Combat.WeaponBankTests
Combat.PilotTurretTests
Combat.PilotMissileTests
Combat.PilotCombatTests
Combat.RemoteAssistanceTests
Combat.RemoteAssistanceRuleTests
Combat.ConcordTests
Targeting.TargetingTests
Exploration.AbyssalTests
Fittings.ApplyFittingTests
Persistence.InactiveShipInventoryTests
Thermal.RemainingModuleHeatTests
Thermal.OverloadFittingTests
Persistence.PassiveFittingTests
Thermal.MissileHeatTests
```

The follow-up filter uses `=Combat.RemoteAssistanceTests.AdmittedLogisticsHullsHaveOperationalRemoteAssistanceSelectors`
and `~Inventory.CargoContainerAssemblyTests`, with the same namespace prefix.

</details>

### Live acceptance

Not performed; agent client testing is disabled.

### Optional maintainer checks

1. Overheat a repeating capacitor booster and toggle heat off while it is cycling.
2. Use the booster's last charge with auto-reload enabled. Watch the completed cycle, reload sweep, and new charge count.
3. Use Ghost Fitting on an owned ship with loaded charges at a remote station.

## Third emulator bug audit

The third audit started at Eden `0ae8c93f` and fixed 13 defects. The topic records describe the behavioral changes and the
related pinned-client, EVE.js and CCP evidence.

- [Militia membership statistics and navy pursuit recovery](faction-warfare.md#militia-membership-statistics-and-navy-pursuit-recovery)
- [Local Skyhook and resource system resolution](sovereignty.md#local-skyhook-and-resource-system-resolution)
- [Salvage targets and repair drone safety](drones.md#salvage-targets-and-repair-drone-safety)
- [Standup fighter tubes across operators](capital-logistics.md#standup-fighter-tubes-across-operators)
- [Docked progression items and skill queue refresh](characters.md#docked-progression-items-and-skill-queue-refresh)
- [CONCORD exchange location](industry.md#concord-exchange-location)
- [Station repair for carried hulls and fittings](fitting.md#station-repair-for-carried-hulls-and-fittings)
- [Fleet boosts during same-system translocation](navigation.md#fleet-boosts-during-same-system-translocation)

### Automated validation

The 13 exact-method selectors matched 17 cases. On baseline `0ae8c93f`, the 13 regressions failed and the four controls
passed in 15.45 seconds. All 17 cases passed with the fixes in 20.05 seconds. A pre-existing loyalty store fixture still expected
an overflow when an existing reward stack was full. The baseline reproduced that failure. The updated fixture verifies a separate
reward stack, the original stack, both balances, the required items and a single payment receipt. Together with the
`Market.LoyaltyStoreTests` class, the exact-method selection passed all 40 cases in 19.62 seconds.

The broader affected-feature selection ran 671 cases in 408.35 seconds. Its only failure was the old loyalty fixture.
The broader run passed all 644 cases outside that class, and the rerun passed all 27 cases in the updated loyalty class.

The solution built with zero warnings or errors. The catalog setup policy (8 tests) and formatting policy (9 tests) passed.
The full formatting check passed in an isolated checkout in 39.11 seconds, checking 3,342 files and the 140-column limit.

<details>
<summary>Test filters</summary>

Prefix each suffix with `Eden.Protocol.Tests.` and join the `FullyQualifiedName` selectors with `|`.
The exact-method selection uses `=`.

```text
Repair.RepairTests.StationRepairsUseTheLocationOfTheCarrierHoldingTheHull
Flight.TranslocationTests.SameSystemTranslocationPreservesCommandBurstsAfterNpcUndock
Sovereignty.SovereigntyResourceBoundaryTests.LocalSkyhooksUseTheDockedOrUndockSystemInsteadOfTheSavedNpcStation
FactionWarfare.MilitiaProgressionTests.BiomassDropsMilitiaHeadcountsAndKeepsHistoricalActivityAcrossCheckpoint
FactionWarfare.MilitiaNavyTests.PursuitWaitsAcrossReopenAndDeploysOnlyOneLiveWingPerGrid
Persistence.ImplantTests.ProgressionItemsUseTheCurrentUpwellHangarInsteadOfThePreviousNpcStation
PilotSessions.FreeSkillPointServiceTests.QueueSnapshotPublishesExternallyRemovedSkillsBeforeAcknowledgingTheRevision
Market.LoyaltyStoreTests.RejectedConcordExchangesPreserveBothIssuerBalances
FactionWarfare.MilitiaProgressionTests.DirectEnlistmentCountsThePilotWithoutEnlistingTheirCorporationInStatistics
Combat.UtilityDroneIntegrationTests.AutomaticSalvageKeepsItsCycleOnTheAssignedWreckUntilItDisappears
Combat.UtilityDroneIntegrationTests.SalvageDroneStartsWorkingAtTheResidentTractorPositionBeforeItIsCheckpointed
Combat.UtilityDroneIntegrationTests.RepairDroneCancelsCleanlyWhenTheTargetDroneOwnerBecomesCriminalBeforeFirstCycle
Structures.StandupFighterTests.ASecondStructureManagerCannotLoadAnOccupiedTubeUntilItsSquadronLands
```

The broader affected-feature selection uses `~`.

```text
Repair.RepairTests
Flight.TranslocationTests
Flight.TranslocationTargetTests
Flight.GateCloakTests
Sovereignty.SovereigntyResource
FactionWarfare.MilitiaProgressionTests
FactionWarfare.MilitiaNavyTests
FactionWarfare.MilitiaEnlistmentTests
FactionWarfare.MilitiaOrganizationTests
Combat.UtilityDrone
Combat.DroneEquipmentTests
Structures.StandupFighterTests
Flight.CapitalTravelTests.Archon
Persistence.ImplantTests
Persistence.PilotSkillBookTests
Persistence.BoosterTests
Persistence.BoosterTimingTests
PilotSessions.BoosterServiceTests
PilotSessions.FreeSkillPointServiceTests
Market.LoyaltyStoreTests
Market.LoyaltyStoreSkinLicenseTests
PilotSessions.LoyaltyWalletServiceTests
```

</details>

### Live acceptance

Not performed; agent client testing is disabled.

### Optional maintainer checks

None.

## Second emulator bug audit

The second audit began at Eden `7efbc04d` and fixed 15 defects. The topic records preserve the behavioral changes,
local EVE.js references and relevant pinned-client evidence for build 3662168.

- [Abyssal cooperative admission and trace expiry](abyssal.md#cooperative-admission-and-exact-trace-expiry)
- [Wormhole travel after NPC undock](wormholes.md#wormhole-travel-after-npc-undock)
- [Lost probe reconnection](information.md#lost-probe-reconnection)
- [NPC station contract hull location](contracts.md#npc-station-contract-hull-location)
- [Customs access, tax quotes and transit routes](planetary.md#customs-access-tax-quotes-and-transit-routes)
- [Calendar invite retention and retired mail participants](social.md#calendar-invite-retention-and-retired-mail-participants)
- [Clone jump station cache updates](characters.md#clone-jump-station-cache-updates)
- [Missile contact after undocking and disconnecting](combat.md#missile-contact-after-undocking-and-disconnecting)
- [Ship insurance cancellation deadline](inventory.md#ship-insurance-cancellation-deadline)
- [Interrupted checkpoint file recovery](performance.md#interrupted-checkpoint-file-recovery)

### Automated validation

The 16 exact-method selectors matched 18 cases. On baseline `7efbc04d`, 17 failed and the explicit-system
missile control passed in 15.67 seconds. On the corrected revision, all 18 passed in 17.93 seconds.
The solution built with zero warnings or errors. The 25 affected-feature selectors passed all 407 cases in 192.25 seconds.
The Python catalog and formatting policy suites passed all 17 cases. The complete formatting and line-width checks passed in
an isolated checkout in 37.66 seconds, including restore.

<details>
<summary>Test filters</summary>

Prefix each suffix with `Eden.Protocol.Tests.` and join the `FullyQualifiedName` selectors with `|`.
The exact-method selection uses `=`.

```text
Combat.PilotMissileTests.OfflineVictimRemainsHittableAndItsPvpDeadlineExtendsAtImpact
Persistence.IncrementalCheckpointTests.StartupReclaimsAbandonedCheckpointFilesRegardlessOfCaptureMode
Persistence.InsuranceTests.PolicyExpiresAtItsDeadlineEvenIfTheClientSendsACancelRequest
PilotSessions.CalendarContactPolicyTests.ExistingBlockedInviteeDoesNotPreventRemovingAnotherGuest
PilotSessions.JumpCloneServiceTests.NativeUnboardAndCloneJumpReplaceTheCapsuleAndReleaseOldStationReferencesBeforeTheSessionDelta
PilotSessions.MailContactPolicyTests.BiomassedRecipientCannotReceivePaidRepliesToHistoricalMail
PilotSessions.MailingListServiceTests.OwnerBiomassRetiresTheListAndPreservesHistoricalMessagesAcrossReopen
Persistence.MailingListLifecycleTests.StartupRetiresLegacyMailingListsOwnedByBiomassedPilots
Exploration.WormholeTravelTests.WormholeJumpAcceptsTheSystemInferredFromAnNpcStationUndock
Exploration.AbyssalCooperativeTests.TraceOwnerCanStillEnterAfterAMateStartsTheRunAndAnotherDeploymentIsRejected
Exploration.AbyssalTests.ExpiredAbyssalRunStopsAdvertisingItsTraceAndActiveStateBeforeSettlement
Exploration.ProbeScanningTests.ReconnectReplaysAlreadyPublishedProbesWithoutConsumingMoreCharges
PilotSessions.ContractServiceTests.NpcStationContractsExcludeHullsDockedAtUpwellStructures
Planetary.PlanetaryProtocolTests.CustomsOfficeWindowAndLaunchpadTransfersWorkAwayFromShipCargoRange
Planetary.PlanetaryProtocolTests.CustomsTransferWithAnOutdatedQuoteRequiresConfirmationAtTheNewRate
Planetary.PlanetaryIndustryTests.SchematicChangesPreservePlanetaryTransitRoutes
```

The affected class selection uses `~`.

```text
Combat.PilotMissileTests
Combat.CrimewatchTests
Persistence.IncrementalCheckpointTests
Persistence.LiveWorldTests
Persistence.InsuranceTests
PilotSessions.InsuranceServiceTests
PilotSessions.CalendarContactPolicyTests
PilotSessions.CalendarServiceTests
Persistence.CalendarTests
PilotSessions.JumpCloneServiceTests
PilotSessions.MailContactPolicyTests
PilotSessions.MailingListServiceTests
Persistence.MailingListLifecycleTests
Persistence.CharacterDeletionTests
Exploration.Abyssal
Exploration.WormholeTravelTests
Exploration.WormholeLifecycleTests
Exploration.ProbeScanningTests
PilotSessions.ContractServiceTests
PilotSessions.ContractAssetServiceTests
Persistence.ContractAssetTests
Planetary.PlanetaryProtocolTests
Planetary.PlanetaryIndustryTests
Planetary.CustomsConfigurationTests
Planetary.PlanetaryConfigurationTests
```

</details>

### Live acceptance

Not performed; agent client testing is disabled.

### Optional maintainer checks

None.

## Emulator bug audit

The audit fixed 16 player-facing and host defects in Eden. The topic records explain the corrected behavior and preserve the
relevant build 3662168 and EVE.js evidence.

- [Launcher credential deadlines](startup.md#launcher-credential-deadlines)
- [Maintenance and checkpoint failure isolation](performance.md#maintenance-and-checkpoint-failure-isolation)
- [Market delivery and industry job corrections](industry.md#market-delivery-and-industry-job-corrections)
- [Live organization mail and mailbox selection](social.md#live-organization-mail-and-mailbox-selection)
- [Fleet departure and bridge notifications](fleets.md#fleet-departure-and-bridge-notifications)
- [Cynosural cycles and travel restrictions](navigation.md#cynosural-cycles-and-travel-restrictions)

### Automated validation

Against the original `63ec0c4f` server, 23 of the 25 focused cases failed in 16.73 seconds. The two industry resume
controls passed. All 25 cases passed against the corrected server in 22.48 seconds using the same exact-method selection.

The solution built with zero warnings or errors. The 22-class follow-up filter passed 406 cases in 385.42 seconds,
with one optional Rhea acquisition case skipped because `EDEN_CAPITAL_MARKET_CATALOG` was unset. This selection covered
launcher authentication, checkpointing, industry and markets, corporation wallets, mail, fleets, flight and structures.
The Python catalog and formatting policy suites passed all 17 cases.
The full formatting and line-width checks passed in a clean checkout in 38.81 seconds, including restore. The working checkout
contains a local `.artifacts` archive that CSharpier also scans.

<details>
<summary>Test filters</summary>

Prefix each suffix with `Eden.Protocol.Tests.` and join the `FullyQualifiedName` selectors with `|`.
The exact-method selection uses `=`.

```text
Launcher.LauncherAccountTests.RefreshedAccessExpiresAtTheRememberedSessionDeadline
Launcher.LauncherApiTests.LaunchReplyReportsTheExactTicketDeadlineNearSessionExpiry
Economy.EconomicLifecycleTests.FailedMarketDemandDoesNotBlockBeltRenewal
Persistence.LiveWorldTests.SlowCheckpointStaysSuccessfulWhenTheLogSinkThrows
Market.StandardMarketTests.StationAsksClearAfterUndockingWhileSystemAndRegionAsksRemain
Market.CorporationMarketSaleTests.NativeCorporationSaleCreditsTheDivisionAndPreservesTheUnsoldStockAcrossCheckpoint
Market.PersonalMarketTests.FullHangarStackDoesNotPreventDeliveryOfPurchasedItems
Structures.StructureTests.ManufacturingUsesEngineeringBonusesAndPausesAtTheExactFuelDeadlineAcrossReopen
PilotSessions.MailServiceTests.MissingReplacementMaskLeavesExistingMailLabelsIntact
Alliances.AllianceSocialTests.AllianceMailSnapshotsRecipientsAndCalendarChecksLiveMembershipAcrossReopen
PilotSessions.CooperativeFleetTests.FleetDepartureStillNotifiesClientAfterPendingEventsOverflow
Flight.CapitalTravelTests.CovertMobileBeaconSupportsFleetPortalWithHostFuel
Flight.CapitalTravelTests.JumpPortalPublishesAndRejectsRepeatActivationWithAnImplicitOriginSystem
Flight.CapitalTravelTests.CynosuralFieldRemainsActiveWhenItsEmitterUndocksFromTheLocalStation
Flight.CapitalTravelTests.MicroJumpSettlementHonorsPanicAppliedDuringSpool
Flight.GateCloakTests.DeveloperTranslocationEndsGateCloakInSpaceAndWhenDocking
```

The class selection uses `~`.

```text
Launcher.LauncherAccountTests
Launcher.LauncherApiTests
Launcher.LoginTicketCheckpointTests
Launcher.LauncherCleanupTests
Launcher.PasswordConcurrencyTests
Hosting.ServerServicesTests
Persistence.LiveWorldTests
Persistence.IncrementalCheckpointTests
Economy.EconomicLifecycleTests
Market.StandardMarketTests
Market.PersonalMarketTests
Market.CorporationMarketSaleTests
Structures.StructureTests
PilotSessions.CorporationWalletTests
Industry.StarterProductionTests
Alliances.AllianceSocialTests
PilotSessions.MailServiceTests
PilotSessions.MailArrivalContractTests
PilotSessions.CooperativeFleetTests
Flight.CapitalTravelTests
Flight.GateCloakTests
Flight.TypedFlightTests
```

</details>

### Live acceptance

Not performed; agent client testing is disabled.

## EVE.js comparison for account and station clone reads

On November 21, 2026, five routes were verified against Eden `83f8629a`, local EVE.js **261108.1** (client build **3396210**),
and the original build **3662168** client archive with SHA-256
`37fb2af4fa0ec5c8fa320f34cd28c8b7dbf4917418336b38cba20a7860db0368`. The client call sites were disassembled as data.

| Route | Pinned client call and Eden reply |
| --- | --- |
| `charUnboundMgr.GetNumCharacters()` | `CharacterCreationContainer.CheckSkipTutorial` compares the result to one. The resident roster returns only the authenticated account's character count. Prepared characters count until biomass completes. |
| `userSvc.GetCreateDate()` | `newFeatureNotify.UserIsTooNew` passes the result to `gametime.GetDaysSinceWallclockTime`. Eden returns the authenticated account's saved creation FILETIME. EVE.js derives this value from the current character when available. |
| `loginRewardFacilities.get_my_clone_grade()` | `SeasonalLoginCampaignService._get_my_clone_grade_from_sever` reads the same saved Alpha/Omega scalar as Eden's subscription service. |
| `cache.GetServerVersionAndBuild()` | `BugReportingService.CollectData` unpacks version and build. Eden returns the tuple `(24.01, 3662168)` from the boot metadata shared with the compatibility handshake and login challenge. |
| `jumpCloneSvc.GetStationCloneState()` | `CloneJump.GetStationClones` calls a location-bound moniker. The reply uses the existing jump-clone rowset (`jumpCloneID`, `locationID`, `cloneName`) filtered to the selected pilot's inactive clones at their current NPC station. Renaming a station clone invalidates the native station cache. In space or docked at an Upwell structure the rowset is empty. |

Reference files under `server/src/services` are `character/charService.js` (`5128a5ebd2f2`),
`user/userService.js` (`ef2e6cded872`), `campaign/loginRewardFacilitiesService.js` (`ecf0c54ea2fd`),
`cache/cacheService.js` (`3345cd30287f`), `station/jumpCloneService.js` (`340aba96bd46`), and
`station/jumpCloneRuntime.js` (`9a1082e0c456`). These are SHA-256 prefixes because the reference lacks Git metadata.
[EVE University jump clones](https://wiki.eveuniversity.org/Jump_clones) ·
[CCP daily login campaigns](https://support.eveonline.com/hc/en-us/articles/360007432240-Daily-Login-Campaigns)

The personal map visit filter requires checkpointed per-character travel history. The PLEX vault balance requires
authoritative account PLEX storage. These remain follow-up candidates.

**Automated validation.** The four exact method filters passed all seven cases in 9.37 seconds. The solution build passed
with zero warnings or errors. The adjacent filter covered `PilotServicesTests`, `SubscriptionServiceTests`,
`JumpCloneServiceTests`, `JumpCloneTests`, `CharacterCreationTests`, `CharacterDeletionTests`, `CloneGradeTests`,
`CompatibilityHandshakeTests` and `InstalledRorqualCloneSurvivesRestartUntilUsedOrHostDestroyed`. It passed 113 of 119
cases in 39.00 seconds. All six failures reproduced on baseline `83f8629a` in 14.70 seconds. Four were rejection-message
assertions in `GameplayRejectionShowsTextAndKeepsTheModuleAndSessionIntact`, and two were missing resident world fixtures
in `NativePilotServicesPacketsReturnSubscriptionTimeWithoutDestinationErrors`. With those two methods excluded, all 113
cases passed in 36.43 seconds. Both Python policy suites passed (8 catalog and 9 formatting cases), along with the
formatting and protocol link checks. The full .NET suite was outside this focused run.
After rebasing onto `df6aa8d1`, the solution build passed in 18.35 seconds with zero warnings or errors and all seven exact
cases passed again in 10.14 seconds.

**Live acceptance.** Not performed. Agent client testing is disabled.

**Optional maintainer checks.** Open the clone bay at an NPC station and verify the visible clone name after renaming it.

## EVE.js comparison for map, character and dungeon routes

The November 21, 2026 pass compared Eden `157c5190` with local EVE.js **261108.1** (client build **3396210**).
Eden's client audit used build **3662168** and archive SHA-256
`37fb2af4fa0ec5c8fa320f34cd28c8b7dbf4917418336b38cba20a7860db0368`.
The scan decoded 12,789 modules and 171,678 code objects with zero failures after correcting xdis 6.3.0's read of the
signed Python 2 long digit count in the audit process. Client bytecode was inspected as data.

| Route | Pinned client and EVE.js behavior | Eden implementation |
| --- | --- | --- |
| `map.GetStationCount()` | `MapFilterStationCount` constructs a Python dictionary from the returned sequence. EVE.js returns pairs for all catalog systems. | Returns a list of `(solarSystemID, count)` tuples from the pinned catalog, including zero-count systems. Player structures are outside the NPC station count. |
| `charMgr.GetCharacterCreationDate()` | `CCSvc._GetCharacterCreationDate` calls with zero arguments. EVE.js returns a FILETIME. | Returns the selected character's saved creation FILETIME. |
| `charMgr.GetOrganizationInfoForCharacters(characterIDs)` | `LocalChatChannelController._update_member_list` requests a list of missing pilot IDs and reads `corporationID`, `allianceID` and `warFactionID` from each returned entry. EVE.js uses a dictionary keyed by character ID. | Batches one committed resident owner-directory snapshot with catalog NPC identities. Duplicate IDs coalesce and unknown identities carry zeroes. |
| `keeper.GetCurrentDungeonForCharacter()` | `DungeonTracking.OnCharacterSessionChanged` unpacks `(dungeonID, roomID, instanceID, values)` before ballpark binding. EVE.js answers with current room state or Python None. | Reads the active participant's Abyssal room or the saved Ghost Site at the ship's position. Ghost Site values include the active visible countdown, and the arrival notification can refresh it if the timer changes during reconnect. Other locations return Python None. |

The EVE.js source was available without Git metadata. Compared `map/mapService.js` (SHA-256 prefix `6c06a8e47c57`),
`character/charMgrService.js` (`82731fcebb67`), `dungeon/keeperService.js` (`46fe5bc9604e`) and
`dungeon/dungeonTrackingRuntime.js` (`c632edb39169`) under `server/src/services`. Eden's implementations use its own
catalog, resident snapshots and existing Blue adapters.
[Carbon Blue at fcbf0c2e](https://github.com/carbonengine/blue/blob/fcbf0c2e7f092568adb82edb7b8fb97df75ad4ae/src/Marshal.cpp) ·
[EVE University Star Map](https://wiki.eveuniversity.org/Star_Map) ·
[Abyssal Deadspace](https://wiki.eveuniversity.org/Abyssal_Deadspace) · [Ghost Sites](https://wiki.eveuniversity.org/Ghost_Sites)

The literal service-name and handler comparison found 411 pinned client calls with an EVE.js method and no Eden source
candidate after this pass. It also found 34 with only Eden compatibility candidates. These counts include possible aliases,
disabled features and developer calls. EVE.js matches also include placeholder bodies. For example EVE.js's agent map
filter returns an empty rowset, while the system-visit filter reads persisted per-character travel history. Ship killmarks
require per-hull awards and updates to visible ship state. These are separate gaps from the four verified implementations.
The [previous inventory](../client-routes/README.md) preserves its November 5 source snapshot.

**Automated validation.** The four exact regression methods passed in 11.01 seconds through `Test-Feature.ps1`.
Tool and solution restores passed, and the solution built in 2.79 seconds with zero warnings or errors.
The following focused filter passed 118 tests (44.46 seconds including the test runner).

```text
FullyQualifiedName~StationDirectoryTests|FullyQualifiedName~CharacterSheetServiceTests|FullyQualifiedName~OwnerDirectoryTests|FullyQualifiedName~AbyssalTests|FullyQualifiedName~DedAndGhostSiteTests|FullyQualifiedName~HackingWorldTests|FullyQualifiedName~MapStartupTests|FullyQualifiedName~Eden.Protocol.Tests.Hosting
```

The cases cover native serialization, argument rejection, selection gating, zero-count systems, committed affiliation
changes, Abyssal room changes, and reading a Ghost Site's timer without advancing its simulation. The full .NET suite
was out of scope for this focused run. The catalog and formatting policy suites passed 8 and 9 tests respectively.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** Open the star map's station-count filter and compare a system with NPC stations to one without.

### Follow-up candidates

The [Upwell repair shop](structures.md#native-upwell-repair-shop) was implemented from the next pass. The comparison also
confirmed these gaps against the pinned client and the same EVE.js version.

| Route | Client use and implementation dependency |
| --- | --- |
| `map.GetSolarSystemVisits` | The Personal map filter reads `lastDateTime`, `solarSystemID` and `visits` from each row. EVE.js increments on a return from another system, filters private Abyssal locations, and preserves history across reconnects. See [Eden's checkpointed visit history](navigation.md#personal-map-visit-history). |
| `allianceRegistry.GetDaysInAlliance`, `GetAllianceMembersOlderThan` | The corporation wallet calls these to check EverMark donation eligibility. EVE.js computes whole elapsed days from current membership. Eden already saves membership start times. The donation flow still needs alliance-aware EverMark settlement. |

## In-game text for routine rejections

Routine service rejections after pilot selection use the native `CustomNotify` message with a Unicode `notify` value.
This covers commonplace refusals in flight, module operation, targeting, inventory and station services, including failures
returned by the first call inside `MachoBindObject`. Both direct and bound callers still receive the Macho code-2
`UserError`, so a rejection follows the client's normal error-handling path. The reply precedes queued updates.

Build **3662168** gives `CustomNotify` the `notify` dialog type and body ID **259599** (`{notify}`). It gives `CustomInfo`
the `info` dialog type and body ID **259687** (`{info}`). The pinned client's
`player_messaging.client.dialog_handler._handle_player_fsd_dialog` routes `notify` through its text-message handler.
The original client archive has SHA-256 **37FB2AF4FA0EC5C8FA320F34CD28C8B7DBF4917418336B38CBA20A7860DB0368**.
See also [EVE University's Log and Messages reference](https://wiki.eveuniversity.org/Neocom#Log_and_Messages).

EveJs **261108.1** (client build **3396210**) was checked for module operation, station access and warp refusals. Its
`dogmaService.js`, `corpStationMgrService.js` and `warpFailureUserError.js` use `CustomNotify` for those routine cases.
The explicit Information paths cover character selection, market and contract errors that need a dialog, crimewatch warp
restrictions, the pending agent-dialog limit and oversized replies. Named client errors such as the cargo quantity retry
and targeting cleanup keep their message keys and parameters. Agent questions keep their client callbacks and redemption
keeps its per-token reports. The wire models use existing Carbon serialization support.
[Carbon Blue reference at fcbf0c2e7f092568adb82edb7b8fb97df75ad4ae](https://github.com/carbonengine/blue/blob/fcbf0c2e7f092568adb82edb7b8fb97df75ad4ae/src/Marshal.cpp)

**Automated validation** covers direct and nested module refusals, unavailable warp and station-market checks, Unicode
message text, notification order, the retained Information and named-error replies, and successful calls after a rejection.
All **334 focused .NET tests** passed in **3m 34s**. Tool restore, solution restore, the build, both Python policy suites
and formatting verification passed. The first exact-method run stopped during Windows test-seed publication with an
access-denied error. Using `EDEN_TEST_TEMP_DIRECTORY` on the repository drive resolved it, and all four cases passed.

**Live acceptance** was not performed. Agent client testing is disabled.

**Optional maintainer checks.** Try to take a module offline in space and confirm that the refusal appears as on-screen text.

## Client RPC backlog inventory (November 5, 2026)

The [original client route inventory](https://github.com/CJ-SPT/Eden/tree/4c1fe418fe557f481867be3c15688af41b866f58/docs/client-routes) compares pinned build **3662168** with Eden production source **01dea7b6a045afed1727a6eec842929ffbee044a**. Inert inspection decoded **12,789 modules** and visited **171,678 code objects**, finding **1,204 unique service/method pairs**: **835 no-handler-found**, **45 compatibility-review**, and **324 handler-candidate**. **39 dynamic selectors** remained unresolved; decoding and analysis reported **zero failures**. The CSV is sortable, the JSON retains all detected client module/function/bytecode-offset evidence and server source candidates, and the separate unresolved CSV identifies dynamic selectors. See the [current route recognition record](#pinned-client-route-recognition-november-29-2026) for the refreshed scan and runtime registry.

These are source candidates, not an exhaustive implementation checklist. The scanner follows literal remote/proxy selectors, moniker factories, aliases, self fields, local-service GUIDs, bounded remote-return summaries, CSPA string dispatch and remote method references passed to callbacks. Explicit bridges cover Michelle's remote ballpark and invCache's dynamic container wrappers; local inventory cache methods are excluded from automatic forwarding. Server matching conservatively combines dispatch-file literals and prefers exact tuple matches in its evidence. A handler candidate does not establish argument, role, location, persistence or gameplay support. Compatibility replies need semantic review: some intentionally represent valid empty state. Developer-only, deprecated, feature-flagged and unreachable client references remain in the backlog; dynamic dispatch, unknown wrappers, native binaries and HTTP/gateway APIs can escape it.

Useful player-feature entries include drone commands (`entity.CmdEngage`, `CmdReturnBay`), overheating (`dogmaIM.Overload`, `StopOverload`), fleet creation (`fleetObjectHandler.CreateFleet`), scan-result bookmarking (`beyonce.BookmarkScanResult`), planetary interaction, alliance operations and corporation voting. These are examples from the candidate backlog, not newly implemented features or priority commitments.

The tool refuses a client archive whose SHA-256 differs from **37FB2AF4FA0EC5C8FA320F34CD28C8B7DBF4917418336B38CBA20A7860DB0368**. It uses **xdis 6.3.0** to decode Python 2 bytecode as data; no client module is imported or executed. No game, client UI or normal runtime save is used. The existing [Carbon Blue reference at fcbf0c2e7f092568adb82edb7b8fb97df75ad4ae](https://github.com/carbonengine/blue/blob/fcbf0c2e7f092568adb82edb7b8fb97df75ad4ae/src/Marshal.cpp) was consulted; this audit changes no Blue codec or Destiny behavior.

To refresh the snapshot from the repository root, supply an existing xdis installation with `--python-libs`, or install an isolated copy first:

```powershell
python -m pip install --target artifacts/client-route-libs xdis==6.3.0
python tools/Audit-ClientRoutes.py --archive 'E:\EdenDev\3662168\tq\code.ccp' --python-libs artifacts/client-route-libs --output docs/client-routes
```

**Automated validation.** The complete static scan passed in **49.92 seconds** with zero decode/analysis failures. Eleven focused Python audit regressions passed (**0.005 seconds**), including direct and callback RPCs, dynamic-name retention, local-service exclusion, bound references, cross-module wrapper summaries, inventory cache forwarding, private/data attributes, CSPA string dispatch and server guard matching. Tool/solution restores and an isolated solution build passed (**5.76 seconds**, zero warnings/errors); focused .NET filter `FullyQualifiedName~Eden.Protocol.Tests.Hosting` passed **9 tests** (**3 seconds**). Catalog policy passed **3 tests** (**0.233 seconds**) and formatting policy passed **9 tests** (**0.017 seconds**); formatting and snapshot integrity checks passed. The initial regular build was stopped after the running server locked its outputs; isolated outputs under `artifacts/client-route-validation` then passed without stopping that server. The earlier build preceded the concurrent corporation-share milestone; the final build and hosting results cover production revision `01dea7b`. No full .NET suite was requested or run. Static reachability and full feature semantics remain unverified.

**Live acceptance.** Not performed; agent client testing is disabled.

**Optional maintainer checks.** None; this milestone delivers an offline audit and backlog.

## Localization QA wrap compatibility (November 5, 2026)

The reported **Invalid Packet Destination** dialog identified the missing `localizationServer.UpdateLocalizationQAWrap` route. The account-phase localization handler now accepts exactly one native boolean before or after pilot selection, records it on the connection context and returns Python **None**. Repeated updates replace the flag; other connections and saved pilot settings are unaffected. Character logoff retains the connection flag, and a new connection defaults to false. Invalid argument types/counts and unexpected service keywords fail without changing the flag; the router still removes transport-owned `machoVersion`. Unknown localization methods remain unsupported.

In build **3662168**, `localization.settings.qaSettings.UpdateAndSaveSettings` saves preferences locally, invalidates its cached QA-wrap decision and sends `LocWrapSettingsActive()` to this method. `carbon.client.script.localization.localizationClient.OnCharacterSessionChanged` also sends it on initial selection for `ROLE_QA`. Both callers discard the result. The server branch of `LocWrapSettingsActive` reads the connection session variable `localizationQAWrap`, default false. Eden retains the equivalent flag; it does not yet generate localized server text or QA markup from that flag. The client continues to own its localization display preferences. Live text-cache updates (`GetAllTextChanges`) remain outside this correction.

Sources: inert bytecode inspection of the pinned staged build **3662168** `code.ccp`, SHA-256 **37FB2AF4FA0EC5C8FA320F34CD28C8B7DBF4917418336B38CBA20A7860DB0368**. The same call sites and argument behavior were confirmed in `E:\Eve\tq\code.ccp`, SHA-256 **9EC838341FCDAAC99080BC849FAB47DBFABBA9EBF97A1AA0F2CBAE474265C6D3**. Consulted the public Carbon repository inventory and [Carbon Blue `Marshal.cpp` revision fcbf0c2e7f092568adb82edb7b8fb97df75ad4ae](https://github.com/carbonengine/blue/blob/fcbf0c2e7f092568adb82edb7b8fb97df75ad4ae/src/Marshal.cpp), including the existing boolean and `TY_NONE` adapters. No codec, Destiny, game launch, client-script execution or normal runtime database modification occurred. The screenshot establishes the original failure only.

**Automated validation:** tool/solution restore, build (zero warnings/errors), **40 focused .NET tests** (14 seconds), both Python policy suites (**3 catalog / 9 formatting tests**) and formatting verification (**729 files**, 140-column check) passed in **33.34 seconds** total. The recorded .NET filter was `FullyQualifiedName~LocalizationServiceTests|FullyQualifiedName~PilotServicesTests|FullyQualifiedName~PilotBindingsTests|FullyQualifiedName~CharacterLogoffTests|FullyQualifiedName~TypedCallResultTests`. Focused regressions cover boolean updates before/after selection, repeated changes, connection isolation/reset, rejected requests preserving state, no notifications and successful native session replies without invalid-destination errors. No full .NET suite was requested or run.

**Live acceptance:** Not performed; agent client testing is disabled.

**Optional maintainer checks:** after deploying the rebuilt server, repeat the action that produced the dialog and confirm it no longer appears.

## Console logging cleanup (November 5, 2026)

Routine handshake, RPC, notification, gateway, movement and successful checkpoint reports now use a quiet-by-default debug sink. Startup/shutdown and authenticated account/character lifecycle summaries remain visible. Invalid service calls, slow calls/updates, TLS negotiation problems, NPC seed warnings and failed checkpoints remain visible as warnings/errors. Ordinary socket closures are debug diagnostics; unexpected connection failures retain error reports. Console entries share a timestamp and severity label, with warnings/errors on standard error. Chat diagnostics continue to exclude stanzas and authentication tokens.

Set `EDEN_VERBOSE_LOGGING=1` before host startup for routine diagnostics. The existing opt-in performance and motion trace switches retain independent output. This change only routes diagnostics; it does not change Blue, transport, Destiny, gameplay or checkpoint/retry behavior, so no new Carbon behavior/revision comparison is required. Automated validation covers quiet/verbose output, explicit tracing, session warning/lifecycle routing and existing hosting/session/checkpoint behavior. Live acceptance: **Not performed; agent client testing is disabled.**

**Automated validation:** tool/solution restore and build passed (zero warnings/errors; final build 2.83 seconds). Filter `FullyQualifiedName~Eden.Protocol.Tests.Hosting|FullyQualifiedName~PilotServicesTests|FullyQualifiedName~PilotLoginTests|FullyQualifiedName~SessionPerformanceTests|FullyQualifiedName~LiveWorldTests|FullyQualifiedName~Eden.Protocol.Tests.Chat|FullyQualifiedName~GatewayRequestsTests`, with `xUnit.MaxParallelThreads=4`, passed **89 cases in 11 seconds**. The new quiet/verbose, explicit trace and session-routing regressions also passed an initial four-case development run. Both Python policy suites passed (3 catalog and 9 formatting cases). Formatting verification initially caught the checkpoint trace sink's layout; it was formatted before the final verification, which passed (710 files and the 140-column check). No full .NET suite was requested or run. Optional maintainer checks: none.

## Placeholder route implementation (November 4, 2026)

The route audit starts with `DockedCompatibilityHandler` and `AccountCompatibilityHandler`. Empty replies are valid for features with no earned or configured state, but these handlers also conceal missing persistence and feature operations. Work proceeds by client feature, with a single handler owning each implemented service/method pair.

| Feature | Audited routes | State |
| --- | --- | --- |
| Character settings | `charMgr.GetCharacterSettings`, `SaveCharacterSetting`, `DeleteCharacterSetting` | Implemented with private persistent values |
| Station directory | `map.GetStationInfo`, `stationSvc.GetStation` | Implemented for every catalog station, including service masks |
| Personal contacts | `charMgr.GetContactList`, add/edit/delete, block/unblock, labels; `onlineStatus.GetInitialState`, `GetOnlineStatus` | Implemented for local pilots and saved NPC agents, including optional notification messages; organization contacts pending |
| Personal locations | `accessGroupBookmarkMgr.GetMyActiveBookmarks` and private folder/bookmark operations; `beyonce.BookmarkLocation` and bookmark warp | Implemented for personal folders; shared ACLs and scan-result bookmarks pending |
| Ship insurance | `insuranceSvc` quotes, contracts, purchase/replacement and cancellation | Implemented for personal station-owned hulls and NPC-loss payouts; corporation policies pending |
| Task tracking | `monolithTaskTrackerMgr.HasEverWarped`, `GetCompletedAchievementsAndClientEventCount`, `UpdateClientAchievmentsAndCounters` | Implemented with persistent client snapshots and supported server activities; pinned legacy UI is disabled |
| Home station | `home_station` read, candidates, selection, remote-change time and docked clone destruction | Implemented for current NPC station and school HQ; player-corporation remote offices pending |
| Agent directory | `agentMgr.GetAgents`, NPC owner/profile lookups and scalar `charMgr.AddContact` for agents | Implemented from pinned catalog with persistent private agent bookmarks; mission gameplay pending |
| Jump clones | `jumpCloneSvc` state, quote, preflight, install, rename, destroy and jump; `ship.LeaveShip` | Implemented for personal bodies and learning implants in NPC stations; structure/capital bays and Pochven installation pending |
| Personal calendar | `calendarProxy.GetEventList`, details; `calendarMgr` create, edit, invitations, responses and cancellation | Implemented for personal events and local Eden pilot invitees; corporation/alliance and official events pending |
| Notification inbox | `notificationMgr` history, unread/group reads, processed state and deletion | Implemented with durable contact-add/edit messages and native delivery; other gameplay producers pending |
| Personal EVE Mail | `mailMgr` send, synchronization, headers/bodies, read/unread, trash/restore/delete and label operations | Persistent local-pilot mail, private mailbox state, reply/forward flags, block/rate checks and native events implemented; mailing lists implemented below; organization mail and paid CSPA pending |
| Mailing lists | `mailingListsMgr` membership, role/access management and welcome mail; `mailMgr` list delivery and selectors | Persistent zero-fee local lists, private broadcasts, owner/operator/muted roles and welcome messages implemented; alliance access and paid CSPA pending |
| Contract preparation | `contractProxy.GetItemsInDockableLocation`, `GetItemsInContainer`, `GetNumItemsInContainers`, `SplitStack` | Implemented for personal station assets; escrowed assets hidden; corporation assets pending |
| Personal contracts | `contractProxy` create, details, login, escrow, lists, search, acceptance, rejection, cancellation, collection, courier delivery/failure, package inventory, auction bidding/buyouts, claims and bulk fitted-ship creation | Personal item exchange, couriers, auctions and bulk fitted-ship creation implemented at NPC stations; corporation/structure contracts and package subcontracting pending |
| Ship appearance | `ship.GetDirtTimestamp`, `ResetDirtTimestamp` and player-ship `dirtTime` metadata | Implemented with per-hull persistence, ownership/location checks and owner/observer updates; hull rendering unverified |
| Personal security status | `crimewatch.GetMySecurityStatus`, `GetCharacterSecurityStatus`, `GetSecurityStatusTransactions` | Implemented for credited pirate NPC kills, persistent five-minute windows, private history and owner updates; PvP penalties and tags pending |
| Account redemption | `userSvc.GetRedeemTokens`, `ClaimRedeemTokens`, `TrashRedeemTokens`, `ReverseRedeem` | Persistent ordinary inventory, fixed SP and ISK/EverMarks rewards, administrator issuance, expiry, home/fixed station delivery and account updates implemented; other special activation and blueprint rewards pending |
| Unallocated skill points | Bound `@skills` reads, queue/free-point snapshot, direct/selected-level/queue previews and applications | Persistent pool, all 59 fixed redeem rewards, transactional spending, training/Alpha rules and native notifications implemented; injector activation/conversion and extraction implemented below |
| Loyalty wallets and stores | `LPSvc.GetAllMyCharacterWalletLPBalances`, `LPStoreMgr` | Saved personal/corporate issuer balances, donations, supported physical LP-store purchases and personal CONCORD conversion; blueprint copies, cosmetic/Analysis Kredit offers and mission LP payouts remain pending. See [store scope](industry.md#loyalty-point-stores-november-8-2026). |
| Implants | Bound `@skills.GetImplants`, `dogmaIM.InjectImplant`, `DestroyImplant` and effective character attributes | All 25 published learning implants, catalog-supported hardwirings/set modifiers, physical clone ownership, destructive unplugging, training bonuses and active-clone fitting effects implemented; unsupported dogma profiles and native presentation unverified |
| Cerebral accelerators | Bound `@skills.GetBoosters`, `dogmaIM.UseBooster(itemID, locationID)` and effective character attributes | All 186 published pure learning profiles, timed/age expiry, Biology, clone persistence and expiry-aware skill queues implemented; combat/side-effect boosters pending |
| Skill injectors | Bound `@skills` allocated-SP read, injector preview/preflight/activation and split/combine; Alpha cooldown and non-diminishing allowance reads | All five published injector profiles, persistent daily timers, capacity-preserving conversion and historical Absolute augmentor implemented; extraction implemented below |
| Skill extraction | Bound `@skills.ExtractSkills` with points-to-remove selections | Atomic removal/output, allocated minimum, capsule/Alpha/queue/prerequisite/clone/implant restrictions, receipts, history and session notifications implemented |
| Larger feature systems | Agent missions/journal, standings, drones/fighters and player corporations | Compatibility states; gameplay pending |

## Gameplay rejection dialogs, November 2, 2026

The missing-skill fitting rejection above exposed a response classification issue: a handled gameplay validation failure used Macho error code **0 / UnMachoDestination**, giving it the native title **Invalid Packet Destination**. Checked the same pinned client build/hash. `fittingSvc.CheckBusyFittingAndRaiseIfNeeded` raises `UserError('CustomInfo', {'info': text})` for its readable fitting rejection; `searchUtil._ValidateSearchInput` uses the same message shape. The session now sends handled `PilotCallRouter.Error` reasons through this native **Information** dialog using the already supported code-2 nested `exceptions.UserError` encoding. Existing named errors, including cargo-capacity quantity retry and targeting failures, keep their names and values. Unsupported calls and invalid bindings retain their destination-error classification. There is no new codec, Carbon revision, world migration or gameplay permission change.

The first native online-state check also exposed an unhandled call shape: Godma's `EffectWrapper.Deactivate` sends `dogmaIM.Deactivate(moduleID, 'online')`, sometimes as the first call in a new binding, rather than `TakeModuleOffline(shipID, moduleID)`. `StateManager.Activate` sends the corresponding four-argument activation with target/repeat. The single module-activation dispatcher now routes effect **16 / online** to the existing fitting operation, validating the self target and repeat shape. The same ownership, active hull, docking, skill and resource checks apply; the existing explicit online/offline methods remain supported. It emits the same online-effect and ship-resource notifications as those methods.

**Automated checks.** Restore, build with zero warnings/errors, all **270 tests**, and formatting verification passed. Wire regression cases reject taking a module offline in space through both a direct call and a nested first bound call, using both native effect and explicit method shapes. They verify the exact CustomInfo reason, retain the fitted online module, and read the wallet successfully on the same connection. Docked fitting coverage cycles native and explicit online/offline calls and verifies online-state primes and notifications. The unavailable station-market bound call now checks its exact CustomInfo payload. Existing capacity-error coverage checks the original NotEnoughCargoSpace payload, and unsupported methods still check code 0.

**Live Windows client.** Used the Computer Use skill on the same normal-damage `shield-boost-20261102` save. Selected **Eden Pilot**, verified the recovered Ibis and its **100 Tritanium / Civilian Miner / 6 of 125 m³** cargo outside Perimeter II - Moon 1, and right-clicked the online booster's HUD button. Chose **Put Offline**, accepted the local module prompt, and observed **Information — Change module online state on your docked active ship.** Dismissed it and successfully docked on the same connection. The captured client log records the expected CustomInfo UserError from `_ChangeOnline`; optional gateway and unsupported ping-service errors still occur. This native run accepted the validation dialog and continued gameplay; successful docked native-effect toggles were automated coverage.

Independent comparison with the prior shield-cycle audit retained every item/slot/online row, skill, queue, wallet, loss, wreck, health, capacitor and cooldown row after rejection. Booster **2000000000027** remained singleton, online and fitted at flag **19**. The normal-damage host/client are left running docked at the same station with the recovered Ibis active.
