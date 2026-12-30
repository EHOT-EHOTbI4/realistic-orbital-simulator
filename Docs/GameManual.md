# Realistic Orbital Simulator — руководство для передачи

> **Что это:** playable smoke increment космического симулятора на Unity.
> В нём уже можно запустить LaunchScene, управлять ракетой, переключать камеры,
> выходить в локальный EVA и возвращаться на борт.
>
> **Важно:** это ещё не готовый фотореалистичный симулятор полёта на орбиту.
> Визуалы и физика намеренно упрощены; список незавершённых частей — в разделе
> [Известные ограничения](#10-известные-ограничения).
>
> **Репозиторий:** https://github.com/EHOT-EHOTbI4/realistic-orbital-simulator
>
> Этот документ рассчитан на самостоятельное чтение. Для запуска и проверки
> игры не нужно разбираться в C#.

## 1. Шпаргалка: запустить и сыграть

### Быстрый старт в Unity

1. Установите **Unity Hub** и редактор **Unity 6000.7.0f1**.
2. Если работаете с Git-клоном, установите **Git LFS**: `git lfs install`,
   затем при необходимости `git lfs pull`.
3. Откройте корень репозитория через **Open from disk / Add project** в Unity Hub.
4. Дождитесь импорта и восстановления пакетов из `Packages/manifest.json`.
5. Откройте сцену:
   `Assets/_Project/Scenes/LaunchScene.unity`.
6. Нажмите **Play**.

Для обычного smoke-запуска подробная HDRP-постобработка не обязательна.
Для полной визуальной настройки см. раздел [HDRP и визуалы](#8-hdpr-и-визуалы).

### Управление — основная шпаргалка

| Клавиша | Rocket mode | EVA mode |
| --- | --- | --- |
| `W` / `S` | Увеличить / уменьшить throttle | Вперед / назад по локальной оси ракеты |
| `A` / `D` | Не используется | Влево / вправо по локальной оси ракеты |
| `Space` | Включить или выключить двигатель | Двигаться вверх по локальной оси |
| `Q` | Не используется | Двигаться вниз по локальной оси |
| `T` | Jettison текущий smoke stage | Не используется |
| `F` | Переключить cockpit / exterior camera | Не используется |
| `E` | Undock и перейти в EVA | Попытаться dock, если astronaut рядом |
| `R` | Сбросить smoke flight | Сбросить smoke flight |

**Первый взлёт:** увеличьте throttle клавишей `W`, включите двигатель `Space`.
Если ракета не отрывается, увеличьте throttle: нужна тяга больше веса
(TWR больше 1). Не забудьте, что `T` выключает двигатель и обнуляет throttle.

### HUD

В левом верхнем углу отображаются:

- `MODE` — текущий режим;
- `THROTTLE` и `ENGINE` — тяга и состояние двигателя;
- `FUEL` и `STAGES` — запас топлива и число smoke stages;
- `SPEED` и `ALT` — скорость в м/с и высота над поверхностью Земли;
- `EVA OFFSET` и `DOCK` — расстояние astronaut от ракеты и возможность docking.

Управление только клавиатурное; мышь и gamepad в этом increment не настроены.

## 2. Что происходит в игре

### Начальное состояние

| Параметр | Значение smoke scene |
| --- | --- |
| Ракета | Упрощённый примитивный визуал |
| Старт | Приблизительно 100 м над поверхностью Земли |
| Начальная скорость | 0 м/с |
| Сухая масса | 10 000 кг |
| Топливо | 5 000 кг |
| Двигатель | Выключен |
| Throttle | 0 % |
| Smoke stages | 2 |
| Максимальная тяга | 200 000 Н |

Если двигатель не включён, ракета будет опускаться к поверхности. Ограничение
поверхности не позволяет провалиться ниже неё; для взлёта нужна достаточная тяга.
При начальной массе полная тяга даёт ориентировочный TWR около **1,36** — это
только smoke-balanced значение, не полноценный расчёт миссии.

### Типовой игровой цикл

1. В режиме `RocketInterior` или `RocketExterior` настройте throttle.
2. Включите двигатель `Space` и наблюдайте за fuel, speed и altitude в HUD.
3. При необходимости используйте `T` для упрощённого staging.
4. Переключите камеру `F`, чтобы осмотреть ракету снаружи.
5. Для выхода используйте `E`; в EVA двигайтесь клавишами `WASD`, `Space`, `Q`.
6. Верните astronaut на расстояние не более **5 м** от ракеты и нажмите `E` для docking.
7. `R` возвращает к начальному состоянию smoke flight.

### Режимы

| Режим | Что видит игрок | Ограничение |
| --- | --- | --- |
| `RocketInterior` | Упрощённая cockpit camera | Детализированного интерьера кабины пока нет |
| `RocketExterior` | Внешняя camera вокруг ракеты | Ракета пока состоит из простых примитивов |
| `Eva` | Трёхмерный astronaut и локальное движение рядом с ракетой | Не полная относительная орбитальная EVA |

## 3. EVA и docking

- EVA — **локальный smoke mode**: состояние ракеты во время выхода удерживается.
- Координаты astronaut хранятся относительно локальных осей ракеты.
- Docking доступен, когда расстояние `EvaOffset` не превышает **5 м**.
- Начальное смещение после undocking составляет примерно 4 м, поэтому возврат
  возможен сразу; для настоящего перемещения используйте движения клавишами.
- При слишком большом расстоянии `DOCK` в HUD показывает `NO`; вернитесь
  короткими нажатиями противоположных клавиш и повторите `E`.
- Полная относительная орбитальная EVA, физические стыковочные узлы и аварийные
  сценарии в этот increment не входят.

## 4. Физика и orbital foundation

Для технического сопровождающего проекта уже есть фундамент:

- double-precision координаты и скорости в SI-единицах (`DoubleVector3`);
- Earth radius `6 371 000 м` и gravitational parameter `3.986004418e14`;
- two-body propagation, Keplerian elements, atmospheric drag/RK4 и N-body
  foundations;
- Floating Origin для уменьшения float-jitter при больших координатах;
- Time-warp ladder foundation.

**Но текущий rocket smoke loop не является полноценным ascent solver.**
Он использует упрощённую point-mass модель с gravity, thrust, fuel и staging.
Atmospheric flight, re-entry, полноценная орбита и высокий time warp ещё не
проверены как законченная игровая миссия.

## 5. Технический стек и структура проекта

### Стек

- Unity **6000.7.0f1**.
- HDRP **17.7.0**.
- Input System и Timeline **6.7.0**.
- Active Input Handling: **Input System Package (New)** (`activeInputHandler: 1`).
- CI Windows target: **StandaloneWindows64**, scripting backend **Mono**.
- Git LFS для тяжёлых моделей, текстур и аудио.

### Где что находится

| Путь | Назначение |
| --- | --- |
| `Assets/_Project/Scenes/LaunchScene.unity` | Основная играемая сцена |
| `Assets/_Project/Scripts/Core/` | Орбитальная математика, floating origin, состояние ракеты и runtime controls |
| `Assets/_Project/Tests/EditMode/` | Тесты состояния, орбитальной математики и smoke-логики |
| `Assets/_Project/Tests/PlayMode/` | PlayMode-тесты floating origin, OrbitalGame и gameplay loop |
| `Assets/_Project/Models/`, `Textures/`, `Materials/` | Место для будущих detailed/PBR assets |
| `Assets/Settings/HDRP/` | Инструкции и место generated HDRP assets |
| `Packages/manifest.json` | Зафиксированные пакеты Unity |
| `ProjectSettings/` | Настройки проекта и Input System backend |
| `.github/workflows/build.yml` | GameCI static validation, tests и Windows build |
| `Docs/ROADMAP.md` | Ordered roadmap и оставшиеся этапы |
| `Docs/GameplaySmokeReport.md` | Отчёт о проверенном gameplay smoke increment |

## 6. Локальная сборка Windows

1. Откройте проект в Unity 6000.7.0f1.
2. Откройте **File → Build Settings**.
3. Убедитесь, что `LaunchScene.unity` включена в список сцен.
4. Выберите **Standalone Windows**, target **Windows x86_64**.
5. Для совместимости с CI используйте scripting backend **Mono**.
6. Нажмите **Build And Run**.

CI также собирает исполняемый файл `OrbitalSimulator.exe`. Можно скачать готовый
artifact без локальной сборки:

1. Откройте **Actions → Build and test** в GitHub.
2. Выберите успешный запуск для нужного коммита.
3. Скачайте artifact **Windows-main**.
4. Распакуйте ZIP и запустите `OrbitalSimulator.exe` на Windows.

Artifact — это smoke build, а не финальный релиз с полным HDRP-скеном.

## 7. CI, тесты и релизы

`.github/workflows/build.yml` выполняет:

- статическую проверку проекта и проверку секретов;
- EditMode и PlayMode tests через GameCI;
- StandaloneWindows64 build;
- кэш `Library` для ускорения повторных запусков;
- при тегах `v*` — ZIP Windows build и публикацию в GitHub Releases.

Локальная статическая проверка:

```bash
python3 tools/validate_project.py
```

Она не заменяет Unity-тесты. Актуальные результаты и artifacts всегда смотрите
в **Actions → Build and test**; зафиксированный отчёт по gameplay находится в
[GameplaySmokeReport.md](GameplaySmokeReport.md).

## 8. HDRP и визуалы

HDRP package уже указан в манифесте. Для полной визуальной настройки один раз
выполните в Editor:

1. `Window → Rendering → High Definition RP → HDRP Wizard` — initialize.
2. `Project Settings → Graphics` — назначьте generated HDRP asset.
3. `Project Settings → Quality` — назначьте asset нужным tier.
4. Если отсутствуют global settings, используйте
   `Window → Rendering → High Definition RP → HDRP Global Settings → Create / Setup`.
5. Сохраните и закоммитьте generated `*.asset` файлы после проверки.

Целевые визуальные возможности: physically based sky, clouds, physical light
units, SSR/ray tracing где поддерживается, ACES, bloom, lens flare,
Camera-Relative Rendering и Floating Origin. **Их полная настройка и проверка
ещё не завершены.**

Требуемые будущие assets:

- modular rocket parts с LOD и чистыми UV;
- PBR sets: Albedo без baked shadows, Normal, HDRP Mask Map, Emissive;
- Earth/Moon surface и height maps;
- seamless star sky и layered clouds;
- тяжёлые бинарные assets через Git LFS.

Сейчас в smoke scene используются простые примитивы, а не финальные detailed models.

## 9. Troubleshooting

| Проблема | Что сделать |
| --- | --- |
| Unity не открывает проект или пакеты не совпадают | Установите именно Unity `6000.7.0f1`; дождитесь Package Manager resolve |
| Тусклый или неполный HDRP image | Выполните один раз HDRP Wizard и назначьте generated asset, как в разделе 8 |
| Клавиши не работают | Проверьте **Project Settings → Player → Other Settings → Active Input Handling**: должен быть Input System Package (New) |
| Отсутствуют текстуры/модели из Git | `git lfs install`, затем `git lfs pull` |
| Ракета не взлетает | Включите engine `Space`, увеличьте throttle `W`; нужен TWR больше 1 |
| `T` неожиданно остановил двигатель | Это заданное поведение smoke staging: engine off и throttle 0 |
| Не получается dock | Подойдите на расстояние не более 5 м и нажмите `E` |
| Не видно HUD | Проверьте, что запущена `LaunchScene` и gameplay bootstrap выполнился; перезапустите Play |
| Windows artifact не скачивается | Проверьте, что job **Build StandaloneWindows64** завершился success, затем artifact **Windows-main** |
| CI не активирует Unity | Проверьте repository secrets для Unity activation; значения secrets не публикуйте |

## 10. Известные ограничения

- Это smoke prototype, а не законченная игра или реалистичный flight simulator.
- Детализированный интерьер кабины и modular rocket модели ещё не сделаны.
- EVA локальный; полная относительная орбитальная механика astronaut отсутствует.
- Полный launch → orbit → re-entry цикл ещё не реализован и не проверен.
- Navball, orbit map, apoapsis/periapsis и manoeuvre nodes находятся в roadmap.
- Полная HDRP-картинка, detailed PBR assets и визуальная проверка Windows player
  ещё не завершены.
- Tagged GitHub Release ещё не проверен; текущие CI artifacts не являются финальным релизом.

Актуальный ordered plan: [ROADMAP.md](ROADMAP.md).

## 11. Безопасность при передаче проекта

- Не добавляйте GitHub/Unity токены, пароли или license files в документацию,
  репозиторий, `.env`, build output или публичную конфигурацию.
- Для CI используйте **Settings → Secrets and variables → Actions**.
- Для локального push используйте isolated credential helper, а не встраивайте
  credential в URL или исходники.
- Если токен попал в чат или лог, считайте его скомпрометированным и ротируйте.

---

**Короткая версия для передающего:** запустите `LaunchScene`, используйте таблицу
управления в разделе 1, а статус и оставшиеся этапы читайте в `ROADMAP.md`.
Этот файл можно передавать отдельно от исходников как руководство пользователя
и техническую шпаргалку.
