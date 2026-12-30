# Phase 1 Foundation — verified increment report

**Commit on `main`:** `387ca7be27e7413bcdbfa947e6702fa8d38072d6`
**Pull request:** [#1](https://github.com/EHOT-EHOTbI4/realistic-orbital-simulator/pull/1)
**Full audit:** [Docs/AuditReport.md](AuditReport.md)

## What was actually implemented

1. `FlightEnvironment` — SI physical environment of a spherical rotating central
   body with an exponential atmosphere. Reference presets for Earth, Moon and
   Mars (μ, radius, rotation rate, surface density, scale height, cutoff),
   inverse-square gravity, co-rotating atmosphere velocity, density and drag.
2. `RocketFlightState` — upgraded to RK4 substeps with environment gravity,
   rotating-atmosphere drag, propellant mass flow, Tsiolkovsky Δv remaining,
   TWR and mass-flow rate. Existing constant-gravity overload preserved and
   also integrated with RK4.
3. `TimeController` — warp ladder no longer mutates `Time.timeScale`; exposes
   `FrameSimulationSeconds(unscaledDelta)` and a bounded `SubstepsFor` budget
   (max 400 substeps/frame).
4. `OrbitalGame` / `RocketGameplay` — physics advanced from unscaled clock ×
   warp with bounded substeps; `RocketGameplay` integrates drag and gravity
   from `FlightEnvironment.Earth` per substep; `,`/`.` adjust warp; HUD now
   displays real apoapsis/periapsis altitude, eccentricity, period, Δv, TWR,
   mass, air density and warp.
5. `OrbitalElements` — apoapsis/periapsis radius and altitude helpers;
   `OrbitalPeriod` returns `+Infinity` for hyperbolic/negative-a orbits.
6. `TrajectoryPrediction` — exact two-body sampling from the initial state,
   with no accumulation error along the prediction horizon (library ready for
   the orbit-map renderer).
7. `.github/workflows/build.yml` — Windows artifact name now uses PR number on
   `pull_request` events, fixing PR builds where `github.ref_name` is `1/merge`.

## Changed / added files

- Added: `Assets/_Project/Scripts/Core/FlightEnvironment.cs(.meta)`,
  `Assets/_Project/Scripts/Core/TrajectoryPrediction.cs(.meta)`,
  `Assets/_Project/Tests/EditMode/PhysicsFoundationTests.cs(.meta)`,
  `Docs/AuditReport.md`, `Docs/Phase1FoundationReport.md`.
- Modified: `RocketFlightState.cs`, `RocketGameplay.cs`, `OrbitalGame.cs`,
  `TimeController.cs`, `OrbitalElements.cs`,
  `Assets/_Project/Tests/PlayMode/RocketGameplayTests.cs`,
  `.github/workflows/build.yml`, `tools/validate_project.py`,
  `Docs/ROADMAP.md`, `README.md`.

## Technical decisions

- **Additive RK4 overloads** instead of replacing `RocketFlightState.Advance`:
  preserves all 22 existing EditMode tests while making the playable ascent
  path physically consistent with `FlightEnvironment`.
- **Single RK4 derivative helper with a value-type parameter struct**: shares
  the integrator between legacy and environment paths without per-substep
  closure allocations.
- **Warp applied to the physics clock with bounded substeps**, not
  `Time.timeScale`: high warp cannot destabilise Unity UI/input or turn one
  frame into an unbounded number of integration steps; atmospheric flight
  remains step-limited (physical accuracy is not traded for warp display).
- **Surface clamp clearance of 1 mm**: prevents double-precision rounding of
  `radial * radius` from falling 9e-10 m below the reference radius.

## Integration

`RocketGameplay` owns the powered `RocketFlightState` and publishes its
double-precision state into `OrbitalGame`/`OrbitalFlightModel` via
`SetVesselState`, which keeps `FloatingOrigin` rebasing and visual sync intact.
`OrbitalFlightModel.Advance` remains available for drag-free coasting and is
now budget-limited for high warp. `TrajectoryPrediction` and
`OrbitalElements` provide data to the HUD and are ready for the future orbit
map, without depending on Unity scene objects.

## Verification actually executed

| Check | Result |
| --- | --- |
| `python3 tools/validate_project.py` (local) | Passed |
| GitHub Actions PR #1 run `52669478887` @ `46603ae` | **Success** (static, tests, Windows build) |
| GitHub Actions `main` run `52670672982` @ `387ca7b` | **Success** (static, tests, Windows build) |
| EditMode tests | **32/32 passed** (22 existing + 10 new) |
| PlayMode tests | **5/5 passed** (4 existing + 1 new) |
| StandaloneWindows64 Mono build | **Passed**, artifact `Windows-main` 40,387,615 bytes (PR artifact `Windows-1`) |
| Secret hygiene scan | No credential patterns in repository files |

Intermediate CI failures were real and were fixed, not hidden:
- `52664760916`: `CS8340` — mutable fields in `readonly struct DynamicsParameters`.
- `52665185892`: PlayMode sub-ULP surface clamp (`6370999.9999999991` vs `6371000`).
- `52665753297`: pre-existing artifact name `Windows-1/merge` invalid on PRs.
- `52666990365`: `replace()` is not a GitHub Actions expression function.

## Limitations (still outstanding)

- EVA still freezes the rocket and uses rocket-local kinematics; inertial EVA
  and relative-velocity/alignment docking remain Phase 5 work.
- Staging is still a mass/thrust scaling operation, not a real part graph with
  a jettisoned physical stage object.
- Attitude is visual-only; thrust direction is radial-out, not player-controlled.
- `TrajectoryPrediction` has no rendered trajectory line yet.
- No planetary bodies, procedural textures, HDRP pipeline assets, audio, or
  quality tiers. HDRP Wizard must still be run once in a local Unity Editor.
- No visual run of the Windows player has been performed in CI; verification
  is compilation + EditMode/PlayMode tests + player build.

## Next stage

**Phase 2/3 — Orbital Physics completion & Rocket Engineering:**
1. Explicit vessel attitude control (pitch/yaw/roll + SAS) driving the thrust
   vector, with real player pitch input during ascent.
2. Part-based rocket definition (tanks, engines, decouplers, payload) and real
   stage separation spawning an independent physical object with continuous
   position/velocity and mass budget.
3. Render the `TrajectoryPrediction` path and manoeuvre nodes; add Δv/hohmann
   planning tests.
4. Inertial EVA and relative-state docking (Phase 5).
