using System;
using System.IO;
using System.Threading.Tasks;

namespace CBSharp;

// Shared by the settings and the tray menu. All changes happen on the dispatcher.
internal sealed class UpdateState(Updater updater)
{
    internal enum Step { Idle, Checking, Latest, Available, Downloading, Ready, Failed }
    internal Step Status { get; private set; }
    internal Release? Release { get; private set; }
    internal string? Package { get; private set; }
    internal int Percent { get; private set; }
    internal event Action? Changed;
    internal bool Busy => Status is Step.Checking or Step.Downloading;
    internal bool Offered => Release != null;

    internal string Label => Status switch
    {
        Step.Checking => Ui.T("Проверяю…", "Checking…"),
        Step.Latest => Ui.T("Новых версий нет", "Up to date"),
        Step.Available => Ui.T($"Обновить до {Release!.Version}", $"Update to {Release!.Version}"),
        Step.Downloading => Ui.T($"Загрузка {Percent}%", $"Downloading {Percent}%"),
        Step.Ready => Ui.T($"Установить {Release!.Version}", $"Install {Release!.Version}"),
        Step.Failed => Ui.T("Не удалось. Повторить", "Failed. Try again"),
        _ => Ui.T("Проверить сейчас", "Check now")
    };

    private void Set(Step step)
    {
        Status = step;
        Changed?.Invoke();
    }

    // A background check fails silently. It is repeated the next day.
    internal async Task CheckAsync(bool installed, UiLanguage language, bool quiet)
    {
        if (Busy || Offered) return;
        Set(Step.Checking);
        try
        {
            Release = await updater.CheckAsync(installed, language);
            Set(Release != null ? Step.Available : quiet ? Step.Idle : Step.Latest);
        }
        catch (Exception ex) when (Updater.IsError(ex)) { Set(quiet ? Step.Idle : Step.Failed); }
    }

    internal async Task<bool> DownloadAsync()
    {
        if (Busy || Release == null) return false;
        if (Package != null && File.Exists(Package)) return true;
        Percent = 0;
        Set(Step.Downloading);
        try
        {
            var progress = new Progress<int>(value =>
            {
                if (Status != Step.Downloading) return;
                Percent = value;
                Changed?.Invoke();
            });
            var release = Release;
            Package = await Task.Run(() => updater.DownloadAsync(release, progress));
            Set(Step.Ready);
            return true;
        }
        catch (Exception ex) when (Updater.IsError(ex)) { Set(Step.Failed); return false; }
    }
}
