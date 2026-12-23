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
    private readonly ConcurrentDictionary<long, UserSessionSlot> slots = new();

    public bool HasActiveSession(long userId)
    {
        if (!slots.TryGetValue(userId, out var slot)) return false;
        var session = slot.Session;
        return session is not null && clock.GetUtcNow() - slot.LastUsedUtc <= options.SessionTtl;
    }

    public async Task<AssistantSessionLease> AcquireAsync(
        long userId,
        Func<CancellationToken, ValueTask<AgentSession>> factory,
        CancellationToken ct)
    {
        var slot = slots.GetOrAdd(userId, _ => new UserSessionSlot());
        await slot.Gate.WaitAsync(ct);
        try
        {
            var now = clock.GetUtcNow();
            var wasReset = false;

            if (slot.Session is not null)
            {
                if (now - slot.LastUsedUtc <= options.SessionTtl)
                {
                    slot.LastUsedUtc = now;
                    EvictExpired(now, skipUserId: userId);
                    return CreateLease(slot, wasReset: false);
                }

                slot.Session = null;
                slot.LastReferences = [];
                wasReset = true;
            }

            EvictExpired(now, skipUserId: userId);
            if (slots.Count > MaxActiveSessions)
                EvictOldest(skipUserId: userId);

            slot.Session = await factory(ct);
            slot.LastUsedUtc = now;
            slot.LastReferences = [];
            return CreateLease(slot, wasReset);
        }
        catch
        {
            slot.Gate.Release();
            throw;
        }
    }

    public bool Reset(long userId)
    {
        if (!slots.TryGetValue(userId, out var slot)) return false;
        slot.Gate.Wait();
        try
        {
            var hadSession = slot.Session is not null;
            slot.Session = null;
            slot.LastReferences = [];
            return hadSession;
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    private static AssistantSessionLease CreateLease(UserSessionSlot slot, bool wasReset) =>
        new(slot.Session!, wasReset, slot.Gate, refs => slot.LastReferences = refs, slot.LastReferences);

    private void EvictExpired(DateTimeOffset now, long skipUserId)
    {
        foreach (var item in slots)
        {
            if (item.Key == skipUserId) continue;
            if (!item.Value.Gate.Wait(0)) continue;
            try
            {
                if (item.Value.Session is not null && now - item.Value.LastUsedUtc > options.SessionTtl)
                {
                    item.Value.Session = null;
                    item.Value.LastReferences = [];
                }
            }
            finally
            {
                item.Value.Gate.Release();
            }
        }
    }

    private void EvictOldest(long skipUserId)
    {
        var oldest = slots
            .Where(x => x.Key != skipUserId && x.Value.Session is not null)
            .OrderBy(x => x.Value.LastUsedUtc)
            .FirstOrDefault();
        if (oldest.Key == 0 || !oldest.Value.Gate.Wait(0)) return;
        try
        {
            oldest.Value.Session = null;
            oldest.Value.LastReferences = [];
        }
        finally
        {
            oldest.Value.Gate.Release();
        }
    }

    private sealed class UserSessionSlot
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public AgentSession? Session { get; set; }
        public DateTimeOffset LastUsedUtc { get; set; }
        public IReadOnlyList<PolicyReference> LastReferences { get; set; } = [];
    }
}
