# OrganizerWork

Десктопный органайзер проектов для разработчиков на **C# (.NET 8)** и **WinUI 3**.  
Хранит все проекты в одной корневой папке, автоматически создаёт структуру подпапок и умеет определять тип закинутых проектов.

**Автор:** Terminal11

![OrganizerWork](docs/screenshot.jpg)

## Возможности

- **Единая рабочая папка** — автоматическая раскладка по категориям (`Minecraft-Servers`, `Godot-Games`, `Unity-Games`, `Apps-Tools`, `Web-Backend`, `Ideas-Prototypes`) или в общем корне.
- **Drag & Drop и автоопределение** — перетащи папку, файлы или `.zip`: программа сама распознает Godot, Unity, Minecraft-сервер, веб или .NET/Python/Rust и предложит скопировать/переместить с созданием `README.md` и `.gitignore`.
- **Заранее запланированные проекты** — создание пустой структуры подпапок заранее с планом задач (чек-лист), тегами, приоритетом и заметками.
- **Быстрые действия** — контекстное меню на ПКМ (смена статуса, приоритета, категории в 1 клик), массовое выделение (`Ctrl` / `Shift` или кнопка «Выбрать»), открытие в Проводнике, VS Code и Терминале, отображение текущей Git-ветки.
- **Кастомизация (Liquid Glass)** — настройка прозрачности, блика, скруглений, темы и цветов + конструктор собственных категорий.
- **Автообновления** — проверка новых версий через GitHub Releases (уведомление сверху и загрузка в Настройках).

## Установка

Скачай последний `OrganizerWork-Setup.exe` из раздела [Releases](https://github.com/Saigeko/OrganizerWork/releases/latest) и запусти.  
Установщик полностью автономный (.NET 8 и WinUI 3 уже внутри) и не требует прав администратора.

## Сборка из исходников

Требуется Windows 10/11 (x64) и .NET 8/10 SDK:

```powershell
dotnet test tests\OrganizerWork.Tests\OrganizerWork.Tests.csproj
dotnet publish src\OrganizerWork.App\OrganizerWork.App.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -o App
```
