using System;
using System.Threading.Tasks;

namespace CBSharp;

internal static class Insertion
{
    internal static bool CanType(string text) => text.Length <= 512 && Clip.CanPaste(text);

    internal static async Task<string?> Run(PasteTarget target, IntPtr owner, Clip item, bool copyOnly, Library settings)
    {
        string? reason = null;
        if (!copyOnly)
        {
            if (target.Window == IntPtr.Zero)
                reason = Ui.T("Скопировано. Для вставки откройте круг горячей клавишей в нужном поле.", "Copied. To insert, open the wheel using the shortcut from a text field.");
            else if (!await target.WaitForFocus())
                return Ui.T("Вставка отменена. Активное поле изменилось.", "Insertion canceled. The active field changed.");
            else
            {
                var result = target.TryReplaceSelection(item.Body);
                if (result == PasteTarget.EditResult.Done) return null;
                if (result == PasteTarget.EditResult.Rejected)
                    return Ui.T("Не удалось подтвердить вставку. Проверьте поле ввода. Правый щелчок по записи копирует её.", "Could not confirm insertion. Check the field. Right-click an entry to copy it.");
                if (settings.DirectInput && CanType(item.Body))
                    return Explain(target.TypeLine(item.Body));
                if (!CBSharp.Clip.CanPaste(item.Body) &&
                    (Library.IsCommandGroup(item.Group) || target.IsTerminal || !PlainParagraphs(item.Body)))
                    reason = Ui.T("Скопировано. Проверьте многострочную команду перед ручной вставкой.", "Copied. Review the multiline command before pasting it manually.");
            }
        }

        var stamp = await WindowsClipboard.CopyAsync(owner, item.Body, settings.ExcludeFromHistory);
        if (!stamp.HasValue) return Ui.T("Не удалось записать текст в буфер Windows.", "Could not write to the Windows clipboard.");
        if (copyOnly || reason != null)
            return stamp.Value.IsCurrent ? reason : Explain(PasteTarget.InputResult.ClipboardChanged);
        return Explain(target.Paste(stamp.Value));
    }

    private static string? Explain(PasteTarget.InputResult result) => result switch
    {
        PasteTarget.InputResult.Sent => null,
        PasteTarget.InputResult.FocusChanged => Ui.T("Вставка отменена. Фокус изменился или зажата клавиша. Вызовите круг из нужного поля.", "Focus changed or a key is held down. Reopen the wheel from the text field."),
        PasteTarget.InputResult.ClipboardChanged => Ui.T("Вставка отменена. Содержимое буфера Windows изменилось.", "Insertion canceled. The Windows clipboard changed."),
        PasteTarget.InputResult.Blocked => Ui.T("Windows не приняла ввод. Проверьте, не запущена ли целевая программа от имени администратора.", "Windows rejected the input. Check if the target app is running as administrator."),
        _ => Ui.T("Windows приняла только часть ввода. Проверьте поле перед повторной вставкой.", "Windows accepted only part of the text. Check the field before trying again.")
    };

    internal static bool PlainParagraphs(string text)
    {
        foreach (char c in text)
            if (char.IsControl(c) && c is not ('\r' or '\n' or '\t')) return false;
        return true;
    }
}
