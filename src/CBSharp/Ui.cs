using System.Windows;

namespace CBSharp;

internal static class Ui
{
    internal static UiLanguage Language { get; private set; }
    internal static string T(string ru, string en) => Language == UiLanguage.English ? en : ru;

    // Dynamic resources update even while a popup or an unsaved draft is open.
    internal static void Apply(UiLanguage language)
    {
        Language = language;
        var resources = Application.Current.Resources;
        foreach (var (key, ru, en) in Words)
            resources["Ui." + key] = T(ru, en);
    }

    private static readonly (string Key, string Ru, string En)[] Words =
    [
        ("WindowTitle", "CB#   —   Записи", "CB#   —   Entries"),
        ("PreviewTip", "Открыть запись для правки. Для вставки вызовите круг из поля ввода горячей клавишей.", "Choose an entry to edit. To insert, use the hotkey in a text field."),
        ("Preview", "Предпросмотр", "Preview"),
        ("View", "Вид меню", "Layout"),
        ("FoldersTip", "Папки с раскрытием при наведении", "Hover over a folder to expand it"),
        ("Folders", "Папки", "Folders"),
        ("EntriesTip", "Все записи в одном круге", "All entries on the wheel"),
        ("Entries", "Записи", "Entries"),
        ("MapTip", "Карта связей папок и записей", "See folders and entries on a map"),
        ("Map", "Карта", "Map"),
        ("NewTip", "Новая запись  ·  Ctrl+N", "New entry  ·  Ctrl+N"),
        ("New", "Добавить запись", "Add entry"),
        ("FilterTip", "Выбор папки", "Filter by folder"),
        ("Filter", "Фильтр", "Filter"),
        ("All", "Все записи", "All entries"),
        ("Search", "Поиск", "Search"),
        ("Clear", "Очистить", "Clear"),
        ("Empty", "Нет записей", "No entries"),
        ("MoveDown", "На позицию ниже  ·  Alt+↓", "Move down  ·  Alt+↓"),
        ("MoveUp", "На позицию выше  ·  Alt+↑", "Move up  ·  Alt+↑"),
        ("SettingsTip", "Настройки и горячая клавиша", "Settings and shortcut"),
        ("Title", "Название", "Title"),
        ("TitleTip", "Название для кругового меню", "Title on the wheel"),
        ("TitleHint", "Название записи", "Entry title"),
        ("Pinned", "В главном круге", "On main wheel"),
        ("PinTip", "Закреплённая запись доступна сразу, вне папки", "Access this entry directly on the main wheel"),
        ("Folder", "Папка", "Folder"),
        ("FolderTip", "Введите новое имя папки или выберите существующую", "Type a folder name or choose one"),
        ("ChooseFolder", "Выбрать папку", "Choose folder"),
        ("Clipboard", "Из буфера", "From clipboard"),
        ("InsertText", "Текст для вставки", "Text to insert"),
        ("Body", "Содержимое", "Content"),
        ("Secrets", "Без шифрования. Не храните здесь пароли.", "Unencrypted. Do not store passwords here."),
        ("Save", "Сохранить", "Save"),
        ("Cancel", "Отменить", "Cancel"),
        ("Delete", "Удалить", "Delete"),
        ("Back", "Назад", "Back"),
        ("Exit", "Выйти из CB#", "Quit CB#"),
        ("Settings", "Настройки", "Settings"),
        ("Shortcut", "Горячая клавиша", "Keyboard shortcut"),
        ("Reset", "Сбросить", "Reset"),
        ("Direct", "Вводить короткие строки напрямую, без буфера Windows", "Type short lines directly and keep the Windows clipboard intact"),
        ("DirectTip", "До 512 знаков без переносов строк и табуляции. Если приложение игнорирует ввод, снимите галочку для автоматического Ctrl+V.", "Up to 512 characters without tabs or line breaks. Turn this off to use automatic Ctrl+V if your app ignores direct input."),
        ("NoHistory", "Исключать копии CB# из Win+V и синхронизации Windows", "Exclude CB# copies from Win+V history and Windows sync"),
        ("Library", "Библиотека", "Library"),
        ("Import", "Импорт", "Import"),
        ("Export", "Экспорт", "Export"),
        ("RemoveExamples", "Удалить примеры", "Remove examples"),
        ("Guide", "Наведите на папку, затем щёлкните по записи для вставки.\nПравая кнопка копирует. Ввод букв запускает поиск.\nF3 меняет вид меню. Esc возвращает на уровень выше.", "Hover over a folder, then click an entry to insert it.\nRight-click to copy. Type to search.\nF3 changes the layout. Esc goes back one level."),
        ("Appearance", "Оформление", "Appearance"),
        ("Palette", "Палитра", "Palette"),
        ("EditColors", "Настроить", "Customize"),
        ("EditPaletteHint", "Создать свою палитру на основе выбранной", "Customize the selected palette"),
        ("CustomPalette", "Своя палитра", "Custom palette"),
        ("Accents", "Цвета секторов и папок", "Sector and folder colors"),
        ("ReplaceColors", "Применение заменит сохранённую палитру «Своя»", "Applying will replace your saved custom palette"),
        ("Surface", "Секторы", "Sectors"),
        ("Hub", "Центр", "Center"),
        ("Outline", "Контур", "Outline"),
        ("PickPart", "Нажмите на сектор или центр круга, чтобы выбрать цвет", "Click the center or a sector to edit its color"),
        ("PickTone", "Насыщенность и яркость", "Saturation and brightness"),
        ("PickHue", "Оттенок", "Hue"),
        ("AutoContrast", "Цвет текста подбирается автоматически", "Text contrast adjusts automatically"),
        ("InvalidColor", "Введите цвет в формате #RRGGBB", "Enter a color in #RRGGBB format"),
        ("ResetColors", "Вернуть исходные цвета", "Restore starting colors"),
        ("Font", "Шрифт меню", "Menu font"),
        ("Language", "Язык интерфейса", "Interface language"),
        ("Done", "Готово", "Done"),
        ("Automatic", "Изменения сохраняются сразу", "Changes are saved automatically"),
        ("LookTip", "Палитра, шрифт и язык", "Palette, font and language"),
        ("QuickLanguage", "Переключить на английский", "Switch to Russian"),
        ("NextLanguage", "EN", "RU"),
        ("FolderSearch", "Найти папку", "Find a folder"),
        ("NewFolder", "Новая папка", "New folder"),
        ("NoResults", "Нет совпадений", "No matches"),
        ("TrayLayout", "Вид меню", "Layout"),
        ("TrayEditor", "Открыть редактор", "Open editor"),
        ("Close", "Закрыть", "Close"),
        ("Apply", "Применить", "Apply")
    ];
}
