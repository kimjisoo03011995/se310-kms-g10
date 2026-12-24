using Microsoft.Agents.AI;

namespace Kms.Web.Assistant;

public sealed class AssistantSessionLease(
    AgentSession session,
    bool wasReset,
    Action release,
    Action<IReadOnlyList<PolicyReference>> updateReferences,
    IReadOnlyList<PolicyReference> lastReferences) : IDisposable
{
    private bool disposed;

    public AgentSession Session { get; } = session;
    public bool WasReset { get; } = wasReset;
    public IReadOnlyList<PolicyReference> LastReferences { get; } = lastReferences;

    public void RememberReferences(IReadOnlyList<PolicyReference> references)
    {
        if (references.Count > 0)
            updateReferences(references);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        release();
    }
}

public sealed class AssistantSessionStore(TimeProvider clock, AssistantOptions options)
{
    private readonly object stateLock = new();
    private readonly Dictionary<long, SessionState> activeSessions = [];
    private readonly Dictionary<long, RefCountedLock> userLocks = [];
    private int reservedSlots;

    public int ActiveSessionCount
    {
        get
        {
            lock (stateLock)
            {
                EvictExpiredLocked(clock.GetUtcNow(), skipUserId: null);
                return activeSessions.Count;
            }
        }
    }

    public int ActiveLockCount
    {
        get
        {
            lock (stateLock)
                return userLocks.Count;
        }
    }

    public bool HasActiveSession(long userId)
    {
        lock (stateLock)
        {
            return activeSessions.TryGetValue(userId, out var state) &&
                   clock.GetUtcNow() - state.LastUsedUtc <= options.SessionTtl;
        }
    }

    public async Task<AssistantSessionLease> AcquireAsync(
        long userId,
        Func<CancellationToken, ValueTask<AgentSession>> factory,
        CancellationToken ct)
    {
        var userLock = RentLock(userId);
        var entered = false;
        var reserved = false;
        try
        {
            await userLock.Gate.WaitAsync(ct);
            entered = true;

            var now = clock.GetUtcNow();
            var wasReset = false;

            lock (stateLock)
            {
                EvictExpiredLocked(now, skipUserId: userId);
                if (activeSessions.TryGetValue(userId, out var existing))
                {
                    if (now - existing.LastUsedUtc <= options.SessionTtl)
                    {
                        existing.LastUsedUtc = now;
                        return CreateLease(userId, userLock, existing, wasReset: false);
                    }

                    activeSessions.Remove(userId);
                    wasReset = true;
                }

                while (activeSessions.Count + reservedSlots >= options.MaxActiveSessions)
                {
                    if (!EvictOldestIdleLocked(skipUserId: userId))
                    {
                        throw new AssistantFailure(
                            StatusCodes.Status503ServiceUnavailable,
                            "Trợ lý đang xử lý nhiều phiên đồng thời. Vui lòng thử lại sau ít giây hoặc xem các trang hướng dẫn KMS.");
                    }
                }

                reservedSlots++;
                reserved = true;
            }

            var created = await factory(ct);
            var createdState = new SessionState(created, now);

            lock (stateLock)
            {
                reservedSlots--;
                reserved = false;
                activeSessions[userId] = createdState;
            }

            return CreateLease(userId, userLock, createdState, wasReset);
        }
        catch
        {
            if (reserved)
            {
                lock (stateLock)
                    reservedSlots--;
            }

            ReturnLock(userId, userLock, entered);
            throw;
        }
    }

    public bool Reset(long userId)
    {
        var userLock = RentLock(userId);
        var entered = false;
        try
        {
            userLock.Gate.Wait();
            entered = true;
            lock (stateLock)
                return activeSessions.Remove(userId);
        }
        finally
        {
            ReturnLock(userId, userLock, entered);
        }
    }

    private AssistantSessionLease CreateLease(long userId, RefCountedLock userLock, SessionState state, bool wasReset) =>
        new(
            state.Session,
            wasReset,
            release: () => ReturnLock(userId, userLock, entered: true),
            updateReferences: refs =>
            {
                lock (stateLock)
                    state.LastReferences = refs;
            },
            lastReferences: state.LastReferences);

    private RefCountedLock RentLock(long userId)
    {
        lock (stateLock)
        {
            if (!userLocks.TryGetValue(userId, out var entry))
            {
                entry = new RefCountedLock();
                userLocks[userId] = entry;
            }
            entry.RefCount++;
            return entry;
        }
    }

    private void ReturnLock(long userId, RefCountedLock entry, bool entered)
    {
        if (entered)
            entry.Gate.Release();

        lock (stateLock)
        {
            entry.RefCount--;
            if (entry.RefCount == 0 && userLocks.TryGetValue(userId, out var current) && ReferenceEquals(current, entry))
            {
                userLocks.Remove(userId);
                entry.Gate.Dispose();
            }
        }
    }

    private void EvictExpiredLocked(DateTimeOffset now, long? skipUserId)
    {
        List<long>? expired = null;
        foreach (var item in activeSessions)
        {
            if (skipUserId.HasValue && item.Key == skipUserId.Value) continue;
            if (userLocks.ContainsKey(item.Key)) continue;
            if (now - item.Value.LastUsedUtc > options.SessionTtl)
            {
                expired ??= [];
                expired.Add(item.Key);
            }
        }

        if (expired is null) return;
        foreach (var id in expired)
            activeSessions.Remove(id);
    }

    private bool EvictOldestIdleLocked(long skipUserId)
    {
        long? oldestId = null;
        var oldestTime = DateTimeOffset.MaxValue;
        foreach (var item in activeSessions)
        {
            if (item.Key == skipUserId || userLocks.ContainsKey(item.Key)) continue;
            if (item.Value.LastUsedUtc < oldestTime)
            {
                oldestTime = item.Value.LastUsedUtc;
                oldestId = item.Key;
            }
        }

        if (!oldestId.HasValue) return false;
        return activeSessions.Remove(oldestId.Value);
    }

    private sealed class SessionState(AgentSession session, DateTimeOffset lastUsedUtc)
    {
        public AgentSession Session { get; } = session;
        public DateTimeOffset LastUsedUtc { get; set; } = lastUsedUtc;
        public IReadOnlyList<PolicyReference> LastReferences { get; set; } = [];
    }

    private sealed class RefCountedLock
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public int RefCount { get; set; }
    }
}
