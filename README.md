<div align="center">

<img src="MuseumClient/Resources/logo.png" alt="Museum Space" width="140" />

# Museum Space

**Цифровая витрина и система управления фондами музея: экспонаты, документы, фото, видео, резервные копии и отчёты — в одном Windows-приложении.**

[![Лицензия: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
[![Release](https://img.shields.io/github/v/release/Ginerus/MuseumSpace?filter=client-v*&label=client)](https://github.com/Ginerus/MuseumSpace/releases?q=client-v&expanded=true)
[![Release](https://img.shields.io/github/v/release/Ginerus/MuseumSpace?filter=server-v*&label=server)](https://github.com/Ginerus/MuseumSpace/releases?q=server-v&expanded=true)
![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)
![Platform](https://img.shields.io/badge/client-Windows%2010%2F11-0078D4?logo=windows)
![Server](https://img.shields.io/badge/server-Windows%20%7C%20Linux-informational)

**Русский** · [English](README.en.md)

[Скачать](https://github.com/Ginerus/MuseumSpace/releases) · [Возможности](#возможности) · [Установка](#установка) · [Сборка](#сборка-из-исходников) · [API](#api)

</div>

<!--
Добавьте скриншоты в папку docs/screenshots и раскомментируйте блок:

<p align="center">
  <img src="docs/screenshots/login.png" width="45%" />
  <img src="docs/screenshots/exhibits.png" width="45%" />
</p>
-->

---

## О проекте

**Museum Space** — клиент-серверная система для небольшого музея. Сотрудники ведут каталог отделов и экспонатов, загружают документы, изображения и видео, а посетители (режим «гость») просматривают всё это в удобном интерфейсе. Данные хранятся на сервере, клиент подключается по HTTP, поэтому приложением можно пользоваться с нескольких компьютеров.

## Возможности

| Раздел | Что умеет |
|---|---|
| **О музее** | Счётчики контента, описание музея; администратор редактирует описание прямо в приложении |
| **Статьи** | Загрузка `pdf, doc, docx, txt, md, ppt, pptx`; встроенный просмотр PDF, DOC/DOCX, PPT/PPTX, Markdown и TXT; скачивание |
| **Отделы** | Каталог отделов с изображениями |
| **Экспонаты** | Название, описание, материалы, признак «постоянная экспозиция», фото; список по отделам с виртуализацией и ленивой загрузкой миниатюр |
| **Изображения** | Галерея `png, jpg, jpeg`, просмотр на весь экран |
| **Видео** | Загрузка `mp4, mov, avi`; HTML5-плеер на WebView2; фоновая обработка и подготовка HLS, превью и миниатюр на сервере (ffmpeg) |
| **Настройки** | Сведения о системе, руководство пользователя (PDF), смена пароля администратора, журнал действий |
| **Резервное копирование** | Полные и дифференциальные копии БД, копия медиафайлов, расписание, срок хранения, восстановление |
| **Поиск** | Глобальный поиск по статьям, экспонатам, отделам, изображениям и видео; поиск и подсказки внутри каталогов |\n| **PDF-отчёты** | Отчёты по экспонатам, документам, изображениям, видео, статистике и журналу; сводный отчёт и отдельная PDF-карточка экспоната |
| **Автообновление** | Проверка GitHub Releases, проверка SHA-256, откат при ошибке |

**Роли.** `guest` — только просмотр. `admin` — вход по паролю, добавление, редактирование, удаление, резервные копии, отчёты, настройки.

## Архитектура

```
┌──────────────────┐   HTTP / JSON    ┌────────────────────┐      ┌──────────────┐
│  MuseumClient    │ ───────────────► │   MuseumServer     │ ───► │  SQL Server  │
│  WPF · .NET 8    │  token в header  │  ASP.NET Core 8    │      │  MuseumDB    │
│  MVVM · WebView2 │ ◄─────────────── │  EF Core · ffmpeg  │      └──────────────┘
└────────┬─────────┘                  │  wwwroot/ (файлы)  │
         │ запускает                  └────────────────────┘
┌────────▼─────────┐
│  MuseumUpdater   │  подменяет файлы клиента после проверки хэшей
└──────────────────┘
```

| Проект | Назначение |
|---|---|
| `MuseumClient` | WPF-приложение (исполняемый файл `MuseumSpace.exe`) |
| `MuseumServer` | REST API, хранение файлов, фоновая обработка видео, резервные копии и PDF-отчёты (QuestPDF) |
| `MuseumUpdater` | Вспомогательный установщик обновлений клиента |
| `Shared` | Общая модель манифеста обновления |
| `tools/build-release.ps1` | Сборка релизных архивов и манифестов |

Установщик с мастером лежит в отдельном репозитории: [Ginerus/MuseumSpaceInstaller](https://github.com/Ginerus/MuseumSpaceInstaller).

## Установка

### Требования

| | Клиент | Сервер |
|---|---|---|
| ОС | Windows 10/11 | Windows или Linux x64 |
| Среда | .NET 8 Desktop Runtime, WebView2 Runtime | Не требуется: серверные архивы публикуются self-contained вместе со средой .NET 8 |
| БД | — | Microsoft SQL Server (любая редакция) |

Установщик клиента при необходимости сам установит .NET 8 Desktop Runtime.

### 1. Сервер

1. Скачайте архив сервера из [релиза `server-v*`](https://github.com/Ginerus/MuseumSpace/releases?q=server-v) (`MuseumServer-win-x86.zip` или `MuseumServer-linux-x64.zip`) и файл `Server.sql`.
2. Выполните `Server.sql` в SQL Server — будет создана база `MuseumDB` с таблицами и начальной записью о музее.
3. Укажите строку подключения в `appsettings.json`, заменив шаблонные значения `YOUR_SQL_SERVER`, `YOUR_USER` и `YOUR_PASSWORD`:
   ```json
   {
     "ConnectionStrings": {
       "MuseumDb": "Server=YOUR_SQL_SERVER;Database=MuseumDB;User Id=YOUR_USER;Password=YOUR_PASSWORD;TrustServerCertificate=True;Encrypt=True"
     }
   }
   ```
4. Запустите, указав адрес прослушивания:
   ```bash
   MuseumServer.exe --urls "http://0.0.0.0:5028"
   ```
   Без `--urls` опубликованный сервер слушает порт 5000. Swagger UI доступен на `/swagger`.

Если БД недоступна, сервер повторяет попытки подключения при запуске (до 30 секунд).

> Резервные копии пишутся в `Backups/` рядом с сервером средствами `BACKUP DATABASE`, поэтому служба SQL Server должна иметь доступ к этой папке (проще всего — SQL Server и сервер на одном компьютере).

### 2. Клиент

**Через установщик (рекомендуется).** Скачайте `MuseumSpaceSetup.exe` из [релиза `client-v*`](https://github.com/Ginerus/MuseumSpace/releases?q=client-v) и следуйте мастеру.

**Вручную.** Распакуйте `MuseumSpace-win-x64.zip` (или `win-x86`) в любую папку и запустите `MuseumSpace.exe`.

### 3. Подключение

На экране входа нажмите на шестерёнку и задайте адрес сервера (локальный и/или удалённый). Настройки хранятся в `AppSettings.json`:

```json
{ "Server": { "LocalUrl": "http://localhost:5028", "RemoteUrl": "https://your-host.example" } }
```

Стандартный пароль администратора: `qwerty`. Затем войдите как гость или администратор. **Сразу смените пароль администратора** в «Настройки → Смена пароля».

## Автообновление

Клиент проверяет обновления при запуске и каждые 6 часов; на экране входа появляется кнопка «Доступно обновление».

1. Запрашиваются релизы GitHub, выбираются теги `client-v*`, берётся самый новый.
2. Скачиваются `manifest-<rid>.json` и `MuseumSpace-<rid>.zip`.
3. Проверяется SHA-256 архива и каждого файла; распаковка защищена от zip-slip.
4. `MuseumUpdater.exe` ждёт закрытия программы, ещё раз проверяет файлы, делает резервную копию, заменяет файлы и перезапускает клиент; при ошибке выполняется откат.
5. `AppSettings.json` сохраняется, версия в реестре Windows (`DisplayVersion`) обновляется.

### Выпуск новой версии

Клиент и сервер публикуются независимо друг от друга по тегам. Workflow автоматически собирают архивы и создают GitHub Release. Например, для версии `1.2.0`:

```bash
# Клиент: win-x64 и win-x86, архивы и манифесты
git tag client-v1.2.0
git push origin client-v1.2.0

# Сервер: Windows x86 и Linux x64, плюс Server.sql
git tag server-v1.2.0
git push origin server-v1.2.0
```

Workflow [`release-client.yml`](.github/workflows/release-client.yml) собирает клиент и апдейтер для `win-x64` и `win-x86`. Workflow [`release-server.yml`](.github/workflows/release-server.yml) публикует сервер для `win-x86` и `linux-x64` вместе со скриптом `Server.sql`. Каждый релиз собирается из коммита, на который указывает его тег.

## Сборка из исходников

Нужны .NET 8 SDK и Windows (для клиента).

```bash
git clone https://github.com/Ginerus/MuseumSpace.git
cd MuseumSpace
git checkout dev

dotnet build MuseumClientServerApp.sln -c Release

# сервер
dotnet run --project MuseumServer --urls "http://0.0.0.0:5028"

# релизные архивы клиента
pwsh tools/build-release.ps1 -Version 1.2.0
```

## Веб-клиент

В экспериментальной ветке `feature/web-client` сервер дополнен встроенным веб-клиентом на Blazor Server. После запуска MuseumServer откройте корневой адрес сервера (например, `http://localhost:5028/`). Swagger API остаётся доступен по адресу `/swagger`.

Веб-клиент использует те же API и роли `guest` / `admin`, что и WPF-клиент. Поддерживаются каталоги, поиск, просмотр документов и презентаций, HLS-видео, отчёты, резервные копии и настройки.

Если сервер работает за нестандартным прокси или не удаётся автоматически определить локальный адрес API, задайте необязательный параметр в `appsettings.json`:

```json
{
  "WebClient": {
    "ApiBaseUrl": "http://127.0.0.1:5028/"
  }
}
```

Просмотр HLS-видео и презентаций PowerPoint использует внешние CDN, поэтому браузеру нужен доступ к интернету для загрузки соответствующих библиотек. DOC/DOCX преобразуются сервером в PDF для просмотра в браузере; на Linux для работы графических библиотек преобразования может потребоваться установленный пакет `fontconfig`. Для преобразования DOC/DOCX необходим лицензионный ключ Syncfusion: задайте переменную окружения сервера `SYNCFUSION_LICENSE_KEY` (ключ не следует хранить в репозитории). Без ключа просмотр этих форматов вернёт понятную ошибку конфигурации.

## Структура репозитория

```
MuseumSpace/
├── MuseumClient/        # WPF-клиент (Views, ViewModels, Services, Assets)
├── MuseumServer/        # ASP.NET Core API и Blazor Server веб-клиент
│   ├── Components/      # Blazor-интерфейс
│   ├── Web/             # сессия и API-клиент веб-интерфейса
│   └── wwwroot/         # CSS, JS и просмотрщик презентаций
├── MuseumUpdater/       # утилита обновления
├── Shared/              # UpdateManifest.cs
├── tools/               # build-release.ps1
├── .github/workflows/   # release-client.yml, release-server.yml
├── Server.sql           # схема и начальные данные БД
└── MuseumClientServerApp.sln
```

## Стек

**Клиент:** WPF, MVVM, HandyControl, MahApps.Metro.IconPacks, Microsoft.Xaml.Behaviors, WebView2, Markdig, Syncfusion DocIO / DocToPDFConverter.
**Сервер:** ASP.NET Core 8, Blazor Server, Entity Framework Core (SQL Server), BCrypt.Net, QuestPDF, SkiaSharp, Syncfusion DocIORenderer, Markdig, HtmlSanitizer, Swashbuckle, ffmpeg.

## API

Все маршруты — `api/{контроллер}`. Токен сессии передаётся в HTTP-заголовке `token`; передача токена через query string не используется. Полная документация — в Swagger UI.

| Контроллер | Назначение |
|---|---|
| `Session` | Регистрация сессии (`guest` / `admin`), проверка токена |
| `Department`, `Exhibit` | CRUD, счётчики, изображения и миниатюры |
| `Document`, `MediaFile` | CRUD, счётчики, потоковая отдача; DOC/DOCX preview через `GET /api/Document/preview/{id}` |
| `MuseumInfo` | Описание музея, смена пароля |
| `Backup` | Настройки, полные и дифференциальные копии, восстановление, скачивание |
| `Search` | Глобальный поиск и подсказки (`GET /api/Search`, `GET /api/Search/suggestions`) |
| `Report` | PDF-отчёты; карточка отдельного экспоната (`GET /api/Exhibit/report/{id}`) |
| `Log`, `System`, `Health` | Журнал, версия и руководство, проверка работоспособности |

Операции изменения данных требуют роли `admin`. Максимальный размер загрузки — 500 МБ.

## Участие в разработке

Issues и pull request'ы приветствуются. Работа ведётся в ветке `dev`: форкните репозиторий, создайте ветку, опишите изменения в PR.

## Лицензия

[MIT](LICENSE) © 2026 Исаев Герман
