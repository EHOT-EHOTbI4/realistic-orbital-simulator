# Realistic Orbital Simulator

Фотореалистичный космический симулятор в духе жанра «собери ракету и выйди
на орбиту» на **Unity 6.7 LTS (6000.7.0f1) + HDRP 17.7.0**. В проекте используются
только реальные астрономические названия (Земля, Луна, Марс, Солнце) и нейтральные
инженерные обозначения деталей.

> Статус: **Stage 1 Foundation + Stage 2 orbital physics foundation + Phase 2/3
> (ориентация, сборка, отделение ступеней, манёвровые узлы)**.
> Main `bc0ae91` прошёл CI run `52722317878`: static validation, EditMode
> (`54/54`), PlayMode (`8/8`) и StandaloneWindows64 build. Физика взлёта
> интегрируется RK4 в `FlightEnvironment` (гравитация, вращающаяся атмосфера,
> сопротивление, расход топлива), time warp не масштабирует `Time.timeScale`,
> а лимитируется бюджетом подшагов; HUD показывает реальные орбитальные и
> ракетные параметры. Текущий инкремент (ветка `phase4-inertial-eva`):
> инерциальный EVA — астронавт является независимым телом, ракета продолжает
> лететь во время EVA, стыковка требует расстояние ≤5 м и относительную
> скорость ≤0,5 м/с; исправлено направление импульса отделения ступени,
> визуализация ракеты строится по физическим деталям сборки.
> Планеты, атмосферы и небо уже в сцене (ветка `planet-visuals`): Земля,
> Луна и Марс в истинном масштабе с процедурными текстурами (генератор
> `Tools/generate_planet_textures.py`), Fresnel-оболочки атмосфер по границе
> cutoff физики, скайбокс «дневное небо → звёзды» по высоте.
> Это ещё не полный симулятор: нет PBR-ассетов, собственной ориентации
> астронавта, сохранений и однократного HDRP Wizard в Editor.
> Отчёты: [Docs/AuditReport.md](Docs/AuditReport.md),
> [Docs/Phase1FoundationReport.md](Docs/Phase1FoundationReport.md),
> [Docs/GameplaySmokeReport.md](Docs/GameplaySmokeReport.md),
> [Docs/InertialEvaReport.md](Docs/InertialEvaReport.md).
> Дорожная карта: [Docs/ROADMAP.md](Docs/ROADMAP.md).
> Полное руководство для передачи проекта: [Docs/GameManual.md](Docs/GameManual.md).

## Стек

- Unity `6000.7.0f1`, HDRP `17.7.0`.
- Input System и Timeline `6.7.0` — версии, поставляемые с Unity 6.7.
- Целевые платформы CI: `StandaloneWindows64` (Mono) и `StandaloneLinux64` (IL2CPP — образа linux-mono для Unity 6.7 не опубликовано).
- Double-precision орбитальная математика (`DoubleVector3`, `DoubleQuaternion`),
  Floating Origin, two-body propagation, Keplerian elements, drag/RK4 и N-body
  foundations; `FlightEnvironment` + `RocketFlightState` (RK4, гравитация,
  вращающаяся атмосфера, расход топлива, Δv/TWR), `TimeController` с бюджетом
  подшагов, `TrajectoryPrediction` и физическая телеметрия в LaunchScene.
- Физическая сборка ракеты (`RocketAssembly`, `RocketPart`, `EngineModel`):
  массы, центр масс, инерция, общие баки ступеней, последовательное
  распределение топлива между двигателями; физическое отделение ступеней
  (`StageSeparationController`) с сохранением импульса.
- Ориентация и управление: Эйлерова динамика твёрдого тела
  (`RocketAttitudeState`), контроллер RCS/маховиков/кардана двигателя
  (`RocketAttitudeController`), SAS (`SASController`) с режимами и целью-оверлеем
  для манёвров.
- Манёвровые узлы: планирование (`ManeuverPlanner`, `ManeuverNode`, Hohmann),
  исполнение реальными двигателями и топливом с предполётной проверкой
  (`ManeuverExecutor`), рендер предсказанной и запланированной траекторий
  (`TrajectoryRenderer`).
- Инерциальный EVA (`GameplaySession`): астронавт — независимое тело под
  гравитацией и сопротивлением атмосферы, ракета летит одновременно,
  стыковка по расстоянию и относительной скорости.
- Input System backend явно включён через `activeInputHandler: 1`.
- Git LFS для моделей, текстур и аудио.
- GitHub Actions + GameCI для EditMode/PlayMode-тестов и Windows-сборки.

## Структура

```
Assets/
  _Project/
    Editor/       BuildScript (CI entry point, explicit failure exit code)
    Scenes/       LaunchScene
    Scripts/Core/ DoubleVector3, DoubleQuaternion, FloatingOrigin, TimeController,
                  TwoBodyPropagator, OrbitalElements, AtmosphericDrag, NBodyIntegrator,
                  OrbitalFlightModel, OrbitalGame, GameBootstrap, FlightEnvironment,
                  RocketFlightState, RocketAssembly, RocketPart, EngineModel,
                  RocketAttitudeState, RocketAttitudeController, SASController,
                  StageSeparationController, ManeuverNode, ManeuverPlanner,
                  ManeuverExecutor, TrajectoryPrediction, TrajectoryRenderer,
                  GameplaySession, RocketGameplay
    Tests/EditMode/ Orbital mechanics, flight model + gameplay state tests
    Tests/PlayMode/ Floating-origin, runner + OrbitalGame/gameplay smoke tests
    Models/ Textures/ Materials/ Prefabs/ VFX/ Audio/ UI/
  Settings/HDRP/  место для editor-generated HDRP assets
Packages/manifest.json
ProjectSettings/
tools/validate_project.py
.github/workflows/build.yml
Docs/ROADMAP.md
```

## Локальный запуск

1. Установите Git LFS: `git lfs install`.
2. Откройте проект в Unity Hub с редактором **6000.7.0f1**.
3. Дождитесь резолва пакетов; редактор создаст `Packages/packages-lock.json`
   и недостающие editor-generated файлы. Закоммитьте их после проверки.
4. Для полного HDRP-скена один раз выполните
   `Window > Rendering > High Definition RP > HDRP Wizard` и назначьте
   generated asset в `Project Settings > Graphics` и `Quality`.
   Подробности: `Assets/Settings/HDRP/README.md`.

### Управление в LaunchScene

В LaunchScene после запуска доступны клавиатурное управление и IMGUI HUD:

- `W` / `S` — throttle вверх/вниз; `Space` — двигатель вкл/выкл; `T` — отделение ступени.
- `I` / `K`, `J` / `L`, `U` / `O` — pitch/yaw/roll; `B` — обнулить команды ориентации; `V` — цикл режимов SAS.
- `G` — добавить манёвровый узел (+100 м/с про-град через 60 с).
- `F` — cockpit/exterior; `E` — выход в EVA / стыковка.
- `,` / `.` — уменьшить/увеличить time warp (физика с бюджетом подшагов).
- В EVA `WASD` и `Space`/`Q` работают ранцем вдоль локальных осей корпуса,
  но движение считается в инерциальной системе: ракета продолжает лететь,
  астронавт летит рядом под той же гравитацией. Стыковка (`E`) разрешена
  только при расстоянии ≤5 м и относительной скорости ≤0,5 м/с (HUD: `EVA REL V`).
- `R` — сброс полёта.

Полный отчёт о smoke-инкременте: [Docs/GameplaySmokeReport.md](Docs/GameplaySmokeReport.md);
об инкременте инерциального EVA: [Docs/InertialEvaReport.md](Docs/InertialEvaReport.md).

### Статическая проверка без Unity

```bash
python3 tools/validate_project.py
```

Она проверяет skeleton, версии пакетов, build scene, CI pins, Git LFS и
случайно попавшие в текстовые файлы credential patterns. Это не заменяет
компиляцию и тесты в Unity Editor.

## CI/CD (GitHub Actions)

`.github/workflows/build.yml`:

- `push` в `main`, `pull_request` и ручной `workflow_dispatch`;
- отдельный статический job без Unity;
- один запуск EditMode + PlayMode (`testMode: all`) через
  `game-ci/unity-test-runner@v4.4.1`, без конкуренции за personal-license seat;
- pinned GameCI CLI `v0.1.86` и явные образы generation 4 для Unity 6.7;
- coverage отключён через `GAME_CI_COVERAGE_ENABLED: 'false'` (не через
  проблемный input `coverageEnabled: false`);
- `StandaloneWindows64` (Mono, образ windows-mono) и `StandaloneLinux64`
  (IL2CPP, образ linux-il2cpp) через `game-ci/unity-builder@v6.0.1`;
  методы сборки: `BuildScript.BuildWindows64` / `BuildScript.BuildLinux64`;
- кэш `Library` с отдельными ключами для tests и target platform;
- тег `v*`: ZIP Windows- и Linux-билдов и публикация в GitHub Releases через
  `softprops/action-gh-release@v2`.

`BuildScript.BuildWindows64` явно выбирает Mono backend, проверяет результат
`BuildPipeline.BuildPlayer` и вызывает `EditorApplication.Exit(1)` при ошибке,
чтобы custom build method не мог ошибочно вернуть успех.

### Обязательные секреты репозитория

Текущий GameCI CLI `v0.1.86` поддерживает account activation для personal
license через `UNITY_EMAIL` и `UNITY_PASSWORD`. Для professional/Plus или
machine-bound license могут потребоваться `UNITY_SERIAL` либо `UNITY_LICENSE`.

`Settings > Secrets and variables > Actions`:

- `UNITY_EMAIL` — e-mail аккаунта Unity;
- `UNITY_PASSWORD` — пароль аккаунта Unity;
- `UNITY_SERIAL` или `UNITY_LICENSE` — только если выбран соответствующий
  тип лицензии.

На момент аудита в репозитории были найдены только `UNITY_EMAIL` и
`UNITY_PASSWORD`; `UNITY_LICENSE` и `UNITY_SERIAL` отсутствуют. Значения secrets
не читались и не выводились. Run `52330830064` подтвердил успешную personal account
activation в Unity 6.7 для tests и Windows player build; это не заменяет HDRP Editor setup.

### Секреты и токены

GitHub-токен для пушей используется только локально в изолированной среде;
в файлы проекта он не записывается. `.gitignore` исключает `.env*`, `*.ulf`,
`*.key`, `*.pem` и другие credential files. Статический job также сканирует текстовые файлы
на известные шаблоны токенов.

## Git LFS

`.gitattributes` настроен для `.fbx`, `.glb`, `.blend`, текстур
(`*.png`, `*.jpg`, `*.exr`, `*.hdr` и др.), аудио и архивов.
После `git lfs install` новые тяжёлые файлы подхватятся автоматически.
