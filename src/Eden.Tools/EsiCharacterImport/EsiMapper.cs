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

namespace Eden.Tools.EsiCharacterImport;

public static class EsiMapper
{
    public static Pilot ToPilot(long accountId, EsiModels.Character character)
    {
        return new Pilot
        {
            Id = character.CharacterId,
            AccountId = accountId,
            Name = character.Name,
            CorporationId = character.CorporationId,
            RaceId = character.RaceId,
            BloodlineId = character.BloodlineId,
            GenderId = MapGender(character.Gender),
            AncestryId = character.AncestryId,
            SchoolId = 19, // Default school; ESI does not provide school ID.
            CreatedAt = FileTimeFromIso8601(character.Birthday),
            ActiveShipId = 0, // Filled by WorldImporter when a ship is imported.
            SafetyLevel = ShipSafetyLevel.Full,
        };
    }

    public static SavedCharacterSheet ToCharacterSheet(long pilotId, EsiModels.CharacterAttributes attributes)
    {
        return new SavedCharacterSheet
        {
            PilotId = pilotId,
            Intelligence = attributes.Intelligence,
            Memory = attributes.Memory,
            Charisma = attributes.Charisma,
            Perception = attributes.Perception,
            Willpower = attributes.Willpower,
            BonusRemaps = attributes.AccumulatedRemapCount,
            NextTimedRemap = ParseFileTimeNullable(attributes.RemapCooldownDate),
        };
    }

    public static PilotWallet ToWallet(long pilotId, EsiModels.Wallet wallet)
    {
        return new PilotWallet
        {
            PilotId = pilotId,
            Cents = IskToCents(wallet.Balance),
        };
    }

    public static PilotSkill ToSkill(long pilotId, EsiModels.Skill skill)
    {
        return new PilotSkill
        {
            PilotId = pilotId,
            TypeId = skill.SkillId,
            Points = skill.Skillpoints,
        };
    }

    public static QueuedLevel ToQueuedLevel(long pilotId, EsiModels.SkillQueueEntry entry)
    {
        return new QueuedLevel
        {
            PilotId = pilotId,
            Position = entry.Position,
            TypeId = entry.SkillId,
            Level = entry.Level,
            StartPoints = entry.StartSp,
            EndPoints = entry.EndSp,
            StartTime = FileTimeFromIso8601(entry.StartTime),
            EndTime = FileTimeFromIso8601(entry.EndTime),
            PeriodsJson = "[]",
        };
    }

    public static Ship ToShip(long pilotId, EsiModels.Asset asset, string? shipName = null)
    {
        return new Ship
        {
            Id = asset.ItemId,
            OwnerId = pilotId,
            TypeId = asset.TypeId,
            StationId = MapLocationToStation(asset.LocationId),
            StructureId = MapLocationToStructure(asset.LocationId),
            Name = shipName ?? string.Empty,
            StorageFlagId = MapFlagToStorageFlag(asset.Flag),
        };
    }

    public static OwnedItem ToOwnedItem(long pilotId, EsiModels.Asset asset)
    {
        return new OwnedItem
        {
            Id = asset.ItemId,
            OwnerId = pilotId,
            TypeId = asset.TypeId,
            LocationId = asset.LocationId,
            FlagId = MapFlagToInventoryFlag(asset.Flag),
            Quantity = asset.Quantity,
            Singleton = asset.Singleton,
            Online = false,
            BlueprintRuns = -1,
            MaterialEfficiency = 0,
            TimeEfficiency = 0,
            CrystalDamage = 0,
            VolumeOverride = null,
        };
    }

    public static SavedJumpClone ToJumpClone(long pilotId, EsiModels.ImplantInfo clone)
    {
        return new SavedJumpClone
        {
            Id = clone.JumpCloneId,
            PilotId = pilotId,
            Active = false,
            LocationId = clone.LocationId,
            InShip = false,
            Name = clone.Name ?? string.Empty,
        };
    }

    public static SavedPilotImplant ToImplant(long itemId, long cloneId, int typeId, int slot, int bonus)
    {
        return new SavedPilotImplant
        {
            ItemId = itemId,
            CloneId = cloneId,
            TypeId = typeId,
            Slot = slot,
            Attribute = (DogmaAttributeId)0, // ESI does not provide the attribute; caller may fill from catalog dogma.
            Bonus = bonus,
        };
    }

    public static SavedLoyaltyBalance ToLoyaltyBalance(long pilotId, EsiModels.LoyaltyPoint lp)
    {
        return new SavedLoyaltyBalance
        {
            PilotId = pilotId,
            IssuerCorporationId = lp.CorporationId,
            Points = lp.Points,
        };
    }

    public static SavedContact ToContact(long pilotId, EsiModels.Contact contact)
    {
        return new SavedContact
        {
            PilotId = pilotId,
            ContactId = contact.ContactId,
            Standing = contact.Standing,
            InWatchlist = contact.IsWatchlisted,
            LabelMask = MapLabelsToMask(contact.LabelIds),
        };
    }

    public static SavedBookmarkFolder ToBookmarkFolder(long pilotId, string name, string description)
    {
        return new SavedBookmarkFolder
        {
            Id = 0, // Assigned by WorldImporter
            PilotId = pilotId,
            Name = name,
            Description = description,
            IsActive = true,
            IsKnown = true,
            IsPersonal = true,
        };
    }

    public static SavedBookmark ToBookmark(
        long bookmarkId,
        long folderId,
        long creatorId,
        EsiModels.Bookmark bookmark)
    {
        return new SavedBookmark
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
            CreatedAt = FileTimeFromIso8601(bookmark.Created),
            ExpiresAt = ParseFileTimeNullableIso(bookmark.Expires),
        };
    }

    public static SavedContract ToContract(long pilotId, EsiModels.Contract contract)
    {
        return new SavedContract
        {
            Id = contract.ContractId,
            IssuerId = contract.IssuerId,
            IssuerCorporationId = contract.IssuerCorporationId,
            AssigneeId = contract.AssigneeId,
            AcceptorId = contract.AcceptorId,
            Status = MapContractStatus(contract.Status),
            StationId = contract.StationId,
            SystemId = contract.SystemId,
            ConstellationId = contract.ConstellationId,
            RegionId = contract.RegionId,
            Issued = FileTimeFromIso8601(contract.Issued),
            Expires = FileTimeFromIso8601(contract.Expires),
            Accepted = ParseFileTimeNullableIso(contract.Accepted),
            Completed = ParseFileTimeNullableIso(contract.Completed),
            PriceCents = IskToCents(contract.Price),
            RewardCents = IskToCents(contract.Reward),
            Title = contract.Title,
            Description = contract.Description,
            Volume = contract.Volume,
            BrokerCents = 0,
            DepositCents = 0,
            SalesTaxCents = 0,
            Type = MapContractType(contract.Type),
            Reclaimed = false,
            Dismissed = false,
            EndStationId = MapLocationToStation(contract.EndLocationId ?? 0),
            EndSystemId = contract.EndSystemId ?? contract.SystemId,
            EndConstellationId = contract.ConstellationId,
            EndRegionId = contract.RegionId,
            DurationDays = contract.Days,
            CollateralCents = IskToCents(contract.Collateral ?? 0),
            PackageId = null,
        };
    }

    public static IndustryJob ToIndustryJob(long pilotId, EsiModels.IndustryJob job)
    {
        return new IndustryJob
        {
            Id = job.JobId,
            PilotId = pilotId,
            BlueprintId = job.BlueprintId,
            BlueprintTypeId = job.BlueprintTypeId,
            Activity = MapIndustryActivity(job.Activity),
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
            StartTime = FileTimeFromIso8601(job.StartDate),
            EndTime = FileTimeFromIso8601(job.EndDate),
            DurationSeconds = job.Duration,
            Status = MapIndustryJobStatus(job),
            CompletedAt = ParseFileTimeNullableIso(job.CompletedDate),
            MaterialsJson = "{}",
            CostCents = IskToCents(job.Cost),
        };
    }

    public static SavedMail ToMail(long pilotId, EsiModels.MailHeader mail)
    {
        return new SavedMail
        {
            Id = mail.MailId,
            SenderId = mail.SenderId,
            SentAt = FileTimeFromIso8601(mail.Sent),
            ListId = null,
            OrganizationId = null,
            Subject = mail.Subject,
            Body = mail.Body,
            RecipientsJson = JsonSerializer.Serialize(mail.RecipientIds),
        };
    }

    public static SavedMailEntry ToMailEntry(long pilotId, long messageId, EsiModels.MailHeader mail)
    {
        return new SavedMailEntry
        {
            PilotId = pilotId,
            MessageId = messageId,
            Status = mail.Read ? MailStatus.Read : MailStatus.None,
            Labels = 0,
            Deleted = false,
        };
    }

    public static SavedInboxNotification ToNotification(long pilotId, EsiModels.Notification notification)
    {
        return new SavedInboxNotification
        {
            Id = notification.NotificationId,
            Type = (InboxNotificationType)0, // ESI notification type string is stored in Message; no direct enum mapping exists.
            SenderId = notification.SenderId ?? 0,
            ReceiverId = pilotId,
            Processed = false,
            Deleted = false,
            Created = FileTimeFromIso8601(notification.Sent),
            ContactLevel = 0,
            Message = notification.Text,
            AllianceId = null,
        };
    }

    // Public helpers used by WorldImporter.

    public static int MapGender(string gender) =>
        gender switch
        {
            "male" => 1,
            "female" => 0,
            _ => 1,
        };

    public static int MapFlagToStorageFlag(string flag) =>
        flag switch
        {
            "Hangar" => (int)InventoryFlag.Hangar,
            "Cargo" => (int)InventoryFlag.Cargo,
            "ShipMaintenanceBay" => (int)InventoryFlag.ShipMaintenanceBay,
            "FuelBay" => (int)InventoryFlag.FuelBay,
            _ => (int)InventoryFlag.Hangar,
        };

    public static int MapLocationToStation(long locationId)
    {
        return locationId > int.MaxValue ? 0 : (int)locationId;
    }

    public static long? MapLocationToStructure(long locationId)
    {
        return locationId > int.MaxValue ? locationId : null;
    }

    public static int MapFlagToInventoryFlag(string flag) =>
        flag switch
        {
            "Hangar" => (int)InventoryFlag.Hangar,
            "Cargo" => (int)InventoryFlag.Cargo,
            "DroneBay" => (int)InventoryFlag.DroneBay,
            "ShipMaintenanceBay" => (int)InventoryFlag.ShipMaintenanceBay,
            "FuelBay" => (int)InventoryFlag.FuelBay,
            "GeneralMiningHold" => (int)InventoryFlag.GeneralMiningHold,
            "GasHold" => (int)InventoryFlag.GasHold,
            "MineralHold" => (int)InventoryFlag.MineralHold,
            "AmmoHold" => (int)InventoryFlag.AmmoHold,
            "Implant" => (int)InventoryFlag.Implant,
            _ => (int)InventoryFlag.Hangar,
        };

    public static long MapLabelsToMask(List<long> labelIds)
    {
        long mask = 0;
        foreach (long id in labelIds)
        {
            int bit = (int)(id % 64);
            mask |= 1L << bit;
        }
        return mask;
    }

    public static ContractStatus MapContractStatus(string status) =>
        status switch
        {
            "outstanding" => ContractStatus.Outstanding,
            "completed" => ContractStatus.Finished,
            "in_progress" => ContractStatus.InProgress,
            "failed" => ContractStatus.Failed,
            "rejected" => ContractStatus.Rejected,
            "deleted" => ContractStatus.Deleted,
            "reversed" => ContractStatus.Finished,
            _ => ContractStatus.Outstanding,
        };

    public static ContractType MapContractType(string type) =>
        type switch
        {
            "item_exchange" => ContractType.ItemExchange,
            "auction" => ContractType.Auction,
            "courier" => ContractType.Courier,
            _ => ContractType.ItemExchange,
        };

    public static IndustryActivity MapIndustryActivity(string activity) =>
        activity switch
        {
            "manufacturing" => IndustryActivity.Manufacturing,
            "researching_material" => IndustryActivity.ResearchMaterial,
            "researching_time" => IndustryActivity.ResearchTime,
            "invention" => IndustryActivity.Invention,
            "copying" => IndustryActivity.Copying,
            "reaction" => IndustryActivity.Reaction,
            _ => IndustryActivity.Manufacturing,
        };

    public static IndustryJobStatus MapIndustryJobStatus(EsiModels.IndustryJob job) =>
        job.CompletedDate is not null ? IndustryJobStatus.Delivered : IndustryJobStatus.Installed;

    public static long IskToCents(decimal isk) => checked((long)(isk * 100m));

    public static long FileTimeFromIso8601(DateTimeOffset dto) => dto.UtcTicks;

    public static long FileTimeFromIso8601(string iso8601)
    {
        if (DateTimeOffset.TryParse(iso8601, out DateTimeOffset dto))
        {
            return dto.UtcTicks;
        }
        return DateTimeOffset.UtcNow.UtcTicks;
    }

    public static long? ParseFileTimeNullable(string? iso8601)
    {
        if (iso8601 is null)
        {
            return null;
        }
        if (DateTimeOffset.TryParse(iso8601, out DateTimeOffset dto))
        {
            return dto.UtcTicks;
        }
        return null;
    }

    public static long? ParseFileTimeNullableIso(DateTimeOffset? dto) => dto is { } value ? value.UtcTicks : null;
}
