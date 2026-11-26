# Athena

Прототип персонального ШІ-асистента з модульною архітектурою та довгостроковою пам’яттю. Обсяг визначено в [ТЗ](docs/ТЗ_MVP.md), хід розробки — у [журналі рішень](docs/Журнал_рішень.md).

## Склад

| Проєкт | Призначення |
|---|---|
| `Athena_Core` | Бекенд: `Core` (інтерфейси, Agent Core), `Providers`, `Storage`, `Modules`, `Composition` (єдине місце, що знає конкретні реалізації) |
| `Athena_Console` | Консольний чат |
| `Athena_Experiment` | Експериментальний стенд |
| `Athena_Tests` | Тести xUnit (без мережі) |
| `Athena_UI/Athena_UI` | Тимчасовий застосунок .NET MAUI для Windows |

Потрібні .NET SDK 10; для UI — робоче навантаження MAUI.

## Ключ і модель

Ключ задається лише змінною середовища. У PowerShell, для поточного користувача (після цього відкрийте новий термінал):

```powershell
[Environment]::SetEnvironmentVariable('GEMINI_API_KEY', '<ваш ключ>', 'User')
```

Для Claude — змінна `ANTHROPIC_API_KEY` (провайдер не перевірено на реальному API).

Провайдер і назви моделей задаються у `athena.config.json` у корені. Тимчасово їх можна змінити змінними `ATHENA_PROVIDER` і `ATHENA_MODEL`. Після редагування файлу потрібна повторна збірка (він копіюється поряд із програмою).

## Збірка й тести

```powershell
dotnet build Athena.slnx
dotnet test Athena_Tests/Athena_Tests.csproj
```

## Консоль

```powershell
dotnet run --project Athena_Console
```

| Параметр | Дія |
|---|---|
| `--no-memory` | конфігурація без пам’яті |
| `--fresh` | тимчасова база з тестовими даними, нічого не зберігається |
| `--db <шлях>` | інший файл бази |
| `--now 2026-11-26T09:00` | умовний поточний час |
| `--ask "<запит>"` | виконати запит і вийти |

У чаті: `/reset` — нова розмова, `/exit` — вихід.

Демо-сценарій:

```powershell
dotnet run --project Athena_Console -- --fresh --now 2026-11-26T09:00 --ask "Признач зустріч із Вадимом цього тижня"
```

## Експеримент

```powershell
dotnet run --project Athena_Experiment
```

Сценарії — у `experiment/scenarios.json`. Результати: `experiment/results.csv` (колонку `relevance_1_5` заповнює автор), `experiment/summary.md`, повні дані — `experiment/results_raw.json`.

- Повторний запуск виконує лише відсутні прогони (наприклад, після вичерпання ліміту).
- `--out <тека>` — писати в `experiment/<тека>` (окремий повтор); `--aggregate a,b,c` — звести повтори з цих тек у `experiment/summary_3runs.md` (число — кількість тек).
- За помилки квоти (429) стенд одразу зупиняється.
- `--fresh` — усе спочатку; `--only S01,S02` — окремі сценарії; `--interval 8` — пауза між викликами моделі в секундах; `--report` — лише перебудувати звіти.
- Перед перезаписом наявний `results.csv` копіюється у `results_<дата>.bak.csv`.

## UI

```powershell
dotnet run --project Athena_UI/Athena_UI -f net10.0-windows10.0.19041.0
```

## Дані

Консоль і UI використовують спільну базу `%LOCALAPPDATA%\Athena\athena.db`. Тестові дані додаються один раз, з датами відносно тижня першого запуску. Щоб заповнити її заново, видаліть цей файл.
