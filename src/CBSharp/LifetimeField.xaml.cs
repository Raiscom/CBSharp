using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace CBSharp;

internal partial class LifetimeField : UserControl
{
    private static readonly long[] Factors = [1, 60, 3600, 86400, 0];
    private readonly Button[] units;
    private int unit;
    public LifetimeField()
    {
        InitializeComponent();
        units = [Seconds, Minutes, Hours, Days, Forever];
        Set(900);
    }

    private void Select(int selected)
    {
        unit = selected;
        for (int i = 0; i < units.Length; i++) units[i].Tag = i == unit ? "selected" : null;
        Amount.IsEnabled = unit != 4;
        Amount.Opacity = Amount.IsEnabled ? 1 : .35;
    }

    private void UnitClick(object sender, RoutedEventArgs e) => Select(Array.IndexOf(units, (Button)sender));

    internal void Set(long seconds)
    {
        if (seconds == 0) { Amount.Text = "15"; Select(4); return; }
        int i = 3;
        while (i > 0 && seconds % Factors[i] != 0) i--;
        Amount.Text = (seconds / Factors[i]).ToString(CultureInfo.InvariantCulture);
        Select(i);
    }

    internal bool TryRead(out long seconds)
    {
        seconds = 0;
        if (unit == 4) return true;
        if (!long.TryParse(Amount.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long value)
            || value < 1 || value > VaultStore.MaxSeconds / Factors[unit]) return false;
        seconds = value * Factors[unit];
        return true;
    }
}
