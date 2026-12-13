# STALZONE Launcher — UI

Публичная витрина интерфейса лаунчера Stalzone: разметка WPF, стили, иконка и code-behind.

В репозитории намеренно нет сервисного слоя (авторизация, API, торрент-загрузка, HWID),
вью-моделей и кэша — только UI-слой, чтобы показать вёрстку и оформление.

```
SCXLauncher/
  App.xaml, MainWindow.xaml        окно и точка входа
  Panels/                          формы: вход, игра, новости, настройки
  Styles/                          тема, кнопки, прочие стили
  SCConfirmBox.xaml, SCMessageBox.xaml
  Controls/MinThumb.cs             кастомный грип окна
  Converters.cs                    конвертеры для привязок
```

Проект не собирается сам по себе: `SCXLauncher.csproj` ссылается на скрытые
`Services/` и `MVVM/`, которые остаются в приватной части.

https://youtu.be/PwkRKTheFq8?si=GPArDKpNfI-Eh2HR

EXE- https://www.virustotal.com/gui/file-analysis/ODM5MTkxZDcwNTgwODY4NTg2Y2EzMzY2OTA3MDgxNDA6MTc5NzExNTE2MA==

DLL- https://www.virustotal.com/gui/file/b27bd8ce58de67abce982351033ac14dec746e040415f76883dc6f29430fd31f?nocache=1
