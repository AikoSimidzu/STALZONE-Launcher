using System.Windows;
using System.Windows.Input;

namespace SCXLauncher
{
    /// <summary>
    /// Логика взаимодействия для SCMessageBox.xaml
    /// </summary>
    public partial class SCMessageBox : Window
    {
        public SCMessageBox() : this("Введите код подтверждения")
        {
        }

        public SCMessageBox(string title)
        {
            InitializeComponent();
            TitleLabel.Text = title;
        }

        public string Code => AuthCode.Text.Trim();

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            AuthCode.Focus();
            Keyboard.Focus(AuthCode);
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        }

        private void close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Auth_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(AuthCode.Text))
            {
                AuthError.Visibility = Visibility.Visible;
                AuthCode.Focus();
                return;
            }

            DialogResult = true;
            Close();
        }
    }
}
