using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Mass and volume capacity enforced for one physical <see cref="StorageForm"/> pool.</summary>
public sealed record StoragePoolCapacity(
    StorageForm Form,
    double MaxMassKg,
    double MaxVolumeM3);

/// <summary>Physical stock of one commodity stored at a location, distinguishing available vs reserved mass.</summary>
public sealed record CommodityStock(
    string CommodityId,
    double StoredKg,
    double ReservedKg = 0.0)
{
    public double AvailableKg => Math.Max(0.0, StoredKg - ReservedKg);
}

/// <summary>Versioned manufactured unit item tracked inside a <see cref="StorageForm.EngineeredUnit"/> bay.</summary>
public sealed record EngineeredUnitItem(
    string DesignId,
    int Revision,
    int Count,
    double UnitMassKg,
    double UnitVolumeM3);

/// <summary>Live utilization summary for one <see cref="StorageForm"/> pool.</summary>
public sealed record StoragePoolUsage(
    StorageForm Form,
    double UsedMassKg,
    double MaxMassKg,
    double UsedVolumeM3,
    double MaxVolumeM3);

/// <summary>
/// Immutable, strictly mass- and volume-conserving physical inventory owned by a facility, station,
/// cargo vehicle, or spacecraft. Every deposit, withdrawal, reservation, and transfer is atomic.
/// </summary>
public sealed record LocationInventory(
    string LocationId,
    string OwnerId,
    ImmutableArray<StoragePoolCapacity> Capacities,
    ImmutableArray<CommodityStock> Stocks,
    ImmutableArray<EngineeredUnitItem> Units = default)
{
    private const double Epsilon = 1e-9;

    public static LocationInventory CreateEmpty(
        string locationId,
        string ownerId,
        IEnumerable<StoragePoolCapacity> capacities)
    {
        if (string.IsNullOrWhiteSpace(locationId))
            throw new ArgumentException("Location ID is required.", nameof(locationId));
        if (string.IsNullOrWhiteSpace(ownerId))
            throw new ArgumentException("Owner ID is required.", nameof(ownerId));
        return new(
            locationId,
            ownerId,
            [.. capacities.OrderBy(c => c.Form)],
            [],
            []);
    }

    public static ImmutableArray<StoragePoolCapacity> CombineCapacities(
        IEnumerable<StoragePoolCapacity> a,
        IEnumerable<StoragePoolCapacity> b)
    {
        var map = new Dictionary<StorageForm, (double Mass, double Vol)>();
        foreach (var cap in a.Concat(b))
        {
            if (map.TryGetValue(cap.Form, out var cur))
                map[cap.Form] = (cur.Mass + cap.MaxMassKg, cur.Vol + cap.MaxVolumeM3);
            else
                map[cap.Form] = (cap.MaxMassKg, cap.MaxVolumeM3);
        }
        return [.. map.OrderBy(kv => kv.Key).Select(kv => new StoragePoolCapacity(kv.Key, kv.Value.Mass, kv.Value.Vol))];
    }

    public StoragePoolCapacity? GetPoolCapacity(StorageForm form)
    {
        if (Capacities.IsDefaultOrEmpty) return null;
        foreach (var cap in Capacities)
        {
            if (cap.Form == form) return cap;
        }
        return null;
    }

    public CommodityStock GetStock(string commodityId)
    {
        if (!Stocks.IsDefaultOrEmpty)
        {
            foreach (var s in Stocks)
            {
                if (string.Equals(s.CommodityId, commodityId, StringComparison.Ordinal))
                    return s;
            }
        }
        return new(commodityId, 0.0, 0.0);
    }

    public double StoredKg(string commodityId) => GetStock(commodityId).StoredKg;
    public double AvailableKg(string commodityId) => GetStock(commodityId).AvailableKg;
    public double ReservedKg(string commodityId) => GetStock(commodityId).ReservedKg;

    public StoragePoolUsage GetPoolUsage(StorageForm form)
    {
        var cap = GetPoolCapacity(form);
        var usedMass = 0.0;
        var usedVol = 0.0;
        if (!Stocks.IsDefaultOrEmpty)
        {
            foreach (var stock in Stocks)
            {
                if (stock.StoredKg <= 0 || !EconomyMaterials.TryGet(stock.CommodityId, out var mat))
                    continue;
                if (mat.StorageForm != form)
                    continue;
                usedMass += stock.StoredKg;
                usedVol += stock.StoredKg / Math.Max(1e-6, mat.DensityKgPerCubicMetre);
            }
        }
        if (form == StorageForm.EngineeredUnit && !Units.IsDefaultOrEmpty)
        {
            foreach (var unit in Units)
            {
                if (unit.Count <= 0) continue;
                usedMass += unit.Count * unit.UnitMassKg;
                usedVol += unit.Count * unit.UnitVolumeM3;
            }
        }
        return new(form, usedMass, cap?.MaxMassKg ?? 0.0, usedVol, cap?.MaxVolumeM3 ?? 0.0);
    }

    public ImmutableArray<StoragePoolUsage> AllPoolUsages()
    {
        if (Capacities.IsDefaultOrEmpty) return [];
        var list = ImmutableArray.CreateBuilder<StoragePoolUsage>(Capacities.Length);
        foreach (var cap in Capacities)
            list.Add(GetPoolUsage(cap.Form));
        return list.ToImmutable();
    }

    /// <summary>Returns exact maximum additional mass (kg) of <paramref name="commodityId"/> that fits in its typed storage pool.</summary>
    public double MaxDepositableKg(string commodityId)
    {
        var mat = EconomyMaterials.GetRequired(commodityId);
        var usage = GetPoolUsage(mat.StorageForm);
        var remMass = Math.Max(0.0, usage.MaxMassKg - usage.UsedMassKg);
        var remVolKg = Math.Max(0.0, usage.MaxVolumeM3 - usage.UsedVolumeM3) * mat.DensityKgPerCubicMetre;
        return Math.Min(remMass, remVolKg);
    }

    public bool CanDeposit(string commodityId, double massKg) =>
        double.IsFinite(massKg) && massKg >= 0 && massKg <= MaxDepositableKg(commodityId) + 1e-6;

    /// <summary>Deposits up to <paramref name="massKg"/> into the matching containment pool without overflowing mass or volume.</summary>
    public (LocationInventory Updated, double DepositedKg) Deposit(string commodityId, double massKg, bool allowPartial = false)
    {
        if (!double.IsFinite(massKg) || massKg < 0)
            throw new ArgumentOutOfRangeException(nameof(massKg), "Deposit mass must be finite and non-negative.");
        if (massKg <= Epsilon)
            return (this, 0.0);

        var headroom = MaxDepositableKg(commodityId);
        if (!allowPartial && massKg > headroom + 1e-6)
            throw new InvalidOperationException($"Insufficient storage capacity for {massKg:N2} kg of '{commodityId}' (room: {headroom:N2} kg).");

        var actual = Math.Min(massKg, headroom);
        if (actual <= Epsilon)
            return (this, 0.0);

        var cur = GetStock(commodityId);
        var next = UpsertStock(commodityId, cur.StoredKg + actual, cur.ReservedKg);
        return (next, actual);
    }

    /// <summary>Atomically withdraws <paramref name="massKg"/> from available (or reserved) stock. Never goes negative.</summary>
    public LocationInventory Withdraw(string commodityId, double massKg, bool fromReserved = false)
    {
        if (!double.IsFinite(massKg) || massKg < 0)
            throw new ArgumentOutOfRangeException(nameof(massKg), "Withdraw mass must be finite and non-negative.");
        if (massKg <= Epsilon)
            return this;

        var cur = GetStock(commodityId);
        if (fromReserved)
        {
            if (massKg > cur.ReservedKg + 1e-6 || massKg > cur.StoredKg + 1e-6)
                throw new InvalidOperationException($"Insufficient reserved stock of '{commodityId}' (need {massKg:N2} kg, reserved {cur.ReservedKg:N2} kg).");
            var nextStored = Math.Max(0.0, cur.StoredKg - massKg);
            var nextReserved = Math.Max(0.0, cur.ReservedKg - massKg);
            return UpsertStock(commodityId, nextStored, Math.Min(nextReserved, nextStored));
        }

        if (massKg > cur.AvailableKg + 1e-6)
            throw new InvalidOperationException($"Insufficient available stock of '{commodityId}' (need {massKg:N2} kg, available {cur.AvailableKg:N2} kg).");
        var remStored = Math.Max(0.0, cur.StoredKg - massKg);
        return UpsertStock(commodityId, remStored, Math.Min(cur.ReservedKg, remStored));
    }

    /// <summary>Reserves available mass for a planned shipment or order so it cannot be double-allocated.</summary>
    public LocationInventory Reserve(string commodityId, double massKg)
    {
        if (!double.IsFinite(massKg) || massKg < 0)
            throw new ArgumentOutOfRangeException(nameof(massKg), "Reserve mass must be finite and non-negative.");
        if (massKg <= Epsilon)
            return this;
        var cur = GetStock(commodityId);
        if (massKg > cur.AvailableKg + 1e-6)
            throw new InvalidOperationException($"Cannot reserve {massKg:N2} kg of '{commodityId}'; only {cur.AvailableKg:N2} kg available.");
        return UpsertStock(commodityId, cur.StoredKg, Math.Min(cur.StoredKg, cur.ReservedKg + massKg));
    }

    /// <summary>Releases previously reserved stock back to available stock.</summary>
    public LocationInventory ReleaseReservation(string commodityId, double massKg)
    {
        if (!double.IsFinite(massKg) || massKg < 0)
            throw new ArgumentOutOfRangeException(nameof(massKg), "Release mass must be finite and non-negative.");
        if (massKg <= Epsilon)
            return this;
        var cur = GetStock(commodityId);
        return UpsertStock(commodityId, cur.StoredKg, Math.Max(0.0, cur.ReservedKg - massKg));
    }

    public LocationInventory WithCapacities(ImmutableArray<StoragePoolCapacity> nextCapacities) =>
        this with { Capacities = [.. nextCapacities.OrderBy(c => c.Form)] };

    /// <summary>Atomically transfers mass from <paramref name="source"/> to <paramref name="destination"/> conserving exact kg.</summary>
    public static (LocationInventory Source, LocationInventory Destination, double TransferredKg) Transfer(
        LocationInventory source,
        LocationInventory destination,
        string commodityId,
        double massKg,
        bool fromReserved = false,
        bool allowPartial = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        if (!double.IsFinite(massKg) || massKg <= 0)
            throw new ArgumentOutOfRangeException(nameof(massKg), "Transfer mass must be positive.");

        var available = fromReserved ? source.ReservedKg(commodityId) : source.AvailableKg(commodityId);
        var headroom = destination.MaxDepositableKg(commodityId);
        var feasible = Math.Min(massKg, Math.Min(available, headroom));
        if (!allowPartial && feasible + 1e-6 < massKg)
        {
            if (available + 1e-6 < massKg)
                throw new InvalidOperationException($"Source '{source.LocationId}' lacks {massKg:N2} kg of '{commodityId}' (available: {available:N2} kg).");
            throw new InvalidOperationException($"Destination '{destination.LocationId}' lacks storage room for {massKg:N2} kg of '{commodityId}' (room: {headroom:N2} kg).");
        }
        if (feasible <= Epsilon)
            return (source, destination, 0.0);

        var nextSource = source.Withdraw(commodityId, feasible, fromReserved);
        var (nextDest, deposited) = destination.Deposit(commodityId, feasible, allowPartial: false);
        return (nextSource, nextDest, deposited);
    }

    /// <summary>
    /// Atomically applies continuous mass deltas (positive = produced, negative = consumed) across multiple commodities
    /// in one transaction, enforcing zero negative stock and typed pool mass/volume ceilings.
    /// </summary>
    public LocationInventory ApplyDeltasAtomic(IReadOnlyDictionary<string, double> deltasKg)
    {
        if (deltasKg.Count == 0)
            return this;

        var map = new Dictionary<string, CommodityStock>(StringComparer.Ordinal);
        if (!Stocks.IsDefaultOrEmpty)
        {
            foreach (var s in Stocks)
                map[s.CommodityId] = s;
        }

        foreach (var (commodityId, delta) in deltasKg)
        {
            if (Math.Abs(delta) <= Epsilon) continue;
            _ = EconomyMaterials.GetRequired(commodityId);
            var cur = map.TryGetValue(commodityId, out var existing) ? existing : new CommodityStock(commodityId, 0, 0);
            if (delta < 0 && -delta > cur.AvailableKg + 1e-5)
                throw new InvalidOperationException($"Atomic inventory delta would underflow '{commodityId}' (need {-delta:N4} kg, available {cur.AvailableKg:N4} kg).");
            var nextStored = Math.Max(0.0, cur.StoredKg + delta);
            var nextReserved = Math.Min(cur.ReservedKg, nextStored);
            if (nextStored <= Epsilon)
                map.Remove(commodityId);
            else
                map[commodityId] = new(commodityId, nextStored, nextReserved);
        }

        var candidate = this with
        {
            Stocks = [.. map.Values.OrderBy(s => s.CommodityId, StringComparer.Ordinal)],
        };

        // Verify no containment pool overflowed mass or volume.
        foreach (var cap in Capacities)
        {
            var usage = candidate.GetPoolUsage(cap.Form);
            if (usage.UsedMassKg > usage.MaxMassKg + 1e-4)
                throw new InvalidOperationException($"Storage pool '{cap.Form}' exceeded mass limit ({usage.UsedMassKg:N2} > {usage.MaxMassKg:N2} kg).");
            if (usage.UsedVolumeM3 > usage.MaxVolumeM3 + 1e-4)
                throw new InvalidOperationException($"Storage pool '{cap.Form}' exceeded volume limit ({usage.UsedVolumeM3:N2} > {usage.MaxVolumeM3:N2} m³).");
        }

        return candidate;
    }

    private LocationInventory UpsertStock(string commodityId, double storedKg, double reservedKg)
    {
        var builder = ImmutableArray.CreateBuilder<CommodityStock>((Stocks.IsDefault ? 0 : Stocks.Length) + 1);
        var updated = false;
        if (!Stocks.IsDefaultOrEmpty)
        {
            foreach (var s in Stocks)
            {
                if (string.Equals(s.CommodityId, commodityId, StringComparison.Ordinal))
                {
                    if (storedKg > Epsilon)
                        builder.Add(new(commodityId, storedKg, Math.Clamp(reservedKg, 0.0, storedKg)));
                    updated = true;
                }
                else
                {
                    builder.Add(s);
                }
            }
        }
        if (!updated && storedKg > Epsilon)
            builder.Add(new(commodityId, storedKg, Math.Clamp(reservedKg, 0.0, storedKg)));

        builder.Sort((a, b) => string.CompareOrdinal(a.CommodityId, b.CommodityId));
        return this with { Stocks = builder.ToImmutable() };
    }
}
