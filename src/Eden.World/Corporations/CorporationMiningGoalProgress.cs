using System.Collections.Immutable;
using Eden.Data.World.Characters;
using Eden.Data.World.Corporations;
using Eden.Gameplay.Corporations;
using Eden.World.Runtime.Economy;
using Eden.World.Storage;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;

namespace Eden.World.Corporations;

internal static class CorporationMiningGoalProgress
{
    private const int MaximumConfigurationLength = 16 * 1024;

    // Build 3662168 selector fields from Eden.Protocol/Gateway/corporation_goal.proto.
    private const int MineOreSelectorField = 5;
    private const int HarvestGasSelectorField = 22;
    private const int MinedOreSelectorField = 25;
    private const int LastKnownSelectorField = 38;

    internal static IReadOnlyList<CorporationGoalProgressUpdate> Record(
        WorldAction world,
        long pilotId,
        int corporationId,
        int oreTypeId,
        int solarSystemId,
        bool gas,
        ulong quantity,
        long now
    )
    {
        if (corporationId <= 0 || quantity == 0 || world.Set<SavedCorporation>().Find(corporationId)?.ClosedAt is not null)
        {
            return [];
        }

        return Record(
            world.Filter<SavedCorporationGoal>(goal => goal.CorporationId == corporationId).AsEnumerable(),
            () => MemberAccountIds(world.Pilots, world.Set<SavedCharacterDeletion>(), corporationId),
            pilotId,
            corporationId,
            oreTypeId,
            solarSystemId,
            gas,
            quantity,
            now
        );
    }

    internal static IReadOnlyList<CorporationGoalProgressUpdate> Record(
        WorldDbContext world,
        long pilotId,
        int corporationId,
        int oreTypeId,
        int solarSystemId,
        bool gas,
        ulong quantity,
        long now
    )
    {
        if (corporationId <= 0 || quantity == 0 || world.Set<SavedCorporation>().Find(corporationId)?.ClosedAt is not null)
        {
            return [];
        }

        return Record(
            world.Set<SavedCorporationGoal>().Where(goal => goal.CorporationId == corporationId).AsEnumerable(),
            () => MemberAccountIds(world.Pilots, world.Set<SavedCharacterDeletion>(), corporationId),
            pilotId,
            corporationId,
            oreTypeId,
            solarSystemId,
            gas,
            quantity,
            now
        );
    }

    private static IReadOnlyList<CorporationGoalProgressUpdate> Record(
        IEnumerable<SavedCorporationGoal> rows,
        Func<IReadOnlyList<long>> readMemberAccountIds,
        long pilotId,
        int corporationId,
        int oreTypeId,
        int solarSystemId,
        bool gas,
        ulong quantity,
        long now
    )
    {
        if (oreTypeId <= 0 || solarSystemId <= 0)
        {
            return [];
        }

        List<CorporationGoalProgressUpdate> progressed = [];
        IReadOnlyList<long>? memberAccountIds = null;

        foreach (SavedCorporationGoal row in rows)
        {
            CorporationGoal goal = row.Snapshot();
            if (
                goal.CorporationId != corporationId
                || goal.State != CorporationGoalState.Active
                || goal.ExpiresAt is long expiresAt && expiresAt <= now
                || goal.ParticipationLimit is not null
                || goal.ContributionLimit is not null
                || !MatchesConfiguration(goal.ContributionConfiguration, gas)
            )
            {
                continue;
            }

            ulong progress =
                quantity >= goal.DesiredProgress - Math.Min(goal.CurrentProgress, goal.DesiredProgress)
                    ? goal.DesiredProgress
                    : goal.CurrentProgress + quantity;
            bool completed = progress >= goal.DesiredProgress;

            var contributors = new Dictionary<long, ulong>(goal.Contributors ?? new Dictionary<long, ulong>());
            ulong previousContributorProgress = contributors.GetValueOrDefault(pilotId);
            ulong contributorProgress =
                quantity > ulong.MaxValue - previousContributorProgress ? ulong.MaxValue : previousContributorProgress + quantity;
            contributors[pilotId] = contributorProgress;

            row.Write(
                goal with
                {
                    CurrentProgress = progress,
                    State = completed ? CorporationGoalState.Completed : CorporationGoalState.Active,
                    FinishedAt = completed ? now : null,
                    Contributors = contributors,
                }
            );

            progressed.Add(
                new(
                    goal.Id,
                    corporationId,
                    goal.CurrentProgress,
                    progress,
                    previousContributorProgress,
                    contributorProgress,
                    completed,
                    memberAccountIds ??= readMemberAccountIds()
                )
            );
        }

        return progressed;
    }

    private static IReadOnlyList<long> MemberAccountIds(
        IQueryable<Pilot> pilots,
        IQueryable<SavedCharacterDeletion> deletions,
        int corporationId
    ) =>
        pilots
            .Where(pilot =>
                pilot.CorporationId == corporationId
                && pilot.AccountId > 0
                && !deletions.Any(deletion => deletion.PilotId == pilot.Id && deletion.DeletedAt != null)
            )
            .Select(pilot => pilot.AccountId)
            .Distinct()
            .Order()
            .ToArray();

    private static bool MatchesConfiguration(ImmutableArray<byte> configuration, bool gas)
    {
        if (configuration.IsDefaultOrEmpty || configuration.Length > MaximumConfigurationLength)
        {
            return false;
        }

        try
        {
            int selectedField = 0;
            bool selectedMatches = false;
            using var input = new CodedInputStream(configuration.ToArray());
            while (!input.IsAtEnd)
            {
                uint tag = input.ReadTag();
                if (tag == 0)
                {
                    break;
                }

                uint number = tag >> 3;
                int wire = (int)(tag & 7);
                if (number is < 1 or > LastKnownSelectorField || wire != 2)
                {
                    return false;
                }

                ByteString selector = input.ReadBytes();
                selectedField = (int)number;
                selectedMatches = selectedField switch
                {
                    MineOreSelectorField => HasMiningMethod(selector),
                    HarvestGasSelectorField => true,
                    MinedOreSelectorField => true,
                    _ => false,
                };
            }

            return selectedMatches;
        }
        catch (InvalidProtocolBufferException)
        {
            return false;
        }
    }

    private static bool HasMiningMethod(ByteString selector)
    {
        bool hasMethod = false;
        using var input = new CodedInputStream(selector.ToByteArray());
        while (!input.IsAtEnd)
        {
            uint tag = input.ReadTag();
            if (tag == 0)
            {
                break;
            }

            uint number = tag >> 3;
            int wire = (int)(tag & 7);
            if (number == 1)
            {
                if (wire != 2)
                {
                    return false;
                }

                _ = Empty.Parser.ParseFrom(input.ReadBytes());
                hasMethod = true;
            }
            else
            {
                input.SkipLastField();
            }
        }

        return hasMethod;
    }
}
