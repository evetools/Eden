using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using Eden.Gameplay.Corporations;
using Eden.Protocol.Gateway.CorporationGoals;
using Eden.Protocol.Gateway.Goals;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using ContributionKind = Eden.Protocol.Gateway.Goals.GoalContributionConfiguration.KindOneofCase;
using CorporationGoalTypes = Eden.Protocol.Gateway.CorporationGoals;
using GoalTypes = Eden.Protocol.Gateway.Goals;

namespace Eden.Protocol.Gateway;

internal static class CorporationGoalRequests
{
    private const string Api = "eve_public.corporationgoal.api.";
    private const string GoalApi = "eve_public.goal.api.";
    private const int DefaultPageSize = 20;
    private const int MaximumPageSize = 100;
    private static readonly ByteString s_manualContribution = new GoalContributionConfiguration { Manual = new() }.ToByteString();

    internal static GatewayReply? Read(
        string type,
        ByteString payload,
        AuthoritativeContext? context,
        long? account,
        ICorporationGoals goals,
        TimeProvider clock
    )
    {
        if (!IsKnown(type))
        {
            return null;
        }

        long pilotId = context?.Identity?.Character?.Sequential ?? 0;
        if (account is not long accountId || accountId <= 0 || pilotId <= 0)
        {
            return new(HttpStatusCode.Unauthorized);
        }

        var owner = new CorporationGoalOwner(accountId, pilotId);
        try
        {
            return type switch
            {
                Api + "GetAllRequest" => ReadAll(payload, owner, goals),
                Api + "GetActiveRequest" => ReadActive(payload, owner, goals),
                Api + "GetInactiveRequest" => ReadInactive(payload, owner, goals),
                Api + "GetMineWithRewardsRequest" => ReadMineWithRewards(payload),
                Api + "GetContributorSummariesForGoalRequest" => ReadContributorSummaries(payload, owner, goals),
                Api + "GetMyContributorSummaryForGoalRequest" => ReadMyContributorSummary(payload, owner, goals),
                GoalApi + "CreateRequest" => Create(payload, owner, goals, clock),
                GoalApi + "GetRequest" => ReadGoal(payload, owner, goals),
                GoalApi + "GetAllRequest" => ReadAllStates(payload, owner, goals),
                GoalApi + "GetCapacityRequest" => ReadCapacity(payload, owner, goals),
                GoalApi + "SetCurrentProgressRequest" => SetCurrentProgress(payload, owner, goals, clock),
                GoalApi + "CloseRequest" => Close(payload, owner, goals, clock),
                GoalApi + "DeleteRequest" => Delete(payload, owner, goals, clock),
                _ => null,
            };
        }
        catch (UnauthorizedAccessException)
        {
            return new(HttpStatusCode.Forbidden);
        }
        catch (KeyNotFoundException)
        {
            return new(HttpStatusCode.NotFound);
        }
        catch (InvalidOperationException)
        {
            return new(HttpStatusCode.Conflict);
        }
        catch (Exception error)
            when (error is InvalidDataException or InvalidProtocolBufferException or OverflowException or ArgumentException)
        {
            return new(HttpStatusCode.BadRequest);
        }
    }

    private static bool IsKnown(string type) =>
        type
            is Api + "GetAllRequest"
                or Api + "GetActiveRequest"
                or Api + "GetInactiveRequest"
                or Api + "GetMineWithRewardsRequest"
                or Api + "GetContributorSummariesForGoalRequest"
                or Api + "GetMyContributorSummaryForGoalRequest"
                or GoalApi + "CreateRequest"
                or GoalApi + "GetRequest"
                or GoalApi + "GetAllRequest"
                or GoalApi + "GetCapacityRequest"
                or GoalApi + "SetCurrentProgressRequest"
                or GoalApi + "CloseRequest"
                or GoalApi + "DeleteRequest";

    private static GatewayReply ReadAll(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals)
    {
        _ = CorporationGoalTypes.GetAllRequest.Parser.ParseFrom(payload);
        var response = new CorporationGoalTypes.GetAllResponse();
        response.GoalIds.Add(goals.List(owner, includeInactive: true, state: null).Select(goal => WriteId(goal.Id)));
        return new(HttpStatusCode.OK, response);
    }

    private static GatewayReply ReadActive(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals)
    {
        var request = CorporationGoalTypes.GetActiveRequest.Parser.ParseFrom(payload);
        var (items, next) = Slice(goals.List(owner, includeInactive: false, state: null), request.Page);
        var response = new CorporationGoalTypes.GetActiveResponse();
        response.GoalIds.Add(items.Select(goal => WriteId(goal.Id)));
        response.NextPage = next is null ? null : new() { Token = next };
        return new(HttpStatusCode.OK, response);
    }

    private static GatewayReply ReadInactive(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals)
    {
        var request = CorporationGoalTypes.GetInactiveRequest.Parser.ParseFrom(payload);
        IEnumerable<CorporationGoal> inactive = goals
            .List(owner, includeInactive: true, state: null)
            .Where(goal => goal.State != CorporationGoalState.Active);
        if (request.EndedTimespan is { } span)
        {
            if (span.StartTime is null || span.Duration is null)
            {
                throw new InvalidDataException("Choose a start time and duration for the ended timespan.");
            }
            long start = TimestampFileTime(span.StartTime);
            TimeSpan duration = span.Duration.ToTimeSpan();
            if (duration < TimeSpan.Zero)
            {
                throw new InvalidDataException("Choose a non-negative ended timespan.");
            }
            long end = checked(start + duration.Ticks);
            inactive = inactive.Where(goal => goal.FinishedAt is long finished && finished >= start && finished < end);
        }
        var (items, next) = Slice(inactive.ToArray(), request.Page);
        var response = new CorporationGoalTypes.GetInactiveResponse();
        response.GoalIds.Add(items.Select(goal => WriteId(goal.Id)));
        response.NextPage = next is null ? null : new() { Token = next };
        return new(HttpStatusCode.OK, response);
    }

    private static GatewayReply ReadMineWithRewards(ByteString payload)
    {
        _ = CorporationGoalTypes.GetMineWithRewardsRequest.Parser.ParseFrom(payload);
        return new(HttpStatusCode.OK, new CorporationGoalTypes.GetMineWithRewardsResponse());
    }

    private static GatewayReply ReadContributorSummaries(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals)
    {
        var request = CorporationGoalTypes.GetContributorSummariesForGoalRequest.Parser.ParseFrom(payload);
        Guid goalId = ReadId(request.Goal);
        CorporationGoal goal = goals.Read(owner, goalId);
        var contributors = (goal.Contributors ?? new Dictionary<long, ulong>())
            .OrderByDescending(entry => entry.Value)
            .ThenBy(entry => entry.Key)
            .Select(entry => (PilotId: entry.Key, Progress: entry.Value))
            .ToArray();
        var (items, next) = Slice(contributors, request.Page);
        var response = new CorporationGoalTypes.GetContributorSummariesForGoalResponse();
        response.Summaries.Add(
            items.Select(entry => new GoalTypes.ContributorSummary
            {
                Contributor = new() { Sequential = checked((uint)entry.PilotId) },
                Progress = entry.Progress,
                Goal = WriteId(goal.Id),
            })
        );
        response.NextPage = next is null ? null : new() { Token = next };
        return new(HttpStatusCode.OK, response);
    }

    private static GatewayReply ReadMyContributorSummary(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals)
    {
        var request = CorporationGoalTypes.GetMyContributorSummaryForGoalRequest.Parser.ParseFrom(payload);
        Guid goalId = ReadId(request.Goal);
        CorporationGoal goal = goals.Read(owner, goalId);
        ulong progress = goal.Contributors is { } contributors && contributors.TryGetValue(owner.PilotId, out ulong amount) ? amount : 0;
        var response = new CorporationGoalTypes.GetMyContributorSummaryForGoalResponse
        {
            Summary = new GoalTypes.ContributorSummary
            {
                Contributor = new() { Sequential = checked((uint)owner.PilotId) },
                Progress = progress,
                Goal = WriteId(goalId),
            },
        };
        return new(HttpStatusCode.OK, response);
    }

    private static GatewayReply Create(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals, TimeProvider clock)
    {
        var request = GoalTypes.CreateRequest.Parser.ParseFrom(payload);
        if (request.Rewards.Count > 0 || request.RewardPools.Count > 0)
        {
            return new(HttpStatusCode.NotImplemented);
        }
        CorporationGoal goal = goals.Create(owner, ReadDraft(request));
        var goalId = WriteId(goal.Id);
        return new(
            HttpStatusCode.OK,
            new GoalTypes.CreateResponse { Goal = goalId },
            [Notice(owner.PilotId, new GoalTypes.CreatedNotice { Id = goalId, Goal = WriteAttributes(goal) }, clock)]
        );
    }

    private static CorporationGoalDraft ReadDraft(GoalTypes.CreateRequest request)
    {
        if (!HasDisplayableContribution(request.ContributionConfiguration))
        {
            throw new InvalidDataException("Choose a supported goal contribution method.");
        }
        long? expiresAt = request.ExpiryCase switch
        {
            GoalTypes.CreateRequest.ExpiryOneofCase.NoExpiry => null,
            GoalTypes.CreateRequest.ExpiryOneofCase.Timestamp => TimestampFileTime(request.Timestamp),
            _ => throw new InvalidDataException("Choose a goal expiry."),
        };
        ulong? participationLimit = request.ParticipationCase switch
        {
            GoalTypes.CreateRequest.ParticipationOneofCase.Unlimited => null,
            GoalTypes.CreateRequest.ParticipationOneofCase.Limit when request.Limit > 0 => request.Limit,
            _ => throw new InvalidDataException("Choose a valid participation limit."),
        };
        ulong? contributionLimit = request.CoverageCase switch
        {
            GoalTypes.CreateRequest.CoverageOneofCase.ContributionUnlimited => null,
            GoalTypes.CreateRequest.CoverageOneofCase.ContributionLimit when request.ContributionLimit > 0 => request.ContributionLimit,
            _ => throw new InvalidDataException("Choose a valid contribution limit."),
        };
        double? multiplier = request.MultiplierCase switch
        {
            GoalTypes.CreateRequest.MultiplierOneofCase.Default => null,
            GoalTypes.CreateRequest.MultiplierOneofCase.Scalar => request.Scalar,
            _ => throw new InvalidDataException("Choose a valid goal multiplier."),
        };

        return new(
            request.Name,
            request.Description,
            request.DesiredProgress,
            request.InitialProgress,
            request.ContributionConfiguration.ToByteArray().ToImmutableArray(),
            request.Career,
            expiresAt,
            participationLimit,
            contributionLimit,
            multiplier
        );
    }

    private static GatewayReply ReadGoal(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals)
    {
        var request = GoalTypes.GetRequest.Parser.ParseFrom(payload);
        return new(HttpStatusCode.OK, new GoalTypes.GetResponse { Goal = WriteAttributes(goals.Read(owner, ReadId(request.Goal))) });
    }

    private static GatewayReply ReadAllStates(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals)
    {
        var request = GoalTypes.GetAllRequest.Parser.ParseFrom(payload);
        uint? state = request.StateFilterCase == GoalTypes.GetAllRequest.StateFilterOneofCase.ShowOnlyState ? request.ShowOnlyState : null;
        bool includeInactive = request.StateFilterCase switch
        {
            GoalTypes.GetAllRequest.StateFilterOneofCase.ShowAllStates => request.ShowAllStates,
            GoalTypes.GetAllRequest.StateFilterOneofCase.ShowOnlyState => state != (uint)CorporationGoalState.Active,
            _ => false,
        };
        if (state is uint requestedState && !CorporationGoalRules.IsValidState(requestedState))
        {
            throw new InvalidDataException("Choose a valid corporation goal state.");
        }

        var response = new GoalTypes.GetAllResponse();
        response.Goals.Add(
            goals
                .List(owner, includeInactive, state)
                .Select(goal => new GoalTypes.GetAllResponse.Types.GoalEntry { Id = WriteId(goal.Id), Goal = WriteAttributes(goal) })
        );
        return new(HttpStatusCode.OK, response);
    }

    private static GatewayReply ReadCapacity(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals)
    {
        _ = GoalTypes.GetCapacityRequest.Parser.ParseFrom(payload);
        return new(
            HttpStatusCode.OK,
            new GoalTypes.GetCapacityResponse
            {
                Count = checked((uint)goals.ActiveCount(owner)),
                Capacity = CorporationGoalRules.MaxActiveGoals,
            }
        );
    }

    private static GatewayReply SetCurrentProgress(
        ByteString payload,
        CorporationGoalOwner owner,
        ICorporationGoals goals,
        TimeProvider clock
    )
    {
        var request = GoalTypes.SetCurrentProgressRequest.Parser.ParseFrom(payload);
        Guid goalId = ReadId(request.Goal);
        CorporationGoal? updated = goals.SetCurrentProgress(owner, goalId, request.CurrentProgress, request.NewProgress);
        if (updated is null)
        {
            return new(HttpStatusCode.OK, new GoalTypes.SetCurrentProgressResponse());
        }
        var id = WriteId(goalId);
        List<Notice> notices =
        [
            Notice(owner.PilotId, new GoalTypes.ProgressedNotice { Goal = id, CurrentProgress = updated.CurrentProgress }, clock),
        ];
        if (updated.State == CorporationGoalState.Completed)
        {
            notices.Add(Notice(owner.PilotId, new GoalTypes.CompletedNotice { Goal = id }, clock));
        }
        return new(HttpStatusCode.OK, new GoalTypes.SetCurrentProgressResponse(), notices);
    }

    private static GatewayReply Close(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals, TimeProvider clock)
    {
        var request = GoalTypes.CloseRequest.Parser.ParseFrom(payload);
        Guid goalId = ReadId(request.Goal);
        goals.Close(owner, goalId);
        return new(
            HttpStatusCode.OK,
            new GoalTypes.CloseResponse(),
            [
                Notice(
                    owner.PilotId,
                    new GoalTypes.ClosedNotice
                    {
                        Goal = WriteId(goalId),
                        Closer = new Eden.Protocol.Gateway.PublicCharacter.Identifier { Sequential = checked((ulong)owner.PilotId) },
                    },
                    clock
                ),
            ]
        );
    }

    private static GatewayReply Delete(ByteString payload, CorporationGoalOwner owner, ICorporationGoals goals, TimeProvider clock)
    {
        var request = GoalTypes.DeleteRequest.Parser.ParseFrom(payload);
        Guid goalId = ReadId(request.Goal);
        goals.Delete(owner, goalId);
        return new(
            HttpStatusCode.OK,
            new GoalTypes.DeleteResponse(),
            [Notice(owner.PilotId, new GoalTypes.DeletedNotice { Goal = WriteId(goalId) }, clock)]
        );
    }

    private static Notice Notice(long pilotId, IMessage payload, TimeProvider clock) =>
        new()
        {
            Dispatched = Timestamp.FromDateTimeOffset(clock.GetUtcNow()),
            Uuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray(bigEndian: true)),
            InternalOrigin = "eden",
            TargetGroup = new() { Character = checked((uint)pilotId) },
            Payload = Any.Pack(payload),
        };

    private static GoalTypes.Attributes WriteAttributes(CorporationGoal goal)
    {
        var contribution = ByteString.CopyFrom(goal.ContributionConfiguration.AsSpan());
        var organization = new GoalTypes.OrganizationPayload
        {
            Corporation = new() { Sequential = checked((uint)goal.CorporationId) },
        }.ToByteString();
        var attributes = new GoalTypes.Attributes
        {
            Created = Timestamp.FromDateTime(DateTime.FromFileTimeUtc(goal.CreatedAt)),
            UserInputName = goal.Name,
            UserInputDescription = goal.Description,
            Creator = new GoalTypes.CharacterIdentifierPayload { Sequential = checked((uint)goal.CreatorId) }.ToByteString(),
            Progress = new() { Desired = goal.DesiredProgress, Current = goal.CurrentProgress },
            State = (uint)goal.State,
            // Older saves can contain malformed or unsupported display settings. Keep the goal manageable.
            ContributionConfig = HasDisplayableContribution(contribution) ? contribution : s_manualContribution,
            Organization = organization,
            Assigner = organization,
            Assignee = organization,
            Career = goal.Career,
        };
        if (goal.State == CorporationGoalState.Active)
        {
            attributes.NotFinished = true;
        }
        else
        {
            attributes.Finished = Timestamp.FromDateTime(DateTime.FromFileTimeUtc(goal.FinishedAt ?? goal.CreatedAt));
        }
        if (goal.ExpiresAt is long expiresAt)
        {
            attributes.Due = Timestamp.FromDateTime(DateTime.FromFileTimeUtc(expiresAt));
        }
        else
        {
            attributes.NoDueTimestamp = true;
        }
        if (goal.ParticipationLimit is ulong participationLimit)
        {
            attributes.Limit = participationLimit;
        }
        else
        {
            attributes.Unlimited = true;
        }
        if (goal.ContributionLimit is ulong contributionLimit)
        {
            attributes.ContributionLimit = contributionLimit;
        }
        else
        {
            attributes.ContributionUnlimited = true;
        }
        if (goal.Multiplier is double multiplier)
        {
            attributes.Scalar = multiplier;
        }
        else
        {
            attributes.Default = true;
        }
        return attributes;
    }

    private static bool HasDisplayableContribution(ByteString payload)
    {
        try
        {
            var configuration = GoalContributionConfiguration.Parser.ParseFrom(payload);
            // The pinned formatter indexes the first method for the older repeated-method variants.
            return configuration switch
            {
                {
                    KindCase: ContributionKind.Manual
                        or ContributionKind.CompleteGoal
                        or ContributionKind.MinedOre
                        or ContributionKind.DamagedShip
                        or ContributionKind.PvpDestroyedShip
                        or ContributionKind.EarnedLoyaltypoints
                        or ContributionKind.ShipInsurance
                } => true,
                { DeliverItem.ContributionMethods.Count: > 0 }
                or { KillNpc.ContributionMethods.Count: > 0 }
                or { DamageShip.ContributionMethods.Count: > 0 }
                or { MineOre.ContributionMethods.Count: > 0 }
                or { DestroyPlayerShip.ContributionMethods.Count: > 0 }
                or { FwCapture.ContributionMethods.Count: > 0 }
                or { FwDefend.ContributionMethods.Count: > 0 }
                or { RemoteArmorRepair.ContributionMethods.Count: > 0 }
                or { RemoteShieldRepair.ContributionMethods.Count: > 0 }
                or { ScanSignature.ContributionMethods.Count: > 0 }
                or { InstallManufacturingJob.ContributionMethods.Count: > 0 }
                or { SalvageWreck.ContributionMethods.Count: > 0 }
                or { EarnLoyaltyPoints.ContributionMethods.Count: > 0 }
                or { ShipLostPvp.ContributionMethods.Count: > 0 } => true,
                _ => false,
            };
        }
        catch (InvalidProtocolBufferException)
        {
            return false;
        }
    }

    private static GoalTypes.Identifier WriteId(Guid id) => new() { Uuid = ByteString.CopyFrom(id.ToByteArray(bigEndian: true)) };

    private static Guid ReadId(GoalTypes.Identifier? identifier)
    {
        if (identifier?.Uuid.Length != 16)
        {
            throw new InvalidDataException("Choose a valid corporation goal ID.");
        }
        Guid id = new(identifier.Uuid.Span, bigEndian: true);
        return id == Guid.Empty ? throw new InvalidDataException("Choose a valid corporation goal ID.") : id;
    }

    private static long TimestampFileTime(Timestamp timestamp) => timestamp.ToDateTime().ToFileTimeUtc();

    private static (IReadOnlyList<T> Items, string? Next) Slice<T>(IReadOnlyList<T> goals, Page? page)
    {
        int size = page is null || page.Size == 0 ? DefaultPageSize : checked((int)page.Size);
        if (size is < 1 or > MaximumPageSize)
        {
            throw new InvalidDataException($"Choose a page size from 1 to {MaximumPageSize}.");
        }
        int offset = 0;
        if (!string.IsNullOrEmpty(page?.Token))
        {
            if (!int.TryParse(page.Token, NumberStyles.None, CultureInfo.InvariantCulture, out offset) || offset < 0)
            {
                throw new InvalidDataException("Choose a valid page token.");
            }
        }
        var items = goals.Skip(offset).Take(size).ToArray();
        string? next = offset + items.Length < goals.Count ? (offset + items.Length).ToString(CultureInfo.InvariantCulture) : null;
        return (items, next);
    }
}
