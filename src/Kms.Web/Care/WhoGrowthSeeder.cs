using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Care;

public sealed record WhoSeedResult(int InsertedCount, int ExistingCount, int TotalCatalogCount);

public sealed class WhoGrowthSeeder(KmsDbContext db)
{
    private static readonly string[] ManagedVersions =
    [
        WhoGrowthReferenceCatalog.Who2006Version,
        WhoGrowthReferenceCatalog.Who2007Version
    ];

    public async Task<WhoSeedResult> SeedAsync(CancellationToken ct = default)
    {
        var catalog = WhoGrowthReferenceCatalog.All;
        var existingKeys = await db.GrowthReferences.AsNoTracking()
            .Where(x => ManagedVersions.Contains(x.Version))
            .Select(x => new { x.Version, x.Sex, x.Indicator, x.Axis, x.AxisValue })
            .ToListAsync(ct);

        var existingSet = existingKeys
            .Select(x => (x.Version, x.Sex, x.Indicator, x.Axis, x.AxisValue))
            .ToHashSet();

        var pending = catalog
            .Where(row => !existingSet.Contains((row.Version, row.Sex, row.Indicator, row.Axis, row.AxisValue)))
            .Select(row => new GrowthReference
            {
                Version = row.Version,
                Sex = row.Sex,
                Indicator = row.Indicator,
                Axis = row.Axis,
                AxisValue = row.AxisValue,
                L = row.L,
                M = row.M,
                S = row.S
            })
            .ToList();

        if (pending.Count > 0)
        {
            if (db.Database.CurrentTransaction is null)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.GrowthReferences.AddRange(pending);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            else
            {
                db.GrowthReferences.AddRange(pending);
                await db.SaveChangesAsync(ct);
            }
        }

        return new WhoSeedResult(
            InsertedCount: pending.Count,
            ExistingCount: existingSet.Count,
            TotalCatalogCount: catalog.Count);
    }
}
