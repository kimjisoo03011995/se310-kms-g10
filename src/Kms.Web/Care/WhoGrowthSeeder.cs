using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Care;

public sealed record WhoSeedResult(int InsertedCount, int UpdatedCount, int ExistingCount, int TotalCatalogCount);

public sealed class WhoGrowthSeeder(KmsDbContext db)
{
    private static readonly string[] ManagedVersions =
    [
        WhoGrowthReferenceCatalog.Who2006Version,
        WhoGrowthReferenceCatalog.Who2006WflVersion,
        WhoGrowthReferenceCatalog.Who2007Version
    ];

    public async Task<WhoSeedResult> SeedAsync(CancellationToken ct = default)
    {
        var catalog = WhoGrowthReferenceCatalog.All;
        var existingRows = await db.GrowthReferences
            .Where(x => ManagedVersions.Contains(x.Version))
            .ToListAsync(ct);

        var existingByKey = existingRows
            .ToDictionary(x => (x.Version, x.Sex, x.Indicator, x.Axis, x.AxisValue));

        var pending = new List<GrowthReference>();
        var updatedCount = 0;

        foreach (var row in catalog)
        {
            var key = (row.Version, row.Sex, row.Indicator, row.Axis, row.AxisValue);
            if (existingByKey.TryGetValue(key, out var existing))
            {
                if (existing.L != row.L || existing.M != row.M || existing.S != row.S)
                {
                    existing.L = row.L;
                    existing.M = row.M;
                    existing.S = row.S;
                    updatedCount++;
                }
            }
            else
            {
                pending.Add(new GrowthReference
                {
                    Version = row.Version,
                    Sex = row.Sex,
                    Indicator = row.Indicator,
                    Axis = row.Axis,
                    AxisValue = row.AxisValue,
                    L = row.L,
                    M = row.M,
                    S = row.S
                });
            }
        }

        if (pending.Count > 0 || updatedCount > 0)
        {
            if (db.Database.CurrentTransaction is null)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                if (pending.Count > 0)
                    db.GrowthReferences.AddRange(pending);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            else
            {
                if (pending.Count > 0)
                    db.GrowthReferences.AddRange(pending);
                await db.SaveChangesAsync(ct);
            }
        }

        return new WhoSeedResult(
            InsertedCount: pending.Count,
            UpdatedCount: updatedCount,
            ExistingCount: existingByKey.Count,
            TotalCatalogCount: catalog.Count);
    }
}
