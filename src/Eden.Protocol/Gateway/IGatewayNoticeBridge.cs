using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;

namespace Eden.Protocol.Gateway;

/// <summary>Queues notices produced by game-session handlers for the gateway notice stream.</summary>
public interface IGatewayNoticeBridge
{
    void Enqueue(long accountId, long pilotId, IMessage payload);

    void EnqueueCorporation(long originAccountId, IReadOnlyList<long> memberAccountIds, int corporationId, IMessage payload);

    IDisposable RegisterStream(long accountId);

    IReadOnlyList<Notice> Drain(long accountId, int maximumCount);
}
