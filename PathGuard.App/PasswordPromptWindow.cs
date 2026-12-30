using System.Windows;
using System.Windows.Controls;

namespace PathGuard.App;

public sealed class PasswordPromptWindow : Window
{
    private readonly PasswordBox _passwordBox = new();
    private readonly PasswordBox? _confirmationBox;

    public string Password => _passwordBox.Password;

    public PasswordPromptWindow(string title, bool confirmPassword)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = "Use uma senha forte com pelo menos 12 caracteres. Guarde-a em local seguro; ela não pode ser recuperada.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });
        panel.Children.Add(new TextBlock { Text = "Senha" });
        panel.Children.Add(_passwordBox);

        if (confirmPassword)
        {
            panel.Children.Add(new TextBlock { Text = "Confirme a senha", Margin = new Thickness(0, 10, 0, 0) });
            _confirmationBox = new PasswordBox();
            panel.Children.Add(_confirmationBox);
        }

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var cancelButton = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 90, Padding = new Thickness(8, 4, 8, 4) };
        var acceptButton = new Button { Content = "Continuar", IsDefault = true, MinWidth = 90, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(8, 0, 0, 0) };
        acceptButton.Click += AcceptButton_Click;
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(acceptButton);
        panel.Children.Add(buttons);

        Content = panel;
        Loaded += (_, _) => _passwordBox.Focus();
    }

    private void AcceptButton_Click(object sender, RoutedEventArgs e)
    {
        if (Password.Length < 12)
        {
            MessageBox.Show(this, "A senha deve ter pelo menos 12 caracteres.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_confirmationBox is not null && !string.Equals(Password, _confirmationBox.Password, StringComparison.Ordinal))
        {
            MessageBox.Show(this, "As senhas não coincidem.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
    }
}
