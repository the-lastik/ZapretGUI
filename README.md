![Vibe Coded](https://img.shields.io/badge/vibe%20coded-yes-purple)
![Built with AI](https://img.shields.io/badge/built%20with-AI-blue)

ZapretGUI — навайбкоденый независимый клиент и не связан с Flowseal или bol-van

# ⚡ ZapretGUI

Красивый графический интерфейс для [zapret-discord-youtube](https://github.com/Flowseal/zapret-discord-youtube) — обхода DPI-блокировок Discord, YouTube и других сервисов

## ✨ Возможности

- 🎨 Современный тёмный UI с анимациями и аккордеоном настроек
- 🧪 Встроенное тестирование сети (Standard и DPI-проверки) — автоответы на вопросы скрипта
- 🤖 Автоматический выбор лучшей стратегии по результатам теста и её автозапуск
- 🛡 Подсветка рекомендуемой стратегии в выпадающем списке
- 📊 Компактные чипы доступности серверов для выбранной стратегии
- 📂 Встроенный редактор списков доменов и IP
- ⬆ Обновление zapret в один клик с переносом пользовательских настроек
- 🛑 Кнопка выключения WinDivert
- 🔔 Работа в трее Windows

## 📋 Требования

- Windows 10/11 x64
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) **или** self-contained сборка
- Права администратора (для WinDivert)
- Распакованный [zapret-discord-youtube](https://github.com/Flowseal/zapret-discord-youtube/releases/latest)

## 🚀 Быстрый старт

1. Скачайте готовый `ZapretGUI.exe` со страницы [Releases](../../releases)
2. Запустите — программа предложит указать папку с zapret или скачать её автоматически
3. Нажмите **🧪 Тест сети** → выберите **Стандартную проверку** или **Проверку DPI**
4. После теста лучшая стратегия установится автоматически ✅

## 🔨 Сборка из исходников

```powershell
git clone 
cd ZapretGUI
dotnet restore
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true

## ⚖️ Лицензия и отказ от ответственности

ZapretGUI распространяется под лицензией **MIT** — см. [LICENSE](LICENSE).

**ZapretGUI — независимый проект.** Он не содержит, не модифицирует и не распространяет
бинарные файлы или исходный код проектов [zapret-discord-youtube](https://github.com/Flowseal/zapret-discord-youtube),
[zapret](https://github.com/bol-van/zapret) или [WinDivert](https://github.com/basil00/WinDivert).
Для работы требуется отдельно распакованный zapret-discord-youtube, полученный пользователем.

Использование WinDivert регулируется условиями его лицензии (LGPL v3 / GPL v2).
Полный список third-party уведомлений — в файле LICENSE.

**Отказ от гарантий.** Программа предоставляется «как есть», без каких-либо гарантий.
Авторы не несут ответственности за любые последствия использования, включая проблемы
с интернет-соединением, конфликты с антивирусами или блокировки со стороны провайдеров.