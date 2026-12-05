# Bounded main-sequence stellar descriptors (Phase F2)

Issue [#77](https://github.com/Docbuchanan84/Quasar/issues/77) implements stage
`stellar-descriptors` v1 in `src/Quasar.Simulation/StellarDescriptors.cs`,
deriving physically consistent single main-sequence stellar properties from
Phase F1's `SystemSummary`.

## Supported population & calibration domain

- **Scope:** Single main-sequence stars (luminosity class `V`, spectral types
  `A`, `F`, `G`, `K`, `M`) spanning **0.08–2.50 solar masses** and metallicity
  **[Fe/H] ∈ [-1.0, +0.5]**. Binary/multiple systems, brown dwarfs, white
  dwarfs, and evolved giants are intentionally deferred from 0.1; body IDs
  retain `star` slot indices so future multiplicity can extend cleanly.
- **Effect on 100-light-year counts:** Because the 0.1 population restricts
  sampling to single main-sequence systems (excluding substellar brown dwarfs,
  remnants, and unresolved companions counted in the full 10 pc census of ~0.081
  systems/pc³), `UniversePresets.Local100LightYears` uses `0.04` systems/pc³,
  yielding ~4,700–4,900 systems within 100 light-years of Sol.
- **Age conditioning:** Mass is sampled via the exact analytical inverse CDF of
  a two-segment Kroupa IMF ($\alpha_1 = 1.3$ on $[0.08, 0.50]$, $\alpha_2 = 2.3$
  on $[0.50, 2.50]$) truncated at `MaxSurvivingMassSolar(ageGyr, feH)` so every
  generated star satisfies `AgeGyr <= MainSequenceLifetimeGyr` without
  rejection loops.
- **Physical closure:** Piecewise continuous mass–luminosity ($L_0(M)$) and
  mass–radius ($R_0(M)$) relations with bounded metallicity shifts reproduce
  exact solar values at $(1.0\,M_\odot, [\text{Fe/H}]=0)$. Effective
  temperature is derived directly from Stefan–Boltzmann closure
  $L = 4\pi R^2 \sigma T_{\text{eff}}^4$ using IAU 2015 nominal constants, and
  spectral class (`A0V`–`M9V`) is derived from $T_{\text{eff}}$.
- **Authored Sol:** `AuthoredSol` returns exact IAU/JPL solar constants (`G2V`,
  $5772\text{ K}$, $\mu = 1.32712440018 \times 10^{11}\text{ km}^3/\text{s}^2$).
- **Derived formation inputs:** Exposes `SnowLineAu` ($2.7\sqrt{L/L_\odot}$)
  and simple flux-reference bounds (`FluxReferenceInnerAu`,
  `FluxReferenceOuterAu`) for Phase G1/G2 without implying habitability or life.
