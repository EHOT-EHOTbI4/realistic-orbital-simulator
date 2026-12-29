# Gameplay smoke increment report

## Scope implemented

The combined playable smoke increment adds:

- `RocketFlightState`: bounded thrust integration, fuel consumption, engine
  shutdown and staging.
- `GameplaySession`: rocket interior, rocket exterior, local EVA, undocking,
  docking, and reset transitions.
- `RocketGameplay`: Input System keyboard controls, surface constraint, local
  EVA camera/visual handling, rocket controls, and a simple IMGUI HUD.
- `GameBootstrap`: LaunchScene runtime wiring for the gameplay controller.
- EditMode state tests and a PlayMode initialization/EVA/docking/surface test.

This is a smoke increment, not the complete HDRP simulator or full orbital EVA
system. EVA holds the rocket state while the astronaut moves in rocket-local
coordinates. Detailed modular/PBR assets and the one-time HDRP Editor setup
remain pending.

## Controls

| Input | Action |
| --- | --- |
| W / S | Increase / decrease throttle |
| Space | Toggle engine (rocket mode); up in EVA |
| T | Jettison the current smoke stage |
| F | Toggle cockpit/exterior camera mode |
| E | Undock for EVA; dock when close |
| R | Reset the smoke flight |
| EVA WASD | Move along rocket-local forward/right axes |
| EVA Space / Q | Move along rocket-local up/down axes |

## Verified results

Code checkpoint: `5ec10531a1ede0f0c6265a7aaea4a62c79408133`.

GitHub Actions run: [52440079828](https://github.com/EHOT-EHOTbI4/realistic-orbital-simulator/actions/runs/52440079828)
— **Success**.

| Check | Result |
| --- | --- |
| Static project validation | Passed (job `162220702123`) |
| EditMode tests | Passed; 22 test methods in the test assembly |
| PlayMode tests | Passed; 4 test methods in the test assembly |
| StandaloneWindows64 build | Passed (job `162222215880`) |
| Test artifact | `test-results`, ID `18110708626`, 40,509 bytes |
| Windows artifact | `Windows-main`, ID `18111091537`, 40,381,748 bytes |

The new gameplay code was compiled by Unity in CI and the EditMode/PlayMode
job passed. A visual Windows player run and tag-based GitHub Release verification
have not been performed.

## Security

The supplied GitHub token was used only in an ephemeral sandbox credential
helper for Git push. Its value was not written to repository files, `.env`,
build output, or public configuration. Because it was exposed in chat, it
should be rotated.
