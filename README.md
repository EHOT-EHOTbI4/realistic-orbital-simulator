# Realistic Orbital Simulator

Фотореалистичный космический симулятор в духе жанра «собери ракету и выйди
на орбиту» на **Unity 6.7 LTS (6000.7.0f1) + HDRP 17.7.0**. В проекте используются
только реальные астрономические названия (Земля, Луна, Марс, Солнце) и нейтральные
инженерные обозначения деталей.

> Статус: **Stage 1 foundation**. В репозитории уже есть каркас Unity/HDRP,
> Git LFS, статическая проверка и CI/CD. Это ещё не готовый играбельный симулятор:
> для полного HDRP-скена нужен один раз запустить HDRP Wizard в Editor, а для
> облачных тестов и сборки — подтвердить подходящие Unity credentials
> (personal account или serial/license) в GitHub Secrets.
> Дорожная карта: [Docs/ROADMAP.md](Docs/ROADMAP.md).

## Стек

- Unity `6000.7.0f1`, HDRP `17.7.0`.
- Input System и Timeline `6.7.0` — версии, поставляемые с Unity 6.7.
- Целевая платформа CI: `StandaloneWindows64`; backend — Mono.
- Double-precision орбитальная математика (`DoubleVector3`) и Floating Origin —
  foundation для Stage 2, не полноценная орбитальная физика.
- Git LFS для моделей, текстур и аудио.
- GitHub Actions + GameCI для EditMode/PlayMode-тестов и Windows-сборки.

## Структура

```
Assets/
  _Project/
    Editor/       BuildScript (CI entry point, explicit failure exit code)
    Scenes/       LaunchScene
    Scripts/Core/ DoubleVector3, FloatingOrigin, TimeController
    Tests/EditMode/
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
- `StandaloneWindows64` через `game-ci/unity-builder@v5.0.1`;
- кэш `Library` с отдельными ключами для tests и target platform;
- тег `v*`: ZIP Windows-билда и публикация в GitHub Releases через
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
не читались и не выводились. Test job уже подтвердил успешную personal account
activation в Unity 6.7.

### Секреты и токены

GitHub-токен для пушей используется только локально в изолированной среде;
в файлы проекта он не записывается. `.gitignore` исключает `.env*`, `*.ulf`,
`*.key`, `*.pem` и другие credential files. Статический job также сканирует текстовые файлы
на известные шаблоны токенов.

## Git LFS

`.gitattributes` настроен для `.fbx`, `.glb`, `.blend`, текстур
(`*.png`, `*.jpg`, `*.exr`, `*.hdr` и др.), аудио и архивов.
После `git lfs install` новые тяжёлые файлы подхватятся автоматически.
