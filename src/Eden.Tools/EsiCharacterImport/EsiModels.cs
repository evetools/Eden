namespace Eden.Tools.EsiCharacterImport;

public sealed class EsiModels
{
    public sealed record Character(
        int CharacterId,
        string Name,
        string Birthday,
        int RaceId,
        int BloodlineId,
        int AncestryId,
        string Gender,
        int CorporationId,
        int? AllianceId,
        string? Description
    );

    public sealed record CharacterAttributes(
        int Intelligence,
        int Memory,
        int Charisma,
        int Perception,
        int Willpower,
        int AccumulatedRemapCount,
        int UnallocatedSp,
        string? RemapCooldownDate,
        string? LastRemapDate
    );

    public sealed record Wallet(decimal Balance);

    public sealed record Skill(
        int SkillId,
        long Skillpoints,
        int TrainedSkillLevel,
        int ActiveSkillLevel
    );

    public sealed record SkillQueueEntry(
        int Level,
        long StartSp,
        long EndSp,
        DateTimeOffset StartTime,
        DateTimeOffset EndTime,
        bool Finished,
        int SkillId,
        int Position
    );

    public sealed record Asset(
        long ItemId,
        int TypeId,
        long LocationId,
        string Flag,
        int Quantity,
        bool Singleton,
        int? RawQuantity
    );

    public sealed record ImplantInfo(
        long JumpCloneId,
        long? LocationId,
        string? Name,
        List<int> Implants
    );

    public sealed record LoyaltyPoint(
        int CorporationId,
        long Points
    );

    public sealed record Contact(
        long ContactId,
        string ContactName,
        bool IsWatchlisted,
        List<long> LabelIds,
        double Standing,
        string ContactType
    );

    public sealed record Bookmark(
        long BookmarkId,
        long? ItemId,
        long? LocationId,
        int? TypeId,
        double X,
        double Y,
        double Z,
        string Label,
        string? Notes,
        long CreatorId,
        DateTimeOffset Created,
        DateTimeOffset? Expires
    );

    public sealed record Contract(
        long ContractId,
        long IssuerId,
        int IssuerCorporationId,
        long? AssigneeId,
        long? AcceptorId,
        string Status,
        string Type,
        int StationId,
        int SystemId,
        int ConstellationId,
        int RegionId,
        DateTimeOffset Issued,
        DateTimeOffset Expires,
        DateTimeOffset? Accepted,
        DateTimeOffset? Completed,
        decimal Price,
        decimal Reward,
        decimal? Buyout,
        string Title,
        string Description,
        double Volume,
        decimal? Collateral,
        int Days,
        long? EndLocationId,
        int? EndSystemId
    );

    public sealed record IndustryJob(
        long JobId,
        long InstallerId,
        long? FacilityId,
        DateTimeOffset StartDate,
        DateTimeOffset EndDate,
        DateTimeOffset? PausedDate,
        DateTimeOffset? CompletedDate,
        int? SuccessfulRuns,
        string Activity,
        decimal Cost,
        long BlueprintId,
        int BlueprintTypeId,
        int ProductTypeId,
        int Runs,
        int OutputQuantity,
        long? OutputLocationId,
        int? OutputStationId,
        int Duration,
        double Probability,
        int? LicensedRuns,
        int? MaterialEfficiency,
        int? TimeEfficiency,
        int? RcTypeId
    );

    public sealed record MailHeader(
        long MailId,
        long SenderId,
        List<long> RecipientIds,
        string Subject,
        string Body,
        DateTimeOffset Sent,
        bool Read
    );

    public sealed record Notification(
        long NotificationId,
        long? SenderId,
        DateTimeOffset Sent,
        string Type,
        string Text
    );
}
