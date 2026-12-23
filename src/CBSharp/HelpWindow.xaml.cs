using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CBSharp;

// A guide with pictures. The wheel can be opened and tried while this window is open.
internal partial class HelpWindow : Window
{
    private sealed record Topic(string Name, string Heading, Func<UIElement>? Draw, string[] Steps, string Tip);
    private readonly MainWindow editor;
    private Topic[] topics = [];
    private Library shown = null!;
    private Shortcut Key => editor.Hotkey?.Active ?? editor.Data.Shortcut;
    internal int Count => topics.Length;
    internal const int Welcome = 0;
    internal int WhatsNew => topics.Length - 1; // The only page without a picture.

    internal HelpWindow(MainWindow editor)
    {
        this.editor = editor;
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Load();
        // The pictures use the current language, colors, font and shortcut.
        Activated += (_, _) =>
        {
            var now = editor.Data;
            if (now.Language != shown.Language || now.Palette != shown.Palette || now.Custom != shown.Custom || now.Font != shown.Font || now.Shortcut != shown.Shortcut) Load();
        };
    }

    private void Load()
    {
        int selected = Math.Max(0, Topics.SelectedIndex);
        shown = editor.Data;
        Title = "Clipboard#   —   " + Ui.T("Как пользоваться", "How to use");
        Caption.Text = Ui.T("Как пользоваться", "How to use");
        TryHint.Text = Ui.T("Открыть снова: F1 в круге или меню значка CB# рядом с часами", "Open again: F1 in the wheel or the menu of the CB# icon next to the clock");
        topics =
        [
            new(Ui.T("С чего начать", "Getting started"), Ui.T("Добро пожаловать в Clipboard#", "Welcome to Clipboard#"), DrawWelcome,
            [
                Ui.T($"Поставьте курсор в поле ввода и нажмите {Key}. Рядом с мышью откроется круг.", $"Click in a text field and press {Key}. The wheel opens next to the mouse."),
                Ui.T("Выберите запись, и её текст сразу вставится. Для начала там лежат примеры.", "Choose an entry and its text is inserted at once. There are examples to start with."),
                Ui.T("Есть вопросы? Щёлкните правой кнопкой по значку CB# рядом с часами и выберите «Как пользоваться». В круге и редакторе то же делает F1.", "Questions? Right-click the CB# icon next to the clock and select How to use. F1 does the same in the wheel and in the editor.")
            ], Ui.T("Как сохранять свои тексты и заменять записи, показано на следующих страницах.", "The next pages show how to save your own texts and replace entries.")),
            new(Ui.T("Вставить текст", "Insert text"), Ui.T("Вставить сохранённый текст", "Insert saved text"), DrawInsert,
            [
                Ui.T($"Поставьте курсор в любое поле ввода и нажмите {Key}.", $"Click in any text field and press {Key}."),
                Ui.T("Наведите мышь на папку. Рядом раскроются её записи.", "Point at a folder. Its entries open next to it."),
                Ui.T("Щёлкните по записи. Текст сразу появится в поле.", "Click an entry. The text appears in the field at once.")
            ], Ui.T("Правый щелчок только копирует запись. Чтобы закрыть круг, щёлкните мимо него или нажмите Esc.", "Right-click only copies the entry. To close the wheel, click outside it or press Esc.")),
            new(Ui.T("Сохранить текст", "Save text"), Ui.T("Сохранить выделенный текст", "Save the selected text"), DrawSave,
            [
                Ui.T($"Выделите текст в любой программе и нажмите {Key}.", $"Select text in any program and press {Key}."),
                Ui.T("Нажмите на плюс в центре круга или Ctrl + S.", "Click the plus in the center of the wheel or press Ctrl + S."),
                Ui.T("Щёлкните по папке. Чтобы создать новую, напечатайте её название и нажмите Enter.", "Click a folder. To create one, type its name and press Enter.")
            ], Ui.T("Название можно не вводить: CB# возьмёт первую строку текста.", "The title is optional: CB# uses the first line of the text.")),
            new(Ui.T("Заменить запись", "Replace an entry"), Ui.T("Заменить запись выделенным текстом", "Replace an entry with the selected text"), DrawReplace,
            [
                Ui.T($"Выделите новый текст и нажмите {Key}.", $"Select the new text and press {Key}."),
                Ui.T("Зажмите Ctrl и щёлкните левой кнопкой по записи.", "Hold Ctrl and left-click the entry."),
                Ui.T("Новый текст уже подставлен. Нажмите Enter, чтобы сохранить.", "The new text is already filled in. Press Enter to save it.")
            ], Ui.T("Если ничего не выделять, Ctrl + щелчок откроет прежний текст для правки.", "With nothing selected, Ctrl + click opens the saved text for editing.")),
            new(Ui.T("Найти запись", "Find an entry"), Ui.T("Быстро найти запись", "Find an entry quickly"), DrawSearch,
            [
                Ui.T($"Нажмите {Key} и начните печатать. Щёлкать никуда не нужно.", $"Press {Key} and start typing. There is no need to click anything."),
                Ui.T("CB# ищет в названиях, текстах и папках.", "CB# searches titles, texts and folders."),
                Ui.T("Нажмите Enter, чтобы вставить первую найденную запись.", "Press Enter to insert the first match.")
            ], Ui.T("Раскладку переключать не нужно: «ghb» найдёт «Приветствие».", "The Russian keyboard layout is recognized too: “пку” finds “Greeting”.")),
            new(Ui.T("Виды круга", "Layouts"), Ui.T("Три вида круга", "Three layouts"), DrawLayouts,
            [
                Ui.T("Откройте круг и нажмите F3, чтобы сменить вид.", "Open the wheel and press F3 to change the layout."),
                Ui.T("Колёсико мыши листает страницы, если записей много.", "The mouse wheel turns the pages when there are many entries."),
                Ui.T("Записи с отметкой «В главном круге» видны сразу, без папки.", "Entries marked “On main wheel” are shown at once, outside their folder.")
            ], Ui.T("Цвета и шрифт меняются в редакторе, кнопка «Оформление».", "Change colors and the font in the editor under Appearance.")),
            new("Pass Safe", Ui.T("Пароли в Pass Safe", "Passwords in Pass Safe"), DrawSafe,
            [
                Ui.T($"Поставьте курсор в поле пароля, нажмите {Key} и выберите замок.", $"Click in a password field, press {Key} and choose the lock."),
                Ui.T("Введите PIN или мастер-пароль. В первый раз его нужно придумать.", "Enter your PIN or master password. The first time you create one."),
                Ui.T("Щёлкните по записи. Пароль введётся в поле.", "Click an entry. The password is typed into the field.")
            ], Ui.T("Забытый код восстановить нельзя. Адрес сайта проверяйте сами. В обычных папках пароли не храните: они не зашифрованы.", "A forgotten code cannot be recovered. Check the site address yourself. Do not keep passwords in ordinary folders: they are not encrypted.")),
            new(Ui.T("Значок и клавиши", "Icon and keys"), Ui.T("Значок рядом с часами и клавиши", "The icon next to the clock and the keys"), DrawTray,
            [
                Ui.T("Левый щелчок по значку открывает редактор всех записей.", "Left-click the icon to open the editor with all entries."),
                Ui.T("Правый щелчок открывает меню.", "Right-click it to open the menu."),
                Ui.T("Если значка не видно, нажмите стрелку «Показать скрытые значки».", "If you cannot see the icon, click the arrow that shows hidden icons.")
            ], Ui.T("В настройках можно сменить горячую клавишу, включить запуск вместе с Windows и проверить обновления.", "In Settings you can change the shortcut, start CB# with Windows and check for updates.")),
            new(Ui.T("Что нового", "What's new"), Ui.T($"Что нового в версии {Updater.Current}", $"What's new in version {Updater.Current}"), null, [], "")
        ];
        Topics.ItemsSource = topics.Select(x => x.Name).ToArray();
        Topics.SelectedIndex = selected;
    }

    internal void Show(int index) => Topics.SelectedIndex = index;

    private void TopicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Topics.SelectedIndex < 0) return;
        var topic = topics[Topics.SelectedIndex];
        Heading.Text = topic.Heading;
        Picture.Child = topic.Draw?.Invoke();
        Picture.Visibility = Steps.Visibility = topic.Draw != null ? Visibility.Visible : Visibility.Collapsed;
        News.Visibility = topic.Draw == null ? Visibility.Visible : Visibility.Collapsed;
        if (topic.Draw == null) FillNews();
        AutomationProperties.SetName(Picture, topic.Heading);
        Steps.Children.Clear();
        for (int i = 0; i < topic.Steps.Length; i++)
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            var number = Badge(i + 1);
            number.Margin = new Thickness(0, 0, 11, 0);
            number.VerticalAlignment = VerticalAlignment.Top;
            line.Children.Add(number);
            line.Children.Add(new TextBlock { Text = topic.Steps[i], TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, LineHeight = 20 });
            Steps.Children.Add(line);
        }
        Steps.Children.Add(new TextBlock { Text = topic.Tip, Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 5, 0, 0), LineHeight = 19 });
        PreviousButton.Visibility = Topics.SelectedIndex > 0 ? Visibility.Visible : Visibility.Hidden;
        NextButton.Content = Topics.SelectedIndex < topics.Length - 1 ? Ui.T("Дальше", "Next") : Ui.T("Понятно", "Got it");
        Scroller.ScrollToTop();
    }

    private void FillNews()
    {
        News.Children.Clear();
        foreach (var entry in Changes.All)
        {
            bool current = entry == Changes.All[0];
            if (!current) News.Children.Add(new TextBlock { Text = Ui.T("Версия ", "Version ") + entry.Version, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Mute"), Margin = new Thickness(0, 16, 0, 9) });
            foreach (string line in entry.Lines) News.Children.Add(Bullet(line, current ? 15 : 13.5));
        }
    }

    internal static DockPanel Bullet(string text, double size)
    {
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, size * .55) };
        line.Children.Add(new TextBlock { Text = "•", FontSize = size, Foreground = (Brush)Application.Current.FindResource("Accent"), Margin = new Thickness(0, 0, 10, 0) });
        line.Children.Add(new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, LineHeight = Math.Round(size * 1.45) });
        return line;
    }

    private void PreviousClick(object sender, RoutedEventArgs e) => Topics.SelectedIndex--;

    private void NextClick(object sender, RoutedEventArgs e)
    {
        if (Topics.SelectedIndex < topics.Length - 1) Topics.SelectedIndex++;
        else Close();
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        e.Handled = true;
        Close();
    }
}
