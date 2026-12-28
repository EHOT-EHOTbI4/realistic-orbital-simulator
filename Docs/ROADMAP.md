# Roadmap

Original naming only: real astronomical bodies (Earth, Moon, Mars, Sun)
and neutral engineering part names. No third-party trademarks.

## Stage 1 - Initialization, LFS, CI/CD (this commit)
- [x] Unity 6000.7.0f1 project skeleton (ProjectVersion, manifest with HDRP 17.7.0)
- [x] Folder layout under `Assets/_Project`
- [x] `.gitignore` (Unity + secrets) and `.gitattributes` (Git LFS for models/textures/audio)
- [x] `.github/workflows/build.yml`: cache `Library`, EditMode+PlayMode tests,
      StandaloneWindows64 build via game-ci/unity-builder@v4, ZIP + GitHub Release on `v*` tags
- [x] `BuildScript.BuildWindows64` CI entry point + launch-scene bootstrap
- [ ] One-time, in Editor 6000.7.0f1: run HDRP Wizard, commit generated
      `Assets/Settings/HDRP/*.asset` + regenerated `ProjectSettings/*.asset`,
      `Packages/packages-lock.json` and editor-generated `*.meta` files
- [ ] Add GitHub secrets: `UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`
      (see README) - CI builds go green only after this

## Stage 2 - Physics & orbital mechanics
- [ ] Double-precision state (DoubleVector3 - landed as foundation)
- [ ] Floating origin system (origin bookkeeping landed; full body/physics integration next)
- [ ] N-body gravity for Earth/Moon/Mars/Sun, atmospheric drag model
- [ ] Orbit propagation with substepping at high warp (TimeController ladder landed)
- [ ] Camera-Relative Rendering verification under HDRP

## Stage 3 - Models & PBR textures
- [ ] Starter part set: command module, tanks, engine (HDRP VFX plume),
      decouplers, parachutes, landing legs - neutral names, LODs, clean UVs
- [ ] Full PBR sets per material: Albedo, Normal, MaskMap (HDRP Lit), Emissive
- [ ] Earth/Moon height+albedo, seamless star skybox, layered clouds
      (all heavy binaries via Git LFS)

## Stage 4 - VAB + flight UI
- [ ] Assembly editor with node snapping, staging
- [ ] Per-stage TWR and delta-v (rocket equation), mass budget
- [ ] Flight HUD: navball, orbit map (apoapsis/periapsis), manoeuvre nodes

## Stage 5 - Polish & release build
- [ ] HDRP frame optimization, shader-variant stripping review
- [ ] Scripted smoke flight: launch -> LEO -> re-entry
- [ ] Tagged release build via GitHub Actions (`v*`)
