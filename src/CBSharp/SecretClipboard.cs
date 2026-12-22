using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CBSharp;

// A password goes to the clipboard only on an explicit request. It is excluded
// from Win+V and removed after a short time unless something else was copied since.
internal static class SecretClipboard
{
    internal const int Seconds = 30;
    private static DispatcherTimer? timer;

    internal static async Task<bool> CopyAsync(IntPtr owner, VaultStore store, Guid id)
    {
        byte[] text = [];
        store.Use(id, secret =>
        {
            text = GC.AllocateArray<byte>(secret.Length + 2, pinned: true);
            secret.CopyTo(text);
        });
        try
        {
            if (await WindowsClipboard.CopyAsync(owner, text, exclude: true, secret: true) == null) return false;
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(text); }
        if (timer == null)
        {
            timer = new DispatcherTimer();
            timer.Tick += (_, _) => Clear();
        }
        timer.Stop();
        timer.Interval = TimeSpan.FromSeconds(Seconds);
        timer.Start();
        return true;
    }

    // Another program can hold the clipboard open. Keep trying until it is released.
    internal static void Clear()
    {
        if (timer?.IsEnabled != true) return;
        timer.Stop();
        if (WindowsClipboard.ClearSecret()) return;
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Start();
    }
}
