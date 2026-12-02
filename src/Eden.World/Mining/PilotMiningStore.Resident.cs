using Eden.Data.Catalog;
using Eden.Data.World.Characters;
using Eden.Data.World.Combat;
using Eden.Data.World.Inventory;
using Eden.Data.World.Mining;
using Eden.Gameplay.Agents;
using Eden.Gameplay.Ammunition;
using Eden.Gameplay.Characters;
using Eden.Gameplay.Combat;
using Eden.Gameplay.Configuration;
using Eden.Gameplay.Corporations;
using Eden.Gameplay.Dogma;
using Eden.Gameplay.Flight;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Market;
using Eden.Gameplay.Mining;
using Eden.Gameplay.Skills;
using Eden.Infrastructure.Registration;
using Eden.World.Agents;
using Eden.World.Ammunition;
using Eden.World.Catalog;
using Eden.World.Characters;
using Eden.World.Combat;
using Eden.World.Combat.Npcs;
using Eden.World.Corporations;
using Eden.World.Exploration;
using Eden.World.Fittings;
using Eden.World.Inventory;
using Eden.World.Market;
using Eden.World.Runtime.Economy;
using Eden.World.Skills;
using Eden.World.Storage;
using Eden.World.Thermal;
using Microsoft.EntityFrameworkCore;

namespace Eden.World.Mining;

internal sealed partial class PilotMiningStore
{
    private static readonly MiningSkill[] s_miningSkills = Enum.GetValues<MiningSkill>();

    internal static IReadOnlyDictionary<DogmaAttributeId, double> ModuleAttributes(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        InventoryItem module
    )
    {
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("Unknown pilot.");
        var levels = s_miningSkills.ToDictionary(
            skill => skill,
            skill => PilotSkillReader.OperationalLevel(world, catalog, pilotId, (int)skill)
        );
        return MiningRules.ModuleAttributes(
            new(
                module.GroupId,
                pilot.ActiveShip.TypeId,
                PilotFittingStore.ReadModuleAttributes(world, catalog, pilotId, module),
                PilotFittingStore.ReadAttributes(catalog, pilot.ActiveShip.TypeId),
                levels,
                HullCatalog.UsesCatalogBonuses(catalog, pilot.ActiveShip.TypeId),
                WorldTuningRules.Yield(
                    world.Settings.Resources,
                    MiningDefinitions.Family(module.GroupId, catalog.FittingAttributes(module.TypeId))
                )
            )
        );
    }

    private static ValidatedMining Validate(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        long moduleId,
        long asteroidId,
        long now
    )
    {
        var pilot = world.Pilots.Find(pilotId) ?? throw new InvalidDataException("Unknown pilot.");
        var storedModule = world.Set<OwnedItem>().Find(moduleId);
        var module =
            storedModule?.OwnerId == pilotId && storedModule.LocationId == pilot.ActiveShipId
                ? PilotInventoryStore.Read(catalog, storedModule)
                : null;
        var asteroid = world.Set<WorldAsteroid>().Find(asteroidId);
        if (
            pilot.ActiveShip.Position is not { } position
            || module is null
            || !module.Online
            || !module.Singleton
            || !InventoryDefinitions.IsHighSlot(module.FlagId)
            || !InventoryDefinitions.IsMiningGroup(module.GroupId)
            || FittingCatalog.Definition(catalog, module.TypeId) is null
            || asteroid is null
            || asteroid.Quantity <= 0
        )
        {
            throw new InvalidDataException("Use an online mining laser on an available asteroid while in space.");
        }
        CombatAnomalyStore.RequireIncursionOre(world, asteroidId, now);
        PilotSkillReader.CheckRequirements(world, catalog, pilotId, module.TypeId);
        if (PilotAmmunitionStore.Contents(world, moduleId) is { } crystal)
        {
            var crystalType = catalog.RequireItem(crystal.TypeId);
            var crystalAttributes = catalog.FittingAttributes(crystal.TypeId);
            var targetTypes = CatalogTypeLists.Read(
                catalog,
                checked((long)crystalAttributes.GetValueOrDefault(DogmaAttributeId.MiningCrystalTypeList))
            );
            var target = catalog.RequireItem(asteroid.TypeId);
            if (
                crystal.OwnerId != pilotId
                || crystal.Quantity != 1
                || !MiningCrystalCatalog.Supported(catalog, crystal.TypeId, crystalType.GroupId)
                || !targetTypes.Contains(target.Id, target.GroupId, target.CategoryId)
            )
            {
                throw new InvalidDataException("The fitted mining crystal does not match this resource.");
            }
            PilotSkillReader.CheckRequirements(world, catalog, pilotId, crystal.TypeId);
        }
        NaniteRepairPersistence.RequireAvailable(world, catalog, module.Id, now);
        PilotFittingStore.CheckHull(catalog, module.TypeId, pilot.ActiveShip.TypeId);
        var hull = catalog.RequireItem(pilot.ActiveShip.TypeId);
        var ore = catalog.FittingType(asteroid.TypeId);
        var moduleAttributes = catalog.FittingAttributes(module.TypeId);
        var family = MiningDefinitions.Family(module.GroupId, moduleAttributes);
        bool missionDeposit = MissionMiningRules.IsDeposit(asteroid.Id);
        if (missionDeposit)
        {
            PilotMissionStore.RequireMiningAccess(world, asteroid.Id, pilotId, now);
        }
        bool compatible =
            family == MiningFamily.Gas
                ? ore?.CategoryId == MiningDefinitions.GasCloudCategory
                    && ore.GroupId == MiningDefinitions.GasCloudGroup
                    && (missionDeposit || MiningSiteCatalog.SupportsGas(ore.Id))
                : ore?.CategoryId == AsteroidDefinitions.Category
                    && (
                        family == MiningFamily.Ice
                            ? ore.GroupId == MiningDefinitions.IceGroup
                                && PilotInventoryStore.Volume(catalog, ore.Id) == MiningDefinitions.IceBlockVolume
                            : MiningDefinitions.MatchesOre(ore.GroupId, moduleAttributes)
                    );
        if (!compatible)
        {
            throw new InvalidDataException("The mining module does not match this resource.");
        }
        if (
            Eden.Gameplay.Structures.MoonMiningRules.IsMoonRock(asteroid.Id)
            && (
                world
                    .Set<Eden.Data.World.Structures.SavedMoonExtraction>()
                    .Find(Eden.Gameplay.Structures.MoonMiningRules.ExtractionId(asteroid.Id))
                    ?.FieldExpiresAt
                ?? 0
            ) <= now
        )
        {
            throw new InvalidDataException("The moon field is no longer available.");
        }
        if (MiningSiteRules.IsDeposit(asteroid.Id) && world.Set<SavedMiningDeposit>().Find(asteroid.Id) is { } deposit)
        {
            var site = world.Set<SavedMiningSite>().Find(deposit.SiteId);
            if (site is null || site.ReplaceAt is not null || site.ExpiresAt <= now)
            {
                throw new InvalidDataException("The resource site is no longer available.");
            }
        }
        var ship = PilotFittingStore.ShipAttributes(world, catalog, pilot);
        if (PilotHealthStore.Read(world, pilot.ActiveShipId, ShipHealth.DefenseFrom(ship), now).Remaining.Destroyed)
        {
            throw new InvalidDataException("A destroyed ship cannot mine.");
        }
        int system = position.SystemId ?? catalog.RequireStation(pilot.ActiveShip.StationId).SolarSystemId;
        var attributes = ModuleAttributes(world, catalog, pilotId, module);
        double range = attributes.GetValueOrDefault(DogmaAttributeId.MaxRange);
        double distance =
            new SpacePosition(position.X, position.Y, position.Z).DistanceTo(new(asteroid.X, asteroid.Y, asteroid.Z))
            - (hull.Radius ?? 0)
            - asteroid.Radius;
        if (asteroid.SystemId != system || distance > range)
        {
            throw new InvalidDataException("The asteroid is outside mining range.");
        }
        var laser = new MiningLaser(
            module.Id,
            module.TypeId,
            range,
            attributes.GetValueOrDefault(DogmaAttributeId.Duration),
            attributes.GetValueOrDefault(DogmaAttributeId.MiningAmount),
            attributes.GetValueOrDefault(DogmaAttributeId.CapacitorNeed),
            missionDeposit || family == MiningFamily.Gas ? 0 : attributes.GetValueOrDefault(DogmaAttributeId.MiningCriticalChance),
            family == MiningFamily.Gas ? 0 : attributes.GetValueOrDefault(DogmaAttributeId.MiningCriticalBonusYield),
            missionDeposit ? 0 : attributes.GetValueOrDefault(DogmaAttributeId.MiningResidueChance) / 100,
            attributes.GetValueOrDefault(DogmaAttributeId.MiningResidueMultiplier, 1),
            family
        );
        if (
            !(laser.DurationMilliseconds > 0 && laser.Volume > 0)
            || !double.IsFinite(laser.DurationMilliseconds)
            || !double.IsFinite(laser.Volume)
        )
        {
            throw new InvalidDataException("Invalid mining cycle attributes.");
        }
        return new(pilot, asteroid, laser, ship);
    }

    private static double Available(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        long shipId,
        double capacity,
        InventoryFlag hold
    )
    {
        var items = world
            .Filter<OwnedItem>(item => item.OwnerId == pilotId && item.LocationId == shipId && item.FlagId == (int)hold)
            .AsEnumerable()
            .Select(item => PilotInventoryStore.Read(catalog, item));
        var ships = world
            .Filter<Ship>(ship => ship.OwnerId == pilotId && ship.StoredInId == shipId && ship.StorageFlagId == (int)hold)
            .AsEnumerable()
            .Select(ship => PilotFleetStore.Read(catalog, ship));
        double occupied = items.Concat(ships).OrderBy(item => item.Id).Sum(item => item.Volume * item.Quantity);
        return Math.Max(0, capacity - occupied);
    }

    internal static MiningStart Begin(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        long moduleId,
        long asteroidId,
        long now,
        DogmaEffect? effect = null
    )
    {
        return BeginValidated(world, catalog, Validate(world, catalog, pilotId, moduleId, asteroidId, now), now, effect);
    }

    private static MiningStart BeginValidated(
        WorldAction world,
        CatalogDbContext catalog,
        ValidatedMining validated,
        long now,
        DogmaEffect? effect = null
    )
    {
        var (pilot, asteroid, laser, attributes) = validated;
        long pilotId = pilot.Id;
        long moduleId = laser.ItemId;
        if (effect is not null && effect != laser.Effect)
        {
            throw new InvalidDataException("The mining effect does not match the fitted module.");
        }
        if (world.Set<ModuleCooldown>().Find(moduleId) is { } existing && existing.ReadyAt > now)
        {
            throw new InvalidDataException("Wait for the mining cycle or crystal reload to finish.");
        }
        if (laser.Family == MiningFamily.Gas)
        {
            int limit = PilotSkillReader.OperationalLevel(world, catalog, pilotId, (int)MiningSkill.GasHarvesting);
            var active = world
                .Set<ModuleCooldown>()
                .Where(c => c.Kind == ModuleCooldownKind.Cycle && c.ReadyAt > now)
                .Select(c => c.ModuleId)
                .ToArray();
            int count = world
                .Set<OwnedItem>()
                .Where(i => i.OwnerId == pilotId && i.LocationId == pilot.ActiveShipId && Enumerable.Contains(active, i.Id))
                .AsEnumerable()
                .Count(i =>
                    catalog.FittingType(i.TypeId)?.GroupId is InventoryDefinitions.GasScoopGroup or InventoryDefinitions.GasHarvesterGroup
                );
            if (count >= limit)
            {
                throw new InvalidDataException("Gas Cloud Harvesting limits your simultaneously active harvesters.");
            }
        }
        var hold = OreHold(catalog, pilot.ActiveShip.TypeId, laser.Family);
        double capacity = ShipHoldRules.Capacity((int)hold, attributes);
        double volume = PilotInventoryStore.Volume(catalog, asteroid.TypeId);
        double available = Available(world, catalog, pilotId, pilot.ActiveShipId, capacity, hold);
        if (available + InventoryDefinitions.ResourceTolerance < volume)
        {
            throw new CargoCapacityException(available, volume);
        }
        double charge = ShipResources.SpendCapacitor(world, pilot.ActiveShipId, attributes, laser.CapacitorNeed, now);
        // Keep the already funded beam visible to authoritative repair checks,
        // even when its owning protocol controller has not collected it yet.
        var cooldown = world.Set<ModuleCooldown>().Find(moduleId) ?? world.Add(new ModuleCooldown { ModuleId = moduleId }).Entity;
        cooldown.Kind = ModuleCooldownKind.Cycle;
        cooldown.ReadyAt = checked(now + (long)Math.Ceiling(laser.DurationMilliseconds * TimeSpan.TicksPerMillisecond));
        if (laser.Family == MiningFamily.Ore)
        {
            MiningPollutionStore.Begin(world, catalog, pilot, asteroid, now);
        }
        PilotTaskTrackingStore.Record(world, catalog, pilotId, now, TaskEvents.MiningLaserActivated);
        world.SaveChanges();
        return new(laser, charge);
    }

    internal static MiningYield Collect(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        long moduleId,
        long asteroidId,
        MiningCollection collection,
        long now
    ) => CollectPaid(world, catalog, pilotId, moduleId, asteroidId, collection, now, 1);

    private static MiningYield CollectPaid(
        WorldAction world,
        CatalogDbContext catalog,
        long pilotId,
        long moduleId,
        long asteroidId,
        MiningCollection collection,
        long now,
        int cycles,
        ValidatedMining? validated = null,
        bool droneCargo = false
    )
    {
        CombatAnomalyStore.RequireIncursionOre(world, asteroidId, now);
        var (pilot, asteroid, laser, attributes) = validated ?? Validate(world, catalog, pilotId, moduleId, asteroidId, now);
        if (cycles < 1 || cycles > 1 && PilotAmmunitionStore.Contents(world, moduleId) is not null)
        {
            throw new InvalidDataException("Crystal cycles must settle individually.");
        }
        laser = laser with { Volume = laser.Volume * cycles };
        var cooldown = world.Set<ModuleCooldown>().Find(moduleId);
        if (!droneCargo && cooldown is not { Kind: ModuleCooldownKind.Cycle })
        {
            throw new InvalidDataException("There is no paid mining cycle to collect.");
        }
        var hold = OreHold(catalog, pilot.ActiveShip.TypeId, laser.Family);
        double capacity = ShipHoldRules.Capacity((int)hold, attributes);
        double oreVolume = PilotInventoryStore.Volume(catalog, asteroid.TypeId);
        if (!(oreVolume > 0))
        {
            throw new InvalidDataException("Invalid ore volume.");
        }
        double available = droneCargo
            ? Math.Ceiling(laser.Volume / oreVolume) * oreVolume
            : Available(world, catalog, pilotId, pilot.ActiveShipId, capacity, hold);
        var collected = MiningRules.Collect(asteroid.Quantity, available, oreVolume, laser, collection);
        Magazine? crystalState = null;
        if (PilotAmmunitionStore.Contents(world, moduleId) is { } crystal)
        {
            var crystalAttributes = catalog.FittingAttributes(crystal.TypeId);
            double volatility = attributes.GetValueOrDefault(DogmaAttributeId.CrystalVolatilityChance, 1);
            var wear = CrystalRules.Use(crystalAttributes, crystal.CrystalDamage, collection.Rolls.Crystal, volatility);
            crystal.CrystalDamage = wear.Damage;
            crystal.Quantity = wear.Destroyed ? 0 : 1;
            var module = world.Set<OwnedItem>().Find(moduleId)!;
            crystalState = new(moduleId, pilot.ActiveShipId, module.FlagId, crystal.TypeId, crystal.Quantity, 0, wear.Damage);
            if (wear.Destroyed)
            {
                world.Remove(crystal);
            }
        }
        int extracted = collected.Extracted;
        int bonus = collected.CriticalBonus;
        InventoryChange? change = null;
        if (!droneCargo && extracted + bonus > 0)
        {
            change = InventoryPersistence.MergeOutput(
                world,
                catalog,
                pilotId,
                pilot.ActiveShipId,
                (int)hold,
                asteroid.TypeId,
                checked(extracted + bonus)
            );
        }
        asteroid.Quantity -= (long)extracted + collected.Residue;
        IReadOnlyList<CorporationGoalProgressUpdate> goalProgress = [];
        if (extracted + bonus > 0)
        {
            goalProgress = CorporationMiningGoalProgress.Record(
                world,
                pilot.Id,
                pilot.CorporationId,
                asteroid.TypeId,
                asteroid.SystemId,
                laser.Family == MiningFamily.Gas,
                checked((ulong)(extracted + bonus)),
                now
            );
            // Use the pinned reference quote, never player orders or the testing market price.
            var quote = MarketSnapshotCatalog.Quotes.GetValueOrDefault(asteroid.TypeId);
            decimal value = quote is null ? 0 : MarketValuationRules.EstimateIsk(quote.BuyCents, quote.SellCents) ?? 0;
            long points = ActivitySkillPointRewards.FromValue(
                value,
                checked(extracted + bonus),
                world.Settings.Progression.MiningSkillPointMultiplier,
                world.Settings.Progression.MiningIskPerSkillPoint
            );
            ActivityRewardTickStore.RecordMining(world, pilotId, points, now);
            PilotTaskTrackingStore.RecordMining(world, catalog, pilotId, now, extracted + bonus);
        }
        if (laser.Family != MiningFamily.Gas && !MissionMiningRules.IsDeposit(asteroid.Id))
        {
            Eden.World.Sovereignty.SovereigntyDevelopmentPersistence.Record(
                world,
                asteroid.SystemId,
                Eden.Gameplay.Sovereignty.SovereigntyActivityKind.Industrial,
                (extracted + bonus) * oreVolume,
                now
            );
        }
        PersonalMiningLedgerStore.Record(world, pilot, asteroid, now, new(checked((long)extracted + bonus), bonus, collected.Residue));
        if (cooldown is { Kind: ModuleCooldownKind.Cycle })
        {
            world.Remove(cooldown);
        }
        world.SaveChanges();
        bool depleted = asteroid.Quantity == 0;
        if (MissionMiningRules.IsDeposit(asteroid.Id))
        {
            if (extracted > 0)
            {
                PilotMissionStore.MiningProgress(world, catalog, asteroid.Id, depleted, now);
                world.SaveChanges();
            }
        }
        else if (depleted)
        {
            MiningSiteStore.Collected(world, asteroid.Id, now);
            CombatAnomalyStore.AgencyIceDepleted(world, asteroid.Id, now);
            world.SaveChanges();
        }
        return new(
            change,
            asteroid.TypeId,
            extracted,
            bonus,
            collected.Residue,
            depleted,
            collected.CargoFull,
            crystalState,
            new(capacity, capacity - available + (extracted + bonus) * oreVolume),
            goalProgress
        );
    }

    internal static void Stop(WorldAction world, long pilotId, long moduleId, long expectedCompletesAt)
    {
        world.RemoveRange(
            world
                .Set<ModuleCooldown>()
                .Where(c =>
                    c.ModuleId == moduleId
                    && c.Kind == ModuleCooldownKind.Cycle
                    && c.ReadyAt == expectedCompletesAt
                    && world.Set<OwnedItem>().Any(i => i.Id == moduleId && i.OwnerId == pilotId)
                )
        );
    }
}
