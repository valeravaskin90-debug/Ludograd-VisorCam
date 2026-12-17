# VisorCam by Ludograd
Веб-камера на штатном визоре в Lethal Company. При запуске игры камера выключена.

## [⬇ Скачать VisorCam 0.3.3 (.zip)](https://github.com/valeravaskin90-debug/Ludograd-VisorCam/releases/download/v0.3.3/Ludograd-VisorCam-0.3.3.zip)

Это готовый мод для игроков. Если прямая ссылка не запускает загрузку, открой [релиз 0.3.3](https://github.com/valeravaskin90-debug/Ludograd-VisorCam/releases/tag/v0.3.3) и в разделе **Assets** нажми **Ludograd-VisorCam-0.3.3.zip**. Зелёная кнопка **Code**, файл **Source code** и архив **-source.zip** скачивают исходники, а не готовый мод.

**English:** [Download the ready-to-install mod ZIP](https://github.com/valeravaskin90-debug/Ludograd-VisorCam/releases/download/v0.3.3/Ludograd-VisorCam-0.3.3.zip) or open the [release assets](https://github.com/valeravaskin90-debug/Ludograd-VisorCam/releases/tag/v0.3.3). Import the ZIP without extracting it.

## Установка
1. В r2modman выбери **Lethal Company** и создай отдельный тестовый профиль.
2. Установи [BepInExPack 5.4.2305](https://thunderstore.io/c/lethal-company/p/BepInEx/BepInExPack/v/5.4.2305/).
3. **Settings → Import local mod → Select file**. Выбери `Ludograd-VisorCam-0.3.3.zip` целиком. Если ставишь поверх старого VisorCam, сначала убери старую версию в этом профиле: одновременно должна остаться одна DLL.
4. **Start modded**, зайди на корабль через **Host**. Для первой проверки: **F9** (тестовый узор), затем **F10** (локальная камера). Закрой превью повторным **F9**.

| Кнопка | Что делает |
| --- | --- |
| F7 | Вкл./выкл. передачу веб-камеры другим игрокам с VisorCam в лобби |
| F8 | Вкл./выкл. сетевой тестовый узор вместо веб-камеры |
| F9 | Открыть/закрыть локальный вид на свой визор; начинает с теста |
| F10 | Включить/выключить веб-камеру только в локальном превью |
| Стрелки / Home | Осмотреть визор и вернуть вид спереди |
| [ и ] | Уменьшить/увеличить кроп лица |

Для мультиплеера поставьте одинаковую версию у всех участников и проверьте F8, прежде чем включать F7. F9/F10 не передают изображение другим игрокам. Мод не пишет видео и не использует микрофон. По умолчанию камера может оставаться включённой после Alt+Tab. Выключай F7/F10 вручную или выставь `StopOnFocusLoss = true` в `BepInEx/config/ludograd.visorcam.lab.cfg`.

## Статус 0.3.3
Картинка проецируется на штатный визор в одинаковом масштабе по горизонтали и вертикали, чтобы устранить растяжение по краям. Геометрия после исправления вырезов, горячие клавиши и сетевой протокол не менялись. Сборка и автоматические проверки пройдены; перед публичным релизом проверь вид спереди и под углом (F9/F10), затем закрытое лобби на двух клиентах (F8/F7). Сборка сделана с библиотеками Steam build 22825947; совместимость с другими сборками игры и с модами на кастомные шлемы не заявлена.

## English quick start
Install BepInExPack 5.4.2305, use r2modman **Settings → Import local mod** with this ZIP, then **Start modded**. Once aboard, press **F9** for local helmet preview and **F10** to toggle its webcam. In a private modded lobby, **F8** sends a test pattern; **F7** sends live webcam frames to mod users. Webcam starts off and can stay on after Alt+Tab; set `StopOnFocusLoss = true` to opt out. Public beta. Front-projected image mapping, with the original helmet geometry and unchanged controls. Live multiplayer validation is pending.

## Костюмы и косметика
- **More Suits** с обычными PNG-перекрасками штатного костюма: мод рисует визор отдельным объектом и не меняет материал костюма. Несколько таких костюмов нужно проверить в игре перед публикацией. [Код More Suits](https://github.com/x753/Lethal-Company-More-Suits/blob/main/MoreSuits.cs).
- **TooManySuits / MoreCompany**: в VisorCam нет обязательной зависимости от них. Совместную работу с конкретными модами проверяйте в копии профиля; предмет, физически закрывающий стекло, может заслонять камеру.
- **Полная замена 3D-модели** (ModelReplacementAPI и похожие): посадка другого шлема не поддерживается этой версией. Нужен отдельный якорь и контур стекла для модели. Не стоит растягивать штатный визор поверх другой головы.
