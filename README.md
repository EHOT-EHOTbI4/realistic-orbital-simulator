# Realistic Orbital Simulator

Фотореалистичный космический симулятор в духе жанра «собери ракету и выйди
на орбиту» на **Unity 6.7 LTS (6000.7.0f1) + HDRP 17.7.0**, с настоящей
Солнечной системой: Земля, Луна, Марс, Солнце. Используются только реальные
астрономические названия и нейтральные инженерные обозначения деталей.

> Статус: **Этап 1** - инициализация проекта, Git LFS и CI/CD.
> Дорожная карта: [Docs/ROADMAP.md](Docs/ROADMAP.md)

## Стек

- Unity `6000.7.0f1`, HDRP `17.7.0` (Camera-Relative Rendering, Physically
  Based Sky, Physical Light Units, ACES + Bloom + Lens Flare - после
  одноразовой настройки HDRP-ассетов, см. ниже)
- Двойная точность орбитальной математики (`DoubleVector3`) + Floating Origin
- Git LFS для моделей/текстур/аудио, GitHub Actions + GameCI для сборки
- Целевая платформа: `StandaloneWindows64`

## Структура

```
Assets/
  _Project/
    Editor/       BuildScript (CI entry point)
    Scenes/       LaunchScene
    Scripts/Core/ DoubleVector3, FloatingOrigin, TimeController
    Tests/EditMode/
    Models/ Textures/ Materials/ Prefabs/ VFX/ Audio/ UI/
  Settings/HDRP/  сгенерированные HDRP-ассеты (после первого открытия в редакторе)
Packages/manifest.json
ProjectSettings/
.github/workflows/build.yml
Docs/ROADMAP.md
```

## Локальный запуск

1. Установите Git LFS: `git lfs install`
2. Откройте проект в Unity Hub (редактор **6000.7.0f1**).
3. При первом открытии редактор дополнит `ProjectSettings/*.asset`,
   сгенерирует `Packages/packages-lock.json` и `*.meta` - закоммитьте их.
4. HDRP (один раз): `Window > Rendering > High Definition RP > HDRP Wizard`,
   назначьте созданный ассет в `Project Settings > Graphics` и Quality,
   закоммитьте ассеты из `Assets/Settings/HDRP/`. Детали:
   `Assets/Settings/HDRP/README.md`.

## CI/CD (GitHub Actions)

`.github/workflows/build.yml`:

- `push` в `main` и `pull_request`: кэш `Library`, EditMode- и PlayMode-тесты
  (`game-ci/unity-test-runner@v4`), сборка `StandaloneWindows64`
  (`game-ci/unity-builder@v4`, метод `OrbitalSimulator.Editor.BuildScript.BuildWindows64`)
- тег `v*`: тот же билд упаковывается в ZIP и публикуется в GitHub Releases
  (`softprops/action-gh-release@v2`)

### Обязательные секреты репозитория

Без них GameCI не сможет активировать Unity, и сборка упадёт на лицензии
(это ограничение Unity/GameCI, а не кода):

`Settings > Secrets and variables > Actions`:

- `UNITY_LICENSE` - содержимое файла `Unity_lic.ulf` после ручной активации
  в Unity Hub на любой машине
- `UNITY_EMAIL` - e-mail аккаунта Unity
- `UNITY_PASSWORD` - пароль аккаунта Unity (рекомендуется без спецсимволов)

### Секреты и токены

Токены в репозиторий не коммитим никогда: `.gitignore` исключает `.env*`,
`*.ulf`, `*.key`, `*.pem` и т.д. GitHub-токен для пушей используется только
локально в credential helper окружения, в файлы проекта он не пишется.

## Git LFS

`.gitattributes` уже настроен: `*.fbx`, `*.glb`, `*.blend`, текстуры
(`*.png/*.jpg/*.exr/*.hdr/*.psd/...`), аудио и архивы хранятся в LFS.
После `git lfs install` новые тяжёлые файлы подхватятся автоматически.
