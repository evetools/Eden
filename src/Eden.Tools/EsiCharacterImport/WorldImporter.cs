using System.Text.Json;
using Eden.Data.World.Bookmarks;
using Eden.Data.World.Characters;
using Eden.Data.World.Contracts;
using Eden.Data.World.Industry;
using Eden.Data.World.Inventory;
using Eden.Data.World.Mail;
using Eden.Data.World.Market;
using Eden.Data.World.Skills;
using Eden.Gameplay.Characters;
using Eden.Gameplay.Combat;
using Eden.Gameplay.Contracts;
using Eden.Gameplay.Dogma;
using Eden.Gameplay.Industry;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Mail;
using Eden.Gameplay.Notifications;
using Eden.World.Catalog;
using Eden.World.Storage;
using Microsoft.EntityFrameworkCore;

namespace Eden.Tools.EsiCharacterImport;

public sealed class WorldImporter : IDisposable
{
    private readonly WorldDatabase _database;
    private readonly CatalogProvider _catalog;
    private readonly ImportReport _report;
    private readonly bool _dryRun;
    private long _nextBookmarkId = 1;

    public WorldImporter(WorldDatabase database, CatalogProvider catalog, ImportReport report, bool dryRun = false)
    {
        _database = database;
        _catalog = catalog;
        _report = report;
        _dryRun = dryRun;
    }

    public Task ImportCharacterAsync(
        long accountId,
        long esiCharacterId,
        long pilotId,
        EsiModels.Character character,
        EsiModels.CharacterAttributes attributes,
        EsiModels.Wallet wallet,
        List<EsiModels.Skill> skills,
        List<EsiModels.SkillQueueEntry> skillQueue,
        List<EsiModels.Asset> assets,
        List<EsiModels.ImplantInfo> implants,
        List<EsiModels.LoyaltyPoint> loyaltyPoints,
        List<EsiModels.Contact> contacts,
        List<EsiModels.Bookmark> bookmarks,
        List<EsiModels.Contract> contracts,
        List<EsiModels.IndustryJob> industryJobs,
        List<EsiModels.MailHeader> mails,
        List<EsiModels.Notification> notifications,
        CancellationToken cancellationToken = default)
    {
        if (_dryRun)
        {
            ImportCharacterDryRun(skills, assets, contracts, industryJobs, mails, notifications);
            return Task.CompletedTask;
        }

        using WorldDbContext world = new(_database.Path);
        using var transaction = world.Database.BeginTransaction();
        world.Database.ExecuteSqlRaw("PRAGMA defer_foreign_keys=ON");

        try
        {
            // Validate the account exists.
            var account = world.Set<Account>().Find(accountId);
            if (account is null)
            {
                throw new InvalidDataException($"Account {accountId} does not exist in the world.");
            }

            // Enforce character slot limit (Eden allows 3 characters per account).
            int existingPilots = world.Pilots.Count(p => p.AccountId == accountId);
            bool accountHasRoom = existingPilots < ICharacterCreation.Slots;
            bool isRemapping = pilotId != esiCharacterId;

            // If the account is full, only a pilot-ID remap can proceed (reusing an
            // existing pilot slot under a different identity).
            if (!accountHasRoom && !isRemapping)
            {
                throw new InvalidDataException(
                    $"Account {accountId} already has {existingPilots} characters " +
                    $"(maximum {ICharacterCreation.Slots}). Use --esi-target-pilot-id to remap.");
            }

            // Check if the ESI character ID already exists under a different account.
            var existingEsiPilot = world.Pilots.Find(esiCharacterId);
            if (existingEsiPilot is not null && existingEsiPilot.AccountId != accountId)
            {
                if (!isRemapping)
                {
                    throw new InvalidDataException(
                        $"ESI character {esiCharacterId} already exists under account " +
                        $"{existingEsiPilot.AccountId}. Use --esi-target-pilot-id to remap to a different pilot ID.");
                }
                // When remapping, the ESI ID collision is irrelevant; we use pilotId instead.
            }

            // Check if the target pilot ID is already in use by a different account.
            var existingTargetPilot = world.Pilots.Find(pilotId);
            if (existingTargetPilot is not null && existingTargetPilot.AccountId != accountId)
            {
                throw new InvalidDataException(
                    $"Target pilot ID {pilotId} already exists under account " +
                    $"{existingTargetPilot.AccountId}.");
            }

            // Upsert Pilot (associate with the specified account, using pilotId as the key).
            UpsertPilot(world, pilotId, accountId, character);

            // Upsert CharacterSheet.
            UpsertCharacterSheet(world, pilotId, attributes);

            // Upsert Wallet.
            UpsertWallet(world, pilotId, wallet);

            // Skills.
            UpsertSkills(world, pilotId, skills);

            // Skill queue.
            UpsertSkillQueue(world, pilotId, skillQueue);

            // Assets (ships + items).
            List<EsiModels.Asset> shipAssets = [];
            List<EsiModels.Asset> itemAssets = [];
            foreach (EsiModels.Asset asset in assets)
            {
                bool isShip = IsShipType(asset.TypeId);
                if (isShip)
                {
                    shipAssets.Add(asset);
                }
                else
                {
                    itemAssets.Add(asset);
                }
            }

            // Determine the active ship (first ship in hangar).
            long? activeShipId = shipAssets.Count > 0 ? shipAssets[0].ItemId : null;

            // Update pilot's active ship reference.
            UpdatePilotActiveShip(world, pilotId, activeShipId ?? 0);

            // Import ships.
            foreach (EsiModels.Asset shipAsset in shipAssets)
            {
                UpsertShip(world, pilotId, shipAsset);
            }

            // Import items.
            foreach (EsiModels.Asset itemAsset in itemAssets)
            {
                UpsertOwnedItem(world, pilotId, itemAsset);
            }

            // Implants (within jump clones).
            long nextImplantItemId = 1;
            foreach (EsiModels.ImplantInfo cloneInfo in implants)
            {
                UpsertJumpClone(world, pilotId, cloneInfo);
                int slot = 1;
                foreach (int implantTypeId in cloneInfo.Implants)
                {
                    UpsertImplant(world, nextImplantItemId++, cloneInfo.JumpCloneId, implantTypeId, slot++, 0);
                    _report.Counts.Implants++;
                }
                _report.Counts.JumpClones++;
            }

            // Loyalty balances.
            foreach (EsiModels.LoyaltyPoint lp in loyaltyPoints)
            {
                UpsertLoyaltyBalance(world, pilotId, lp);
                _report.Counts.LoyaltyBalances++;
            }

            // Contacts.
            foreach (EsiModels.Contact contact in contacts)
            {
                UpsertContact(world, pilotId, contact);
                _report.Counts.Contacts++;
            }

            // Bookmarks - create a default folder.
            long folderId = CreateBookmarkFolder(world, pilotId, "ESI Import", "Bookmarks imported from ESI.");
            _report.Counts.BookmarkFolders++;

            foreach (EsiModels.Bookmark bookmark in bookmarks)
            {
                UpsertBookmark(world, _nextBookmarkId++, folderId, pilotId, bookmark);
                _report.Counts.Bookmarks++;
            }

            // Contracts.
            foreach (EsiModels.Contract contract in contracts)
            {
                UpsertContract(world, pilotId, contract);
                _report.Counts.Contracts++;
            }

            // Industry jobs.
            foreach (EsiModels.IndustryJob job in industryJobs)
            {
                UpsertIndustryJob(world, pilotId, job);
                _report.Counts.IndustryJobs++;
            }

            // Mails.
            foreach (EsiModels.MailHeader mail in mails)
            {
                UpsertMail(world, pilotId, mail);
                UpsertMailEntry(world, pilotId, mail.MailId, mail);
                _report.Counts.Mails++;
                _report.Counts.MailEntries++;
            }

            // Notifications.
            foreach (EsiModels.Notification notification in notifications)
            {
                UpsertNotification(world, pilotId, notification);
                _report.Counts.Notifications++;
            }

            _report.Counts.Pilot = 1;
            _report.Counts.CharacterSheet = 1;
            _report.Counts.Wallet = 1;

            world.SaveChanges();
            transaction.Commit();

            _report.Status = ImportStatus.Success;
        }
        catch
        {
            transaction.Rollback();
            throw;
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
    }

    // --- Private helpers ---

    private void ImportCharacterDryRun(
        List<EsiModels.Skill> skills,
        List<EsiModels.Asset> assets,
        List<EsiModels.Contract> contracts,
        List<EsiModels.IndustryJob> industryJobs,
        List<EsiModels.MailHeader> mails,
        List<EsiModels.Notification> notifications)
    {
        // Dry run: validate catalog IDs without writing.
        foreach (EsiModels.Asset asset in assets)
        {
            if (!TypeExistsInCatalog(asset.TypeId))
            {
                _report.AddSkipped("asset", asset.ItemId, $"Type ID {asset.TypeId} not found in catalog.");
            }
            _report.Counts.Assets++;
        }

        _report.Counts.Ships = assets.Count(a => IsShipType(a.TypeId));
        _report.Counts.Skills = skills.Count;
        _report.Counts.Contracts = contracts.Count;
        _report.Counts.IndustryJobs = industryJobs.Count;
        _report.Counts.Mails = mails.Count;
        _report.Counts.Notifications = notifications.Count;
        _report.Status = ImportStatus.Success;
    }

    private void UpsertPilot(WorldDbContext world, long pilotId, long accountId, EsiModels.Character character)
    {
        var existing = world.Pilots.Find(pilotId);
        if (existing is null)
        {
            world.Add(new Pilot
            {
                Id = pilotId,
                AccountId = accountId,
                Name = character.Name,
                CorporationId = character.CorporationId,
                RaceId = character.RaceId,
                BloodlineId = character.BloodlineId,
                GenderId = EsiMapper.MapGender(character.Gender),
                AncestryId = character.AncestryId,
                SchoolId = 19,
                CreatedAt = EsiMapper.FileTimeFromIso8601(character.Birthday),
                ActiveShipId = 0,
                SafetyLevel = ShipSafetyLevel.Full,
            });
        }
        else
        {
            existing.AccountId = accountId;
            existing.Name = character.Name;
            existing.CorporationId = character.CorporationId;
            existing.RaceId = character.RaceId;
            existing.BloodlineId = character.BloodlineId;
            existing.GenderId = EsiMapper.MapGender(character.Gender);
            existing.AncestryId = character.AncestryId;
            existing.CreatedAt = EsiMapper.FileTimeFromIso8601(character.Birthday);
        }
    }

    private void UpdatePilotActiveShip(WorldDbContext world, long pilotId, long activeShipId)
    {
        var pilot = world.Pilots.Find(pilotId);
        if (pilot is not null)
        {
            pilot.ActiveShipId = activeShipId;
        }
    }

    private void UpsertCharacterSheet(WorldDbContext world, long pilotId, EsiModels.CharacterAttributes attributes)
    {
        var existing = world.Set<SavedCharacterSheet>().Find(pilotId);
        if (existing is null)
        {
            world.Add(new SavedCharacterSheet
            {
                PilotId = pilotId,
                Intelligence = attributes.Intelligence,
                Memory = attributes.Memory,
                Charisma = attributes.Charisma,
                Perception = attributes.Perception,
                Willpower = attributes.Willpower,
                BonusRemaps = attributes.AccumulatedRemapCount,
                NextTimedRemap = EsiMapper.ParseFileTimeNullable(attributes.RemapCooldownDate),
            });
        }
        else
        {
            existing.Intelligence = attributes.Intelligence;
            existing.Memory = attributes.Memory;
            existing.Charisma = attributes.Charisma;
            existing.Perception = attributes.Perception;
            existing.Willpower = attributes.Willpower;
            existing.BonusRemaps = attributes.AccumulatedRemapCount;
            existing.NextTimedRemap = EsiMapper.ParseFileTimeNullable(attributes.RemapCooldownDate);
        }
    }

    private void UpsertWallet(WorldDbContext world, long pilotId, EsiModels.Wallet wallet)
    {
        var existing = world.Set<PilotWallet>().Find(pilotId);
        if (existing is null)
        {
            world.Add(new PilotWallet
            {
                PilotId = pilotId,
                Cents = EsiMapper.IskToCents(wallet.Balance),
            });
        }
        else
        {
            existing.Cents = EsiMapper.IskToCents(wallet.Balance);
        }
    }

    private void UpsertSkills(WorldDbContext world, long pilotId, List<EsiModels.Skill> skills)
    {
        // Remove skills not in ESI (full replacement).
        var existing = world.Set<PilotSkill>().Where(s => s.PilotId == pilotId).ToList();
        world.Set<PilotSkill>().RemoveRange(existing);

        foreach (EsiModels.Skill skill in skills)
        {
            if (!TypeExistsInCatalog(skill.SkillId))
            {
                _report.AddSkipped("skill", skill.SkillId, $"Type ID {skill.SkillId} not found in catalog.");
                continue;
            }
            world.Add(new PilotSkill
            {
                PilotId = pilotId,
                TypeId = skill.SkillId,
                Points = skill.Skillpoints,
            });
            _report.Counts.Skills++;
        }
    }

    private void UpsertSkillQueue(WorldDbContext world, long pilotId, List<EsiModels.SkillQueueEntry> queue)
    {
        var existing = world.Set<QueuedLevel>().Where(q => q.PilotId == pilotId).ToList();
        world.Set<QueuedLevel>().RemoveRange(existing);

        foreach (EsiModels.SkillQueueEntry entry in queue)
        {
            if (!TypeExistsInCatalog(entry.SkillId))
            {
                _report.AddSkipped("skill_queue", entry.SkillId, $"Type ID {entry.SkillId} not found in catalog.");
                continue;
            }
            world.Add(new QueuedLevel
            {
                PilotId = pilotId,
                Position = entry.Position,
                TypeId = entry.SkillId,
                Level = entry.Level,
                StartPoints = entry.StartSp,
                EndPoints = entry.EndSp,
                StartTime = EsiMapper.FileTimeFromIso8601(entry.StartTime),
                EndTime = EsiMapper.FileTimeFromIso8601(entry.EndTime),
                PeriodsJson = "[]",
            });
            _report.Counts.SkillQueue++;
        }
    }

    private void UpsertShip(WorldDbContext world, long pilotId, EsiModels.Asset asset)
    {
        if (!TypeExistsInCatalog(asset.TypeId))
        {
            _report.AddSkipped("ship", asset.ItemId, $"Type ID {asset.TypeId} not found in catalog.");
            return;
        }

        var existing = world.Set<Ship>().Find(asset.ItemId);
        if (existing is null)
        {
            world.Add(new Ship
            {
                Id = asset.ItemId,
                OwnerId = pilotId,
                TypeId = asset.TypeId,
                StationId = EsiMapper.MapLocationToStation(asset.LocationId),
                StructureId = EsiMapper.MapLocationToStructure(asset.LocationId),
                Name = string.Empty,
                StorageFlagId = EsiMapper.MapFlagToStorageFlag(asset.Flag),
            });
        }
        else
        {
            existing.OwnerId = pilotId;
            existing.TypeId = asset.TypeId;
            existing.StationId = EsiMapper.MapLocationToStation(asset.LocationId);
            existing.StructureId = EsiMapper.MapLocationToStructure(asset.LocationId);
            existing.StorageFlagId = EsiMapper.MapFlagToStorageFlag(asset.Flag);
        }
        _report.Counts.Ships++;
        _report.Counts.Assets++;
    }

    private void UpsertOwnedItem(WorldDbContext world, long pilotId, EsiModels.Asset asset)
    {
        if (!TypeExistsInCatalog(asset.TypeId))
        {
            _report.AddSkipped("item", asset.ItemId, $"Type ID {asset.TypeId} not found in catalog.");
            return;
        }

        var existing = world.Set<OwnedItem>().Find(asset.ItemId);
        if (existing is null)
        {
            world.Add(new OwnedItem
            {
                Id = asset.ItemId,
                OwnerId = pilotId,
                TypeId = asset.TypeId,
                LocationId = asset.LocationId,
                FlagId = EsiMapper.MapFlagToInventoryFlag(asset.Flag),
                Quantity = asset.Quantity,
                Singleton = asset.Singleton,
                Online = false,
                BlueprintRuns = -1,
                MaterialEfficiency = 0,
                TimeEfficiency = 0,
                CrystalDamage = 0,
                VolumeOverride = null,
            });
        }
        else
        {
            existing.OwnerId = pilotId;
            existing.TypeId = asset.TypeId;
            existing.LocationId = asset.LocationId;
            existing.FlagId = EsiMapper.MapFlagToInventoryFlag(asset.Flag);
            existing.Quantity = asset.Quantity;
            existing.Singleton = asset.Singleton;
        }
        _report.Counts.Assets++;
    }

    private void UpsertJumpClone(WorldDbContext world, long pilotId, EsiModels.ImplantInfo cloneInfo)
    {
        var existing = world.Set<SavedJumpClone>().Find(cloneInfo.JumpCloneId);
        if (existing is null)
        {
            world.Add(new SavedJumpClone
            {
                Id = cloneInfo.JumpCloneId,
                PilotId = pilotId,
                Active = false,
                LocationId = cloneInfo.LocationId,
                InShip = false,
                Name = cloneInfo.Name ?? string.Empty,
            });
        }
        else
        {
            existing.PilotId = pilotId;
            existing.LocationId = cloneInfo.LocationId;
            existing.Name = cloneInfo.Name ?? string.Empty;
        }
    }

    private void UpsertImplant(WorldDbContext world, long itemId, long cloneId, int typeId, int slot, int bonus)
    {
        if (!TypeExistsInCatalog(typeId))
        {
            _report.AddSkipped("implant", typeId, $"Type ID {typeId} not found in catalog.");
            return;
        }

        var existing = world.Set<SavedPilotImplant>().Find(itemId);
        if (existing is null)
        {
            world.Add(new SavedPilotImplant
            {
                ItemId = itemId,
                CloneId = cloneId,
                TypeId = typeId,
                Slot = slot,
                Attribute = (DogmaAttributeId)0,
                Bonus = bonus,
            });
        }
        else
        {
            existing.TypeId = typeId;
            existing.Slot = slot;
            existing.Bonus = bonus;
        }
    }

    private void UpsertLoyaltyBalance(WorldDbContext world, long pilotId, EsiModels.LoyaltyPoint lp)
    {
        var existing = world.Set<SavedLoyaltyBalance>().Find(pilotId, lp.CorporationId);
        if (existing is null)
        {
            world.Add(new SavedLoyaltyBalance
            {
                PilotId = pilotId,
                IssuerCorporationId = lp.CorporationId,
                Points = lp.Points,
            });
        }
        else
        {
            existing.Points = lp.Points;
        }
    }

    private void UpsertContact(WorldDbContext world, long pilotId, EsiModels.Contact contact)
    {
        var existing = world.Set<SavedContact>().Find(pilotId, contact.ContactId);
        if (existing is null)
        {
            world.Add(new SavedContact
            {
                PilotId = pilotId,
                ContactId = contact.ContactId,
                Standing = contact.Standing,
                InWatchlist = contact.IsWatchlisted,
                LabelMask = EsiMapper.MapLabelsToMask(contact.LabelIds),
            });
        }
        else
        {
            existing.Standing = contact.Standing;
            existing.InWatchlist = contact.IsWatchlisted;
            existing.LabelMask = EsiMapper.MapLabelsToMask(contact.LabelIds);
        }
    }

    private long CreateBookmarkFolder(WorldDbContext world, long pilotId, string name, string description)
    {
        long id = _nextBookmarkId++;
        world.Set<SavedBookmarkFolder>().Add(new SavedBookmarkFolder
        {
            Id = id,
            PilotId = pilotId,
            Name = name,
            Description = description,
            IsActive = true,
            IsKnown = true,
            IsPersonal = true,
        });
        return id;
    }

    private void UpsertBookmark(WorldDbContext world, long bookmarkId, long folderId, long creatorId, EsiModels.Bookmark bookmark)
    {
        if (bookmark.LocationId is not null && !TypeExistsInCatalog((int)bookmark.LocationId))
        {
            _report.AddWarning($"Bookmark {bookmarkId} location {bookmark.LocationId} not verified in catalog.");
        }

        world.Set<SavedBookmark>().Add(new SavedBookmark
        {
            Id = bookmarkId,
            FolderId = folderId,
            SubfolderId = null,
            CreatorId = creatorId,
            ItemId = bookmark.ItemId,
            TypeId = bookmark.TypeId ?? 0,
            LocationId = bookmark.LocationId is { } locId ? (int)locId : 0,
            X = bookmark.X,
            Y = bookmark.Y,
            Z = bookmark.Z,
            Name = bookmark.Label,
            Note = bookmark.Notes ?? string.Empty,
            CreatedAt = EsiMapper.FileTimeFromIso8601(bookmark.Created),
            ExpiresAt = EsiMapper.ParseFileTimeNullableIso(bookmark.Expires),
        });
    }

    private void UpsertContract(WorldDbContext world, long pilotId, EsiModels.Contract contract)
    {
        var existing = world.Set<SavedContract>().Find(contract.ContractId);
        if (existing is null)
        {
            world.Add(new SavedContract
            {
                Id = contract.ContractId,
                IssuerId = contract.IssuerId,
                IssuerCorporationId = contract.IssuerCorporationId,
                AssigneeId = contract.AssigneeId,
                AcceptorId = contract.AcceptorId,
                Status = EsiMapper.MapContractStatus(contract.Status),
                StationId = contract.StationId,
                SystemId = contract.SystemId,
                ConstellationId = contract.ConstellationId,
                RegionId = contract.RegionId,
                Issued = EsiMapper.FileTimeFromIso8601(contract.Issued),
                Expires = EsiMapper.FileTimeFromIso8601(contract.Expires),
                Accepted = EsiMapper.ParseFileTimeNullableIso(contract.Accepted),
                Completed = EsiMapper.ParseFileTimeNullableIso(contract.Completed),
                PriceCents = EsiMapper.IskToCents(contract.Price),
                RewardCents = EsiMapper.IskToCents(contract.Reward),
                Title = contract.Title,
                Description = contract.Description,
                Volume = contract.Volume,
                BrokerCents = 0,
                DepositCents = 0,
                SalesTaxCents = 0,
                Type = EsiMapper.MapContractType(contract.Type),
                Reclaimed = false,
                Dismissed = false,
                EndStationId = EsiMapper.MapLocationToStation(contract.EndLocationId ?? 0),
                EndSystemId = contract.EndSystemId ?? contract.SystemId,
                EndConstellationId = contract.ConstellationId,
                EndRegionId = contract.RegionId,
                DurationDays = contract.Days,
                CollateralCents = EsiMapper.IskToCents(contract.Collateral ?? 0),
                PackageId = null,
            });
        }
        else
        {
            existing.Status = EsiMapper.MapContractStatus(contract.Status);
            existing.PriceCents = EsiMapper.IskToCents(contract.Price);
            existing.RewardCents = EsiMapper.IskToCents(contract.Reward);
            existing.Title = contract.Title;
            existing.Description = contract.Description;
            existing.Expires = EsiMapper.FileTimeFromIso8601(contract.Expires);
        }
    }

    private void UpsertIndustryJob(WorldDbContext world, long pilotId, EsiModels.IndustryJob job)
    {
        if (!TypeExistsInCatalog(job.BlueprintTypeId))
        {
            _report.AddSkipped("industry_job", job.JobId, $"Blueprint type ID {job.BlueprintTypeId} not found in catalog.");
            return;
        }
        if (!TypeExistsInCatalog(job.ProductTypeId))
        {
            _report.AddSkipped("industry_job", job.JobId, $"Product type ID {job.ProductTypeId} not found in catalog.");
            return;
        }

        var existing = world.Set<IndustryJob>().Find(job.JobId);
        if (existing is null)
        {
            world.Add(new IndustryJob
            {
                Id = job.JobId,
                PilotId = pilotId,
                BlueprintId = job.BlueprintId,
                BlueprintTypeId = job.BlueprintTypeId,
                Activity = EsiMapper.MapIndustryActivity(job.Activity),
                LicensedRuns = job.LicensedRuns ?? 0,
                BlueprintCopy = false,
                MaterialEfficiency = job.MaterialEfficiency ?? 0,
                TimeEfficiency = job.TimeEfficiency ?? 0,
                OutputRuns = job.OutputQuantity,
                Probability = job.Probability,
                SuccessfulRuns = job.SuccessfulRuns,
                OptionalTypeId = job.RcTypeId,
                StationId = job.OutputStationId ?? 0,
                OutputCorporationId = null,
                OutputLocationId = job.OutputLocationId,
                OutputFlagId = (int)InventoryFlag.Hangar,
                ProductTypeId = job.ProductTypeId,
                Runs = job.Runs,
                OutputQuantity = job.OutputQuantity,
                StartTime = EsiMapper.FileTimeFromIso8601(job.StartDate),
                EndTime = EsiMapper.FileTimeFromIso8601(job.EndDate),
                DurationSeconds = job.Duration,
                Status = EsiMapper.MapIndustryJobStatus(job),
                CompletedAt = EsiMapper.ParseFileTimeNullableIso(job.CompletedDate),
                MaterialsJson = "{}",
                CostCents = EsiMapper.IskToCents(job.Cost),
            });
        }
        else
        {
            existing.Status = EsiMapper.MapIndustryJobStatus(job);
            existing.EndTime = EsiMapper.FileTimeFromIso8601(job.EndDate);
            existing.CompletedAt = EsiMapper.ParseFileTimeNullableIso(job.CompletedDate);
        }
    }

    private void UpsertMail(WorldDbContext world, long pilotId, EsiModels.MailHeader mail)
    {
        var existing = world.Set<SavedMail>().Find(mail.MailId);
        if (existing is null)
        {
            world.Add(new SavedMail
            {
                Id = mail.MailId,
                SenderId = mail.SenderId,
                SentAt = EsiMapper.FileTimeFromIso8601(mail.Sent),
                ListId = null,
                OrganizationId = null,
                Subject = mail.Subject,
                Body = mail.Body,
                RecipientsJson = JsonSerializer.Serialize(mail.RecipientIds),
            });
        }
        else
        {
            existing.Subject = mail.Subject;
            existing.Body = mail.Body;
            existing.RecipientsJson = JsonSerializer.Serialize(mail.RecipientIds);
        }
    }

    private void UpsertMailEntry(WorldDbContext world, long pilotId, long messageId, EsiModels.MailHeader mail)
    {
        var existing = world.Set<SavedMailEntry>().Find(pilotId, messageId);
        if (existing is null)
        {
            world.Add(new SavedMailEntry
            {
                PilotId = pilotId,
                MessageId = messageId,
                Status = mail.Read ? MailStatus.Read : MailStatus.None,
                Labels = 0,
                Deleted = false,
            });
        }
        else
        {
            existing.Status = mail.Read ? MailStatus.Read : MailStatus.None;
        }
    }

    private void UpsertNotification(WorldDbContext world, long pilotId, EsiModels.Notification notification)
    {
        var existing = world.Set<SavedInboxNotification>().Find(notification.NotificationId);
        if (existing is null)
        {
            world.Add(new SavedInboxNotification
            {
                Id = notification.NotificationId,
                Type = (InboxNotificationType)0,
                SenderId = notification.SenderId ?? 0,
                ReceiverId = pilotId,
                Processed = false,
                Deleted = false,
                Created = EsiMapper.FileTimeFromIso8601(notification.Sent),
                ContactLevel = 0,
                Message = notification.Text,
                AllianceId = null,
            });
        }
        else
        {
            existing.Message = notification.Text;
            existing.Created = EsiMapper.FileTimeFromIso8601(notification.Sent);
        }
    }

    // --- Catalog validation ---

    private bool TypeExistsInCatalog(int typeId)
    {
        return _catalog.TryGet(CatalogData.Client.Types, (long)typeId, out _);
    }

    private bool IsShipType(int typeId)
    {
        // Ships are in category 6 (ship) in the EVE SDE.
        if (_catalog.TryGet(CatalogData.Client.Types, (long)typeId, out var type))
        {
            return GetTypeCategoryId(type) == 6;
        }
        return false;
    }

    private static int GetTypeCategoryId(object? type)
    {
        if (type is null)
        {
            return 0;
        }
        var prop = type.GetType().GetProperty("CategoryID") ?? type.GetType().GetProperty("CategoryId");
        if (prop is not null && prop.GetValue(type) is int categoryId)
        {
            return categoryId;
        }
        return 0;
    }
}
