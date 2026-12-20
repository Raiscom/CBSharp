using System.Windows;

namespace CBSharp;

internal partial class ConfirmWindow : Window
{
    internal ConfirmWindow(Window parent, string message, string action)
    {
        InitializeComponent();
        if (parent.IsVisible && parent.WindowState != WindowState.Minimized) Owner = parent;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Question.Text = message;
        ConfirmButton.Content = action;
        Loaded += (_, _) => CancelButton.Focus();
    }

    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
}
