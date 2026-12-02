using System.Collections.Immutable;

namespace Eden.Gameplay.Corporations;

public enum CorporationGoalState : uint
{
    Active = 1,
    Closed = 2,
    Completed = 3,
    Expired = 4,
}

public readonly record struct CorporationGoalOwner(long AccountId, long PilotId);

public sealed record CorporationGoalDraft(
    string Name,
    string Description,
    ulong DesiredProgress,
    ulong InitialProgress,
    ImmutableArray<byte> ContributionConfiguration,
    uint Career,
    long? ExpiresAt,
    ulong? ParticipationLimit,
    ulong? ContributionLimit,
    double? Multiplier
);

public sealed record CorporationGoal(
    Guid Id,
    int CorporationId,
    long CreatorId,
    long CreatedAt,
    string Name,
    string Description,
    ulong DesiredProgress,
    ulong CurrentProgress,
    ImmutableArray<byte> ContributionConfiguration,
    uint Career,
    long? ExpiresAt,
    ulong? ParticipationLimit,
    ulong? ContributionLimit,
    double? Multiplier,
    CorporationGoalState State,
    long? FinishedAt,
    Dictionary<long, ulong>? Contributors = null
);

public sealed record CorporationGoalProgressUpdate(
    Guid GoalId,
    int CorporationId,
    ulong PreviousProgress,
    ulong CurrentProgress,
    ulong PreviousContributorProgress,
    ulong CurrentContributorProgress,
    bool Completed,
    IReadOnlyList<long> MemberAccountIds
);

public interface ICorporationGoals
{
    IReadOnlyList<CorporationGoal> List(CorporationGoalOwner owner, bool includeInactive, uint? state);
    CorporationGoal Read(CorporationGoalOwner owner, Guid goalId);
    CorporationGoal Create(CorporationGoalOwner owner, CorporationGoalDraft draft);
    CorporationGoal? SetCurrentProgress(CorporationGoalOwner owner, Guid goalId, ulong expected, ulong current);
    void Close(CorporationGoalOwner owner, Guid goalId);
    void Delete(CorporationGoalOwner owner, Guid goalId);
    int ActiveCount(CorporationGoalOwner owner);
}

public static class CorporationGoalRules
{
    // Build 3662168 goals.common.goalConst.MAX_ACTIVE_GOALS.
    public const int MaxActiveGoals = 10;
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 1_000;

    public static CorporationGoalDraft Validate(CorporationGoalDraft draft)
    {
        string name = draft.Name.Trim();
        if (
            name.Length is < 1 or > MaxNameLength
            || draft.Description.Length is < 1 or > MaxDescriptionLength
            || draft.Description.Contains('\0')
            || draft.DesiredProgress == 0
            || draft.InitialProgress > draft.DesiredProgress
            || draft.Career > 4
            || draft.ParticipationLimit is 0
            || draft.ContributionLimit is 0
            || draft.Multiplier is double multiplier && (!double.IsFinite(multiplier) || multiplier <= 0 || multiplier > 1)
        )
        {
            throw new InvalidDataException("Choose valid corporation goal details and limits.");
        }

        return draft with
        {
            Name = name,
        };
    }

    public static bool IsValidState(uint state) => Enum.IsDefined((CorporationGoalState)state);
}
