using System.Windows;
using System.Windows.Controls;

namespace SCXLauncher.Panels
{
    /// <summary>
    /// Логика взаимодействия для LoginForm.xaml
    /// </summary>
    public partial class LoginForm : UserControl
    {
        public LoginForm()
        {
            InitializeComponent();
        }

        private void Password_Changed(object sender, RoutedEventArgs e)
        {
            if (DataContext is MVVM.ViewModel.LoginViewModel viewModel)
                viewModel.Password = Password.Password;
        }
    }
}

