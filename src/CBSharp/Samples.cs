using System;
using System.Linq;

namespace CBSharp;

internal static class Samples
{
    private sealed record Entry(string Title, string Body, string Group)
    {
        internal bool Matches(Clip item) => item.Title == Title && item.Body == Body && item.Group == Group;
    }

    // Historical signatures only. Do not infer sample status from a folder, title or position.
    private static readonly Entry[] Legacy =
    [
        new("Состояние Git", "git status --short --branch", "Команды"),
        new("Приветствие", "Здравствуйте! Спасибо за обращение.", "Тексты"),
        new("Загрузки", @"%USERPROFILE%\Downloads", "Пути"),
        new("Настройки сети", "ipconfig /all", "Команды"),
        new("Запрос скриншота", "Пришлите, пожалуйста, скриншот ошибки и опишите, на каком шаге она возникла.", "Тексты"),
        new("Временные файлы", "%TEMP%", "Пути"),
        new("Список процессов", "Get-Process | Sort-Object CPU -Descending | Select-Object -First 10", "Команды"),
        new("Обратная связь", "Получил, спасибо! Проверю и напишу вам, как только будет результат.", "Тексты"),
        new("Рабочий стол", @"%USERPROFILE%\Desktop", "Пути")
    ];

    private static readonly Entry[] Russian =
    [
        new("Дата", "ДД.ММ.ГГГГ", "Шаблоны"),
        new("Приветствие", "Добрый день!", "Фразы"),
        new("Стрелка", "→", "Символы"),
        new("Время", "ЧЧ:ММ", "Шаблоны"),
        new("Спасибо", "Спасибо!", "Фразы"),
        new("Тире", "—", "Символы"),
        new("Подпись", "С уважением, [имя]", "Шаблоны"),
        new("Прощание", "До встречи!", "Фразы"),
        new("Галочка", "✓", "Символы")
    ];

    private static readonly Entry[] English =
    [
        new("Date", "YYYY-MM-DD", "Templates"),
        new("Greeting", "Hello!", "Phrases"),
        new("Arrow", "→", "Symbols"),
        new("Time", "HH:MM", "Templates"),
        new("Thanks", "Thank you!", "Phrases"),
        new("Em dash", "—", "Symbols"),
        new("Signature", "Best regards, [name]", "Templates"),
        new("Farewell", "See you soon!", "Phrases"),
        new("Check mark", "✓", "Symbols")
    ];

    // The user did not choose these names, so they need not outlive the sample text.
    internal static bool IsSampleTitle(string title) => Legacy.Concat(Russian).Concat(English).Any(e => e.Title == title);

    private static Entry[] For(UiLanguage language) => language == UiLanguage.English ? English : Russian;

    internal static Library Create(UiLanguage language) => new()
    {
        Language = language,
        Items = For(language).Select(e => new Clip(Guid.NewGuid(), e.Title, e.Body, e.Group, Example: true)).ToList()
    };

    internal static Library Localize(Library data, UiLanguage language)
    {
        var target = For(language);
        var items = data.Items;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!item.Example) continue;
            int index = Array.FindIndex(Legacy, e => e.Matches(item));
            if (index < 0) index = Array.FindIndex(Russian, e => e.Matches(item));
            if (index < 0) index = Array.FindIndex(English, e => e.Matches(item));
            if (index >= 0 && target[index].Matches(item)) continue;
            if (ReferenceEquals(items, data.Items)) items = items.ToList();
            items[i] = index < 0 ? item with { Example = false } : item with
            {
                Title = target[index].Title, Body = target[index].Body, Group = target[index].Group
            };
        }
        return ReferenceEquals(items, data.Items) && data.Language == language ? data :
            data with { Items = items, Language = language };
    }
}
