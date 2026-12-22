using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace CBSharp;

// The Run key of the current user is the only source of truth. A portable copy that
// was moved shows as off, because the entry still points to its old folder.
internal sealed class Autostart(string? program = null, string root = @"Software\Microsoft\Windows\CurrentVersion")
{
    internal const string Argument = "--autostart";
    private const string Name = "CBSharp";
    private const int CommandLimit = 260; // Windows skips longer Run entries.
    private string Run => root + @"\Run";
    private string Approved => root + @"\Explorer\StartupApproved\Run";
    private string Command => $"\"{program ?? Environment.ProcessPath}\" {Argument}";

    internal bool Enabled
    {
        get
        {
            try
            {
                using var run = Registry.CurrentUser.OpenSubKey(Run);
                if (!Command.Equals(run?.GetValue(Name) as string, StringComparison.OrdinalIgnoreCase)) return false;
                // Task Manager keeps the entry and marks it as disabled with an odd first byte.
                using var approved = Registry.CurrentUser.OpenSubKey(Approved);
                return approved?.GetValue(Name) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
            }
            catch (Exception ex) when (IsError(ex)) { return false; }
        }
    }

    internal bool Set(bool enabled)
    {
        if (enabled == Enabled) return true;
        if (enabled && Command.Length > CommandLimit) return false;
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(Run);
            if (enabled) run.SetValue(Name, Command);
            else run.DeleteValue(Name, false);
            using var approved = Registry.CurrentUser.OpenSubKey(Approved, true);
            approved?.DeleteValue(Name, false);
        }
        catch (Exception ex) when (IsError(ex)) { return false; }
        return enabled == Enabled;
    }

    private static bool IsError(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;
}
