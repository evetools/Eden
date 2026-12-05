namespace Eden.Gameplay.Fleets;

public sealed record FleetInvitation(long TargetId, long FleetId, long InviterId, FleetPlacement Placement, long ExpiresAt, bool FromAdvert)
{
    public bool AutoAccept { get; init; }
}

public sealed partial class FleetWorld
{
    private readonly Dictionary<long, FleetInvitation> _invitations = [];
    private readonly HashSet<long> _promptedInvitations = [];
    private long _nextInvitationExpiry = long.MaxValue;

    private FleetInvitation? CurrentInvitation(long target, long now) =>
        _invitations.TryGetValue(target, out var invitation)
        && invitation.ExpiresAt > now
        && _fleets.TryGetValue(invitation.FleetId, out var fleet)
        && fleet.Members.ContainsKey(invitation.InviterId)
            ? invitation
            : null;

    private bool IsPendingInvitation(long fleetId, long actor, long target, FleetPlacement placement, long now) =>
        CurrentInvitation(target, now) is { } pending
        && pending.FleetId == fleetId
        && pending.InviterId == actor
        && pending.Placement == placement;

    private void SetInvitation(
        Fleet fleet,
        long actor,
        long target,
        FleetPlacement placement,
        long expires,
        bool fromAdvert,
        bool autoAccept = false
    )
    {
        bool militiaApplication = RemoveJoinRequest(fleet, target) && fleet.Advert?.Scope.HasFlag(FleetInviteScope.Militia) == true;
        _invitations[target] = new(target, fleet.Id, actor, placement, expires, fromAdvert || militiaApplication)
        {
            AutoAccept = autoAccept,
        };
        _nextInvitationExpiry = Math.Min(_nextInvitationExpiry, expires);
        ResetInvitationDelivery(target);
        MarkPersistentChange();
    }

    private void RemoveInvitation(long target)
    {
        if (_invitations.Remove(target))
        {
            ResetInvitationDelivery(target);
            MarkPersistentChange();
        }
    }

    private void RemoveInvitationsIssuedBy(long actor)
    {
        foreach (long target in _invitations.Values.Where(invitation => invitation.InviterId == actor).Select(i => i.TargetId).ToArray())
        {
            RemoveInvitation(target);
        }
    }

    private void ResetInvitationDelivery(long target) => _promptedInvitations.Remove(target);

    private void CompleteRejectedInvitation(FleetInvitation invitation, FleetInvitationRejection? reason)
    {
        RemoveInvitation(invitation.TargetId);
        Queue(invitation.InviterId, invitation.FleetId, new FleetEvent.InvitationRejected(invitation.TargetId, reason));
    }

    private FleetDelivery? TakeInvitationDelivery(long target, long now)
    {
        if (CurrentInvitation(target, now) is not { } invitation || !_promptedInvitations.Add(target))
        {
            return null;
        }
        // Normal invitations are only delivered to pilots not already in a fleet.
        if (Identity(target) is not null)
        {
            // A re-join invitation (auto-accepted, same fleet) lets a relogging pilot
            // reseat the client's fleet binding without leaving the fleet first.
            if (Identity(target)?.FleetId == invitation.FleetId && invitation.AutoAccept)
            {
                return new(invitation.FleetId, new FleetEvent.Invitation(invitation.FleetId, invitation.InviterId, invitation.AutoAccept));
            }
            return null;
        }
        return new(invitation.FleetId, new FleetEvent.Invitation(invitation.FleetId, invitation.InviterId, invitation.AutoAccept));
    }

    private IReadOnlyList<FleetInvitation> CaptureInvitations() => _invitations.Values.OrderBy(invitation => invitation.TargetId).ToArray();

    private void RestoreInvitations(IReadOnlyList<FleetInvitation> invitations)
    {
        foreach (var invitation in invitations)
        {
            _invitations.Add(invitation.TargetId, invitation);
            _nextInvitationExpiry = Math.Min(_nextInvitationExpiry, invitation.ExpiresAt);
        }
    }

    public void ExpireInvitations(long now)
    {
        if (now < _nextInvitationExpiry)
        {
            return;
        }
        foreach (var invitation in _invitations.Values.Where(invitation => invitation.ExpiresAt <= now).ToArray())
        {
            CompleteRejectedInvitation(invitation, FleetInvitationRejection.Timeout);
        }
        _nextInvitationExpiry = _invitations.Count == 0 ? long.MaxValue : _invitations.Values.Min(invitation => invitation.ExpiresAt);
    }
}
