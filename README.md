# AL

Десктопное приложение для Windows на **WPF (.NET 8)**. Архитектура — **MVVM**
с внедрением зависимостей через `Microsoft.Extensions.Hosting`.

## Требования

- Windows 10/11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- (опционально) Visual Studio 2022 или JetBrains Rider
- Провайдер **Microsoft ACE OLEDB** (Access Database Engine) нужной разрядности (по умолчанию x64)

## База данных

Файл базы **`base.accdb`** лежит в **корне папки AL** (рядом с `AL.sln`) и при
сборке автоматически копируется в папку приложения — настраивать путь вручную не
нужно. Приложение всегда открывает базу из своей рабочей папки.

- Чтобы использовать свою базу — просто замените `base.accdb` в корне папки AL
  своим файлом (имя оставьте прежним) и пересоберите проект.
- Имя/путь при необходимости меняются в `src/AL/appsettings.json` (секция `Database`).
- Копирование настроено как `PreserveNewest`: данные, изменённые во время работы
  приложения, при обычной пересборке не затираются (но `Clean`/удаление `bin`
  вернёт исходную копию из корня).

## Сборка и запуск

Через .NET CLI из корня репозитория:

```bash
dotnet restore
dotnet build
dotnet run --project src/AL/AL.csproj
```

Или откройте `AL.sln` в Visual Studio и нажмите **F5**.

## Структура

```
AL/
├── AL.sln                       # решение
├── global.json                  # версия .NET SDK
└── src/AL/
    ├── AL.csproj                # проект (net8.0-windows, WPF)
    ├── app.manifest             # DPI-awareness, поддержка Win10/11
    ├── App.xaml(.cs)            # точка входа, настройка DI-контейнера
    ├── Resources/Theme.xaml     # палитра/тема (цвета под брендинг)
    ├── Models/                  # доменные модели
    ├── ViewModels/
    │   └── MainViewModel.cs     # view-модель главного окна
    ├── Views/
    │   └── MainWindow.xaml(.cs) # главное окно
    └── Services/                # сервисы (данные, API, файлы...)
```

## Пакеты

- **CommunityToolkit.Mvvm** — `ObservableObject`, `[ObservableProperty]`,
  `[RelayCommand]` (генерация кода вместо ручного `INotifyPropertyChanged`).
- **Microsoft.Extensions.Hosting** — DI-контейнер и жизненный цикл приложения.

## Как добавлять функциональность

1. Модель данных → `Models/`.
2. Сервис (логика, работа с файлами/API) → `Services/`, регистрируем в
   `App.ConfigureServices`.
3. View-модель → `ViewModels/` (наследник `ObservableObject`).
4. Окно/представление → `Views/`, `DataContext` внедряется через конструктор.

## Готовая версия

Архив с готовой программой (без исходников) – в разделе **Releases** репозитория; что
установить и как запускать, описано в `README.md` внутри архива. Собирается архив одной
командой – `Собрать готовую версию.bat` в корне (подробности – в шапке
`release/Собрать готовую версию.ps1`).

Программа не подписана цифровой подписью, поэтому при первом запуске `AL.exe` Windows
может показать окно SmartScreen «Система Windows защитила ваш компьютер». Нажмите
**«Подробнее» → «Выполнить в любом случае»**.

## Лицензия

AL – свободная программа: её можно распространять и изменять на условиях
**GNU General Public License версии 3** (GPL-3.0) – см. файл `LICENSE`.
Программа распространяется без каких-либо гарантий.

© 2026, автор – mikejum (mikejum@yandex.ru)
