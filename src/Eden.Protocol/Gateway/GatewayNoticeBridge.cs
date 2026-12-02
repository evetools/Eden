using Eden.Infrastructure.Registration;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;

namespace Eden.Protocol.Gateway;

[Injectable(InjectionType.Singleton)]
internal sealed class GatewayNoticeBridge(TimeProvider clock) : IGatewayNoticeBridge
{
    private const int PendingNoticeCapacity = 32;
    private const int PendingNoticeByteLimit = 256 * 1024;
    private const int PendingAccountLimit = 128;

    private sealed class QueueState
    {
        internal Queue<(Notice Notice, int Bytes)> Items { get; } = new();
        internal int Bytes { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly OrderedDictionary<long, QueueState> _pending = new();
    private readonly Dictionary<long, int> _activeStreams = [];

    public void Enqueue(long accountId, long pilotId, IMessage payload)
    {
        if (accountId <= 0 || pilotId <= 0)
        {
            return;
        }

        Enqueue(
            accountId,
            new Notice
            {
                Dispatched = Timestamp.FromDateTimeOffset(clock.GetUtcNow()),
                Uuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray(bigEndian: true)),
                InternalOrigin = "eden",
                TargetGroup = new() { Character = checked((uint)pilotId) },
                Payload = Any.Pack(payload),
            }
        );
    }

    public void EnqueueCorporation(long originAccountId, IReadOnlyList<long> memberAccountIds, int corporationId, IMessage payload)
    {
        if (originAccountId <= 0 || corporationId <= 0)
        {
            return;
        }

        Notice notice = new()
        {
            Dispatched = Timestamp.FromDateTimeOffset(clock.GetUtcNow()),
            Uuid = ByteString.CopyFrom(Guid.NewGuid().ToByteArray(bigEndian: true)),
            InternalOrigin = "eden",
            TargetGroup = new() { Corporation = checked((uint)corporationId) },
            Payload = Any.Pack(payload),
        };
        int bytes = notice.CalculateSize();
        if (bytes > PendingNoticeByteLimit)
        {
            return;
        }

        lock (_gate)
        {
            foreach (long accountId in memberAccountIds.Append(originAccountId).Distinct())
            {
                if (accountId <= 0 || (accountId != originAccountId && !_activeStreams.ContainsKey(accountId)))
                {
                    continue;
                }
                EnqueueLocked(accountId, notice, bytes);
            }
        }
    }

    public IDisposable RegisterStream(long accountId)
    {
        if (accountId <= 0)
        {
            return EmptyRegistration.Instance;
        }

        lock (_gate)
        {
            _activeStreams[accountId] = _activeStreams.GetValueOrDefault(accountId) + 1;
        }
        return new StreamRegistration(this, accountId);
    }

    private void Enqueue(long accountId, Notice notice)
    {
        int bytes = notice.CalculateSize();
        if (bytes > PendingNoticeByteLimit)
        {
            return;
        }

        lock (_gate)
        {
            EnqueueLocked(accountId, notice, bytes);
        }
    }

    private void EnqueueLocked(long accountId, Notice notice, int bytes)
    {
        if (!_pending.TryGetValue(accountId, out QueueState? state))
        {
            if (_pending.Count >= PendingAccountLimit)
            {
                _pending.RemoveAt(0);
            }
            state = new();
            _pending.Add(accountId, state);
        }
        while (state.Items.Count >= PendingNoticeCapacity || state.Bytes + bytes > PendingNoticeByteLimit)
        {
            state.Bytes -= state.Items.Dequeue().Bytes;
        }
        state.Items.Enqueue((notice, bytes));
        state.Bytes += bytes;
    }

    private void UnregisterStream(long accountId)
    {
        lock (_gate)
        {
            if (!_activeStreams.TryGetValue(accountId, out int count))
            {
                return;
            }
            if (count <= 1)
            {
                _activeStreams.Remove(accountId);
            }
            else
            {
                _activeStreams[accountId] = count - 1;
            }
        }
    }

    public IReadOnlyList<Notice> Drain(long accountId, int maximumCount)
    {
        if (maximumCount <= 0)
        {
            return [];
        }

        lock (_gate)
        {
            if (!_pending.TryGetValue(accountId, out QueueState? state))
            {
                return [];
            }
            List<Notice> notices = new(Math.Min(state.Items.Count, maximumCount));
            while (notices.Count < maximumCount && state.Items.TryDequeue(out var item))
            {
                state.Bytes -= item.Bytes;
                notices.Add(item.Notice);
            }
            if (state.Items.Count == 0)
            {
                _pending.Remove(accountId);
            }
            return notices;
        }
    }

    private sealed class StreamRegistration(GatewayNoticeBridge bridge, long accountId) : IDisposable
    {
        private GatewayNoticeBridge? _bridge = bridge;

        public void Dispose() => Interlocked.Exchange(ref _bridge, null)?.UnregisterStream(accountId);
    }

    private sealed class EmptyRegistration : IDisposable
    {
        internal static EmptyRegistration Instance { get; } = new();

        public void Dispose() { }
    }
}
