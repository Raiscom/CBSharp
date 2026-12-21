CB# 0.6.0     •     Быстрая вставка для Windows x64

English instructions are below. Click EN at the top of the editor.

ОФОРМЛЕНИЕ И ЯЗЫК

Щёлкните по значку CB# в трее левой кнопкой для открытия редактора.
Правая кнопка открывает меню выбора вида, оформления и настроек.
Вверху редактора выберите «Оформление». Наведите мышь на палитру для
предпросмотра, щёлкните для выбора. Для круга и карты доступны шрифты
Onest, Segoe UI и Mono. Изменения сохраняются сразу. Переключатель EN
открывает английский интерфейс, RU возвращает русский.
При обновлении и смене языка заменяются только нетронутые примеры.
Собственные названия, папки и тексты сохраняются как есть.
Дата и время в примерах служат образцами формата и вставляются как текст.

Для своей палитры выберите тему и нажмите «Настроить» в «Оформлении».
Нажмите сектор на образце круга или один из шести цветных кружков.
В режиме «Записи» акценты соответствуют позициям на странице. В папках
и на карте цвет зависит от группы. Для фона, центра и контура есть
отдельные кнопки. Выберите оттенок на цветной полосе, затем яркость
и насыщенность на поле выше. Можно ввести код #RRGGBB.
«Применить» сохраняет одну палитру «Своя». Выбор встроенной темы
сохраняет вашу палитру. Повторное применение заменит её.
«Сбросить» возвращает цвета на момент открытия окна. Esc отменяет правки.

КАК ВСТАВИТЬ

1. Если работает предыдущая версия, сохраните изменения и выберите «Выйти из CB#»
   через значок в трее. Распакуйте ZIP и запустите CBSharp.exe.
   При использовании MSI запустите CB# из меню «Пуск».
2. Поставьте курсор в нужное поле и нажмите Alt + S.
3. Наведите на папку. Появится внешняя дуга с записями. Щелчок по записи
   вставит текст на место курсора или выделения. Команды не запускаются.
   Программа не нажимает Enter.

Можно зажать левую кнопку на папке и отпустить её на нужной записи.
При быстром движении от центра за край папки записи раскрываются сразу.
Анимация учитывает настройку эффектов Windows.
После выбора запись вставляется сразу. Нажимать Ctrl + V не нужно.
Программа запускается в трее. Повторный запуск EXE открывает редактор.

Если вы уже настроили свою горячую клавишу, она сохранится. Посмотреть
её можно в трее и внизу редактора. При конфликте с другой программой
выберите свободное сочетание в настройках. Вставка и сохранение работают
по одной клавише. У каждой портативной копии своя библиотека.

КАК СОХРАНИТЬ ВЫДЕЛЕНИЕ

Выделите фразу и нажмите Alt + S. В окне рядом с кругом выберите папку
или впишите новую и нажмите Enter. По умолчанию название записи берётся
из первой строки. Стрелками можно выбрать папку, Esc отменяет сохранение.
Чтобы сразу заменить выделенный текст, нажмите на нужную запись в круге.

CB# запрашивает выделение через интерфейс доступности Windows. Если окно
сохранения не появилось, нажмите плюс в центре круга. В некоторых программах
понадобится Ctrl+C. Перед копированием CB# запросит подтверждение. Буфер
Windows изменится и текст может попасть в историю. Не копируйте так пароли.
Из распознанных полей пароля CB# выделение не считывает.

PASS SAFE

Нажмите замок в круге или откройте Pass Safe из трея. При первом входе
придумайте отдельную длинную фразу от 12 символов или PIN из 6–12 цифр.
Длинная фраза предпочтительнее. Для доступа нужен тот же профиль Windows.
Если забудете код, восстановить доступ через CB# нельзя.

Вводите пароль в самом сейфе через «Добавить пароль». Уже выделенный текст
можно сохранить через «В сейф». В этом случае исходная программа и память
компьютера могут содержать открытый текст. Сохранение его оттуда не удаляет.
Ограничение на пароль — одна строка до 512 знаков.

Для ввода поставьте курсор в поле пароля, нажмите Alt + S и выберите замок.
Проверьте приложение или адрес сайта и нажмите на запись. CB# проверяет
поле и фокус, но не проверяет домен. Если поле пароля не распознано,
вставка заблокирована. Ввод из сейфа не задействует буфер Windows.

Обычные настройки CB# задают два независимых срока. После разблокировки
сеанс по умолчанию длится 2 минуты. Его можно завершить досрочно нажатием
на замок с таймером. При блокировке Windows сеанс завершается. Новые пароли
по умолчанию удаляются через 15 минут. В каждой записи можно изменить срок
или выбрать «Навсегда». Если программа закрыта, истёкшие записи удаляются
при следующем запуске. Настройка срока для новых записей не меняет старые.

После трёх ошибок вход блокируется на 5 секунд. Пауза удваивается с каждой
новой ошибкой, максимум до 5 минут. Счётчик сохраняется при перезапуске.
Правильный код обнуляет его. Вход во время паузы не расходует попытки.

По умолчанию удаление после ошибок выключено. Чтобы включить его, откройте
шестерёнку в разблокированном сейфе, задайте от 5 до 100 ошибок подряд
и подтвердите выбор. На пороге CB# удалит все записи сейфа. Отменить это
нельзя. Удаление может вызвать любой, у кого есть доступ к окну входа.
Обычные папки и код входа сохраняются.

Файл Data\vault.cbv защищён Windows DPAPI для текущего пользователя.
Названия и пароли зашифрованы с помощью AES-256-GCM. Ключ получается
из введённого кода через PBKDF2-HMAC-SHA256 с 600 000 итераций и случайной
солью. Сейф не входит в экспорт библиотеки. Таймеры и лимит ошибок действуют
в приложении. Удаление не гарантирует стирания данных с диска и из копий.
Сейф не защищает от вредоносных программ на вашем компьютере.
Это экспериментальная функция без независимого аудита. Для важных паролей
пользуйтесь проверенным менеджером паролей.

ВИДЫ МЕНЮ

F3 переключает виды. Тот же выбор есть в редакторе и в меню значка CB#.
Последний выбранный вид сохраняется на диске.

Папки     Главный круг показывает закреплённые записи и папки.
           Наведите указатель на папку, чтобы увидеть её содержимое.
           Щёлкните по папке, чтобы зафиксировать раскрытую дугу.
           Для возврата нажмите центр круга или Esc.
Записи    Все записи доступны напрямую, до шести на странице.
Карта     На одной схеме видны до трёх папок по три записи. Для вставки
           выберите конечную запись. Наведите на ветку и используйте
           колёсико для остальных записей. Закреплённые видны в «Быстрых».

КЛАВИШИ И МЫШЬ

Левая кнопка / цифра   Открыть папку или вставить запись
Правая кнопка          Только скопировать выбранную запись
Стрелки и Enter        Выбрать и вставить
Колёсико, PgUp, PgDn   Листать записи в открытой папке или основное меню
Tab, Shift + Tab       Листать основные страницы
Набор букв             Поиск по названию, тексту или папке
Alt + цифра            Выбор при активном поиске
Esc                    Сбросить поиск, закрыть ветку или меню
F2                     Открыть редактор
Ctrl + N               Создать запись

Например, для первой записи в первой папке без выделения нажмите Alt + S,
отпустите клавиши, затем дважды нажмите 1.

РЕДАКТОР

Нажмите на значок в трее или выберите «Редактор» в центре круга.
Верхние кнопки меняют вид меню. Кнопка «Предпросмотр» показывает меню.
Выбор в предпросмотре открывает запись для правки и не меняет буфер.

Нажмите плюс над списком, введите короткое название и текст. В поле «Папка»
можно вписать новое название или выбрать папку из списка. В длинных списках есть поиск. Папка появляется
автоматически при сохранении первой записи и исчезает вместе с последней.
Кнопка «Из буфера» берёт текст из Windows только по вашему запросу.
Нажмите «Сохранить» или Ctrl+S.

Опция «В главном круге» переносит запись из папки на первый уровень.
Снимите отметку, чтобы вернуть запись в папку. Стрелки под списком
или Alt+↑ и Alt+↓ меняют порядок записей при пустом поиске.

Шестерёнка внизу слева открывает настройки. Здесь можно сменить сочетание
клавиш, удалить неизменённые примеры, экспортировать или добавить записи.
Крестик скрывает редактор. Для полного выхода выберите «Выйти из CB#» в меню
значка CB#. Несохранённые изменения существуют только в памяти программы.

ОСОБЕННОСТИ ВСТАВКИ

В обычных полях Edit и RichEdit программа заменяет выделение напрямую.
В других приложениях CB# по умолчанию вводит строки до 512 знаков без
табуляции и переносов напрямую. Содержимое буфера Windows сохраняется.
Если программа игнорирует такой ввод, в настройках CB# снимите флажок
«Вводить короткие строки напрямую» и сохраните настройки.

Длинные строки и обычные абзацы в других приложениях передаются через
буфер Windows и автоматический Ctrl+V. При этом прежнее содержимое
буфера заменяется. Некоторые терминалы используют другие клавиши вставки.
Окна с повышенными правами могут не принять ввод.

CB# сверяет активное окно и поле ввода. Если цель изменилась, вставка
отменяется. В приложениях с собственным интерфейсом несколько полей
могут использовать общий дескриптор Windows. Не меняйте фокус до вставки.
При передаче через Ctrl+V многострочные команды в группе «Команды»
и многострочный текст в распознанных терминалах только копируются.
Проверяйте текст перед ручной вставкой в терминал.

ХРАНЕНИЕ

Программа не собирает историю буфера в фоне. По умолчанию CB# просит
Windows исключать свои копии из истории Win+V и облачной синхронизации.
Обычные папки, резервная копия библиотеки и экспорт не зашифрованы.
Не добавляйте в них пароли, токены и другие секреты.

В портативной версии библиотека лежит рядом с EXE в Data\library.json.
При первом запуске создаются примеры. Перед обновлением или переносом
закройте CB# через трей. Копируйте папку вместе с Data.
Файл library.json.bak содержит предыдущее сохранение, включая текст
недавно удалённых записей. При повреждении основного файла CB# попробует
восстановить резервную копию и сохранит исходник с расширением .damaged.

Установщик MSI создаёт ярлык в меню «Пуск» текущего пользователя.
Папка установленной версии — %LOCALAPPDATA%\CBSharp
Библиотека установленной версии — %LOCALAPPDATA%\CBSharp\Data\library.json
Автозапуск не включается. Удаление через параметры Windows оставляет
пользовательскую папку Data на месте.

Для переноса карточек экспортируйте библиотеку в настройках старой версии.
Закройте её через трей. В новой версии при необходимости удалите примеры
и выберите «Импорт». Совпадения по названию, группе и содержимому
пропускаются. Для переноса настроек и порядка до первого запуска
скопируйте папку Data в новую папку при закрытых программах.

Не запускайте обе версии одновременно с одним сочетанием клавиш.
Пределы библиотеки — 10 000 записей, 64 000 символов на текст и 32 МБ на файл.

ENGLISH

Extract the ZIP before starting CBSharp.exe, or run the English MSI
and open CB# from your Start menu. The app runs in the notification area.
The left mouse button opens the editor. Right-click for the menu.
The top right button in the editor switches between English and Russian.

Place the caret in the destination field. Press your shortcut (Alt+S
by default), release the keys and hover over a folder. Click an entry once
to insert it. You can also hold the left button on a folder and release
it on an entry. Right-click an entry to copy only. CB# never presses Enter.

Select text first to open the save panel alongside the wheel. Choose a
folder or type a new one and press Enter. Click a wheel entry to replace
the selection without saving it. The plus button retries selection capture.
Some apps may need Ctrl+C with your confirmation. This replaces the Windows
clipboard and can leave a copy in its history. Avoid this for secrets.

PASS SAFE

Open the lock on the wheel or Pass Safe from the tray. Choose a unique
master passphrase of at least 12 characters or a 6–12 digit PIN. A long
passphrase is preferable. You need the original Windows profile and your
code to unlock the vault. There is no recovery for a forgotten code.

Enter passwords directly in Pass Safe or choose Save to vault for selected
text. Plaintext may remain in the source app or in memory. Use one line
of up to 512 characters. To fill a password, invoke the wheel from a
recognized password field, open the lock and select an entry. Check the
site or app yourself. CB# checks focus and field type. It cannot verify the domain.
The vault fills the field directly without using the Windows clipboard.

Settings lets you set the session duration (2 minutes by default) and the
default lifetime for new entries (15 minutes). Each entry can have its own
duration, including Forever. Expired entries are removed at the next launch
if CB# is closed. Click the countdown to lock early. Locking Windows also
ends the session.

After three failed attempts a 5-second delay doubles up to 5 minutes.
Restarting keeps the counter. Successful login clears it. Erasure is off
by default. The gear inside the unlocked vault lets you enable it after
5–100 consecutive failures. Confirm only if you accept losing all entries.
Anyone with access to the login screen can trigger erasure. Your login code
and ordinary folders are retained. The app cannot guarantee secure deletion
from physical storage or old copies. The limits apply within the app.

The vault uses Windows DPAPI for the current user and AES-256-GCM for names
and passwords with PBKDF2-HMAC-SHA256 (600,000 iterations, random salt).
Data\vault.cbv is excluded from library exports. This experimental feature
has not had an independent audit and cannot protect against local malware.
Keep sensitive credentials in a trusted password manager.

EDITOR AND STORAGE

F3 switches Folders, Entries and Map. F2 opens the editor. Type to search.
Use the mouse wheel to browse pages. Use Esc to return or dismiss.
Add an entry with Ctrl+N, enter a title, folder and text, then press Ctrl+S.
Select On main wheel to keep an entry at the top level. Appearance changes
the palette, font and language. Hover to preview a palette, click to save.
Only unedited examples are translated. Dates and times are literal examples.

Choose Appearance > Customize to edit a copy of the active palette.
Click a sector or the center on the preview, or choose any color swatch.
The six accents follow positions in Entries and groups in Folders and Map.
Use the hue bar and color field or enter #RRGGBB. Text contrast adjusts
automatically. Apply saves one Custom palette. Switching presets keeps
it until you apply new colors. Reset restores the starting colors.
Press Esc to cancel without saving.

Direct input preserves your clipboard for short single lines up to 512
characters. If a target ignores direct input, disable it in Settings.
Longer text may replace the Windows clipboard and use automatic Ctrl+V.
Multiline commands in the Commands folder or a recognized terminal may
require manual review and pasting. Elevated windows may block input.

Portable data is in Data next to the executable. The installed version uses
%LOCALAPPDATA%\CBSharp\Data. Quit CB# from the tray before copying Data.
Library, backups and exports are unencrypted. Never store passwords here.
