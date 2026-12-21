using System.Collections.Concurrent;
using Microsoft.Agents.AI;

namespace Kms.Web.Assistant;

public sealed class AssistantSessionLease(
    AgentSession session,
    bool wasReset,
    SemaphoreSlim gate,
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
        gate.Release();
    }
}

public sealed class AssistantSessionStore(TimeProvider clock, AssistantOptions options)
{
    private const int MaxActiveSessions = 1024;
    private readonly ConcurrentDictionary<long, SessionEntry> sessions = new();

    public async Task<AssistantSessionLease> AcquireAsync(
        long userId,
        Func<CancellationToken, ValueTask<AgentSession>> factory,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var wasReset = false;

        if (sessions.TryGetValue(userId, out var existing))
        {
            if (now - existing.LastUsedUtc <= options.SessionTtl)
            {
                await existing.Gate.WaitAsync(ct);
                existing.LastUsedUtc = now;
                EvictExpired(now, skipUserId: userId);
                return CreateLease(existing, wasReset: false);
            }

            sessions.TryRemove(userId, out _);
            wasReset = true;
        }

        EvictExpired(now, skipUserId: userId);
        if (sessions.Count >= MaxActiveSessions)
            EvictOldest(skipUserId: userId);

        var created = await factory(ct);
        var entry = new SessionEntry(created, now);
        await entry.Gate.WaitAsync(ct);
        sessions[userId] = entry;
        return CreateLease(entry, wasReset);
    }

    public bool Reset(long userId) => sessions.TryRemove(userId, out _);

    private static AssistantSessionLease CreateLease(SessionEntry entry, bool wasReset) =>
        new(entry.Session, wasReset, entry.Gate, refs => entry.LastReferences = refs, entry.LastReferences);

    private void EvictExpired(DateTimeOffset now, long skipUserId)
    {
        foreach (var item in sessions)
        {
            if (item.Key != skipUserId && now - item.Value.LastUsedUtc > options.SessionTtl)
                sessions.TryRemove(item.Key, out _);
        }
    }

    private void EvictOldest(long skipUserId)
    {
        var oldest = sessions.Where(x => x.Key != skipUserId)
            .OrderBy(x => x.Value.LastUsedUtc)
            .FirstOrDefault();
        if (oldest.Key != 0)
            sessions.TryRemove(oldest.Key, out _);
    }

    private sealed class SessionEntry(AgentSession session, DateTimeOffset lastUsedUtc)
    {
        public AgentSession Session { get; } = session;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public DateTimeOffset LastUsedUtc { get; set; } = lastUsedUtc;
        public IReadOnlyList<PolicyReference> LastReferences { get; set; } = [];
    }
}
