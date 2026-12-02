using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Net;
using Eden.Gameplay.Characters;
using Eden.Gameplay.Corporations;
using Eden.Gameplay.Docking;
using Eden.Gameplay.FactionWarfare;
using Eden.Gameplay.Inventory;
using Eden.Gameplay.Maps;
using Eden.Gameplay.Skills;
using Eden.Infrastructure.Registration;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;

namespace Eden.Protocol.Gateway;

internal sealed record GatewayReply(HttpStatusCode Status, IMessage? Payload = null, IReadOnlyList<Notice>? Notifications = null);

[Injectable(InjectionType.Singleton)]
public sealed class GatewayRequests(
    TimeProvider clock,
    ICelestialResourceDirectory celestialResources,
    ICharacterDirectory characters,
    IPlayerCorporations corporations,
    IPilotLookup pilots,
    Eden.Gameplay.Sovereignty.ISovereigntyResources? sovereignty = null,
    Eden.Protocol.Sovereignty.SovereigntyGatewayUpdates? sovereigntyUpdates = null,
    IFactionWarzones? factionWarzones = null,
    IPersonalSkillPlans? personalSkillPlans = null,
    ShipSkinGateway? shipSkins = null,
    IPlexVault? plexVault = null,
    ICorporationAdministration? corporationAdministration = null,
    ICorporationGoals? corporationGoals = null,
    IAccountEntitlements? accountEntitlements = null,
    IGatewayNoticeBridge? noticeBridge = null
)
{
    internal const int PendingNoticeCapacity = 32;
    internal const int PendingNoticeBatchSize = 16;
    private const int PendingNoticeAccountLimit = 128;
    private const int PendingNoticeByteLimit = 256 * 1024;

    private sealed class PendingNoticeQueue
    {
        internal Queue<(Notice Notice, int Bytes)> Notices { get; } = new();
        internal int Bytes { get; set; }
    }

    private readonly ConcurrentDictionary<long, ConcurrentDictionary<int, MilitiaAdvantageState>> _factionObservations = new();
    private readonly Lock _pendingNoticeGate = new();
    private readonly OrderedDictionary<long, PendingNoticeQueue> _pendingNotices = new();

    private readonly ByteString _instanceId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray());
    private const string FreelanceProjects = "eve_public.freelance.project.api.";

    public static bool IsKnownClientRequestType(string type) => ClientRequests.Types.Contains(type);

    private static class ClientRequests
    {
        internal static readonly FrozenSet<string> Types = Load();

        private static FrozenSet<string> Load()
        {
            using var stream =
                typeof(GatewayRequests).Assembly.GetManifestResourceStream("Eden.Protocol.Gateway.ClientRequests")
                ?? throw new InvalidOperationException("Missing pinned gateway request inventory.");
            using StreamReader reader = new(stream);
            HashSet<string> types = new(StringComparer.Ordinal);
            while (reader.ReadLine() is { } type)
            {
                types.Add(type);
            }
            return types.ToFrozenSet(StringComparer.Ordinal);
        }
    }

    public Response Handle(Request request, long? authenticatedAccount = null)
    {
        string type = Any.GetTypeName(request.Payload?.TypeUrl ?? "");
        var payload = request.Payload?.Value ?? ByteString.Empty;
        var reply =
            (
                sovereignty is null
                    ? null
                    : SovereigntyResourceRequests.Read(
                        type,
                        payload,
                        request.AuthoritativeContext,
                        authenticatedAccount,
                        sovereignty,
                        celestialResources,
                        sovereigntyUpdates
                    )
            )
            ?? (
                factionWarzones is null
                    ? null
                    : FactionActivityRequests.Read(
                        type,
                        payload,
                        factionWarzones,
                        clock.GetUtcNow().UtcDateTime.ToFileTimeUtc(),
                        ObserveFactionScores
                    )
            )
            ?? (
                personalSkillPlans is null
                    ? null
                    : PersonalSkillPlanRequests.Read(type, payload, request.AuthoritativeContext, authenticatedAccount, personalSkillPlans)
            )
            ?? StargateLockRequests.Read(type, payload)
            ?? StructurePaintworkRequests.Read(type, payload)
            ?? AchievementRewardRequests.Read(type, payload)
            ?? UserLicenseRequests.Read(type, payload, authenticatedAccount, pilots, accountEntitlements)
            ?? AchievementScoreRequests.Read(type, payload)
            ?? EmptyLoginReadRequests.Read(type, payload)
            ?? CharacterTitleRequests.Read(type, payload, request.AuthoritativeContext)
            ?? shipSkins?.Read(type, payload, request.AuthoritativeContext, authenticatedAccount)
            ?? ShipLogoEntitlementRequests.Read(type, payload, request.AuthoritativeContext, authenticatedAccount)
            ?? (
                corporationGoals is null
                    ? null
                    : CorporationGoalRequests.Read(
                        type,
                        payload,
                        request.AuthoritativeContext,
                        authenticatedAccount,
                        corporationGoals,
                        clock
                    )
            )
            ?? FreelanceProjectRequests.Read(type, payload)
            ?? PirateInsurgencyRequests.Read(type, payload)
            ?? (plexVault is null ? null : PlexVaultLogRequests.Read(type, payload, authenticatedAccount, plexVault))
            ?? CorporationPaletteRequests.Read(
                type,
                payload,
                request.AuthoritativeContext,
                authenticatedAccount,
                characters,
                corporations,
                corporationAdministration
            )
            ?? CelestialResourceRequests.Read(type, payload, celestialResources);
        if (reply is { Status: HttpStatusCode.OK, Notifications: { } notifications } && authenticatedAccount is long account)
        {
            QueuePendingNotices(account, notifications);
        }
        IMessage? result =
            reply?.Payload
            ?? (
                type switch
                {
                    // Location Info reads the local corruption stage before drawing even a high-security system.
                    "eve_public.pirate.corruption.api.GetSystemInfoRequest" => new Corruption.GetSystemInfoResponse
                    {
                        TotalProgress = new Fraction { Denominator = 1 },
                        EveContribution = new Fraction { Denominator = 1 },
                        VanguardContribution = new Fraction { Denominator = 1 },
                    },
                    "eve_public.plex.vault.api.BalanceRequest" => new PlexVault.BalanceResponse
                    {
                        Balance = PlexCurrency(ReadPlex(authenticatedAccount)),
                    },
                    // Opportunities and Corporation Show Info share the freelance repository. Eden publishes no projects.
                    FreelanceProjects + "GetAllActiveForCorporationRequest" => new Freelance.GetAllActiveForCorporationResponse(),
                    FreelanceProjects + "GetAllBroadcastedRequest" => new Freelance.GetAllBroadcastedResponse(),
                    FreelanceProjects + "GetAllCommittedRequest" => new Freelance.GetAllCommittedResponse(),
                    FreelanceProjects + "GetAllUnredeemedRequest" => new Freelance.GetAllUnredeemedResponse(),
                    // The empty-space menu primes the activity cache synchronously until this read succeeds.
                    "eve_public.sovereignty.mercenaryden.activity.api.GetAllRequest" => new MercenaryDenActivity.GetAllResponse(),
                    _ => null,
                }
            );
        var response = new Response
        {
            StatusCode =
                reply is not null ? (uint)reply.Status
                : result is null ? 501u
                : 200u,
            CorrelationUuid = request.CorrelationUuid,
            ApplicationInstanceUuid = request.ApplicationInstanceUuid,
            GatewayInstanceUuid = _instanceId,
            InternalOrigin = "eden",
            Dispatched = Timestamp.FromDateTimeOffset(clock.GetUtcNow()),
        };
        if (result is not null)
        {
            response.Payload = new Any
            {
                TypeUrl = request.Payload!.TypeUrl[..^"Request".Length] + "Response",
                Value = result.ToByteString(),
            };
        }
        return response;

        void ObserveFactionScores(MilitiaAdvantageState scores)
        {
            if (authenticatedAccount is long account)
            {
                _factionObservations.GetOrAdd(account, static _ => new())[scores.SystemId] = scores;
            }
        }
    }

    public IReadOnlyList<Notice> SovereigntyNotices(long accountId) => sovereigntyUpdates?.Notices(accountId) ?? [];

    public IReadOnlyList<Notice> DrainPendingNotices(long accountId)
    {
        List<Notice> notices = [];
        lock (_pendingNoticeGate)
        {
            if (_pendingNotices.TryGetValue(accountId, out var pending))
            {
                while (notices.Count < PendingNoticeBatchSize && pending.Notices.TryDequeue(out var item))
                {
                    pending.Bytes -= item.Bytes;
                    notices.Add(item.Notice);
                }
                if (pending.Notices.Count == 0)
                {
                    _pendingNotices.Remove(accountId);
                }
            }
        }
        if (notices.Count < PendingNoticeBatchSize)
        {
            notices.AddRange(noticeBridge?.Drain(accountId, PendingNoticeBatchSize - notices.Count) ?? []);
        }
        return notices;
    }

    public IDisposable RegisterNoticeStream(long accountId) => noticeBridge?.RegisterStream(accountId) ?? new EmptyNoticeRegistration();

    private sealed class EmptyNoticeRegistration : IDisposable
    {
        public void Dispose() { }
    }

    private void QueuePendingNotices(long accountId, IReadOnlyList<Notice> notices)
    {
        lock (_pendingNoticeGate)
        {
            foreach (var notice in notices)
            {
                int bytes = notice.CalculateSize();
                // Notices are transient. Clients can recover the current state through the normal goal reads.
                if (bytes > PendingNoticeByteLimit)
                {
                    continue;
                }
                if (!_pendingNotices.TryGetValue(accountId, out var pending))
                {
                    if (_pendingNotices.Count == PendingNoticeAccountLimit)
                    {
                        _pendingNotices.RemoveAt(0);
                    }
                    pending = new();
                    _pendingNotices.Add(accountId, pending);
                }
                while (pending.Notices.Count == PendingNoticeCapacity || pending.Bytes + bytes > PendingNoticeByteLimit)
                {
                    pending.Bytes -= pending.Notices.Dequeue().Bytes;
                }
                pending.Notices.Enqueue((notice, bytes));
                pending.Bytes += bytes;
            }
        }
    }

    public IReadOnlyList<Notice> ShipSkinNotices(long accountId, ShipSkinNoticeCursor cursor) =>
        shipSkins?.Notices(accountId, cursor) ?? [];

    public Notice? UserLicenseNotice(long accountId, UserLicenseNoticeCursor cursor) =>
        accountEntitlements is null ? null : UserLicenseRequests.Observe(accountId, cursor, accountEntitlements, clock);

    private long ReadPlex(long? authenticatedAccount) => authenticatedAccount is long account ? plexVault?.Balance(account) ?? 0 : 0;

    private static Plex.Currency PlexCurrency(long quantity) => new() { TotalInCents = quantity * PlexVaultRules.CentsPerPlex };

    public Notice? PlexBalanceNotice(long accountId, PlexVaultNoticeCursor cursor)
    {
        long next = ReadPlex(accountId);
        long previous = cursor.AccountId == accountId ? cursor.Balance : 0;
        cursor.AccountId = accountId;
        cursor.Balance = next;
        if (next == previous)
        {
            return null;
        }
        var now = clock.GetUtcNow();
        var dispatched = Timestamp.FromDateTimeOffset(now);
        return new()
        {
            Dispatched = dispatched,
            Uuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray(bigEndian: true)),
            InternalOrigin = "eden",
            Payload = Any.Pack(
                new PlexVault.BalanceChangedNotice
                {
                    Identifier = new() { Sequential = now.UtcDateTime.ToFileTimeUtc() },
                    Attributes = new()
                    {
                        Timestamp = dispatched,
                        AmountTransferred = PlexCurrency(next - previous),
                        ResultingBalance = PlexCurrency(next),
                    },
                }
            ),
        };
    }

    public IReadOnlyList<Notice> FactionActivityNotices(long accountId)
    {
        if (factionWarzones is null)
        {
            return [];
        }

        var now = clock.GetUtcNow();
        long time = now.UtcDateTime.ToFileTimeUtc();
        List<Notice> result = factionWarzones
            .AdvantageContributions(accountId, time)
            .Select(contribution => Wrap(FactionActivityRequests.Contribution(contribution)))
            .ToList();
        if (!_factionObservations.TryGetValue(accountId, out var systems))
        {
            return result;
        }
        foreach (var (system, before) in systems)
        {
            var current = factionWarzones.Advantage(system, time);
            if (current is not null && current != before && systems.TryUpdate(system, current, before))
            {
                result.Add(Wrap(FactionActivityRequests.Changed(current)));
            }
        }
        return result;

        Notice Wrap(IMessage message) =>
            new()
            {
                Dispatched = Timestamp.FromDateTimeOffset(now),
                Uuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
                InternalOrigin = "eden",
                Payload = Any.Pack(message),
            };
    }

    public void ForgetSovereigntyNotices(long accountId) => sovereigntyUpdates?.Forget(accountId);
}
