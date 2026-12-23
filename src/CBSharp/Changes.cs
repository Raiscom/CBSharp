using System;

namespace CBSharp;

// What the user sees after an update. Add the new version on top before every release.
internal static class Changes
{
    internal sealed record Entry(string Version, string[] Ru, string[] En)
    {
        internal string[] Lines => Ui.Language == UiLanguage.English ? En : Ru;
    }

    internal static readonly Entry[] All =
    [
        new("0.9.1",
        [
            "Окно обновления показывает, что изменилось в новой версии. После установки этот список открывается сам.",
            "При первом запуске открывается стартовый экран: с чего начать и где потом найти инструкцию.",
            "Подсказка «Ctrl + левый клик» у круга появляется, только если перед этим выделен текст.",
            "После установки программу можно сразу открыть кнопкой в последнем окне установщика."
        ],
        [
            "The update window shows what has changed in the new version. The same list opens after the update.",
            "The first start opens a welcome screen: how to begin and where to find the guide later.",
            "The “Ctrl + left-click” hint appears at the wheel only if text was selected first.",
            "The last window of the installer has a button that opens the program."
        ]),
        new("0.9.0",
        [
            "Инструкция «Как пользоваться» с картинками.",
            "Подсказка у круга о том, как заменить запись выделенным текстом.",
            "Окно обновления с номерами версий и ссылкой на выпуск."
        ],
        [
            "The How to use guide with pictures.",
            "A hint at the wheel on how to replace an entry with the selected text.",
            "An update window with the version numbers and a link to the release."
        ]),
        new("0.8.5",
        [
            "Ctrl + щелчок по записи меняет её текст прямо в круге.",
            "Окно сохранения открывается только по плюсу или Ctrl + S.",
            "В Pass Safe появились резервная копия, смена кода, экспорт и импорт."
        ],
        [
            "Ctrl + click changes the text of an entry right in the wheel.",
            "The save panel opens only with the plus or Ctrl + S.",
            "Pass Safe has a backup copy, a way to change the code, export and import."
        ])
    ];
}
