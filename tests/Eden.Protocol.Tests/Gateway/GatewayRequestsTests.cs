using Eden.Data.World.Characters;
using Eden.Gameplay.Corporations;
using Eden.Gameplay.Docking;
using Eden.Protocol.Gateway;
using Eden.Protocol.Gateway.CharacterTitles.Api;
using Eden.Protocol.Gateway.GoalContributions;
using Eden.Protocol.Gateway.Plans;
using Eden.Protocol.Gateway.PublicCharacter;
using Eden.Protocol.Gateway.StargateLocks.Api;
using Eden.Protocol.Gateway.StructurePaintwork.Api;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;
using Eden.Protocol.Tests.Alliances;
using Eden.Protocol.Tests.PilotSessions;
using Eden.Protocol.Transport;
using Eden.Server;
using Eden.World.Runtime.Economy;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Microsoft.Extensions.DependencyInjection;
using AchievementRewards = Eden.Protocol.Gateway.AchievementRewards.Api;
using AchievementScore = Eden.Protocol.Gateway.AchievementScore;
using GoalTypes = Eden.Protocol.Gateway.Goals;
using Palette = Eden.Protocol.Gateway.CorporationPalette;
using ShipLogoEntitlementRequest = Eden.Protocol.Gateway.ShipLogoEntitlements.GetAllRequest;
using ShipLogoEntitlementResponse = Eden.Protocol.Gateway.ShipLogoEntitlements.GetAllResponse;
using UserLicense = Eden.Protocol.Gateway.UserLicenses;

namespace Eden.Protocol.Tests.Gateway;

public sealed class GatewayRequestsTests
{
    private const string PaletteApi = "type.googleapis.com/eve_public.cosmetic.corporation.palette.api.";
    private const string CharacterTitleApi = "type.googleapis.com/eve_public.cosmetic.character.title.api.";
    private const string MercenaryDenActivityApi = "type.googleapis.com/eve_public.sovereignty.mercenaryden.activity.api.";
    private const string ShipEntitlementApi = "type.googleapis.com/eve_public.entitlement.character.";
    private const string FreelanceApi = "type.googleapis.com/eve_public.freelance.project.api.";
    private const string AchievementRewardApi = "type.googleapis.com/eve_public.achievement.reward.api.";
    private const string AchievementScoreApi = "type.googleapis.com/eve_public.achievement.showcase.api.";
    private const string StargateLockApi = "type.googleapis.com/eve_public.stargate.lock.api.";
    private const string StructurePaintworkApi = "type.googleapis.com/eve_public.cosmetic.structure.paintwork.api.";
    private const string CorruptionApi = "type.googleapis.com/eve_public.pirate.corruption.api.";
    private const string SuppressionApi = "type.googleapis.com/eve_public.pirate.suppression.api.";
    private const string CorporationGoalApi = "type.googleapis.com/eve_public.corporationgoal.api.";
    private const string GoalApi = "type.googleapis.com/eve_public.goal.api.";

    [Fact]
    public void GameConnectionGoalNoticesReachTheAuthenticatedGatewayNoticeStream()
    {
        using TestWorld world = new();
        var bridge = world.Services.GetRequiredService<IGatewayNoticeBridge>();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        Guid goalId = Guid.NewGuid();
        const long accountId = 1000001;
        const long pilotId = AllianceCreationTests.Ceo;

        bridge.Enqueue(
            accountId,
            pilotId,
            new GoalTypes.ProgressedNotice
            {
                Goal = new() { Uuid = ByteString.CopyFrom(goalId.ToByteArray(bigEndian: true)) },
                CurrentProgress = 42,
            }
        );
        bridge.Enqueue(
            accountId,
            pilotId,
            new ContributedNotice
            {
                Timestamp = Timestamp.FromDateTimeOffset(DateTimeOffset.UnixEpoch),
                Contributor = new() { Sequential = checked((ulong)pilotId) },
                Goal = new() { Uuid = ByteString.CopyFrom(goalId.ToByteArray(bigEndian: true)) },
                PreviousProgress = 12,
                CurrentProgress = 42,
            }
        );

        var notices = gateway.DrainPendingNotices(accountId);
        Assert.Equal(2, notices.Count);
        Assert.All(notices, notice => Assert.Equal(checked((uint)pilotId), notice.TargetGroup.Character));
        Assert.Equal(42ul, notices[0].Payload.Unpack<GoalTypes.ProgressedNotice>().CurrentProgress);
        var contribution = notices[1].Payload.Unpack<ContributedNotice>();
        Assert.Equal(12ul, contribution.PreviousProgress);
        Assert.Equal(42ul, contribution.CurrentProgress);
        Assert.Empty(gateway.DrainPendingNotices(accountId));
        Assert.Empty(gateway.DrainPendingNotices(accountId + 1));
    }

    [Fact]
    public void CorporationGoalProgressNoticesReachActiveMemberAccounts()
    {
        using TestWorld world = new();
        var bridge = world.Services.GetRequiredService<IGatewayNoticeBridge>();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        const long ownerAccount = 1000001;
        const long memberAccount = 1000002;
        const long inactiveAccount = 1000003;
        const int corporationId = 98000001;
        using IDisposable memberStream = gateway.RegisterNoticeStream(memberAccount);

        bridge.EnqueueCorporation(
            ownerAccount,
            [ownerAccount, memberAccount, inactiveAccount],
            corporationId,
            new ContributedNotice
            {
                Contributor = new() { Sequential = AllianceCreationTests.Ceo },
                Goal = new() { Uuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray(bigEndian: true)) },
                PreviousProgress = 12,
                CurrentProgress = 42,
            }
        );

        Notice ownerNotice = Assert.Single(gateway.DrainPendingNotices(ownerAccount));
        Notice memberNotice = Assert.Single(gateway.DrainPendingNotices(memberAccount));
        Assert.Equal(checked((uint)corporationId), ownerNotice.TargetGroup.Corporation);
        Assert.Equal(checked((uint)corporationId), memberNotice.TargetGroup.Corporation);
        Assert.Equal(0u, memberNotice.TargetGroup.Character);
        Assert.Equal(42ul, memberNotice.Payload.Unpack<ContributedNotice>().CurrentProgress);
        Assert.Empty(gateway.DrainPendingNotices(inactiveAccount));
    }

    [Fact]
    public void KnownUnimplementedAndUnknownClientRequestTypesKeepTheSameGatewayError()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        const string known = "eve_public.achievement.reward.api.ClaimRequest";
        const string unknown = "eve_public.achievement.reward.api.Claimrequest";
        Assert.True(GatewayRequests.IsKnownClientRequestType(known));
        Assert.False(GatewayRequests.IsKnownClientRequestType(unknown));
        Assert.False(GatewayRequests.IsKnownClientRequestType("eve_public.Request"));

        foreach (string type in new[] { known, unknown })
        {
            var request = new Request
            {
                ApplicationInstanceUuid = ByteString.CopyFrom(1, 2, 3),
                CorrelationUuid = ByteString.CopyFrom(4, 5, 6),
                Payload = new Any { TypeUrl = $"type.googleapis.com/{type}", Value = ByteString.CopyFrom(0xff) },
            };
            var response = gateway.Handle(request);
            Assert.Equal(501u, response.StatusCode);
            Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
            Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
            Assert.Null(response.Payload);
        }
    }

    [Fact]
    public void UnclaimedAchievementRewardsReturnAnEmptyPagedResponse()
    {
        using TestWorld world = new();
        var request = new Request
        {
            ApplicationInstanceUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            Payload = new Any
            {
                TypeUrl = AchievementRewardApi + "GetUnclaimedRequest",
                Value = ByteString.CopyFrom(0x0a, 0x02, 0x08, 0x64),
            },
        };

        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Equal(AchievementRewardApi + "GetUnclaimedResponse", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Value);

        request.Payload.Value = ByteString.CopyFrom(0x0a);
        Assert.Equal(400u, world.Services.GetRequiredService<GatewayRequests>().Handle(request).StatusCode);
    }

    [Fact]
    public void CharacterAchievementScoreUsesNotFoundForNoProgress()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            Payload = Any.Pack(new AchievementScore.GetCharacterScoreRequest { Character = new Identifier { Sequential = 90000004 } }),
        };

        var response = gateway.Handle(request);
        Assert.Equal(404u, response.StatusCode);
        Assert.Null(response.Payload);

        request.Payload = Any.Pack(new AchievementScore.GetCharacterScoreRequest());
        Assert.Equal(400u, gateway.Handle(request).StatusCode);
        request.Payload = new Any { TypeUrl = AchievementScoreApi + "GetCharacterScoreRequest", Value = ByteString.CopyFrom(0x0a) };
        Assert.Equal(400u, gateway.Handle(request).StatusCode);
    }

    [Theory]
    [InlineData("eve_public.campaign.api.GetAllRequest", "eve_public.campaign.api.GetAllResponse")]
    [InlineData("eve_public.dailygoal.api.GetAllWithRewardsRequest", "eve_public.dailygoal.api.GetAllWithRewardsResponse")]
    [InlineData("eve_public.payment.schedule.api.GetActiveByTypeRequest", "eve_public.payment.schedule.api.GetActiveByTypeResponse")]
    [InlineData("eve_public.payment.schedule.api.GetRequest", "eve_public.payment.schedule.api.GetResponse")]
    public void UnsupportedLoginReadsReturnEmptyDefaultResponses(string requestType, string responseType)
    {
        using TestWorld world = new();
        var request = new Request
        {
            Payload = new Any { TypeUrl = "type.googleapis.com/" + requestType, Value = ByteString.CopyFrom(0x0a, 0x02, 0x08, 0x64) },
        };
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var response = gateway.Handle(request);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal("type.googleapis.com/" + responseType, response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Value);

        request.Payload.Value = ByteString.CopyFrom(0x0a);
        Assert.Equal(400u, gateway.Handle(request).StatusCode);
    }

    [Theory]
    [InlineData("eve_public.career.goal.api.GetDefinitionsRequest")]
    [InlineData("eve_public.career.goal.api.GetAllRequest")]
    public void CareerGoalReadsRequireNativeDefinitionsAndProgress(string requestType)
    {
        using TestWorld world = new();
        var response = world
            .Services.GetRequiredService<GatewayRequests>()
            .Handle(new Request { Payload = new Any { TypeUrl = "type.googleapis.com/" + requestType } });

        Assert.Equal(501u, response.StatusCode);
        Assert.Null(response.Payload);
    }

    [Fact]
    public void PinnedAchievementRewardReadReturnsAnEmptyPageAndValidatesNestedPayload()
    {
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            ApplicationInstanceUuid = ByteString.CopyFrom(1, 2, 3),
            CorrelationUuid = ByteString.CopyFrom(4, 5, 6),
            Payload = Any.Pack(
                new AchievementRewards.GetUnclaimedRequest
                {
                    Page = new Page { Size = 100, Token = "1" },
                }
            ),
        };

        var response = Response.Parser.ParseFrom(gateway.Handle(request, 1000001).ToByteArray());
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Empty(response.Payload.Value);
        Assert.Null(response.Payload.Unpack<AchievementRewards.GetUnclaimedResponse>().NextPage);

        request.Payload.Value = ByteString.CopyFrom(0x0A, 0x01, 0x08);
        var invalid = gateway.Handle(request, 1000001);
        Assert.Equal(400u, invalid.StatusCode);
        Assert.Null(invalid.Payload);
    }

    [Fact]
    public void UserLicenseReadUsesTheAuthenticatedAccountsSavedCloneGrade()
    {
        const long omegaAccount = 1000001;
        const long alphaAccount = 1000002;
        using TestWorld world = new(liveWorld: true);
        using (var setup = new WorldActionScope(new(world.Path)))
        {
            setup.World.Set<Account>().Find(omegaAccount)!.CloneGrade = AccountCloneGrade.Omega;
            setup.Commit();
        }
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            AuthoritativeContext = new() { Identity = new() { Character = new() { Sequential = 90000001 } } },
            Payload = Any.Pack(new UserLicense.Api.GetRequest { License = new() { LicenseType = "eve_clonestate_omega" } }),
        };

        Assert.Equal(401u, gateway.Handle(request).StatusCode);
        Assert.Equal(401u, gateway.Handle(request, long.MaxValue).StatusCode);
        Assert.Equal(404u, gateway.Handle(request, alphaAccount).StatusCode);
        request.AuthoritativeContext = null; // The gateway credential also works before character selection.
        var response = Response.Parser.ParseFrom(gateway.Handle(request, omegaAccount).ToByteArray());
        Assert.Equal(200u, response.StatusCode);
        var license = response.Payload.Unpack<UserLicense.Api.GetResponse>().License;
        Assert.Equal(UserLicense.Attributes.HasExpiryDateOneofCase.ExpiryDate, license.HasExpiryDateCase);
        Assert.Equal(new DateTime(2999, 12, 31, 0, 0, 0, DateTimeKind.Utc), license.ExpiryDate.ToDateTime());
        Assert.Equal(DateTime.UnixEpoch, license.LastModified.ToDateTime());
        Assert.Equal(response.Payload, gateway.Handle(request, omegaAccount).Payload);

        request.Payload = Any.Pack(new UserLicense.Api.GetRequest { License = new() { LicenseType = "unavailable" } });
        Assert.Equal(404u, gateway.Handle(request, omegaAccount).StatusCode);
        request.Payload = Any.Pack(new UserLicense.Api.GetRequest());
        Assert.Equal(400u, gateway.Handle(request, omegaAccount).StatusCode);
        request.Payload.Value = ByteString.CopyFrom(0xFF);
        Assert.Equal(400u, gateway.Handle(request, omegaAccount).StatusCode);
    }

    [Fact]
    public void TimedOmegaLicenseAndDowngradeWarningChangeAtTheSameDeadline()
    {
        const long accountId = 1000001;
        TestClock clock = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        using TestWorld world = new(clock: clock, liveWorld: true);
        DateTimeOffset start = clock.GetUtcNow();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            Payload = Any.Pack(new UserLicense.Api.GetRequest { License = new() { LicenseType = "eve_clonestate_omega" } }),
        };
        UserLicenseNoticeCursor cursor = new();
        Assert.Null(gateway.UserLicenseNotice(accountId, cursor));
        DateTimeOffset expiry = start.AddDays(30);
        SetExpiry(start, expiry);
        var created = gateway.UserLicenseNotice(accountId, cursor)!.Payload.Unpack<UserLicense.Api.CreatedNotice>();
        Assert.Equal("eve_clonestate_omega", created.Identifier.LicenseType);
        Assert.Equal(expiry.UtcDateTime, created.License.ExpiryDate.ToDateTime());
        Assert.Null(gateway.UserLicenseNotice(accountId, cursor));

        clock.UtcNow = start.AddDays(1);
        expiry = expiry.AddDays(30);
        SetExpiry(clock.UtcNow, expiry);
        var extension = gateway.UserLicenseNotice(accountId, cursor)!.Payload.Unpack<UserLicense.Api.ExpiryDateExtendedNotice>();
        Assert.Equal(expiry.UtcDateTime, extension.License.ExpiryDate.ToDateTime());
        using var scope = world.Services.CreateScope();
        var router = scope.ServiceProvider.GetRequiredService<PilotCallRouter>();
        var pilot = world.Store.FindPilot(accountId)!;
        using PilotCallContext context = new(
            accountId,
            pilot.Account,
            [pilot],
            _ => throw new InvalidOperationException(),
            42,
            SignedSettings.Empty
        );

        clock.UtcNow = expiry.AddTicks(-1);
        var current = gateway.Handle(request, accountId);
        Assert.Equal(200u, current.StatusCode);
        var license = current.Payload.Unpack<UserLicense.Api.GetResponse>().License;
        Assert.Equal(expiry.UtcDateTime, license.ExpiryDate.ToDateTime());
        Assert.Equal(start.AddDays(1).UtcDateTime, license.LastModified.ToDateTime());
        Assert.False(Downgraded());
        Assert.Equal(AccountCloneGrade.Omega, world.Store.ReadAccount(accountId).CloneGrade);
        Assert.Equal(404u, gateway.Handle(request, 1000002).StatusCode);

        clock.UtcNow = expiry;
        Assert.Equal(404u, gateway.Handle(request, accountId).StatusCode);
        Assert.True(Downgraded());
        Assert.Equal(AccountCloneGrade.Alpha, world.Store.ReadAccount(accountId).CloneGrade);
        var expired = gateway.UserLicenseNotice(accountId, cursor)!.Payload.Unpack<UserLicense.Api.ExpiredNotice>();
        Assert.Equal("eve_clonestate_omega", expired.Identifier.LicenseType);
        Assert.Null(gateway.UserLicenseNotice(accountId, cursor));
        Assert.IsType<PilotCallResult.Failure>(ReadDowngrade(new object?[] { 1000002L }));

        SetExpiry(clock.UtcNow, expiry.AddDays(30));
        var reactivated = gateway.UserLicenseNotice(accountId, cursor)!.Payload.Unpack<UserLicense.Api.ActivatedNotice>();
        Assert.Equal(expiry.AddDays(30).UtcDateTime, reactivated.License.ExpiryDate.ToDateTime());
        Assert.False(Downgraded());
        Assert.Null(gateway.UserLicenseNotice(1000002, cursor));

        void SetExpiry(DateTimeOffset changed, DateTimeOffset ending)
        {
            using var setup = new WorldActionScope(new(world.Path));
            var account = setup.World.Set<Account>().Find(accountId)!;
            account.CloneGrade = AccountCloneGrade.Alpha;
            account.OmegaChangedAt = changed.UtcDateTime.ToFileTimeUtc();
            account.OmegaExpiresAt = ending.UtcDateTime.ToFileTimeUtc();
            setup.Commit();
        }

        PilotCallResult ReadDowngrade(object?[] arguments) =>
            router.Call(context, "charUnboundMgr", "GetCharOmegaDowngradeStatus", arguments, _ => { });

        bool Downgraded()
        {
            var result = Assert.IsType<PilotCallResult.Success>(ReadDowngrade([]));
            return Assert.IsType<bool>(BlueMarshal.Decode(BlueMarshal.Encode(result.Reply.ToBlue())));
        }
    }

    [Fact]
    public void MineWithRewardsReturnsAnEmptyPagedCollection()
    {
        using TestWorld world = new();
        var request = new Request
        {
            AuthoritativeContext = new()
            {
                Identity = new() { Character = new() { Sequential = checked((uint)AllianceCreationTests.Ceo) } },
            },
            Payload = Any.Pack(
                new Protocol.Gateway.CorporationGoals.GetMineWithRewardsRequest { Page = new Protocol.Gateway.Page { Size = 25 } }
            ),
        };
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var response = gateway.Handle(request, 1000001);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(CorporationGoalApi + "GetMineWithRewardsResponse", response.Payload.TypeUrl);
        var result = response.Payload.Unpack<Protocol.Gateway.CorporationGoals.GetMineWithRewardsResponse>();
        Assert.Empty(result.Identifiers);
        Assert.Null(result.NextPage);

        request.Payload = new Any { TypeUrl = CorporationGoalApi + "GetMineWithRewardsRequest", Value = ByteString.CopyFrom(0x0a, 0x01) };
        Assert.Equal(400u, gateway.Handle(request, 1000001).StatusCode);
    }

    [Fact]
    public void CorporationGoalTabReadsReturnPersistentCollectionsAndCapacity()
    {
        using TestWorld world = new(liveWorld: true);
        int corporationId = AllianceCreationTests.Corporation(world);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var activeRequest = new Request
        {
            AuthoritativeContext = new()
            {
                Identity = new() { Character = new() { Sequential = checked((uint)AllianceCreationTests.Ceo) } },
            },
            Payload = Any.Pack(new Protocol.Gateway.CorporationGoals.GetActiveRequest { Page = new Protocol.Gateway.Page { Size = 25 } }),
        };
        var active = gateway.Handle(activeRequest, 1000001);
        Assert.Equal(200u, active.StatusCode);
        Assert.Equal(CorporationGoalApi + "GetActiveResponse", active.Payload.TypeUrl);
        var activeResponse = active.Payload.Unpack<Protocol.Gateway.CorporationGoals.GetActiveResponse>();
        Assert.Empty(activeResponse.GoalIds);
        Assert.Null(activeResponse.NextPage);

        var inactiveRequest = new Request
        {
            AuthoritativeContext = activeRequest.AuthoritativeContext,
            Payload = Any.Pack(new Protocol.Gateway.CorporationGoals.GetInactiveRequest()),
        };
        var inactive = gateway.Handle(inactiveRequest, 1000001);
        Assert.Equal(200u, inactive.StatusCode);
        Assert.Empty(inactive.Payload.Unpack<Protocol.Gateway.CorporationGoals.GetInactiveResponse>().GoalIds);

        var capacity = gateway.Handle(
            new Request
            {
                AuthoritativeContext = activeRequest.AuthoritativeContext,
                Payload = Any.Pack(new GoalTypes.GetCapacityRequest()),
            },
            1000001
        );
        Assert.Equal(200u, capacity.StatusCode);
        var capacityResponse = capacity.Payload.Unpack<Protocol.Gateway.Goals.GetCapacityResponse>();
        Assert.Equal((0u, 10u), (capacityResponse.Count, capacityResponse.Capacity));

        activeRequest.Payload.Value = ByteString.CopyFrom(0x0a);
        Assert.Equal(400u, gateway.Handle(activeRequest, 1000001).StatusCode);

        var all = gateway.Handle(
            new Request
            {
                AuthoritativeContext = activeRequest.AuthoritativeContext,
                Payload = Any.Pack(new Protocol.Gateway.CorporationGoals.GetAllRequest()),
            },
            1000001
        );
        Assert.Equal(200u, all.StatusCode);
        Assert.Empty(all.Payload.Unpack<Protocol.Gateway.CorporationGoals.GetAllResponse>().GoalIds);
        Assert.True(corporationId > 0);
    }

    [Fact]
    public async Task CorporationGoalsCanBeCreatedNotifiedReadAndPersistedWithManualProgress()
    {
        using TestWorld world = new(liveWorld: true);
        int corporationId = AllianceCreationTests.Corporation(world);
        var database = new Eden.World.Storage.WorldDatabase(world.Path);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        Request Authenticated(IMessage payload) =>
            new()
            {
                AuthoritativeContext = new()
                {
                    Identity = new() { Character = new() { Sequential = checked((uint)AllianceCreationTests.Ceo) } },
                },
                Payload = Any.Pack(payload),
            };
        Response Send(IMessage payload) => gateway.Handle(Authenticated(payload), 1000001);

        var create = new GoalTypes.CreateRequest
        {
            Name = "Mine Plagio",
            Description = "Mine Plagioclase for the corporation.",
            DesiredProgress = 100,
            ContributionConfiguration = ByteString.CopyFrom(0x0a, 0x00),
            NoExpiry = true,
            Unlimited = true,
            ContributionUnlimited = true,
            Default = true,
            Career = 2,
        };
        var membership = world.Services.GetRequiredService<ICorporationMembership>();
        var invite = membership.Invite(AllianceCreationTests.Ceo, AllianceCreationTests.Other);
        membership.Update(
            AllianceCreationTests.Other,
            new(invite.Id, AllianceCreationTests.Other, corporationId, "", CorporationApplicationStatus.Joined, "", invite.AppliedAt)
        );
        var memberRequest = new Request
        {
            AuthoritativeContext = new()
            {
                Identity = new() { Character = new() { Sequential = checked((uint)AllianceCreationTests.Other) } },
            },
            Payload = Any.Pack(create),
        };
        Assert.Equal(403u, gateway.Handle(memberRequest, 1000002).StatusCode);
        var paidGoal = create.Clone();
        paidGoal.RewardPools.Add(ByteString.Empty);
        Assert.Equal(501u, Send(paidGoal).StatusCode);

        var created = Send(create);
        Assert.Equal(200u, created.StatusCode);
        Assert.Equal(GoalApi + "CreateResponse", created.Payload.TypeUrl);
        var goalId = created.Payload.Unpack<GoalTypes.CreateResponse>().Goal;
        Assert.Equal(16, goalId.Uuid.Length);
        var createdNotice = Assert.Single(gateway.DrainPendingNotices(1000001));
        Assert.Equal(AllianceCreationTests.Ceo, createdNotice.TargetGroup.Character);
        var createdNoticePayload = createdNotice.Payload.Unpack<GoalTypes.CreatedNotice>();
        Assert.Equal(goalId, createdNoticePayload.Id);
        Assert.Equal("Mine Plagio", createdNoticePayload.Goal.UserInputName);

        var active = Send(new Protocol.Gateway.CorporationGoals.GetActiveRequest());
        Assert.Equal(goalId, Assert.Single(active.Payload.Unpack<Protocol.Gateway.CorporationGoals.GetActiveResponse>().GoalIds));
        var get = Send(new GoalTypes.GetRequest { Goal = goalId });
        var attributes = get.Payload.Unpack<GoalTypes.GetResponse>().Goal;
        Assert.Equal("Mine Plagio", attributes.UserInputName);
        Assert.Equal(100ul, attributes.Progress.Desired);
        Assert.Equal(0ul, attributes.Progress.Current);
        Assert.Equal(1u, attributes.State);
        Assert.Equal(create.ContributionConfiguration, attributes.ContributionConfig);
        Assert.Equal(AllianceCreationTests.Ceo, GoalTypes.CharacterIdentifierPayload.Parser.ParseFrom(attributes.Creator).Sequential);
        Assert.Equal((uint)corporationId, GoalTypes.OrganizationPayload.Parser.ParseFrom(attributes.Organization).Corporation.Sequential);

        var all = Send(new GoalTypes.GetAllRequest { ShowAllStates = true });
        Assert.Equal(goalId, Assert.Single(all.Payload.Unpack<GoalTypes.GetAllResponse>().Goals).Id);
        var progress = Send(
            new GoalTypes.SetCurrentProgressRequest
            {
                Goal = goalId,
                CurrentProgress = 0,
                NewProgress = 40,
            }
        );
        Assert.Equal(200u, progress.StatusCode);
        var progressedNotice = Assert.Single(gateway.DrainPendingNotices(1000001)).Payload.Unpack<GoalTypes.ProgressedNotice>();
        Assert.Equal(goalId, progressedNotice.Goal);
        Assert.Equal(40ul, progressedNotice.CurrentProgress);
        var completion = Send(
            new GoalTypes.SetCurrentProgressRequest
            {
                Goal = goalId,
                CurrentProgress = 40,
                NewProgress = 100,
            }
        );
        Assert.Equal(200u, completion.StatusCode);
        Assert.Collection(
            gateway.DrainPendingNotices(1000001).Select(notice => notice.Payload),
            notice => Assert.Equal(goalId, notice.Unpack<GoalTypes.ProgressedNotice>().Goal),
            notice => Assert.Equal(goalId, notice.Unpack<GoalTypes.CompletedNotice>().Goal)
        );
        Assert.Equal(3u, Send(new GoalTypes.GetRequest { Goal = goalId }).Payload.Unpack<GoalTypes.GetResponse>().Goal.State);
        Assert.Empty(
            Send(new Protocol.Gateway.CorporationGoals.GetActiveRequest())
                .Payload.Unpack<Protocol.Gateway.CorporationGoals.GetActiveResponse>()
                .GoalIds
        );
        Assert.Equal(
            goalId,
            Assert.Single(
                Send(new Protocol.Gateway.CorporationGoals.GetInactiveRequest())
                    .Payload.Unpack<Protocol.Gateway.CorporationGoals.GetInactiveResponse>()
                    .GoalIds
            )
        );
        Assert.Equal(
            goalId,
            Assert.Single(Send(new GoalTypes.GetAllRequest { ShowOnlyState = 3 }).Payload.Unpack<GoalTypes.GetAllResponse>().Goals).Id
        );
        Assert.Empty(Send(new GoalTypes.GetAllRequest { ShowOnlyState = 1 }).Payload.Unpack<GoalTypes.GetAllResponse>().Goals);

        var closeRequest = create.Clone();
        closeRequest.Name = "Close and delete";
        var closeGoal = Send(closeRequest).Payload.Unpack<GoalTypes.CreateResponse>().Goal;
        Assert.Single(gateway.DrainPendingNotices(1000001));
        Assert.Equal(200u, Send(new GoalTypes.CloseRequest { Goal = closeGoal }).StatusCode);
        var closedNotice = Assert.Single(gateway.DrainPendingNotices(1000001)).Payload.Unpack<GoalTypes.ClosedNotice>();
        Assert.Equal(closeGoal, closedNotice.Goal);
        Assert.Equal(AllianceCreationTests.Ceo, checked((long)closedNotice.Closer.Sequential));
        Assert.Equal(200u, Send(new GoalTypes.DeleteRequest { Goal = closeGoal }).StatusCode);
        Assert.Equal(closeGoal, Assert.Single(gateway.DrainPendingNotices(1000001)).Payload.Unpack<GoalTypes.DeletedNotice>().Goal);

        await world.Services.GetRequiredService<Eden.World.Runtime.LiveWorld>().FlushAsync();
        world.Services.Dispose();
        Eden.World.Storage.WorldInitialization.Initialize(database);
        using var reopened = ServerServices.Build(database, liveWorld: true);
        Request ReopenedRequest(IMessage payload) =>
            new() { AuthoritativeContext = Authenticated(payload).AuthoritativeContext, Payload = Any.Pack(payload) };
        var restored = reopened
            .GetRequiredService<GatewayRequests>()
            .Handle(ReopenedRequest(new GoalTypes.GetRequest { Goal = goalId }), 1000001);
        var saved = restored.Payload.Unpack<GoalTypes.GetResponse>().Goal;
        Assert.Equal((uint)corporationId, GoalTypes.OrganizationPayload.Parser.ParseFrom(saved.Organization).Corporation.Sequential);
        Assert.Equal(100ul, saved.Progress.Current);
    }

    [Fact]
    public void CorporationGoalContributionsRejectInvalidWritesAndDisplayOlderGoals()
    {
        using TestWorld world = new(liveWorld: true);
        _ = AllianceCreationTests.Corporation(world);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var context = new AuthoritativeContext
        {
            Identity = new() { Character = new() { Sequential = checked((uint)AllianceCreationTests.Ceo) } },
        };
        var owner = new CorporationGoalOwner(1000001, AllianceCreationTests.Ceo);
        var goals = world.Services.GetRequiredService<ICorporationGoals>();
        Response Send(IMessage payload) => gateway.Handle(new() { AuthoritativeContext = context, Payload = Any.Pack(payload) }, 1000001);

        var request = new GoalTypes.CreateRequest
        {
            Name = "NPC targets",
            Description = "Track corporation hunting.",
            DesiredProgress = 100,
            NoExpiry = true,
            Unlimited = true,
            ContributionUnlimited = true,
            Default = true,
        };
        ByteString legacyConfig = ByteString.CopyFrom(0x0a, 0x01, 0x01);
        foreach (var invalid in new[] { ByteString.Empty, legacyConfig, ByteString.CopyFrom(0x1a, 0x00) })
        {
            request.ContributionConfiguration = invalid;
            Assert.Equal(400u, Send(request).StatusCode);
        }
        Assert.Empty(goals.List(owner, includeInactive: true, state: null));

        request.ContributionConfiguration = ByteString.CopyFrom(0x1a, 0x02, 0x0a, 0x00);
        Assert.Equal(200u, Send(request).StatusCode);
        var older = goals.Create(owner, new("Older goal", "Existing save", 100, 0, [.. legacyConfig], 0, null, null, null, null));
        var listed = Send(new GoalTypes.GetAllRequest { ShowAllStates = true }).Payload.Unpack<GoalTypes.GetAllResponse>().Goals;
        Assert.Equal(2, listed.Count);
        var byName = listed.ToDictionary(entry => entry.Goal.UserInputName, entry => entry.Goal.ContributionConfig);
        Assert.Equal(request.ContributionConfiguration, byName[request.Name]);
        Assert.Equal(ByteString.CopyFrom(0x0a, 0x00), byName[older.Name]);
        Assert.Equal(legacyConfig.ToByteArray(), goals.Read(owner, older.Id).ContributionConfiguration.ToArray());
    }

    [Fact]
    public void GoalProgressNoticesBoundTheBacklogAndDrainInBatches()
    {
        using TestWorld world = new(liveWorld: true);
        _ = AllianceCreationTests.Corporation(world);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var context = new AuthoritativeContext
        {
            Identity = new() { Character = new() { Sequential = checked((uint)AllianceCreationTests.Ceo) } },
        };
        Response Send(IMessage payload) => gateway.Handle(new() { AuthoritativeContext = context, Payload = Any.Pack(payload) }, 1000001);

        const int updates = GatewayRequests.PendingNoticeCapacity + 5;
        var created = Send(
            new GoalTypes.CreateRequest
            {
                Name = "Notice backlog",
                Description = "Track progress while the notice stream is disconnected.",
                DesiredProgress = updates + 1,
                ContributionConfiguration = ByteString.CopyFrom(0x0a, 0x00),
                NoExpiry = true,
                Unlimited = true,
                ContributionUnlimited = true,
                Default = true,
            }
        );
        Assert.Equal(200u, created.StatusCode);
        var goalId = created.Payload.Unpack<GoalTypes.CreateResponse>().Goal;
        for (ulong progress = 0; progress < updates; progress++)
        {
            var advanced = Send(
                new GoalTypes.SetCurrentProgressRequest
                {
                    Goal = goalId,
                    CurrentProgress = progress,
                    NewProgress = progress + 1,
                }
            );
            Assert.Equal(200u, advanced.StatusCode);
        }

        Assert.Empty(gateway.DrainPendingNotices(1000002));
        var first = gateway.DrainPendingNotices(1000001);
        var second = gateway.DrainPendingNotices(1000001);
        Assert.Equal(GatewayRequests.PendingNoticeBatchSize, first.Count);
        Assert.Equal(GatewayRequests.PendingNoticeCapacity - GatewayRequests.PendingNoticeBatchSize, second.Count);
        int firstRetainedProgress = updates - GatewayRequests.PendingNoticeCapacity + 1;
        Assert.Equal(
            Enumerable.Range(firstRetainedProgress, GatewayRequests.PendingNoticeCapacity).Select(i => (ulong)i),
            first.Concat(second).Select(notice => notice.Payload.Unpack<GoalTypes.ProgressedNotice>().CurrentProgress)
        );
        Assert.Empty(gateway.DrainPendingNotices(1000001));
        var current = Send(new GoalTypes.GetRequest { Goal = goalId }).Payload.Unpack<GoalTypes.GetResponse>().Goal;
        Assert.Equal((ulong)updates, current.Progress.Current);
    }

    [Fact]
    public void CorruptionAndSuppressionThresholdRequestsReturnFiveStages()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();

        var corruption = gateway.Handle(new Request { Payload = new Any { TypeUrl = CorruptionApi + "GetStageThresholdsRequest" } });
        Assert.Equal(200u, corruption.StatusCode);
        Assert.Equal(CorruptionApi + "GetStageThresholdsResponse", corruption.Payload.TypeUrl);
        var corruptionThresholds = corruption.Payload.Unpack<Protocol.Gateway.Corruption.GetStageThresholdsResponse>().Thresholds;
        Assert.Equal(new[] { 1ul, 2ul, 3ul, 4ul, 5ul }, corruptionThresholds.Select(threshold => threshold.Numerator));
        Assert.All(corruptionThresholds, threshold => Assert.Equal(5ul, threshold.Denominator));

        var suppressionRequest = new Request { Payload = new Any { TypeUrl = SuppressionApi + "GetStageThresholdsRequest" } };
        var suppression = gateway.Handle(suppressionRequest);
        Assert.Equal(200u, suppression.StatusCode);
        Assert.Equal(SuppressionApi + "GetStageThresholdsResponse", suppression.Payload.TypeUrl);
        Assert.Equal(
            corruptionThresholds,
            suppression.Payload.Unpack<Protocol.Gateway.Suppression.GetStageThresholdsResponse>().Thresholds
        );

        suppressionRequest.Payload = new Any { TypeUrl = SuppressionApi + "GetStageThresholdsRequest", Value = ByteString.CopyFrom(0x0a) };
        Assert.Equal(400u, gateway.Handle(suppressionRequest).StatusCode);
    }

    [Fact]
    public void SuppressionSystemInfoUsesTheZeroStageBaseline()
    {
        using TestWorld world = new();
        var request = new Request
        {
            Payload = Any.Pack(
                new Protocol.Gateway.Suppression.GetSystemInfoRequest
                {
                    System = new Eden.Protocol.Gateway.SolarSystems.Identifier { Sequential = 30002544 },
                }
            ),
        };
        request.Payload.TypeUrl = SuppressionApi + "GetSystemInfoRequest";
        var result = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, result.StatusCode);
        Assert.Equal(SuppressionApi + "GetSystemInfoResponse", result.Payload.TypeUrl);
        var system = result.Payload.Unpack<Protocol.Gateway.Suppression.GetSystemInfoResponse>();
        Assert.Equal(0u, system.Stage);
        Assert.All(
            new[] { system.TotalProgress, system.EveContribution, system.VanguardContribution },
            progress =>
            {
                Assert.Equal(0ul, progress.Numerator);
                Assert.Equal(1ul, progress.Denominator);
            }
        );
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void InactiveCorporationGoalsRejectTimespansWithMissingNestedFields(bool hasStart, bool hasDuration)
    {
        using TestWorld world = new(liveWorld: true);
        _ = AllianceCreationTests.Corporation(world);
        var span = new Protocol.Gateway.CorporationGoals.Timespan();
        if (hasStart)
        {
            span.StartTime = Timestamp.FromDateTimeOffset(DateTimeOffset.UnixEpoch);
        }
        if (hasDuration)
        {
            span.Duration = Duration.FromTimeSpan(TimeSpan.FromDays(1));
        }
        var request = new Request
        {
            AuthoritativeContext = new()
            {
                Identity = new() { Character = new() { Sequential = checked((uint)AllianceCreationTests.Ceo) } },
            },
            Payload = Any.Pack(new Protocol.Gateway.CorporationGoals.GetInactiveRequest { EndedTimespan = span }),
        };

        Assert.Equal(400u, world.Services.GetRequiredService<GatewayRequests>().Handle(request, 1000001).StatusCode);
    }

    [Fact]
    public void StructurePaintworkReadReturnsAnEmptySolarSystemCollection()
    {
        using TestWorld world = new();
        var request = new Request { Payload = Any.Pack(new GetAllInSolarSystemRequest()) };
        request.Payload.TypeUrl = StructurePaintworkApi + "GetAllInSolarSystemRequest";

        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(StructurePaintworkApi + "GetAllInSolarSystemResponse", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Unpack<GetAllInSolarSystemResponse>().Paintworks);

        request.Payload = new Any { TypeUrl = StructurePaintworkApi + "GetAllInSolarSystemRequest", Value = ByteString.CopyFrom(0x0a) };
        Assert.Equal(400u, world.Services.GetRequiredService<GatewayRequests>().Handle(request).StatusCode);

        request.Payload.TypeUrl = StructurePaintworkApi + "GetRequest";
        var unsupported = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(501u, unsupported.StatusCode);
        Assert.Null(unsupported.Payload);
    }

    [Fact]
    public void StructurePaintworkCorporationLicenseReadReturnsAnEmptyCollection()
    {
        using TestWorld world = new();
        var request = new Request { Payload = Any.Pack(new GetAllOwnedByCorporationRequest()) };
        request.Payload.TypeUrl = StructurePaintworkApi + "GetAllOwnedByCorporationRequest";

        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(StructurePaintworkApi + "GetAllOwnedByCorporationResponse", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Unpack<GetAllOwnedByCorporationResponse>().Licenses);

        request.Payload.Value = ByteString.CopyFrom(0x0a);
        Assert.Equal(400u, world.Services.GetRequiredService<GatewayRequests>().Handle(request).StatusCode);
    }

    [Fact]
    public void RestrictedStargateSystemsReadReturnsAnEmptyNativeList()
    {
        using TestWorld world = new();
        var request = new Request { Payload = Any.Pack(new GetRestrictedSystemsRequest()) };
        request.Payload.TypeUrl = StargateLockApi + "GetRestrictedSystemsRequest";

        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(StargateLockApi + "GetRestrictedSystemsResponse", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Unpack<GetRestrictedSystemsResponse>().Solarsystems);

        request.Payload = new Any { TypeUrl = StargateLockApi + "GetRestrictedSystemsRequest", Value = ByteString.CopyFrom(0x0a) };
        Assert.Equal(400u, world.Services.GetRequiredService<GatewayRequests>().Handle(request).StatusCode);

        request.Payload.TypeUrl = StargateLockApi + "GetRequest";
        var unsupported = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(501u, unsupported.StatusCode);
        Assert.Null(unsupported.Payload);
    }

    [Fact]
    public void EquippedCharacterTitleReadReturnsAnExplicitEmptyState()
    {
        using TestWorld world = new();
        var request = new Request
        {
            AuthoritativeContext = new AuthoritativeContext
            {
                Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000003 } },
            },
            Payload = Any.Pack(
                new GetEquippedForCharacterRequest
                {
                    Character = new Eden.Protocol.Gateway.PublicCharacter.Identifier { Sequential = 90000003 },
                }
            ),
        };
        request.Payload.TypeUrl = CharacterTitleApi + "GetEquippedForCharacterRequest";

        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(CharacterTitleApi + "GetEquippedForCharacterResponse", response.Payload.TypeUrl);
        Assert.Equal(new byte[] { 0x10, 0x01 }, response.Payload.Value.ToByteArray());
        var equipped = response.Payload.Unpack<GetEquippedForCharacterResponse>();
        Assert.True(equipped.NoTitle);
        Assert.Null(equipped.Title);

        request.Payload = new Any { TypeUrl = CharacterTitleApi + "GetEquippedForCharacterRequest", Value = ByteString.CopyFrom(0x0a) };
        Assert.Equal(400u, world.Services.GetRequiredService<GatewayRequests>().Handle(request).StatusCode);

        request.Payload = new Any { TypeUrl = CharacterTitleApi + "GetEquippedForCharacterRequest" };
        request.AuthoritativeContext = null;
        Assert.Equal(400u, world.Services.GetRequiredService<GatewayRequests>().Handle(request).StatusCode);

        request.Payload.TypeUrl = CharacterTitleApi + "GetOwnedRequest";
        var unsupported = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(501u, unsupported.StatusCode);
        Assert.Null(unsupported.Payload);
    }

    [Theory]
    [InlineData("GetAllBroadcasted", "0A0508EAC5A70E0A0508EBC5A70E")]
    [InlineData("GetAllCommitted", "")]
    [InlineData("GetAllUnredeemed", "0A020832")]
    public void OpportunitiesFreelanceReadsReceiveNativeEmptyResults(string operation, string payload)
    {
        using TestWorld world = new();
        var request = new Request
        {
            ApplicationInstanceUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            AuthoritativeContext = new AuthoritativeContext
            {
                Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000001 } },
            },
            Payload = new Any
            {
                TypeUrl = FreelanceApi + operation + "Request",
                Value = ByteString.CopyFrom(Convert.FromHexString(payload)),
            },
        };

        var response = Response.Parser.ParseFrom(world.Services.GetRequiredService<GatewayRequests>().Handle(request).ToByteArray());
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Equal(FreelanceApi + operation + "Response", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Value);
    }

    [Fact]
    public void EmptySpaceMenuReceivesASuccessfulEmptyMercenaryDenActivityList()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            ApplicationInstanceUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            AuthoritativeContext = new AuthoritativeContext
            {
                Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000001 } },
            },
            Payload = new Any { TypeUrl = MercenaryDenActivityApi + "GetAllRequest" },
        };

        var response = Response.Parser.ParseFrom(gateway.Handle(request).ToByteArray());
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Equal(MercenaryDenActivityApi + "GetAllResponse", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Unpack<Protocol.Gateway.MercenaryDenActivity.GetAllResponse>().ToByteArray());

        request.Payload.TypeUrl = MercenaryDenActivityApi + "StartRequest";
        var unsupported = gateway.Handle(request);
        Assert.Equal(501u, unsupported.StatusCode);
        Assert.Null(unsupported.Payload);
    }

    [Fact]
    public void OwnedShipLogoEntitlementReadReturnsAnEmptyAuthenticatedCollection()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            ApplicationInstanceUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            AuthoritativeContext = new AuthoritativeContext
            {
                Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000001 } },
            },
            Payload = Any.Pack(new ShipLogoEntitlementRequest()),
        };

        Assert.Equal(401u, gateway.Handle(request).StatusCode);
        var response = Response.Parser.ParseFrom(gateway.Handle(request, 1000001).ToByteArray());
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Equal(ShipEntitlementApi + "GetAllResponse", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Unpack<ShipLogoEntitlementResponse>().Entitlements);
        Assert.Empty(response.Payload.Value);

        request.Payload = new Any { TypeUrl = ShipEntitlementApi + "GetAllRequest", Value = ByteString.CopyFrom(0x0a, 0xff) };
        Assert.Equal(400u, gateway.Handle(request, 1000001).StatusCode);
        request.Payload = Any.Pack(new ShipLogoEntitlementRequest());
        request.AuthoritativeContext = null;
        Assert.Equal(401u, gateway.Handle(request, 1000001).StatusCode);
    }

    [Theory]
    [InlineData("Get", 672, "0A0E0A08089601108001185918012801")]
    [InlineData("GetOwn", 672, "0A0E0A08089601108001185918012801")]
    [InlineData("GetOwn", null, "0A0F0A0908FF0110FF0118FF0118012801")]
    public void PlayerCorporationShowInfoReceivesTheNativeBannerPalette(string route, int? logoColor, string expected)
    {
        using TestWorld world = new();
        PlayerCorporationTests.Prepare(world);
        var details = PlayerCorporationTests.Details() with { Logo = new(415, null, null, logoColor, null, null, null) };
        var corporation = world.Services.GetRequiredService<IPlayerCorporations>().Create(90000001, details).Corporation;
        Assert.Equal(CorporationRules.FirstCorporationId, corporation.Id);

        // Build 3662168 descriptors encode the public corporation ID under identifier.corporation.sequential
        // and the viewing pilot under authoritative_context.identity.character.sequential.
        var request = Request.Parser.ParseFrom(
            Convert.FromHexString(route == "GetOwn" ? "320952070A05088195F52A" : "320952070A05088295F52A")
        );
        request.ApplicationInstanceUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray());
        request.CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray());
        request.Payload = new Any
        {
            TypeUrl = PaletteApi + route + "Request",
            Value = route == "GetOwn" ? ByteString.Empty : ByteString.CopyFrom(Convert.FromHexString("0A070A050880B9DD2E")),
        };
        var response = Response.Parser.ParseFrom(world.Services.GetRequiredService<GatewayRequests>().Handle(request).ToByteArray());
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Equal(PaletteApi + route + "Response", response.Payload.TypeUrl);
        Assert.Equal(Convert.FromHexString(expected), response.Payload.Value.ToByteArray());
    }

    [Theory]
    [InlineData("Get", "0AFF", false, 400u)]
    [InlineData("Get", "", false, 400u)]
    [InlineData("Get", "0A070A050881B9DD2E", false, 404u)]
    [InlineData("GetOwn", "", false, 401u)]
    [InlineData("GetOwn", "", true, 404u)]
    [InlineData("Set", "", true, 400u)]
    public void PaletteRequestsValidateTargetsAndSetPayloads(string route, string payload, bool activePilot, uint status)
    {
        using TestWorld world = new();
        var request = new Request
        {
            AuthoritativeContext = activePilot
                ? new AuthoritativeContext
                {
                    Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000002 } },
                }
                : null,
            Payload = new Any { TypeUrl = PaletteApi + route + "Request", Value = ByteString.CopyFrom(Convert.FromHexString(payload)) },
        };
        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Payload);
    }

    [Fact]
    public void DirectorCanSetAndReadBackThePersistedCorporationPalette()
    {
        using TestWorld world = new();
        int corporationId = CorporationAdministrationTests.CreateAndJoin(world);
        var attributes = new Palette.Attributes
        {
            MainColor = new()
            {
                Red = 65,
                Green = 97,
                Blue = 129,
            },
            SecondaryColor = new()
            {
                Red = 12,
                Green = 34,
                Blue = 56,
            },
            NoTertiaryColor = true,
        };
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            AuthoritativeContext = new()
            {
                Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000001 } },
            },
            Payload = Any.Pack(new Palette.SetRequest { Attributes = attributes }),
        };

        Assert.Equal(403u, gateway.Handle(request, 1000002).StatusCode);
        Assert.Null(world.Services.GetRequiredService<IPlayerCorporations>().Read(corporationId)!.Details.Palette);

        var response = gateway.Handle(request, 1000001);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(PaletteApi + "SetResponse", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Value);

        var saved = world.Services.GetRequiredService<IPlayerCorporations>().Read(corporationId)!.Details.Palette!;
        Assert.Equal(attributes.MainColor.Red, saved.Colors.MainColor.Red);
        Assert.Equal(attributes.MainColor.Green, saved.Colors.MainColor.Green);
        Assert.Equal(attributes.MainColor.Blue, saved.Colors.MainColor.Blue);
        Assert.Equal(new CorporationRgb(12, 34, 56), saved.Colors.SecondaryColor);
        Assert.Null(saved.Colors.TertiaryColor);
        Assert.Equal(90000001, saved.LastModifierId);

        request.Payload = Any.Pack(new Palette.GetOwnRequest());
        var ownResponse = gateway.Handle(request);
        Assert.Equal(200u, ownResponse.StatusCode);
        var own = ownResponse.Payload.Unpack<Palette.GetOwnResponse>();
        Assert.Equal(attributes, own.Attributes);
        Assert.Equal(90000001UL, own.LastModifier.Sequential);
        Assert.NotNull(own.LastModified);

        request.AuthoritativeContext = new()
        {
            Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000002 } },
        };
        request.Payload = Any.Pack(new Palette.SetRequest { Attributes = attributes });
        Assert.Equal(403u, gateway.Handle(request, 1000002).StatusCode);
    }

    [Fact]
    public void CorporationPaletteSetRejectsMissingAuthorityAndOutOfRangeColors()
    {
        using TestWorld world = new();
        CorporationAdministrationTests.CreateAndJoin(world);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request { Payload = Any.Pack(new Palette.SetRequest { Attributes = ValidPaletteAttributes() }) };

        Assert.Equal(401u, gateway.Handle(request).StatusCode);
        request.AuthoritativeContext = new()
        {
            Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000001 } },
        };
        var incompleteAttributes = ValidPaletteAttributes();
        incompleteAttributes.NoSecondaryColor = false;
        request.Payload = Any.Pack(new Palette.SetRequest { Attributes = incompleteAttributes });
        Assert.Equal(400u, gateway.Handle(request, 1000001).StatusCode);

        var invalidAttributes = ValidPaletteAttributes();
        invalidAttributes.MainColor = new() { Red = 256 };
        request.Payload = Any.Pack(new Palette.SetRequest { Attributes = invalidAttributes });
        Assert.Equal(400u, gateway.Handle(request, 1000001).StatusCode);
    }

    private static Palette.Attributes ValidPaletteAttributes() =>
        new()
        {
            MainColor = new()
            {
                Red = 65,
                Green = 97,
                Blue = 129,
            },
            NoSecondaryColor = true,
            NoTertiaryColor = true,
        };

    [Fact]
    public void CorporationFreelanceTabReceivesAnEmptyNativeProjectCollection()
    {
        using TestWorld world = new();
        var request = new Request
        {
            ApplicationInstanceUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            Payload = new Any { TypeUrl = "type.googleapis.com/eve_public.freelance.project.api.GetAllActiveForCorporationRequest" },
        };
        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Equal("type.googleapis.com/eve_public.freelance.project.api.GetAllActiveForCorporationResponse", response.Payload.TypeUrl);
        Assert.Empty(response.Payload.Unpack<Protocol.Gateway.Freelance.GetAllActiveForCorporationResponse>().Projects);
        Assert.Empty(response.Payload.Value);
    }

    [Fact]
    public void FreelanceManagerReadsReturnEmptyProjectsAndDisabledCreationLimits()
    {
        using TestWorld world = new();
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var activeRequest = new Request { Payload = Any.Pack(new Protocol.Gateway.Freelance.GetAllActiveRequest()) };
        var active = gateway.Handle(activeRequest);
        Assert.Equal(200u, active.StatusCode);
        Assert.Empty(active.Payload.Unpack<Protocol.Gateway.Freelance.GetAllActiveResponse>().Projects);

        var limitsRequest = new Request { Payload = Any.Pack(new Protocol.Gateway.Freelance.GetCreationLimitsRequest()) };
        var limits = gateway.Handle(limitsRequest);
        Assert.Equal(200u, limits.StatusCode);
        var response = limits.Payload.Unpack<Protocol.Gateway.Freelance.GetCreationLimitsResponse>();
        Assert.Equal(0u, response.MaxActiveProjectsPerCorporation);
        Assert.Equal(0u, response.MaxActiveProjectsBroadcastPerSystem);

        var pricesRequest = new Request { Payload = Any.Pack(new Protocol.Gateway.Freelance.GetCreationPricesRequest()) };
        var prices = gateway.Handle(pricesRequest);
        Assert.Equal(200u, prices.StatusCode);
        Assert.NotNull(prices.Payload.Unpack<Protocol.Gateway.Freelance.GetCreationPricesResponse>().Prices);

        limitsRequest.Payload = new Any
        {
            TypeUrl = "type.googleapis.com/eve_public.freelance.project.api.GetCreationLimitsRequest",
            Value = ByteString.CopyFrom(0x0a),
        };
        Assert.Equal(400u, gateway.Handle(limitsRequest).StatusCode);
    }

    [Fact]
    public void LocalPlexBalanceUsesTheNativeSuccessShapeInsteadOfWalletFailureCallback()
    {
        using TestWorld world = new();
        var request = new Request
        {
            CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            Payload = new Any { TypeUrl = "type.googleapis.com/eve_public.plex.vault.api.BalanceRequest" },
        };
        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Equal("type.googleapis.com/eve_public.plex.vault.api.BalanceResponse", response.Payload.TypeUrl);
        var balance = response.Payload.Unpack<Protocol.Gateway.PlexVault.BalanceResponse>();
        Assert.NotNull(balance.Balance);
        Assert.Equal(0, balance.Balance.TotalInCents);
        Assert.Equal(new byte[] { 0x0a, 0x00 }, response.Payload.Value.ToByteArray());
    }

    [Fact]
    public void AmsenReportsNoPirateCorruptionToTheLocationPanel()
    {
        using TestWorld world = new();
        var request = new Request
        {
            Payload = new Any
            {
                TypeUrl = "type.googleapis.com/eve_public.pirate.corruption.api.GetSystemInfoRequest",
                // system.sequential = 30001392 (Amsen).
                Value = ByteString.CopyFrom(0x0a, 0x05, 0x08, 0xf0, 0x91, 0xa7, 0x0e),
            },
        };
        var response = world.Services.GetRequiredService<GatewayRequests>().Handle(request);
        Assert.Equal(200u, response.StatusCode);
        var system = response.Payload.Unpack<Protocol.Gateway.Corruption.GetSystemInfoResponse>();
        Assert.Equal(0u, system.Stage);
        Assert.All(
            new[] { system.TotalProgress, system.EveContribution, system.VanguardContribution },
            progress =>
            {
                Assert.Equal(0ul, progress.Numerator);
                Assert.Equal(1ul, progress.Denominator);
            }
        );
    }

    [Fact]
    public void SkillPlanResponsesCarryTheCorrectTypeAndRequestIdentity()
    {
        const long Account = 1000001;
        const string Api = "type.googleapis.com/eve_public.character.skill.plan.";
        using TestWorld world = new(liveWorld: true);
        var gateway = world.Services.GetRequiredService<GatewayRequests>();
        var request = new Request
        {
            ApplicationInstanceUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            CorrelationUuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            AuthoritativeContext = new AuthoritativeContext
            {
                Identity = new ActiveIdentity { Character = new CharacterIdentifier { Sequential = 90000001 } },
            },
            Payload = new Any { TypeUrl = Api + "GetActiveRequest" },
        };
        Assert.Equal(401u, gateway.Handle(request).StatusCode);
        Assert.Equal(401u, gateway.Handle(request, 1000002).StatusCode);
        var response = Response.Parser.ParseFrom(gateway.Handle(request, Account).ToByteArray());
        Assert.Equal(200u, response.StatusCode);
        Assert.Equal(request.ApplicationInstanceUuid, response.ApplicationInstanceUuid);
        Assert.Equal(request.CorrelationUuid, response.CorrelationUuid);
        Assert.Equal(Api + "GetActiveResponse", response.Payload.TypeUrl);
        Assert.Equal(new byte[16], response.Payload.Unpack<GetActiveResponse>().SkillPlan.Uuid.ToByteArray());
        Assert.Equal("0A120A1000000000000000000000000000000000", Convert.ToHexString(response.Payload.Value.ToByteArray()));

        request.Payload.TypeUrl = Api + "GetAllRequest";
        var all = gateway.Handle(request, Account);
        Assert.Equal(200u, all.StatusCode);
        Assert.Equal(Api + "GetAllResponse", all.Payload.TypeUrl);
        Assert.Empty(all.Payload.Unpack<GetAllResponse>().SkillPlans);
        request.Payload.TypeUrl = "type.googleapis.com/unknown.GetAllRequest";
        var unsupported = gateway.Handle(request, Account);
        Assert.Equal(501u, unsupported.StatusCode);
        Assert.Null(unsupported.Payload);
    }
}
