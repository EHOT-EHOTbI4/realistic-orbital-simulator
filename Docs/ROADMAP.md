# Roadmap

Original naming only: real astronomical bodies (Earth, Moon, Mars, Sun)
and neutral engineering part names. No third-party trademarks.

## Visual Overhaul (2026-12-31)

Полноценная визуальная переработка по фазам Ф0–Ф10: аудит и
художественное направление зафиксированы в
[VISUAL_OVERHAUL.md](VISUAL_OVERHAUL.md); дальше — материалы и
геометрический фундамент, модели ракеты, terrain/окружение, космодром,
освещение, интерфейс, камера, астронавт, анимации и полировка.
Каждый этап: запуск, скриншоты, проверка по критериям качества, PR.

## Stage 1 — Initialization, LFS and CI/CD

- [x] Unity `6000.7.0f1` project skeleton and HDRP `17.7.0` manifest.
- [x] Unity 6.7 Input System/Timeline `6.7.0` package pins.
- [x] Folder layout under `Assets/_Project` and stable GUIDs for missing `.meta` files.
- [x] `.gitignore` (Unity, build outputs and secrets) and `.gitattributes` (Git LFS).
- [x] CI workflow with Library cache, one EditMode+PlayMode invocation
      (`testMode: all`), StandaloneWindows64 build, StandaloneLinux64 build
      (IL2CPP, образ linux-il2cpp), ZIP and GitHub Release on
      `v*` tags.
- [x] GameCI CLI `v0.1.86`, test runner `v4.4.1`, builder `v6.0.1`;
      explicit Unity 6.7 generation-4 container images.
- [x] `BuildScript.BuildWindows64`: Mono backend, build-result validation,
      artifact existence check and explicit non-zero failure exit.
- [x] Dependency-free static validation: `python3 tools/validate_project.py`.
- [x] Explicit valid Input System backend (`activeInputHandler: 1`) and CI log check.
- [ ] One-time Editor setup: run HDRP Wizard, assign the generated pipeline,
      and commit generated HDRP assets, `Packages/packages-lock.json` and
      any editor-regenerated settings/meta files.
- [x] Verify the available Unity account activation method in CI run
      `52330830064` using `UNITY_EMAIL` and `UNITY_PASSWORD`. `UNITY_SERIAL` or
      a suitable license file remains optional for other license types.
- [x] Verify licensed CI: EditMode `17/17`, PlayMode `3/3`, and the
      StandaloneWindows64 player artifact. Full Stage 1 still requires the
      one-time Editor HDRP setup above.

## Stage 2 — Physics and orbital mechanics

- [x] Double-precision vector and floating-origin foundation.
- [x] Time-warp ladder foundation.
- [x] Double-precision two-body propagation, Keplerian elements, atmospheric
      drag/RK4 and N-body integrator foundations.
- [x] Deterministic `OrbitalFlightModel` and LaunchScene `OrbitalGame` smoke
      bootstrap with floating-origin vessel/camera sync (CI run `52330830064`).
- [x] Playable gameplay smoke increment: interior/exterior camera modes, local
      EVA/undocking/docking, throttle/engine/staging, simple HUD and tests
      (CI run `52440079828`). EVA remains rocket-local and holds rocket state.
- [x] `FlightEnvironment` (Earth/Moon/Mars gravity, rotating exponential
      atmosphere), RK4 powered ascent/drag integration in `RocketFlightState`,
      warp decoupled from `Time.timeScale` with bounded substep budgeting,
      apoapsis/periapsis helpers and analytic `TrajectoryPrediction`; physics
      telemetry in the LaunchScene HUD (verified: main `387ca7b`, CI run
      `52670672982`, EditMode 32/32, PlayMode 5/5, Windows build).
- [x] Физическое состояние корабля: сборка из деталей, Эйлерова динамика
      ориентации, SAS, кардан двигателя, управление игрока (I/K/J/L/U/O, B, V);
      манёвровые узлы с исполнением реальными двигателями и рендер траектории.
      Проверено на `bc0ae91` (CI run `52722317878`).
- [x] Инерциальный EVA: астронавт — независимое тело под гравитацией,
      ракета продолжает лететь, стыковка по расстоянию и относительной скорости.
- [ ] High-warp substep budgeting for N-body/planetary scenes and
      camera-relative rendering verification.

## Stage 3 — Models and PBR textures

- [ ] Starter part set: command module, tanks, engine (HDRP VFX plume),
      decouplers, parachutes and landing legs with neutral names, LODs and clean UVs.
      Физическая модель деталей и стартовый корабль уже есть (`RocketAssembly`,
      `RocketPart`, `EngineModel`); их визуализация в сцене пока примитивная
      (по одному примитиву на деталь), полноценные модели/PBR/LOD pending.
      Парашюты и посадочные ноги отсутствуют.
- [ ] Full PBR sets per material: Albedo, Normal, HDRP Mask Map and Emissive.
- [x] Procedural Earth/Moon/Mars albedo, Fresnel atmosphere shells and
      day-to-space skybox (`PlanetVisuals`, `Tools/generate_planet_textures.py`,
      heavy binaries through Git LFS).
- [x] Local terrain at the launch pole: one heightmap drives both the mesh
      (`TerrainView`) and surface contact physics (`TerrainModel` in
      `RocketFlightState`/`GameplaySession`), procedural albedo+normal with
      roads and concrete aprons (`Tools/generate_terrain.py`).
- [x] Shared PBR material library (Built-in RP for now; HDRP migration is a
      separate editor step): painted metal, concrete, asphalt, dark/rusted
      metal, hazard stripes (`MaterialLibrary`, `Tools/generate_materials.py`).
      Rocket parts are already repainted through it.
- [ ] Height maps, layered clouds and full PBR sets.

## Stage 4 — VAB and flight UI

- [ ] Assembly editor (VAB) with node snapping; staging as a data model exists
      (`RocketAssembly` nodes + physical `StageSeparationController`), editor UI pending.
- [x] Per-stage TWR and delta-v (rocket equation over the physical assembly),
      mass budget in HUD.
- [x] Simple flight HUD and keyboard smoke controls (CI run `52440079828`),
      extended with attitude/SAS state, apoapsis/periapsis, Δv plan and EVA relative velocity.
- [x] Manoeuvre nodes (plan + execute) and trajectory line rendering (smoke level).
- [ ] Flight HUD: navball, full orbit map.

## Stage 5 — Polish and release build

- [ ] HDRP frame optimization and shader-variant stripping review.
- [ ] Scripted smoke flight: launch, low Earth orbit and re-entry.
- [ ] Tagged release build through GitHub Actions (`v*`).
