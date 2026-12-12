using System.Collections.Immutable;

namespace Quasar.Simulation;

/// <summary>Validation result for installing or updating an extractor configuration on a planetary facility.</summary>
public sealed record ExtractorValidationResult(
    bool IsValid,
    string? Error,
    string? ResolvedDepositId,
    double EffectiveRateKgPerHour,
    ExtractionBottleneck InitialBottleneck,
    string? StatusMessage);

/// <summary>
/// Phase-compatible, conservation-enforcing analytical extraction engine supporting:
/// 1) SolidExcavation (surface regolith/open-pit or subterranean deposits matched by depth),
/// 2) LiquidPumping (surface liquid reservoirs or finite subsurface liquid/hydrocarbon deposits), and
/// 3) GasCollection (collisional atmospheric intake bounded by local gas species density).
/// Integrates exact causal stop ticks (storage full, deposit depleted) with zero per-second ticking.
/// </summary>
public static class ExtractionEngine
{
    public const string EventStorageFull = "economy-extractor-storage-full";
    public const string EventDepositDepleted = "economy-extractor-deposit-depleted";
    public const string EventSurveyCompleted = "economy-survey-completed";

    public const double MaxConfiguredRateKgPerHour = 100_000.0;
    public const double MaxStorageCapacityKg = 50_000_000.0;

    public static ExtractorValidationResult ValidateConfiguration(
        PlanetaryGeography.PlanetaryWorld world,
        ScopedPlanetaryEntityRecord entity,
        ExtractorConfiguration config,
        PlanetaryBodyDepositIndex? depositIndex,
        ResourceOverlayProjection projection,
        PlanetaryPointEnvironment sample)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(sample);

        if (entity.Kind is not (PlanetaryEntityKind.SurfaceFacility or PlanetaryEntityKind.SubterraneanFacility))
        {
            return Invalid("Extractors can only be configured on a SurfaceFacility or SubterraneanFacility.");
        }

        if (!EconomyMaterials.TryGet(config.CommodityId, out var commodity))
            return Invalid($"Unknown commodity '{config.CommodityId}'.");

        if (!double.IsFinite(config.NominalRateKgPerHour) || config.NominalRateKgPerHour <= 0 || config.NominalRateKgPerHour > MaxConfiguredRateKgPerHour)
            return Invalid($"Nominal extraction rate must be between 0 and {MaxConfiguredRateKgPerHour:N0} kg/hr.");

        if (!double.IsFinite(config.StorageCapacityKg) || config.StorageCapacityKg <= 0 || config.StorageCapacityKg > MaxStorageCapacityKg)
            return Invalid($"Local output storage capacity must be between 0 and {MaxStorageCapacityKg:N0} kg.");

        var latDeg = double.RadiansToDegrees(entity.Location.LatitudeRadians);
        var lonDeg = double.RadiansToDegrees(entity.Location.LongitudeRadians);

        return config.Mode switch
        {
            ExtractionMode.SolidExcavation => ValidateSolid(entity, config, commodity, depositIndex, projection, sample, latDeg, lonDeg),
            ExtractionMode.LiquidPumping => ValidateLiquid(world, entity, config, commodity, depositIndex, projection, sample, latDeg, lonDeg),
            ExtractionMode.GasCollection => ValidateGas(world, entity, config, commodity, sample),
            _ => Invalid($"Unsupported extraction mode '{config.Mode}'."),
        };

        static ExtractorValidationResult Invalid(string error) =>
            new(false, error, null, 0.0, ExtractionBottleneck.SiteIncompatible, error);
    }

    private static ExtractorValidationResult ValidateSolid(
        ScopedPlanetaryEntityRecord entity,
        ExtractorConfiguration config,
        EconomyCommodity commodity,
        PlanetaryBodyDepositIndex? depositIndex,
        ResourceOverlayProjection projection,
        PlanetaryPointEnvironment sample,
        double latDeg,
        double lonDeg)
    {
        if (commodity.Phase != PlanetaryMaterialPhase.Solid)
            return new(false, $"SolidExcavation requires a Solid commodity ('{commodity.Id}' is {commodity.Phase}).", null, 0, ExtractionBottleneck.SiteIncompatible, null);

        if (sample.Water.Coverage is PlanetaryWaterCoverage.Ocean or PlanetaryWaterCoverage.InlandLiquid or PlanetaryWaterCoverage.River
            && entity.Kind == PlanetaryEntityKind.SurfaceFacility)
        {
            return new(false, "Surface solid excavation cannot operate on open liquid water; use a dry or grounded-ice site.", null, 0, ExtractionBottleneck.SiteIncompatible, null);
        }

        // Bulk surface regolith / silicate rock is always available on dry solid ground without a named deposit.
        if (string.IsNullOrWhiteSpace(config.TargetDepositId)
            && commodity.Id is EconomyMaterials.Regolith or EconomyMaterials.SilicateRock)
        {
            var bulkRate = Math.Round(config.NominalRateKgPerHour * 0.65, 3);
            var status = config.Enabled
                ? $"Excavating bulk {commodity.Name} at {bulkRate:N1} kg/hr."
                : "Extractor paused by operator.";
            return new(true, null, null, bulkRate, config.Enabled ? ExtractionBottleneck.None : ExtractionBottleneck.Disabled, status);
        }

        if (depositIndex is null)
            return new(false, "No solid resource deposits exist on this body.", null, 0, ExtractionBottleneck.SiteIncompatible, null);

        ResourceDeposit? target = null;
        if (!string.IsNullOrWhiteSpace(config.TargetDepositId))
        {
            if (!depositIndex.TryGetById(config.TargetDepositId, out var found))
                return new(false, $"Deposit '{config.TargetDepositId}' does not exist on this body.", null, 0, ExtractionBottleneck.SiteIncompatible, null);
            if (!depositIndex.ContainsPoint(found, latDeg, lonDeg))
                return new(false, $"Facility at ({latDeg:F2}°, {lonDeg:F2}°) is outside the footprint of deposit '{found.DepositId}'.", null, 0, ExtractionBottleneck.SiteIncompatible, null);
            target = found;
        }
        else
        {
            foreach (var candidate in depositIndex.QueryAt(latDeg, lonDeg))
            {
                if (string.Equals(candidate.CommodityId, commodity.Id, StringComparison.Ordinal))
                {
                    target = candidate;
                    break;
                }
            }
        }

        if (target is null)
            return new(false, $"No '{commodity.Id}' solid deposit exists at this facility's coordinates.", null, 0, ExtractionBottleneck.SiteIncompatible, null);

        if (!string.Equals(target.CommodityId, commodity.Id, StringComparison.Ordinal))
            return new(false, $"Deposit '{target.DepositId}' yields '{target.CommodityId}', not '{commodity.Id}'.", null, 0, ExtractionBottleneck.SiteIncompatible, null);

        var (tier, _) = projection.VisibilityFor(target);
        if (tier == DepositSurveyTier.None)
            return new(false, $"Target deposit '{target.DepositId}' has not been surveyed yet. Run an orbital scan or surface prospect first.", null, 0, ExtractionBottleneck.UnsurveyedTarget, null);

        if (target.RequiresSubterranean && entity.Kind != PlanetaryEntityKind.SubterraneanFacility)
        {
            return new(false,
                $"Deposit '{target.DepositId}' begins at {target.TopDepthKm * 1_000.0:N0} m depth and requires a SubterraneanFacility.",
                null, 0, ExtractionBottleneck.SiteIncompatible, null);
        }

        if (entity.Kind == PlanetaryEntityKind.SubterraneanFacility)
        {
            var facilityDepthKm = entity.DepthMetres / 1_000.0;
            if (facilityDepthKm + 0.15 < target.TopDepthKm || facilityDepthKm - 0.15 > target.BottomDepthKm)
            {
                return new(false,
                    $"Subterranean facility depth ({entity.DepthMetres:N0} m) does not intersect deposit '{target.DepositId}' ({target.TopDepthKm * 1_000:N0}–{target.BottomDepthKm * 1_000:N0} m).",
                    null, 0, ExtractionBottleneck.SiteIncompatible, null);
            }
        }

        var remaining = projection.RemainingReserveKg(target);
        if (remaining <= 1e-6)
        {
            return new(true, null, target.DepositId, 0.0, ExtractionBottleneck.DepositDepleted,
                $"Deposit '{target.Name}' is exhausted.");
        }

        // Grade scales recoverable commodity mass rate cleanly (high grade approaches full nominal throughput).
        var gradeScale = Math.Clamp(0.35 + target.GradeMassFraction * 1.25, 0.35, 1.0);
        var effectiveRate = Math.Round(config.NominalRateKgPerHour * gradeScale, 3);
        var msg = config.Enabled
            ? $"Extracting {commodity.Name} from {target.Name} at {effectiveRate:N1} kg/hr."
            : "Extractor paused by operator.";
        return new(true, null, target.DepositId, effectiveRate,
            config.Enabled ? ExtractionBottleneck.None : ExtractionBottleneck.Disabled, msg);
    }

    private static ExtractorValidationResult ValidateLiquid(
        PlanetaryGeography.PlanetaryWorld world,
        ScopedPlanetaryEntityRecord entity,
        ExtractorConfiguration config,
        EconomyCommodity commodity,
        PlanetaryBodyDepositIndex? depositIndex,
        ResourceOverlayProjection projection,
        PlanetaryPointEnvironment sample,
        double latDeg,
        double lonDeg)
    {
        if (commodity.Phase != PlanetaryMaterialPhase.Liquid)
            return new(false, $"LiquidPumping requires a Liquid commodity ('{commodity.Id}' is {commodity.Phase}).", null, 0, ExtractionBottleneck.SiteIncompatible, null);

        // 1. Check local surface liquid environmental reservoir first (ocean, lake, river, sea-ice borehole).
        if (string.IsNullOrWhiteSpace(config.TargetDepositId))
        {
            var reservoirs = PlanetaryResourceCatalog.EvaluateEnvironmentalReservoirs(world, entity.Location, sample);
            foreach (var r in reservoirs)
            {
                if (r.Phase == PlanetaryMaterialPhase.Liquid && string.Equals(r.CommodityId, commodity.Id, StringComparison.Ordinal))
                {
                    var effective = Math.Round(Math.Min(config.NominalRateKgPerHour, r.MaxRateKgPerHourPerUnit), 3);
                    var msg = config.Enabled
                        ? $"Pumping {commodity.Name} from {r.Name} at {effective:N1} kg/hr."
                        : "Pump paused by operator.";
                    return new(true, null, null, effective,
                        config.Enabled ? ExtractionBottleneck.None : ExtractionBottleneck.Disabled, msg);
                }
            }
        }

        // 2. Otherwise match a finite subsurface liquid deposit (groundwater aquifer or biogenic hydrocarbons).
        if (depositIndex is not null)
        {
            ResourceDeposit? target = null;
            if (!string.IsNullOrWhiteSpace(config.TargetDepositId))
            {
                if (!depositIndex.TryGetExistingById(config.TargetDepositId, out var found) || !depositIndex.ContainsPoint(found, latDeg, lonDeg))
                    return new(false, $"Liquid deposit '{config.TargetDepositId}' is not present at this facility's coordinates.", null, 0, ExtractionBottleneck.SiteIncompatible, null);
                target = found;
            }
            else
            {
                foreach (var candidate in depositIndex.QueryAt(latDeg, lonDeg))
                {
                    if (candidate.Phase == PlanetaryMaterialPhase.Liquid
                        && string.Equals(candidate.CommodityId, commodity.Id, StringComparison.Ordinal))
                    {
                        target = candidate;
                        break;
                    }
                }
            }

            if (target is not null)
            {
                var (tier, _) = projection.VisibilityFor(target);
                if (tier == DepositSurveyTier.None)
                    return new(false, $"Subsurface liquid deposit '{target.DepositId}' has not been surveyed yet.", null, 0, ExtractionBottleneck.UnsurveyedTarget, null);
                if (target.RequiresSubterranean && entity.Kind != PlanetaryEntityKind.SubterraneanFacility)
                    return new(false, $"Deep liquid reservoir '{target.DepositId}' ({target.TopDepthKm * 1_000:N0} m) requires a SubterraneanFacility well.", null, 0, ExtractionBottleneck.SiteIncompatible, null);
                var remaining = projection.RemainingReserveKg(target);
                if (remaining <= 1e-6)
                    return new(true, null, target.DepositId, 0.0, ExtractionBottleneck.DepositDepleted, $"Liquid deposit '{target.Name}' is depleted.");
                var effective = Math.Round(config.NominalRateKgPerHour * Math.Clamp(0.45 + target.GradeMassFraction, 0.45, 1.0), 3);
                var msg = config.Enabled
                    ? $"Pumping {commodity.Name} from {target.Name} at {effective:N1} kg/hr."
                    : "Pump paused by operator.";
                return new(true, null, target.DepositId, effective,
                    config.Enabled ? ExtractionBottleneck.None : ExtractionBottleneck.Disabled, msg);
            }
        }

        return new(false, $"No compatible '{commodity.Id}' surface liquid or subsurface reservoir exists at this site.", null, 0, ExtractionBottleneck.SiteIncompatible, null);
    }

    private static ExtractorValidationResult ValidateGas(
        PlanetaryGeography.PlanetaryWorld world,
        ScopedPlanetaryEntityRecord entity,
        ExtractorConfiguration config,
        EconomyCommodity commodity,
        PlanetaryPointEnvironment sample)
    {
        if (commodity.Phase != PlanetaryMaterialPhase.Gas)
            return new(false, $"GasCollection requires a Gas commodity ('{commodity.Id}' is {commodity.Phase}).", null, 0, ExtractionBottleneck.SiteIncompatible, null);

        var reservoirs = PlanetaryResourceCatalog.EvaluateEnvironmentalReservoirs(world, entity.Location, sample);
        foreach (var r in reservoirs)
        {
            if (r.Phase == PlanetaryMaterialPhase.Gas && string.Equals(r.CommodityId, commodity.Id, StringComparison.Ordinal))
            {
                var effective = Math.Round(Math.Min(config.NominalRateKgPerHour, r.MaxRateKgPerHourPerUnit), 3);
                var msg = config.Enabled
                    ? $"Collecting {commodity.Name} from atmosphere at {effective:N1} kg/hr."
                    : "Gas collector paused by operator.";
                return new(true, null, null, effective,
                    config.Enabled ? ExtractionBottleneck.None : ExtractionBottleneck.Disabled, msg);
            }
        }

        return new(false, $"No collisional atmosphere containing '{commodity.Name}' exists at this site.", null, 0, ExtractionBottleneck.SiteIncompatible, null);
    }

    /// <summary>Computes the exact analytical next causal tick when this site hits storage full or deposit depletion, or null if paused/stopped.</summary>
    public static long? NextCausalTick(ExtractionSiteRecord site, double? remainingDepositKg)
    {
        if (!site.Config.Enabled || site.Bottleneck != ExtractionBottleneck.None || site.EffectiveRateKgPerHour <= 0.0)
            return null;

        var ratePerSecond = site.EffectiveRateKgPerHour / 3_600.0;
        var storageRoom = Math.Max(0.0, site.Config.StorageCapacityKg - site.StoredOutputKg);
        if (storageRoom <= 1e-6)
            return site.LastUpdatedTicks;

        var dtStorageSec = storageRoom / ratePerSecond;
        var dtDepleteSec = remainingDepositKg is { } rem
            ? (rem <= 1e-6 ? 0.0 : rem / ratePerSecond)
            : double.PositiveInfinity;

        var dtMinSec = Math.Min(dtStorageSec, dtDepleteSec);
        if (!double.IsFinite(dtMinSec))
            return null;

        // Cap single horizon at 10 years to avoid Int64 overflow; analytical integration remains exact across hops.
        var maxSeconds = 10.0 * 365.0 * 86_400.0;
        var clampedSec = Math.Min(dtMinSec, maxSeconds);
        var deltaTicks = Math.Max(1L, (long)Math.Ceiling(clampedSec * TimeSpan.TicksPerSecond));
        return checked(site.LastUpdatedTicks + deltaTicks);
    }

    /// <summary>Pure analytical read-only projection of an extraction site at <paramref name="atTicks"/> without mutating state.</summary>
    public static SampledExtractionState SampleAt(ExtractionSiteRecord site, double? remainingDepositKg, long atTicks)
    {
        var (updated, extractedDelta, _) = AdvanceToTick(site, remainingDepositKg, atTicks);
        var projectedRem = remainingDepositKg is { } rem ? Math.Max(0.0, rem - extractedDelta) : double.PositiveInfinity;
        var nextTick = NextCausalTick(updated, remainingDepositKg is null ? null : projectedRem);
        return new(updated, updated.StoredOutputKg, projectedRem, updated.EffectiveRateKgPerHour, updated.Bottleneck, nextTick);
    }

    /// <summary>
    /// Analytically advances an extraction site from <c>site.LastUpdatedTicks</c> to <paramref name="targetTicks"/>,
    /// conserving mass strictly across finite reserves and local storage capacity.
    /// </summary>
    public static (ExtractionSiteRecord Updated, double ExtractedMassDeltaKg, TerrestrialEventSpec? Event) AdvanceToTick(
        ExtractionSiteRecord site,
        double? remainingDepositKg,
        long targetTicks)
    {
        if (targetTicks <= site.LastUpdatedTicks)
            return (site, 0.0, null);

        if (!site.Config.Enabled || site.Bottleneck != ExtractionBottleneck.None || site.EffectiveRateKgPerHour <= 0.0)
            return (site with { LastUpdatedTicks = targetTicks }, 0.0, null);

        var elapsedSeconds = (double)(targetTicks - site.LastUpdatedTicks) / TimeSpan.TicksPerSecond;
        var ratePerSecond = site.EffectiveRateKgPerHour / 3_600.0;
        var potentialKg = ratePerSecond * elapsedSeconds;
        var storageRoomKg = Math.Max(0.0, site.Config.StorageCapacityKg - site.StoredOutputKg);
        var reserveCapKg = remainingDepositKg ?? double.PositiveInfinity;

        var extractedKg = Math.Min(potentialKg, Math.Min(storageRoomKg, reserveCapKg));
        extractedKg = Math.Max(0.0, extractedKg);
        var nextStored = Math.Min(site.Config.StorageCapacityKg, site.StoredOutputKg + extractedKg);

        var hitDepletion = remainingDepositKg is { } rem && (rem - extractedKg) <= 1e-4;
        var hitStorageFull = (site.Config.StorageCapacityKg - nextStored) <= 1e-4;

        ExtractionBottleneck nextBottleneck;
        string? nextStatus;
        TerrestrialEventSpec? emitted = null;

        if (hitDepletion)
        {
            nextBottleneck = ExtractionBottleneck.DepositDepleted;
            nextStatus = $"Deposit '{site.Config.TargetDepositId}' depleted after extracting {extractedKg:N1} kg.";
            emitted = new(site.SystemId, site.BodyId, site.EntityId, targetTicks, EventDepositDepleted,
                $"Extractor '{site.EntityId}' stopped: deposit '{site.Config.TargetDepositId}' is depleted.", ShouldInterrupt: false);
        }
        else if (hitStorageFull)
        {
            nextBottleneck = ExtractionBottleneck.OutputStorageFull;
            nextStatus = $"Output buffer full ({nextStored:N0} / {site.Config.StorageCapacityKg:N0} kg {site.Config.CommodityId}).";
            emitted = new(site.SystemId, site.BodyId, site.EntityId, targetTicks, EventStorageFull,
                $"Extractor '{site.EntityId}' paused: local {site.Config.CommodityId} storage is full ({site.Config.StorageCapacityKg:N0} kg).", ShouldInterrupt: false);
        }
        else
        {
            nextBottleneck = ExtractionBottleneck.None;
            nextStatus = site.StatusMessage;
        }

        var updated = site with
        {
            StoredOutputKg = Math.Round(nextStored, 4),
            LastUpdatedTicks = targetTicks,
            Bottleneck = nextBottleneck,
            StatusMessage = nextStatus,
        };
        return (updated, extractedKg, emitted);
    }
}
