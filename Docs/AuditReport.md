# Technical Audit — Realistic Orbital Simulator

**Audit date:** 2026-12-30
**Commit audited:** `07ac509658` (`main`)
**Unity version (from `ProjectSettings/ProjectVersion.txt`):** `6000.7.0f1`
**HDRP (from `Packages/manifest.json`):** `17.7.0`
**Verification environment:** Unity Editor is **not installed locally** and no C# compiler is available in the sandbox. Authoritative verification is GitHub Actions (`game-ci/unity-test-runner@v4.4.1`, `game-ci/unity-builder@v6.0.1`, personal license activation via `UNITY_EMAIL`/`UNITY_PASSWORD`). Last CI run `52661081765` on `07ac509` = **success**.

## 1. GitHub authentication and repository access (executed, not assumed)

| Step | Result |
| --- | --- |
| Network access to `github.com` / `api.github.com` | HTTP 200 / authenticated requests HTTP 200 |
| Git CLI | `git 2.47.3` available; `gh` not installed |
| PAT in environment / credential stores | Absent in env vars and credential files; supplied PAT used via ephemeral sandbox-local file outside workspace |
| `GET /user` with PAT | **HTTP 200**, login `EHOT-EHOTbI4`, id `203601765` |
| `GET /repos/EHOT-EHOTbI4/realistic-orbital-simulator` | **HTTP 200**, public, `default_branch: main`, `permissions: admin/maintain/push/pull = true` |
| Branches | Single branch `main` @ `07ac509658` |
| Recent commits | `07ac509` docs handoff, `7286672` docs smoke report, `5ec1053` playable rocket gameplay smoke loop, `6bfa934` docs, `e676fb7` Input System backend fix, `1d78309` orbital model → LaunchScene |
| Clone + local checkout | Succeeded; remote URL stored **without** the token |
| Commit/push capability | Confirmed by `admin`/`push` permission; actual push verified in this session's implementation step |
| CI state | Last 8 runs all `success`; `UNITY_EMAIL` and `UNITY_PASSWORD` secrets present (values never read); `UNITY_LICENSE`/`UNITY_SERIAL` absent |

## 2. Project configuration and asset inventory

- `Packages/manifest.json`: HDRP `17.7.0`, Input System `6.7.0`, Timeline `6.7.0`, Burst `1.8.21`, Collections `2.4.3`, Mathematics `1.3.2`, Test Framework `1.4.6`. PhysX and VR modules correctly removed for Unity 6.7. **No `Packages/packages-lock.json`** in repo (generated only by local Editor).
- `ProjectSettings`: minimal hand-written `ProjectSettings.asset` with `activeInputHandler: 1`, `m_ActiveColorSpace: 1`, 1920×1080 defaults. `EditorBuildSettings.asset` contains only `LaunchScene.unity`.
- `Assets`: 1 scene (`LaunchScene.unity`, 6.5 KB — camera + directional light only), 13 Core scripts, 6 EditMode test files, 3 PlayMode test files, 3 assembly definitions, 47 `.meta` files, 10 `.gitkeep` placeholders. **Zero** models, textures, materials, prefabs, audio, VFX, UI assets, HDRP pipeline assets, or HDRP volume profiles.
- `tools/validate_project.py`: dependency-free static guard (versions, CI pins, LFS rules, GUID uniqueness, secret patterns). Passes locally.
- Naming constraint (from `Docs/ROADMAP.md` / README): real astronomical bodies only (Earth, Moon, Mars, Sun) and neutral engineering part names; no third-party trademarks.

## 3. Mechanics audit (A–E classification)

Classification: **A** fully implemented and verified in gameplay; **B** partially implemented with limitations; **C** technical prototype; **D** stub; **E** absent.

| # | Mechanic | Files / classes / entry points | Runtime call chain & tests | Grade | Findings / limitations |
| --- | --- | --- | --- | --- | --- |
| 1 | Double-precision vector & floating origin | `DoubleVector3.cs`, `FloatingOrigin.cs` (`Register`, `TryRebase`, `ShiftOrigin`, `WorldToLocalFloat`) | `OrbitalGame.EnsureInitialized` → `ShiftOrigin`; `SyncVisual` → `TryRebase`. EditMode `SmokeTests`, PlayMode `PlayModeSmokeTests` | **B** | Correct double subtraction before float cast; registered transforms rebased. No integration with celestial-body visuals or camera-relative rendering yet; `ShiftOrigin` shifts all registered transforms by a float delta, so world-space scale is limited by float precision of accumulated shifts. |
| 2 | Time warp | `TimeController.cs` (`WarpLadder`, `SetWarp`, `WarpUp`, `WarpDown`) | `OrbitalGame.EnsureInitialized` sets `timeController.SetWarp(1)`; `Time.timeScale` mutated directly. `SmokeTests` checks ladder monotonicity only | **C** | **Critical integration defect:** `TimeController` only scales `Time.timeScale`. `RocketGameplay` clamps `Time.deltaTime` to `0.25 s`, so warp > ~15× does not accelerate the actual gameplay simulation; `Time.timeScale` high values also risk `Time.deltaTime` spikes in `OrbitalGame`. No substep budgeting. |
| 3 | Two-body propagation | `TwoBodyPropagator.cs` (`Propagate`, `Substep`), universal variables + Stumpff | `OrbitalFlightModel.Advance` (drag-free). EditMode `OrbitalMechanicsTests` (circular/elliptical/hyperbolic/reversibility/substep) | **A** (library) / **C** (in-game) | Mathematically sound and well tested, but **dead code during LaunchScene gameplay** because `RocketGameplay.EnsureInitialized` sets `OrbitalGame.AutomaticSimulation = false` and drives `SetVesselState` from `RocketFlightState`. |
| 4 | Keplerian elements | `OrbitalElements.cs` (`FromState`, `PositionAtTrueAnomaly`, `VelocityAtTrueAnomaly`, `OrbitalPeriod`) | `OrbitalFlightModel.GetOrbitalElements` (not called by gameplay); EditMode round-trip tests | **B** | Good elliptical/inclined round-trip coverage. `OrbitalPeriod` throws for hyperbolic negative semi-major axis instead of returning infinity. No apoapsis/periapsis/time-to-apoapsis helpers; no HUD consumption. |
| 5 | Atmosphere & drag | `AtmosphericDrag.cs` (`Density`, `Acceleration`, `StepRungeKutta4`) | `OrbitalFlightModel.Advance` with explicit params (default `referenceDensity = 0`), `OrbitalGame` serialized fields default 0; EditMode tests | **B** | Exponential density + RK4 drag implementation is correct. **Not active in LaunchScene**: `RocketGameplay` applies gravity + thrust only, no drag, no atmospheric rotation, no aerodynamic heating. `OrbitalFlightModel` hardcodes `atmosphereVelocity = Zero` and `centralBodyVelocity = Zero`. |
| 6 | N-body gravity | `NBodyIntegrator.cs` (`AddBody`, `Step` KDK leapfrog) | Only EditMode momentum-conservation test; never instantiated in gameplay | **C** | Correct symplectic leapfrog for point masses, but allocates two `DoubleVector3[]` arrays per step (GC churn) and has no scene integration. |
| 7 | Rocket propulsion & mass | `RocketFlightState.cs` (`Advance`, `SetThrottle`, `ToggleEngine`, `Stage`) | `RocketGameplay.AdvanceRocket` every `Update`; EditMode `RocketGameplayStateTests` | **B** | Real SI thrust/ISP/mass-flow equations with bounded substeps and fuel exhaustion. **Defects:** gravity vector computed once per frame (stale during long steps); semi-implicit Euler rather than RK4; no atmospheric drag; no TWR or Tsiolkovsky Δv; `Stage()` magically scales `DryMassKg`/`FuelKg`/`MaxThrustN` rather than representing real hardware. |
| 8 | Staging & separation | `RocketFlightState.Stage()` | Key `T` → `RocketGameplay.HandleInput` → `rocket.Stage()` | **C** | Shuts down engine and decrements stage count, but no part graph, no jettisoned physical debris object, no mass continuity of a spawned stage. Class is explicitly documented as "Arcade rocket flight state". |
| 9 | Launch / ascent | `RocketGameplay.cs` (`AdvanceRocket`, `ConstrainToSurface`, `SyncRocketOrientation`) | `Update` → `HandleInput` → `AdvanceRocket`; PlayMode `RocketGameplayTests` | **B** | Real gravity turn is **not** simulated: visual orientation is derived from radial/velocity vectors while thrust direction equals that visual up vector; surface constraint clamps radius and cancels downward radial velocity (no impact detection/destruction). No pad, no guidance, no fairing, no staging events, no ascent profile. |
| 10 | Orbital manoeuvres / nodes / prediction | None | — | **E** | No impulse application, node planning, Hohmann transfer, or trajectory line. |
| 11 | EVA | `GameplaySession.cs` (`Undock`, `MoveEva`, `Dock`), `RocketGameplay.cs` (`Undock`, `ReadEvaAcceleration`, `SyncVisuals`) | Key `E` → `Undock`; WASD/Space/Q → `MoveEva`; EditMode + PlayMode tests | **C** | **Violates directive 7.1:** during EVA `RocketGameplay.Update` skips `AdvanceRocket`, freezing the rocket; astronaut position is rocket-local with damped kinematic velocity, not an independent inertial body with gravity/orbital velocity. Docking checks distance ≤ 5 m only, no relative velocity or alignment check. |
| 12 | Docking | `GameplaySession.Dock` / `CanDock` | Key `E` in EVA | **C** | Distance gate only; no relative-speed, axis alignment, contact, or joint state. |
| 13 | Camera system | `RocketGameplay.SyncCamera` (interior/exterior/EVA), `OrbitalGame.SyncCamera` | `Update` → `SyncVisuals` → `SyncCamera`; key `F` | **B** | Three modes with instant switching and floating-origin-aware positioning; no smooth blending, free camera, surface/nav camera, or scale-adaptive near/far planes. Hardcoded offsets. |
| 14 | UI / HUD / telemetry | `RocketGameplay.OnGUI` (IMGUI) | OnGUI each frame | **C** | Displays real throttle, engine, fuel, stages, speed, altitude, EVA offset, dock availability. No navball, orbit map, manoeuvre panel, event log, settings, or camera-relative nav data; no scene-based UI assets. |
| 15 | Input | `UnityEngine.InputSystem.Keyboard`, `GameBootstrap` | `RocketGameplay.HandleInput` | **B** | `activeInputHandler: 1` verified in CI; keyboard works. No mouse/gamepad, no action map asset, no rebinding. |
| 16 | Celestial bodies / planets / surfaces | None (only `OrbitalGame` constants for Earth μ and radius) | — | **E** | No Earth/Moon/Mars/Sun objects, no orbital elements for bodies, no surfaces, no LOD, no procedural terrain or clouds. |
| 17 | HDRP rendering / materials / VFX | `Assets/Settings/HDRP/README.md` instructions only; empty folders | — | **D** | HDRP package in manifest, but **no generated HDRP pipeline asset** configured in Graphics/Quality settings; no materials, normal maps, shaders, skybox, lighting volume, particles, or post-processing. Scene uses default built-in simple camera/light. |
| 18 | Audio | `Assets/_Project/Audio/.gitkeep` | — | **E** | No audio assets or audio manager; vacuum propagation constraint not applicable yet. |
| 19 | Save / load | None | — | **E** | No persistence. |
| 20 | Graphics quality tiers | None | — | **E** | No Low/Medium/High/Ultra settings. |
| 21 | CI/CD & validation | `.github/workflows/build.yml`, `tools/validate_project.py`, `Assets/_Project/Editor/BuildScript.cs` | GitHub Actions on push/PR/tag | **A** | Static validation, EditMode+PlayMode (`testMode: all` pinned GameCI CLI `v0.1.86`, generation-4 Unity 6.7 images), StandaloneWindows64 Mono build, tagged release. 8 consecutive green runs. Visual player run and tag-based release verification not yet performed. |
| 22 | Tests | 22 EditMode + 4 PlayMode methods across 6 files | Executed by CI | **B** | Strong coverage of pure orbital math and gameplay state transitions; no tests for warp integration, drag-augmented rocket ascent, trajectory prediction, EVA inertial physics, or docking dynamics. |

## 4. Technical risk register

| Risk | Severity | Evidence | Mitigation |
| --- | --- | --- | --- |
| Two parallel physics states (`OrbitalFlightModel` vs `RocketFlightState`) with one-way sync; exact propagator unused in playable scene | **High** | `RocketGameplay.EnsureInitialized` sets `AutomaticSimulation = false`; `AdvanceRocket` calls `SetVesselState` | Unify on a single RK4 double-precision ascent/re-entry integrator driven by one `FlightEnvironment`, using analytic two-body propagation for coast/prediction |
| Time warp does not affect gameplay simulation; potential `Time.deltaTime` spikes | **High** | `TimeController` mutates `Time.timeScale`; `RocketGameplay` clamps `deltaTime` to 0.25 s | Keep `Time.timeScale = 1`, drive physics from `unscaledDeltaTime * CurrentScale` with an explicit substep budget |
| No aerodynamic drag/rotation/heating in launch | **High** | `RocketGameplay.AdvanceRocket` passes only gravity + thrust | Add `FlightEnvironment` with rotating atmosphere, density, and ballistic coefficient into rocket RK4 |
| EVA freezes the spacecraft | **High** | `Update` skips `AdvanceRocket` in EVA mode | Give EVA astronaut its own inertial double-precision state integrated in the same substep loop; dock on relative position + speed + alignment |
| Circular dependency between visual orientation and thrust direction | **Medium** | `SyncRocketOrientation` sets `vessel.rotation` from velocity; `AdvanceRocket` uses `rocket.Position.Normalized` as thrust direction (always radial out, ignoring visual pitch) | Introduce explicit physical attitude state + throttle/engine gimbal vector; visual follows physics |
| HDRP not actually initialized in scene or CI | **High** | No `HDRenderPipelineAsset` in repo; `Assets/Settings/HDRP/` contains README + `.gitkeep` only | One-time Editor HDRP Wizard setup, commit generated assets, then enable Camera-Relative Rendering and physically based sky |
| No local Unity/compiler | **Medium** | Sandbox has only Python + Git | Every C# change verified through GitHub Actions; static validator + careful API usage |
| CI license dependency on personal account activation | **Medium** | No `UNITY_LICENSE`/`UNITY_SERIAL` secrets; runs pass via `UNITY_EMAIL`/`UNITY_PASSWORD` | Document and keep current activation path; add `UNITY_SERIAL` if license type changes |
| Exposed PAT in chat | **Medium** | Token was provided in plaintext by user | Never written to repo; rotate after session; CI uses `secrets` |
| GC churn in physics loops | **Low/Medium** | `AtmosphericDrag.StepRungeKutta4` allocates `Func` closure; `NBodyIntegrator` allocates arrays per step | Replace delegates with static in-placeRK4 for hot path; pool buffers (later optimization phase) |

## 5. Roadmap (mapping directive phases 1–10 to actual state)

### PHASE 1 — Foundation (status: ~70%, target of current increment)
- [x] Unity 6.7 + HDRP manifest pins, Input System backend, LFS, CI with real tests + Windows build, static validator.
- [x] Double-precision `DoubleVector3`, `FloatingOrigin`, `TimeController` ladder.
- [ ] Unified `FlightEnvironment` (Earth/Moon/Mars μ, radius, rotation, atmosphere).
- [ ] Decouple time warp from `Time.timeScale` + explicit substep budget.
- [ ] One-time Editor HDRP Wizard setup + generated assets (requires local Unity Editor — **external prerequisite**).

### PHASE 2 — Orbital Physics (status: ~55%, next after Phase 1)
- [x] Exact two-body universal-variable propagator, Keplerian elements, exponential atmosphere + RK4 drag, symplectic N-body leapfrog.
- [ ] Connect exact propagator to active playable gameplay; apoapsis/periapsis/period HUD; physics-based trajectory prediction.
- [ ] RK4 ascent/re-entry integrator with rotating atmosphere, drag, and surface impact handling.
- [ ] High-warp coasting substep budget and integration error tests (energy drift).

### PHASE 3 — Rocket Engineering
- [ ] Part/vessel data model (stages, tanks, engines with thrust/ISP/flow type, fairings, payload).
- [ ] Real stage separation producing an independent physical object with continuous kinematics.
- [ ] Pre-launch checklist, ignition spool-up, thrust gimbal, burn control.

### PHASE 4 — Flight Control
- [ ] Explicit attitude control (pitch/yaw/roll, SAS stabilization), navball, camera modes with smooth blending.
- [ ] Telemetry HUD driven exclusively by physical state; event log, simulation settings.

### PHASE 5 — Space Operations
- [ ] Manoeuvre nodes, Δv calculations (Hohmann, inclination change), predicted trajectory line.
- [ ] Inertial EVA astronaut with independent orbital state; relative-velocity/alignment-gated docking.

### PHASE 6 — Planetary Systems
- [ ] Earth/Moon/Mars/Sun bodies with correct μ, radii, rotation, orbital parameters; surface/LOD/atmosphere rendering.

### PHASE 7 — HDRP Visual Overhaul
- [ ] HDRP pipeline assets, procedural planet noise/normal/roughness maps, PBR vehicle materials, contact shadows, volumetric atmosphere, physically motivated particles/post-processing, quality tiers.

### PHASE 8 — UI/UX
- [ ] Cohesive flight deck UI (replacing raw IMGUI), orbit map, staging panel, mission info.

### PHASE 9 — Audio & Polish
- [ ] Cabin/UI audio, engine vibration conducted through structure (no vacuum sound between objects), warnings.

### PHASE 10 — QA & Optimization
- [ ] Full EditMode/PlayMode/Integration suite, performance profiling, shader variant review, tagged release build verification.

## 6. Immediate engineering decision for the next commit

**Chosen approach:** incrementally replace the arcade integration path with one physically coherent, double-precision RK4 core driven by `FlightEnvironment`, while keeping all currently passing public APIs and tests intact (additive overloads). Rejected alternatives: (a) rewriting LaunchScene from scratch — high risk, loses verified CI/guids/bootstrap; (b) switching directly to `TwoBodyPropagator` for powered ascent — analytically incorrect with continuous thrust and drag; (c) raising `Time.timeScale` further — breaks frame stability and does not add substepping.

**Acceptance criteria for this increment:**
1. `FlightEnvironment` with Earth/Moon/Mars constants, gravity, rotating-atmosphere velocity, density, drag.
2. `RocketFlightState` RK4 integration through `FlightEnvironment` + Δv/TWR/mass-flow telemetry.
3. `TimeController` no longer drives `Time.timeScale`; warp applied to physics with bounded substep budget in `RocketGameplay` and `OrbitalGame`.
4. `OrbitalElements` apoapsis/periapsis helpers + hyperbolic period fix; `TrajectoryPrediction` analytic sampling.
5. LaunchScene HUD shows real orbital/propulsion telemetry (apoapsis, periapsis, Δv, TWR, density, warp).
6. New EditMode tests; all existing 22 EditMode + 4 PlayMode tests preserved; static validator + GitHub Actions green.
