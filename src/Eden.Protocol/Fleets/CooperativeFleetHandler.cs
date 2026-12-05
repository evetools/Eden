using System.Globalization;
using Eden.Gameplay.Characters;
using Eden.Gameplay.Combat;
using Eden.Gameplay.Fleets;
using Eden.Gameplay.Flight;
using Eden.Gameplay.Mail;
using Eden.Infrastructure.Registration;
using Eden.Protocol.Characters;
using Eden.Protocol.PilotSessions;
using Eden.Protocol.Serialization;

namespace Eden.Protocol.Fleets;

[Injectable(InjectionType.Scoped)]
internal sealed partial class CooperativeFleetHandler(
    ICooperativeFleets fleets,
    ISystemObjects systems,
    IPilotSecurityStatus security,
    IPilotCapitalTravel? capital = null
) : ISelectedPilotCallHandler, IDisposable
{
    internal const string Prefix = "@fleet:";
    private readonly Guid _session = Guid.NewGuid();
    private long? _pilot;
    private FleetPilot? _presence;
    private const int MaximumDamageSenders = 100; // Pinned evefleet.MAX_DAMAGE_SENDERS.
    private FleetMembership? _watchingAs;
    private readonly Dictionary<long, FleetMembership> _watchlist = [];
    private readonly Dictionary<long, ShipHealth> _watchHealth = [];
    private int _watchSystem;
    private IReadOnlyList<CynosuralField> _sentCynos = [];
    private IReadOnlyList<JumpPortal> _sentPortals = [];
    public bool IsMonitoring => _pilot.HasValue;

    public void Advance(PilotCallContext context)
    {
        if (!context.Selected)
        {
            Dispose();
            return;
        }
        var pilot = context.Pilot;
        bool inTransit = IsInTransit(context);
        long? docked = pilot.Position is null && !inTransit ? pilot.DockedLocationId : null;
        _pilot = pilot.PilotId;
        if (
            _presence is not { } last
            || last.Id != pilot.PilotId
            || last.CorporationId != pilot.CorpId
            || last.AllianceId != pilot.Identity.AllianceId
            || last.ShipId != pilot.ShipId
            || last.ShipTypeId != pilot.ShipTypeId
            || last.SystemId != pilot.SystemId
            || last.Position != pilot.Position
            || last.InTransit != inTransit
            || last.DockedLocationId != docked
        )
        {
            _presence = new(
                pilot.PilotId,
                pilot.CorpId,
                pilot.ShipId,
                pilot.ShipTypeId,
                pilot.SystemId,
                pilot.Position,
                inTransit,
                pilot.Identity.AllianceId,
                DockedLocationId: docked
            );
            fleets.Update(_session, _presence);
        }
        var identity = fleets.Identity(pilot.PilotId);
        if (pilot.Identity.Fleet != identity)
        {
            context.Flight.UpdateFleet(identity);
            context.ReleaseFleetReferences(identity?.FleetId);
        }
        AdvanceWatchlist(context);
        foreach (var delivery in fleets.Drain(pilot.PilotId))
        {
            var value = delivery.Event;
            // A post-departure overflow replaces the original leave event with a resync under no fleet ID.
            bool departed =
                identity is null
                && (
                    value is FleetEvent.Left { PilotId: var leaving } && leaving == pilot.PilotId
                    || value is FleetEvent.Disbanded closed && closed.PilotIds.Contains(pilot.PilotId)
                    || value is FleetEvent.Resync { Member: null } && pilot.Identity.Fleet is not null
                );
            if (
                value
                    is not (
                        FleetEvent.Invitation
                        or FleetEvent.StandingChanged
                        or FleetEvent.JoinRequestRejected
                        or FleetEvent.AdvertInvalidated
                    )
                && delivery.FleetId != identity?.FleetId
                && !departed
            )
            {
                continue;
            }
            switch (value)
            {
                case FleetEvent.Invitation invite:
                    if (invite.AutoAccept && fleets.Identity(pilot.PilotId) is { } id && id.FleetId == invite.FleetId)
                    {
                        // Re-join invite for a relogging pilot: send OnFleetInvite so the client's
                        // AcceptInvite path re-seats fleetSvc.fleet.
                        context.Notifications.Add(new FleetInviteNotification(invite.FleetId, invite.InviterId, invite.AutoAccept));
                    }
                    else if (identity is null && fleets.CanBind(pilot.PilotId, invite.FleetId))
                    {
                        context.Notifications.Add(new FleetInviteNotification(invite.FleetId, invite.InviterId, invite.AutoAccept));
                    }
                    break;
                case FleetEvent.InvitationRejected rejected:
                    context.Notifications.Add(new FleetInvitationRejectedNotification(rejected.PilotId, rejected.Reason));
                    break;
                case FleetEvent.Joined joined:
                    context.Notifications.Add(new FleetJoinNotification(delivery.FleetId, joined.Member));
                    if (joined.Member.Pilot.Id == pilot.PilotId)
                    {
                        _sentTags = null;
                    }
                    break;
                case FleetEvent.Left left:
                    context.Notifications.Add(new FleetLeaveNotification(left.PilotId));
                    break;
                case FleetEvent.Disbanded disbanded:
                    context.Notifications.Add(new FleetDisbandedNotification(disbanded.PilotIds));
                    break;
                case FleetEvent.Changed changed when identity is not null:
                    context.Notifications.Add(
                        new FleetMemberNotification(identity.FleetId, changed.Before, changed.After, changed.OnlyMember)
                    );
                    break;
                case FleetEvent.MembersMoved moved:
                    foreach (var change in moved.Changes)
                    {
                        context.Notifications.Add(
                            new FleetMemberNotification(delivery.FleetId, change.Before, change.After, change.OnlyMember)
                        );
                    }
                    break;
                case FleetEvent.MoveFailed failed:
                    context.Notifications.Add(new FleetMoveFailedNotification(failed.PilotId));
                    break;
                case FleetEvent.Hierarchy hierarchy when identity is not null:
                    context.Notifications.Add(new FleetHierarchyNotification(hierarchy));
                    break;
                case FleetEvent.Options options when identity is not null:
                    context.Notifications.Add(new FleetOptionsNotification(options.Before, options.After));
                    break;
                case FleetEvent.Registration registration:
                    context.Notifications.Add(
                        new FleetRegistrationNotification(
                            registration.Before,
                            registration.After,
                            registration.FreeMove,
                            registration.AutoJoinSquadId
                        )
                    );
                    break;
                case FleetEvent.AdvertInvalidated:
                    context.Notifications.Add(new FleetAdvertInvalidatedNotification());
                    break;
                case FleetEvent.JoinRequest request:
                    context.Notifications.Add(new FleetJoinRequestNotification(request.Pilot));
                    break;
                case FleetEvent.JoinRequestRejected rejected:
                    context.Notifications.Add(new FleetJoinRequestRejectedNotification(rejected.ReviewerId));
                    break;
                case FleetEvent.JoinRequestsChanged changed:
                    context.Notifications.Add(new FleetJoinRequestsChangedNotification(changed.Requests));
                    break;
                case FleetEvent.Motd motd when identity is not null:
                    context.Notifications.Add(new FleetMotdNotification(motd.Text));
                    break;
                case FleetEvent.Broadcast broadcast when identity is not null:
                    context.Notifications.Add(new FleetBroadcastNotification(broadcast.Value));
                    break;
                case FleetEvent.Warp warp:
                    if (context.Flight.CanTarget && fleets.CanExecuteWarp(pilot.PilotId, warp.Order))
                    {
                        var order = warp.Order;
                        context.Flight.Execute(
                            order.Point is { } point
                                ? new FlightCommand.WarpToPoint(order.TargetId, point, order.Range)
                                {
                                    FormationLanding = order.FormationLanding,
                                    LandingObstacles = order.LandingObstacles,
                                }
                                : new FlightCommand.WarpTo(order.TargetId, order.Range)
                        );
                    }
                    break;
                case FleetEvent.Regroup regroup:
                    if (context.Flight.CanTarget && fleets.CanExecuteRegroup(pilot.PilotId, regroup.Order))
                    {
                        context.Flight.Execute(new FlightCommand.Follow(regroup.Order.CommanderShipId, 0, false));
                    }
                    break;
                case FleetEvent.StandingChanged standing:
                    context.Notifications.Add(new NpcStandingSet(standing.SourceId, pilot.PilotId, standing.Value));
                    break;
                case FleetEvent.Resync resync:
                    _sentTags = null;
                    context.Notifications.Add(
                        resync.Member is null ? new FleetLeaveNotification(pilot.PilotId) : new FleetJoinNotification(delivery.FleetId, resync.Member)
                    );
                    break;
            }
        }
        AdvanceTags(context);
        AdvanceCynos(context);
        AdvancePortals(context);
    }

    private void AdvanceCynos(PilotCallContext context)
    {
        var current = capital?.FleetFields(context.Pilot.PilotId) ?? [];
        foreach (var removed in _sentCynos.ExceptBy(current.Select(field => field.Beacon.Id), field => field.Beacon.Id))
        {
            context.Notifications.Add(FleetBeacon(removed, false));
        }
        foreach (var added in current.ExceptBy(_sentCynos.Select(field => field.Beacon.Id), field => field.Beacon.Id))
        {
            context.Notifications.Add(FleetBeacon(added, true));
        }
        _sentCynos = current;
    }

    private static FleetNotification FleetBeacon(CynosuralField field, bool active) =>
        field.DeployableId is long id ? new FleetDeployableBeaconChanged(id, field, active) : new FleetModuleBeaconChanged(field, active);

    private void AdvancePortals(PilotCallContext context)
    {
        var current = capital?.FleetPortals(context.Pilot.PilotId) ?? [];
        foreach (var removed in _sentPortals.Except(current))
        {
            context.Notifications.Add(new FleetPortalChanged(removed, false));
        }
        foreach (var added in current.Except(_sentPortals))
        {
            context.Notifications.Add(new FleetPortalChanged(added, true));
        }
        _sentPortals = current;
    }

    private static bool IsInTransit(PilotCallContext context) => context.Flight.InWarp || context.Flight.Translocating;

    private void UpdateWatchlist(long actor, long fleet, string method, object?[] args)
    {
        IEnumerable<long> members = (method, args) switch
        {
            ("RegisterForDamageUpdates", [var current]) => WatchlistMembers(current),
            ("AddToWatchlist", [List<object?> added, var current]) => WatchlistMembers(current).Concat(WatchlistMembers(added)),
            ("RemoveFromWatchlist", [long removed, var current]) => WatchlistMembers(current).Where(id => id != removed),
            _ => throw new InvalidDataException("Invalid fleet watchlist request."),
        };
        var selection = members.Where(id => id != actor).Distinct().ToArray();
        if (selection.Length > MaximumDamageSenders)
        {
            throw new InvalidDataException($"Watch up to {MaximumDamageSenders} fleet members.");
        }
        _watchingAs = fleets.JoinMembership(actor);
        _watchlist.Clear();
        foreach (long id in selection)
        {
            if (fleets.JoinMembership(id) is { FleetId: var memberFleet } membership && memberFleet == fleet)
            {
                _watchlist[id] = membership;
            }
        }
        foreach (long id in _watchHealth.Keys.Where(id => !_watchlist.ContainsKey(id)).ToArray())
        {
            _watchHealth.Remove(id);
        }
    }

    private static IEnumerable<long> WatchlistMembers(object? value) =>
        value switch
        {
            null => [],
            HashSet<long> set when set.Count <= MaximumDamageSenders => set,
            List<object?> list when list.Count <= MaximumDamageSenders && list.All(id => id is long) => list.Cast<long>(),
            _ => throw new InvalidDataException("Choose valid fleet watchlist members."),
        };

    private void AdvanceWatchlist(PilotCallContext context)
    {
        if (_watchlist.Count == 0)
        {
            return;
        }
        if (_watchingAs != fleets.JoinMembership(context.Pilot.PilotId))
        {
            _watchingAs = null;
            _watchlist.Clear();
            _watchHealth.Clear();
            return;
        }
        if (!context.Flight.CanTarget || _watchSystem != context.Pilot.SystemId)
        {
            _watchHealth.Clear();
            _watchSystem = context.Pilot.SystemId;
        }
        if (!context.Flight.CanTarget)
        {
            return;
        }
        var visible = context.Flight.VisiblePeers;
        foreach (var watched in _watchlist)
        {
            var peer = visible.FirstOrDefault(ship => ship.Pilot.PilotId == watched.Key);
            if (
                peer is not { Warp: null, DepartureGate: null, Arriving: false, Health: { } health }
                || fleets.JoinMembership(watched.Key) != watched.Value
            )
            {
                _watchHealth.Remove(watched.Key);
                continue;
            }
            if (_watchHealth.GetValueOrDefault(watched.Key) != health)
            {
                _watchHealth[watched.Key] = health;
                context.Flight.NotifyFleetHealth(health);
            }
        }
    }

    public void Dispose()
    {
        fleets.Update(_session, null);
        _pilot = null;
        _presence = null;
        _watchingAs = null;
        _watchlist.Clear();
        _watchHealth.Clear();
        _sentTags = null;
        _sentCynos = [];
        _sentPortals = [];
        _tagFleet = null;
    }

    public void CancelMovementOrders(long actor) => fleets.CancelMovementOrders(actor);

    public FlightCommand MemberWarp(PilotCallContext context, FlightCommand.WarpToFleetMember request)
    {
        Advance(context);
        var identity = fleets.Identity(context.Pilot.PilotId) ?? throw new InvalidDataException("Join a fleet before warping to a member.");
        var member = fleets.Read(context.Pilot.PilotId, identity.FleetId).Members.SingleOrDefault(m => m.Pilot.Id == request.PilotId);
        if (member is null || member.Pilot.SystemId != context.Pilot.SystemId || member.Pilot.Position is not { } position)
        {
            throw new InvalidDataException("Choose a fleet member in space in your current system.");
        }
        return new FlightCommand.WarpToPoint(-request.PilotId, position, request.Range);
    }

    public PilotCallResult Locations(PilotCallContext context, object?[] args, Dictionary<string, object?>? keywords)
    {
        Advance(context);
        try
        {
            if (args.Length != 0 || keywords is { Count: > 0 } || context.Pilot.Position is null)
            {
                throw new InvalidDataException("Request fleet locations in space without extra arguments.");
            }
            var identity =
                fleets.Identity(context.Pilot.PilotId) ?? throw new InvalidDataException("Join a fleet before reading locations.");
            return new FleetLocationsReply(
                fleets
                    .Read(context.Pilot.PilotId, identity.FleetId)
                    .Members.Where(m => m.Pilot.SystemId == context.Pilot.SystemId && m.Pilot.Position is not null)
                    .ToArray()
            );
        }
        catch (InvalidDataException error)
        {
            return new PilotCallResult.Failure(error.Message);
        }
    }

    private PilotCallResult Regroup(PilotCallContext context, object?[] args, Dictionary<string, object?>? keywords)
    {
        if (args.Length != 0 || keywords is { Count: > 0 } || !context.Flight.CanTarget)
        {
            return new PilotCallResult.Failure("Issue fleet regroup in space without arguments.");
        }
        Advance(context);
        long actor = context.Pilot.PilotId;
        if (fleets.Identity(actor) is not { } identity)
        {
            return new PilotCallResult.Failure("Join a fleet before commanding fleet regroup.");
        }
        try
        {
            fleets.Regroup(actor, identity.FleetId);
            return PilotCallResult.None;
        }
        catch (InvalidDataException error)
        {
            return new PilotCallResult.Failure(error.Message);
        }
    }

    public PilotCallResult Warp(PilotCallContext context, FlightCommand command, object? formation = null)
    {
        Advance(context);
        try
        {
            var settings = FleetFormationWire.Read(formation);
            var identity =
                fleets.Identity(context.Pilot.PilotId) ?? throw new InvalidDataException("Join a fleet before commanding fleet warp.");
            var member = fleets.Read(context.Pilot.PilotId, identity.FleetId).Members.Single(m => m.Pilot.Id == context.Pilot.PilotId);
            if (member.Placement.Role == FleetRole.Member || !context.Flight.CanTarget)
            {
                throw new InvalidDataException("A commander ready to warp must issue fleet warp.");
            }
            var (target, range, point) = command switch
            {
                FlightCommand.WarpTo warp => (warp.TargetId, warp.Range, (SpacePosition?)null),
                FlightCommand.WarpToPoint warp => (warp.OrderId, warp.Range, (SpacePosition?)warp.Position),
                _ => throw new InvalidDataException("This fleet movement is unsupported."),
            };
            if (
                !double.IsFinite(range)
                || range is < 0 or > FleetRules.MaximumWarpRange
                || point is null && !systems.Load(context.Pilot.SystemId).Any(o => o.Id == target)
            )
            {
                throw new InvalidDataException("Choose a known warp destination in this system and a valid distance.");
            }
            if (settings is not null)
            {
                fleets.ValidateWarpFormation(context.Pilot.PilotId, settings);
            }
            var result = context.Flight.Execute(command, false, out var destination);
            if (result is PilotCallResult.Success && (settings is null || destination is not null))
            {
                fleets.Warp(
                    context.Pilot.PilotId,
                    identity.FleetId,
                    target,
                    range,
                    point,
                    settings is null ? null : new(settings, destination),
                    (command as FlightCommand.WarpToPoint)?.LandingObstacles
                );
            }
            return result;
        }
        catch (InvalidDataException error)
        {
            return new PilotCallResult.Failure(error.Message);
        }
    }

    public PilotCallResult Call(
        PilotCallContext context,
        string service,
        string method,
        object?[] args,
        Dictionary<string, object?>? keywords = null
    )
    {
        if (service == "beyonce" && method == "CmdFleetTagTarget")
        {
            return TagTarget(context, args, keywords);
        }
        if (service == "beyonce" && method == "CmdFleetRegroup")
        {
            return Regroup(context, args, keywords);
        }
        bool bound = service.StartsWith(Prefix, StringComparison.Ordinal);
        if (!bound && service is not ("fleetObjectHandler" or "fleetMgr" or "fleetProxy"))
        {
            return PilotCallResult.Unsupported;
        }
        Advance(context);
        long actor = context.Pilot.PilotId;
        try
        {
            if (service == "fleetProxy")
            {
                if (keywords is { Count: > 0 })
                {
                    throw new InvalidDataException("Unexpected fleet advert arguments.");
                }
                return AdvertCall(context, method, args);
            }
            if (service == "fleetObjectHandler" && method == "CreateFleet" && args.Length == 0 && keywords is not { Count: > 0 })
            {
                var created = fleets.Create(actor);
                context.Notifications.RemoveAll(n => n is FleetNotification);
                return context.Reference($"{Prefix}{created.Id}", PilotBindingLifetime.Pilot);
            }
            if (service == "fleetObjectHandler" && method is "MachoResolveObject" or "MachoBindObject")
            {
                if (
                    keywords is { Count: > 0 }
                    || args.Length != (method == "MachoBindObject" ? 2 : 1)
                    || args[0] is not long fleetId
                    || !fleets.CanBind(actor, fleetId)
                )
                {
                    throw new InvalidDataException("Bind your fleet or a current invitation.");
                }
                if (method == "MachoResolveObject")
                {
                    return PilotLogin.NodeId;
                }
                string name = $"{Prefix}{fleetId}";
                PilotCallResult result = PilotCallResult.None;
                if (args[1] is object?[] { Length: 2 or 3 } first && first[1] is object?[] innerArgs)
                {
                    result = Call(
                        context,
                        name,
                        BlueMarshal.Text(first[0]),
                        innerArgs,
                        first.ElementAtOrDefault(2) as Dictionary<string, object?>
                    );
                }
                else if (args[1] is not null)
                {
                    throw new InvalidDataException("Invalid first fleet call.");
                }
                return result is PilotCallResult.Success success
                    ? new BoundPilotReply(context.Reference(name, PilotBindingLifetime.Pilot), success.Reply)
                    : result;
            }
            long id;
            if (bound)
            {
                if (!long.TryParse(service.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out id) || id <= 0)
                {
                    throw new InvalidDataException("Invalid fleet reference.");
                }
            }
            else
            {
                id = fleets.Identity(actor)?.FleetId ?? throw new InvalidDataException("Join a fleet before using fleet services.");
            }
            if (!fleets.CanBind(actor, id))
            {
                throw new InvalidDataException("This fleet reference is no longer accessible.");
            }
            if (
                bound
                && method == "AcceptInvite"
                && args is [var invitedShip]
                && (invitedShip is null || Equals(invitedShip, (long)context.Pilot.ShipTypeId))
                && keywords is not { Count: > 0 }
            )
            {
                fleets.Accept(actor, id);
                context.Notifications.RemoveAll(n => n is FleetNotification);
                return PilotCallResult.None;
            }
            if (bound && method == "RejectInvite" && (args.Length == 0 || args is [bool]) && keywords is not { Count: > 0 })
            {
                fleets.Reject(actor, id, args is [true]);
                return PilotCallResult.None;
            }
            var fleet = fleets.Read(actor, id);
            if (bound && method == "Init")
            {
                return InitializeFleet(context, id, args, keywords);
            }
            if (bound && method == "Invite")
            {
                return Invite(actor, id, args, keywords);
            }
            if (bound && method == "MassInvite")
            {
                return MassInvite(actor, id, args, keywords);
            }
            if (keywords is { Count: > 0 })
            {
                throw new InvalidDataException("Unexpected fleet arguments.");
            }
            if (service == "fleetMgr")
            {
                if (method == "ForceLeaveFleet" && args.Length == 0)
                {
                    fleets.Leave(actor, id);
                    return PilotCallResult.None;
                }
                if (method is "BroadcastToSystem" or "BroadcastToBubble")
                {
                    SendBroadcast(actor, id, args, method == "BroadcastToSystem" ? FleetBroadcastRange.System : FleetBroadcastRange.Bubble);
                    return PilotCallResult.None;
                }
                if (method is "RegisterForDamageUpdates" or "AddToWatchlist" or "RemoveFromWatchlist")
                {
                    UpdateWatchlist(actor, id, method, args);
                    AdvanceWatchlist(context);
                    return true;
                }
                throw new InvalidDataException("This fleet manager operation is not supported.");
            }
            if (!bound)
            {
                throw new InvalidDataException("Use a bound fleet reference.");
            }
            switch (method, args)
            {
                case ("GetFleetID", []):
                    return id;
                case ("GetInitState", []):
                    return new FleetInitReply(fleet);
                case ("GetWings", []):
                    return new FleetWingsReply(fleet.Wings);
                case ("GetMembers", []):
                    return new BlueMap<long, FleetMemberReply>(fleet.Members.ToDictionary(m => m.Pilot.Id, m => new FleetMemberReply(m, id)));
                case ("GetFleetComposition", []):
                    return new BlueList<FleetCompositionReply>(
                        fleets.Composition(actor, id).Select(row => new FleetCompositionReply(row)).ToArray()
                    );
                case ("GetOptions", []):
                    return new FleetOptionsReply(fleet.Options);
                case ("GetFleetMaxSize", []):
                    return fleet.MaximumSize;
                case ("SetFleetMaxSize", [long size]) when size is >= 1 and <= FleetRules.MaximumMembers:
                    return fleets.SetMaximumSize(actor, id, (int)size);
                case ("SetAutoJoinSquadID", [null or long]):
                    fleets.SetAutoJoinSquad(actor, id, args[0] as long?);
                    return true;
                case ("GetJoinRequests", []):
                    return new FleetJoinRequestsReply(fleets.JoinRequests(actor, id));
                case ("RejectJoinRequest", [long applicant]):
                    fleets.RejectApplication(actor, id, applicant);
                    return PilotCallResult.None;
                case ("GetMotd", []):
                    return fleet.Motd;
                case ("LoadFleetSetup", [var setupName]):
                    ApplyFleetSetup(context, id, BlueRead.Text(setupName));
                    return true;
                case ("UpdateMemberInfo", [var ship]) when ship is null || Equals(ship, (long)context.Pilot.ShipTypeId):
                    return PilotCallResult.None;
                case ("Reconnect", []):
                    return true;
                case ("FinishMove", []):
                    return PilotCallResult.None;
                case ("MoveMember", [long target, var wing, var squad, long role]):
                    fleets.Move(actor, id, target, Placement(wing, squad, role));
                    return false;
                case ("MassMoveMembers", [List<object?> targets, var wing, var squad, long role])
                    when targets.Count <= FleetRules.MaximumMembers:
                    return new BlueList<long>(fleets.MoveMany(actor, id, BlueRead.PositiveIds(targets), Placement(wing, squad, role)));
                case ("MakeLeader", [long target]):
                    fleets.MakeBoss(actor, id, target);
                    return PilotCallResult.None;
                case ("KickMember", [long target]):
                    fleets.Kick(actor, id, target);
                    return PilotCallResult.None;
                case ("LeaveFleet", []):
                    fleets.Leave(actor, id);
                    return PilotCallResult.None;
                case ("DisbandFleet", []):
                    fleets.Disband(actor, id);
                    return PilotCallResult.None;
                case ("CreateWing", []):
                    return fleets.CreateWing(actor, id);
                case ("CreateSquad", [long wing]):
                    return fleets.CreateSquad(actor, id, wing);
                case ("DeleteWing" or "DeleteSquad", [long group]):
                    fleets.ChangeGroup(actor, id, group, method == "DeleteSquad", null);
                    return PilotCallResult.None;
                case ("ChangeWingName" or "ChangeSquadName", [long group, var text]) when text is string or byte[]:
                    fleets.ChangeGroup(actor, id, group, method == "ChangeSquadName", BlueMarshal.Text(text));
                    return PilotCallResult.None;
                case ("SetOptions", [var options]):
                    var fields = options is BlueInstance instance ? BlueRead.Fields(instance.State) : BlueRead.Fields(options);
                    if (
                        fields.Keys.Any(k => k is not ("isFreeMove" or "isRegistered" or "autoJoinSquadID"))
                        || fields.GetValueOrDefault("isRegistered") is { } registered && !Equals(registered, fleet.Registered)
                        || fields.TryGetValue("autoJoinSquadID", out var autoJoin) && !Equals(autoJoin, fleet.AutoJoinSquadId)
                        || fields.GetValueOrDefault("isFreeMove") is not bool enabled
                    )
                    {
                        throw new InvalidDataException("Only the free-move option can be changed.");
                    }
                    fleets.SetFreeMove(actor, id, enabled);
                    return PilotCallResult.None;
                case ("SetMotdEx", [var motdText]) when motdText is string or byte[]:
                    fleets.SetMotd(actor, id, BlueMarshal.Text(motdText));
                    return PilotCallResult.None;
                case ("SetTakesFleetWarp", [bool takesWarp]):
                    fleets.SetTakesWarp(actor, id, takesWarp);
                    return PilotCallResult.None;
                case ("SetAcceptsConduitJumpsValue", [bool acceptsConduit]):
                    fleets.SetAcceptsConduitJumps(actor, id, acceptsConduit);
                    return PilotCallResult.None;
                case ("SetAcceptsRegroupValue", [bool acceptsRegroup]):
                    fleets.SetAcceptsRegroup(actor, id, acceptsRegroup);
                    return PilotCallResult.None;
                case ("SendBroadcast", _):
                    SendBroadcast(actor, id, args, FleetBroadcastRange.Universe);
                    return PilotCallResult.None;
                default:
                    throw new InvalidDataException("Invalid or unsupported fleet request.");
            }
        }
        catch (InvalidDataException error)
        {
            return new PilotCallResult.Failure(error.Message);
        }
    }

    private PilotCallResult Invite(long actor, long fleet, object?[] args, Dictionary<string, object?>? keywords)
    {
        if (
            args is not [long and > 0 and var target, var wing, var squad, var role]
            || role is not (null or long)
            || keywords?.Keys.Any(key => key != "approvedCost") == true
        )
        {
            throw new InvalidDataException("Invalid fleet invitation.");
        }
        long approval = ContactCostWire.Approval(keywords?.GetValueOrDefault("approvedCost"), MailContactRules.MaximumCostIsk);
        // The default invite menu and dropping a pilot into My Fleet send None for the member role.
        var placement = Placement(wing, squad, role as long? ?? (long)FleetRole.Member);
        try
        {
            fleets.InviteWithContactPolicy(actor, fleet, target, placement, approval);
            return PilotCallResult.None;
        }
        catch (MailContactCostApprovalRequired quote)
        {
            return ContactCostWire.Requote(quote.CostIsk);
        }
    }

    private PilotCallResult MassInvite(long actor, long fleet, object?[] args, Dictionary<string, object?>? keywords)
    {
        if (
            args is not [List<object?> targets, var wing, var squad, var role]
            || targets.Count is < 1 or > FleetRules.MaximumMembers
            || role is not (null or long)
            || keywords?.Keys.Any(key => key != "approvedCost") == true
        )
        {
            throw new InvalidDataException("Invalid fleet group invitation.");
        }
        long approval = ContactCostWire.Approval(
            keywords?.GetValueOrDefault("approvedCost"),
            MailContactRules.MaximumCostIsk * FleetRules.MaximumMembers
        );
        var placement = Placement(wing, squad, role as long? ?? (long)FleetRole.Member);
        try
        {
            var result = fleets.InviteMany(actor, fleet, BlueRead.PositiveIds(targets), placement, approval);
            if (result.Rejected.Count == 0)
            {
                return new BlueList<long>(result.Invited);
            }
            string error = result.Rejected.Values.Distinct().Take(2).ToArray() switch
            {
                [FleetInviteRejection.AlreadyInFleet] => "FleetErrorMany",
                [FleetInviteRejection.NotAllowed] => "FleetNotAllowedMany",
                [FleetInviteRejection.NoPosition] => "FleetNoPositionFoundMany",
                [FleetInviteRejection.FleetFull] => "FleetTooManyMembersMany",
                _ => "FleetInviteMultipleErrors",
            };
            return new PilotCallResult.NamedFailure(error, new FleetInviteFailureValues(result.Rejected.Keys.ToArray()));
        }
        catch (MailContactCostApprovalRequired quote)
        {
            return ContactCostWire.RequoteMany(quote.Charges);
        }
    }

    private static FleetPlacement Placement(object? wing, object? squad, long role)
    {
        if (wing is not (null or long) || squad is not (null or long) || role is < (long)FleetRole.Commander or > (long)FleetRole.Member)
        {
            throw new InvalidDataException("Choose a valid fleet command position.");
        }
        return new(wing as long? ?? FleetRules.NoGroup, squad as long? ?? FleetRules.NoGroup, (FleetRole)role);
    }

    private void SendBroadcast(long actor, long fleet, object?[] args, FleetBroadcastRange range)
    {
        if (
            args is not [var name, long direction, var item, var type]
            || name is not (string or byte[])
            || !Enum.TryParse<FleetBroadcastKind>(BlueMarshal.Text(name), out var kind)
            || !Enum.IsDefined(kind)
            || kind.ToString() != BlueMarshal.Text(name)
            || direction is < (long)FleetBroadcastScope.Down or > (long)FleetBroadcastScope.All
            || item is not (null or long)
            || type is not (null or long)
            || type is long typeId && typeId is <= 0 or > int.MaxValue
        )
        {
            throw new InvalidDataException("Invalid fleet broadcast.");
        }
        if (
            kind == FleetBroadcastKind.JumpBeacon
            && (
                range != FleetBroadcastRange.Universe
                || capital
                    ?.FleetFields(actor)
                    .Any(field =>
                        field.PilotId == actor
                        && field.FleetId == fleet
                        && item is long id
                        && field.Beacon.Id == id
                        && type is long beaconType
                        && field.Beacon.TypeId == beaconType
                    ) != true
            )
        )
        {
            throw new InvalidDataException("Broadcast only your active fleet cynosural field.");
        }
        fleets.Broadcast(actor, fleet, kind, (FleetBroadcastScope)direction, range, item as long?, type is long t ? (int)t : null);
    }
}
