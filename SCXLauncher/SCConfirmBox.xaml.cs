using System.Windows;
using System.Windows.Input;

namespace SCXLauncher
{
    /// <summary>
    /// Подтверждение разрушительного действия. Фокус по умолчанию — на «Отмена»,
    /// Esc закрывает без изменений.
    /// </summary>
    public partial class SCConfirmBox : Window
    {
        private SCConfirmBox(string title, string message, string confirmText)
        {
            InitializeComponent();

            Title = title;
            TitleLabel.Text = title;
            MessageLabel.Text = message;
            ConfirmButton.Content = confirmText;
        }

        public static bool Confirm(Window? owner, string title, string message,
            string confirmText = "Удалить")
        {
            var dialog = new SCConfirmBox(title, message, confirmText);

            if (owner is not null)
                dialog.Owner = owner;

            return dialog.ShowDialog() == true;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            CancelButton.Focus();
            Keyboard.Focus(CancelButton);
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
