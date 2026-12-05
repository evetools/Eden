namespace Eden.Gameplay.Fleets;

public sealed record FleetStateCapture(long NextId, IReadOnlyList<FleetCapture> Fleets, IReadOnlyList<FleetInvitation> Invitations);

public sealed record FleetCapture(
    long Id,
    IReadOnlyList<FleetMemberCapture> Members,
    IReadOnlyList<FleetWing> Wings,
    bool FreeMove,
    int MaximumSize,
    FleetPlacement? AutoJoinPlacement,
    string Motd,
    FleetAdvertSettings? Advert,
    long AdvertCreatedAt,
    long AdvertUpdatedAt,
    IReadOnlyList<FleetPilot> JoinRequests
);

public sealed record FleetMemberCapture(FleetMember Member, long? DisconnectedUntil);

public sealed partial class FleetWorld
{
    private readonly Dictionary<long, long> _disconnected = [];
    private readonly SortedSet<(long Until, long Pilot)> _disconnectDeadlines = [];
    private FleetStateCapture? _captured;

    public long PersistentRevision { get; private set; }

    private void MarkPersistentChange()
    {
        PersistentRevision++;
        _captured = null;
    }

    private static FleetPilot WithoutPresence(FleetPilot pilot) =>
        pilot with
        {
            Position = null,
            DockedLocationId = null,
            ShipId = 0,
            ShipTypeId = 0,
            InTransit = true,
        };

    private void Disconnect(long actor, long now)
    {
        if (Identity(actor) is not { } identity)
        {
            return;
        }
        var fleet = _fleets[identity.FleetId];
        var member = fleet.Members[actor];
        fleet.Members[actor] = member with { Pilot = WithoutPresence(member.Pilot) };
        fleet.OnlineMembers--;
        _memberships.Remove(actor);
        long until = checked(now + FleetRules.ReconnectGrace.Ticks);
        _disconnected.Add(actor, until);
        _disconnectDeadlines.Add((until, actor));
        MarkPersistentChange();
    }

    private void ResumeMembership(Fleet fleet, long actor, long now)
    {
        ClearDisconnect(actor);
        var membership = new FleetMembership(fleet.Id, checked(++_membershipVersion));
        _memberships.Add(actor, membership);
        ActivateFleet(fleet, now);
        MarkPersistentChange();
        _events[actor].Clear();
        // Notify every fleet member (including the returning pilot) that membership resumed.
        // A returning pilot must be visible to the rest of the fleet after a relog, matching
        // the publish behavior used when a pilot first joins.
        Publish(fleet, new FleetEvent.Joined(fleet.Members[actor]));
    }

    /// <summary>
    /// Offers a relogging pilot a re-join invitation with auto-accept, so the client's
    /// AcceptInvite path re-binds @fleet:<id> (reseating fleetSvc.fleet). Returns false when
    /// there is no other fleet member who can act as inviter (single-member fleet).
    /// </summary>
    private bool OfferRejoinInvitation(Fleet fleet, long actor, FleetPlacement placement, long now)
    {
        // Prefer the boss as inviter (they can place anyone), then any commander+.
        // The relogging pilot may invite themselves if they are the boss.
        long inviterId = fleet.Members.Values
            .Where(m => m.Placement.Role >= FleetRole.SquadCommander)
            .OrderByDescending(m => (m.Job & FleetRules.BossJob) != 0)
            .ThenBy(m => m.Pilot.Id)
            .Select(m => m.Pilot.Id)
            .FirstOrDefault();

        if (inviterId == 0)
        {
            return false;
        }

        long expires = checked(now + FleetRules.InvitationLifetime.Ticks);
        SetInvitation(fleet, inviterId, actor, placement, expires, fromAdvert: false, autoAccept: true);
        return true;
    }

    private void ActivateFleet(Fleet fleet, long now)
    {
        if (fleet.OnlineMembers++ != 0)
        {
            return;
        }
        foreach (long id in fleet.Members.Keys)
        {
            if (_disconnected.TryGetValue(id, out long until))
            {
                _disconnectDeadlines.Add((until, id));
            }
        }
        ExpireDisconnects(now);
    }

    private void ClearDisconnect(long actor)
    {
        if (_disconnected.Remove(actor, out long until))
        {
            _disconnectDeadlines.Remove((until, actor));
        }
    }

    public void ExpireDisconnects(long now)
    {
        while (_disconnectDeadlines.Count != 0)
        {
            var expired = _disconnectDeadlines.Min;
            if (expired.Until > now)
            {
                return;
            }
            _disconnectDeadlines.Remove(expired);
            if (Identity(expired.Pilot) is { } identity && _fleets[identity.FleetId] is { OnlineMembers: > 0 } fleet)
            {
                RemoveMember(fleet, expired.Pilot);
            }
        }
    }

    public FleetStateCapture? CapturePersistentState()
    {
        if (_captured is not null)
        {
            return _captured;
        }
        if (PersistentRevision == 0)
        {
            return null;
        }
        return _captured = new(_nextId, _fleets.Values.OrderBy(fleet => fleet.Id).Select(CaptureFleet).ToArray(), CaptureInvitations());
    }

    private FleetCapture CaptureFleet(Fleet fleet) =>
        new(
            fleet.Id,
            fleet
                .Members.Values.OrderBy(member => member.Pilot.Id)
                .Select(member => new FleetMemberCapture(
                    member with
                    {
                        Pilot = WithoutPresence(member.Pilot),
                    },
                    _disconnected.TryGetValue(member.Pilot.Id, out long until) ? until : null
                ))
                .ToArray(),
            fleet.Wings.Values.OrderBy(wing => wing.Id).ToArray(),
            fleet.FreeMove,
            fleet.MaximumSize,
            fleet.AutoJoinPlacement,
            fleet.Motd,
            fleet.Advert,
            fleet.AdvertCreatedAt,
            fleet.AdvertUpdatedAt,
            fleet.JoinRequests.Values.Select(WithoutPresence).OrderBy(pilot => pilot.Id).ToArray()
        );

    public void RestorePersistentState(FleetStateCapture capture, long now)
    {
        _nextId = capture.NextId;
        _captured = capture;
        foreach (var saved in capture.Fleets)
        {
            var fleet = new Fleet(saved.Id)
            {
                FreeMove = saved.FreeMove,
                MaximumSize = saved.MaximumSize,
                AutoJoinPlacement = saved.AutoJoinPlacement,
                Motd = saved.Motd,
                Advert = saved.Advert,
                AdvertCreatedAt = saved.AdvertCreatedAt,
                AdvertUpdatedAt = saved.AdvertUpdatedAt,
            };
            foreach (var wing in saved.Wings)
            {
                fleet.Wings.Add(wing.Id, wing);
            }
            foreach (var entry in saved.Members)
            {
                var member = entry.Member;
                long id = member.Pilot.Id;
                fleet.Members.Add(id, member);
                SaveIdentity(fleet, member);
                _joinMemberships.Add(id, new(fleet.Id, checked(++_membershipVersion)));
                _disconnected.Add(id, entry.DisconnectedUntil ?? checked(now + FleetRules.ReconnectGrace.Ticks));
            }
            foreach (var applicant in saved.JoinRequests)
            {
                fleet.JoinRequests.Add(applicant.Id, applicant);
            }
            _fleets.Add(fleet.Id, fleet);
        }
        RestoreInvitations(capture.Invitations);
    }
}
