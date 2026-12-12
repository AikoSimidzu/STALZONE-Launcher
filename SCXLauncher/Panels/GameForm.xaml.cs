using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SCXLauncher.MVVM.ViewModel;

namespace SCXLauncher.Panels
{
    /// <summary>
    /// Логика взаимодействия для GameForm.xaml
    /// </summary>
    public partial class GameForm : UserControl
    {
        private bool _aboutOpen;

        public GameForm()
        {
            InitializeComponent();

            AccountsPopup.CustomPopupPlacementCallback = (_, targetSize, _) => new[]
            {
                new CustomPopupPlacement(new Point(0, targetSize.Height + 8), PopupPrimaryAxis.Horizontal)
            };
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
        }

        private void PlayOrDownload_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is GameViewModel viewModel)
                viewModel.PlayCommand.Execute(null);
        }

        private void Logout_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is GameViewModel viewModel)
                viewModel.LogoutCommand.Execute(null);
        }

        private void Question_Click(object sender, RoutedEventArgs e) => SetAboutOpen(!_aboutOpen);

        private void CloseAbout_Click(object sender, RoutedEventArgs e) => SetAboutOpen(false);

        private void GameForm_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && DataContext is GameViewModel game && game.HandleEscape())
            {
                AccountChip.Focus();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && DataContext is GameViewModel viewModel && viewModel.IsAccountMenuOpen)
            {
                viewModel.IsAccountMenuOpen = false;
                AccountChip.Focus();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && _aboutOpen)
            {
                SetAboutOpen(false);
                e.Handled = true;
            }
        }

        private void AccountsPopup_Opened(object? sender, EventArgs e)
        {
            // Фокус внутрь списка: с клавиатуры можно сразу выбрать или добавить.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                AddAccountButton.Focus();
                Keyboard.Focus(AddAccountButton);
            }));
        }

        private void AccountsPopup_Closed(object? sender, EventArgs e)
        {
            if (AccountsPopup.Child is not { IsKeyboardFocusWithin: true })
                return;

            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                AccountChip.Focus();
                Keyboard.Focus(AccountChip);
            }));
        }

        private void AccountsPopup_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
                return;

            if (DataContext is GameViewModel viewModel)
                viewModel.IsAccountMenuOpen = false;

            e.Handled = true;

            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                AccountChip.Focus()));
        }

        /// <summary>
        /// Раньше восемь подписей проявлялись по одной двенадцать секунд.
        /// Теперь это один блок с коротким появлением; при отключённых анимациях
        /// в системе текст показывается сразу. Фокус переходит на «Закрыть»,
        /// чтобы блок можно было убрать с клавиатуры.
        /// </summary>
        private void SetAboutOpen(bool open)
        {
            _aboutOpen = open;

            if (open)
                AboutPanel.Visibility = Visibility.Visible;

            var duration = SystemParameters.ClientAreaAnimation
                ? TimeSpan.FromMilliseconds(180)
                : TimeSpan.Zero;

            var fade = new DoubleAnimation(open ? 1 : 0, duration);
            fade.Completed += (_, _) =>
            {
                if (!open && !_aboutOpen)
                    AboutPanel.Visibility = Visibility.Collapsed;
            };

            AboutPanel.BeginAnimation(OpacityProperty, fade);

            // Фокус переносим после раскладки: у только что показанной панели
            // ещё нет актуальных координат.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (_aboutOpen)
                    AboutCloseButton.Focus();
                else
                    AboutButton.Focus();
            }));
        }

        private void Profile_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://exbo.net/user") { UseShellExecute = true });
        }

        private void Forum_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://forum.exbo.ru/") { UseShellExecute = true });
        }

        private void Support_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://support.exbo.net/ru") { UseShellExecute = true });
        }
    }
}

