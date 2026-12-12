using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SCXLauncher.MVVM.ViewModel;
using SCXLauncher.Services;
using Forms = System.Windows.Forms;

namespace SCXLauncher
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private const double DesignWidth = 960;
        private const double DesignHeight = 540;

        private Forms.NotifyIcon? _tray;
        private System.Drawing.Icon? _trayIcon;
        private bool _ownsTrayIcon;
        private bool _exitRequested;

        public MainWindow()
        {
            InitializeComponent();
            ApplyAppIcon();
            FitToWorkArea();

            StateChanged += Window_StateChanged;
            Closing += Window_Closing;

            if (Application.Current is { } app)
                app.SessionEnding += (_, _) => _exitRequested = true;

            UpdateMaximizeVisual();
        }

        /// <summary>
        /// Холст фиксированный (960x540), а окно подстраивается под рабочую область:
        /// при масштабе 200% на 1080p окно 540 DIP не помещается по высоте.
        /// Минимальный масштаб 0.8 — ниже текст становится нечитаемым.
        /// </summary>
        private void FitToWorkArea()
        {
            var work = SystemParameters.WorkArea;
            var scale = Math.Min(1.0,
                Math.Min((work.Width - 32) / DesignWidth, (work.Height - 32) / DesignHeight));
            scale = Math.Max(0.8, scale);

            Width = Math.Round(DesignWidth * scale);
            Height = Math.Round(DesignHeight * scale);
        }

        private void Root_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateWindowLayout();

        private void WindowFrame_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateWindowLayout();

        /// <summary>
        /// Скругление окна задаёт DWM (см. OnSourceInitialized), поэтому клип и радиус
        /// больше не нужны: отказ от AllowsTransparency убрал программную композицию
        /// слоя, и видео перестало тормозить.
        ///
        /// Остаётся одна задача: WindowChrome в максимуме растягивает окно за рабочую
        /// область на толщину рамки (при 200% — 12 px с каждой стороны). Поджимаем холст.
        /// </summary>
        private void UpdateWindowLayout()
        {
            // Top/Left в максимуме не обновляются (остаются от обычного окна),
            // поэтому берём реальную позицию окна у системы.
            if (WindowState == WindowState.Maximized && PresentationSource.FromVisual(this) is not null)
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                var origin = PointToScreen(new Point(0, 0));
                var screen = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;

                var left = origin.X / dpi.DpiScaleX;
                var top = origin.Y / dpi.DpiScaleY;
                var workLeft = screen.Left / dpi.DpiScaleX;
                var workTop = screen.Top / dpi.DpiScaleY;
                var workRight = screen.Right / dpi.DpiScaleX;
                var workBottom = screen.Bottom / dpi.DpiScaleY;

                Root.Margin = new Thickness(
                    Math.Max(0, workLeft - left),
                    Math.Max(0, workTop - top),
                    Math.Max(0, left + ActualWidth - workRight),
                    Math.Max(0, top + ActualHeight - workBottom));
            }
            else
            {
                Root.Margin = new Thickness(0);
            }
        }

        private void Window_StateChanged(object? sender, EventArgs e)
        {
            UpdateMaximizeVisual();
            UpdateWindowLayout();
        }

        /// <summary>
        /// Скругление окна после отказа от AllowsTransparency: слоистое окно
        /// заставляет WPF компоновать кадр программно, и видео на нём тормозит.
        /// Радиус теперь системный (DWM), поэтому задаём только режим.
        /// </summary>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                var round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */,
                    ref round, sizeof(int));
            }
            catch
            {
                // Windows 10 и старше: углы останутся прямыми
            }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute,
            ref int value, int size);

        private void UpdateMaximizeVisual()
        {
            if (maximizeGlyph is null)
                return;

            var maximized = WindowState == WindowState.Maximized;
            maximizeGlyph.Data = Geometry.Parse(maximized
                ? "M 0,3 H 7 V 10 H 0 Z M 3,3 V 0 H 10 V 7 H 7"
                : "M 0,0 H 10 V 10 H 0 Z");

            var text = maximized ? "Восстановить" : "Развернуть";
            maximize.ToolTip = text;
            AutomationProperties.SetName(maximize, text);
        }

        private void maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

        private void ToggleMaximize()
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
                return;

            // Перетаскивание окна не должно мешать полям, спискам и ползункам.
            if (e.OriginalSource is DependencyObject source && IsInteractive(source))
                return;

            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }

            if (WindowState == WindowState.Maximized)
                return;

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // кнопка мыши уже отпущена — ничего страшного
            }
        }

        private static bool IsInteractive(DependencyObject? source)
        {
            while (source is not null)
            {
                if (source is ButtonBase or TextBoxBase or PasswordBox or ComboBox
                    or Slider or ScrollBar or Thumb or RichTextBox)
                    return true;

                source = source switch
                {
                    Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(source),
                    ContentElement content => ContentOperations.GetParent(content)
                        ?? (content as FrameworkContentElement)?.Parent,
                    _ => null
                };
            }

            return false;
        }

        private void minimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        /// <summary>
        /// Иконка окна берётся из ресурсов сборки, а не из процесса: у packed.exe процесс — dotnet,
        /// и панель задач показала бы иконку muxer. Ключ в .g.resources хранится в нижнем регистре,
        /// но обе формы проверяются — после обфускации имя может прийти любой.
        /// </summary>
        private void ApplyAppIcon()
        {
            foreach (var name in new[] { "Icon5.ico", "icon5.ico" })
            {
                try
                {
                    var uri = new Uri("pack://application:,,,/" + name, UriKind.Absolute);
                    if (System.Windows.Application.GetResourceStream(uri)?.Stream is not { } stream)
                        continue;

                    using (stream)
                    {
                        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(
                            stream,
                            System.Windows.Media.Imaging.BitmapCreateOptions.None,
                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    }

                    return;
                }
                catch
                {
                    // имя не подошло — пробуем следующее
                }
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (FindTrailer() is { } fullPath)
            {
                videoPlayer.Source = new Uri(fullPath);
                videoPlayer.Play();
            }

            UpdateWindowLayout();
            InitTray();
        }

        /// <summary>
        /// Трейлер лежит рядом с приложением, но упакованный .packed.exe распаковывает сборку
        /// во временный каталог: BaseDirectory там, а Resources — рядом с самим .packed.exe.
        /// Поэтому проверяем и текущий каталог запуска.
        /// </summary>
        private static string? FindTrailer()
        {
            var relative = Path.Combine("Resources", "SCXTrailer.wmv");
            var roots = new[]
            {
                AppDomain.CurrentDomain.BaseDirectory,
                Environment.CurrentDirectory,
                Path.GetDirectoryName(Environment.ProcessPath)
            };

            foreach (var root in roots)
            {
                if (string.IsNullOrEmpty(root)) continue;

                var path = Path.Combine(root, relative);
                if (File.Exists(path)) return path;
            }

            return null;
        }

        private void videoPlayer_MediaOpened(object sender, RoutedEventArgs e)
        {
            videoPlayer.Play();
        }

        private void videoPlayer_MediaEnded(object sender, RoutedEventArgs e)
        {
            videoPlayer.Position = TimeSpan.Zero;
            videoPlayer.Play();
        }

        // ===== Трей =====

        private void InitTray()
        {
            if (_tray is not null)
                return;

            try
            {
                var path = Environment.ProcessPath;
                if (path is not null)
                {
                    _trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                    _ownsTrayIcon = _trayIcon is not null;
                }

                // У packed.exe процесс — dotnet, и его иконка чужas. Свой значок лежит в ресурсах
                // сборки, поэтому он и берётся первым.
                if (LoadAppIcon() is { } own)
                {
                    _trayIcon?.Dispose();
                    _trayIcon = own;
                    _ownsTrayIcon = true;
                }

                _tray = new Forms.NotifyIcon
                {
                    Icon = _trayIcon ?? System.Drawing.SystemIcons.Application,
                    Text = "SZ Launcher",
                    Visible = true
                };

                _tray.MouseUp += TrayIcon_MouseUp;
                _tray.DoubleClick += (_, _) => ShowFromTray();
            }
            catch
            {
                // без трея лаунчер остаётся рабочим
            }
        }

        private static System.Drawing.Icon? LoadAppIcon()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Icon5.ico");
                using Stream? stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
                return stream is null ? null : new System.Drawing.Icon(stream);
            }
            catch
            {
                return null;
            }
        }

        private void TrayIcon_MouseUp(object? sender, Forms.MouseEventArgs e)
        {
            if (e.Button == Forms.MouseButtons.Right)
                ShowTrayMenu();
            else if (e.Button == Forms.MouseButtons.Left)
                ShowFromTray();
        }

        private void ShowTrayMenu()
        {
            if (FindResource("TrayMenu") is not ContextMenu menu)
                return;

            menu.DataContext = DataContext;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private void ShowFromTray()
        {
            Show();

            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;

            Activate();
            Focus();
        }

        private void HideToTray() => Hide();

        private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_exitRequested || !AppStorage.Settings.MinimizeToTrayOnClose)
                return;

            if (_tray is null)
                InitTray();

            if (_tray is null)
                return;

            e.Cancel = true;
            HideToTray();
        }

        private void TrayOpen_Click(object sender, RoutedEventArgs e) => ShowFromTray();

        private void TrayNews_Click(object sender, RoutedEventArgs e)
        {
            ShowFromTray();

            if (DataContext is MainViewModel main)
                main.ShowNews();
        }

        private void TraySettings_Click(object sender, RoutedEventArgs e)
        {
            ShowFromTray();

            if (DataContext is MainViewModel main)
                main.ShowSettings();
        }

        private void TrayExit_Click(object sender, RoutedEventArgs e) => ExitApplication();

        private void ExitApplication()
        {
            _exitRequested = true;

            if (_tray is not null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }

            if (_ownsTrayIcon)
                _trayIcon?.Dispose();

            _trayIcon = null;
            Environment.Exit(0);
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_tray is not null)
            {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }

            if (_ownsTrayIcon)
                _trayIcon?.Dispose();

            _trayIcon = null;
            base.OnClosed(e);
        }
    }
}
