using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SCXLauncher.MVVM.ViewModel;

namespace SCXLauncher.Panels
{
    public partial class NewsPanel : UserControl
    {
        private NewsViewModel? _subscribed;

        public NewsPanel()
        {
            InitializeComponent();
            Loaded += (_, _) => Subscribe();
            Unloaded += (_, _) => Unsubscribe();
        }

        private NewsViewModel? ViewModel => DataContext as NewsViewModel;

        /// <summary>
        /// RichTextBox.Document — обычное CLR-свойство, привязка к нему невозможна.
        /// Переносим документ вручную при открытии новости.
        /// </summary>
        private void Subscribe()
        {
            if (_subscribed is not null)
                return;

            _subscribed = ViewModel;
            if (_subscribed is not null)
                _subscribed.PropertyChanged += ViewModel_PropertyChanged;
        }

        private void Unsubscribe()
        {
            if (_subscribed is not null)
                _subscribed.PropertyChanged -= ViewModel_PropertyChanged;

            _subscribed = null;
        }

        private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(NewsViewModel.Document))
                SyncDocument();
        }

        private void SyncDocument()
        {
            if (ViewModel?.Document is { } document && !ReferenceEquals(NewsBody.Document, document))
                NewsBody.Document = document;
        }

        private void NewsPanel_Loaded(object sender, RoutedEventArgs e)
        {
            Subscribe();
            SyncDocument();
        }

        private void NewsBody_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            CopyMenuItem.IsEnabled = !NewsBody.Selection.IsEmpty;
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (NewsBody.Selection.IsEmpty)
                return;

            NewsBody.Copy();
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            NewsBody.SelectAll();
            NewsBody.Focus();
        }

        private void OpenForum_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is NewsViewModel viewModel)
                viewModel.OpenForumCommand.Execute(null);
        }

        private void OpenForumRoot_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://forum.exbo.net/") { UseShellExecute = true });
            }
            catch
            {
                // браузер может быть недоступен
            }
        }

        private void NewsBody_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (NewsBody.IsVisible)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => NewsBody.ScrollToHome()));
        }
    }
}
