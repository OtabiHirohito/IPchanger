using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IPchanger
{
    /// <summary>
    /// IPアドレス切替器 - メインウィンドウ
    /// </summary>
    public partial class MainWindow : Window
    {
        private const int MinPatternRows = 2;
        private const int MaxPatternRows = 10;

        private sealed class PatternRow
        {
            public required Grid Root { get; init; }
            public required ColumnDefinition GwColumn { get; init; }
            public required ColumnDefinition DnsColumn { get; init; }
            public required TextBox Ip { get; init; }
            public required TextBox Sub { get; init; }
            public required TextBox Gw { get; init; }
            public required TextBox Dns { get; init; }
            public required Button ApplyButton { get; init; }
        }

        private readonly List<PatternRow> _patternRows = new();
        private int _patternRowCount = 4;

        private MemoWindow? _memoWindow;
        private PingWindow? _pingWindow;
        private bool _isShuttingDown;

        public MainWindow()
        {
            InitializeComponent();
            InitializePatternRows();

            LocationChanged += (s, e) =>
            {
                SyncMemoPosition();
                SyncPingPosition();
            };
            Activated += OnWindowActivated;
            Loaded += OnWindowLoaded;
            
            InitializeApplication();
        }

        #region 初期化処理

        private void InitializeApplication()
        {
            try
            {
                var s = Properties.Settings.Default;
                Width = s.WindowWidth > 100 ? s.WindowWidth : 850;
                Height = s.WindowHeight > 100 ? s.WindowHeight : 500;

                LanguageManager.Instance.PropertyChanged += (sender, args) =>
                {
                    UpdateCurrentIpDisplay();
                    UpdatePatternRowTexts();
                };

                var language = s.Language;
                if (string.IsNullOrWhiteSpace(language))
                {
                    // 未設定時はOSの言語に合わせる（日本語以外は英語）
                    language = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "ja" ? "ja" : "en";
                }
                LanguageManager.Instance.ChangeLanguage(language == "en" ? "en" : "ja");

                LoadSettings();
                RefreshAdapterList();
                ApplyGwModeVisibility();
            }
            catch (Exception ex)
            {
                MessageBox.Show(LanguageManager.Instance.GetString("InitErrorFormat", ex.Message), LanguageManager.Instance.GetString("InitErrorTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (Properties.Settings.Default.IsMemoOpen)
            {
                OpenMemoWindow();
            }
            if (Properties.Settings.Default.IsPingOpen)
            {
                OpenPingWindow();
            }
        }

        #endregion

        #region 設定・データ管理

        private void InitializePatternRows()
        {
            for (var i = 0; i < MaxPatternRows; i++)
            {
                var patternNo = i + 1;
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                var gwColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
                var dnsColumn = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };

                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(gwColumn);
                grid.ColumnDefinitions.Add(dnsColumn);
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });

                TextBox CreateTextBox(int column)
                {
                    var box = new TextBox
                    {
                        Style = (Style)FindResource("ModernTextBox"),
                        Margin = new Thickness(2, 0, 2, 0)
                    };
                    box.TextChanged += txt_TextChanged;
                    Grid.SetColumn(box, column);
                    grid.Children.Add(box);
                    return box;
                }

                var txtIp = CreateTextBox(0);
                var txtSub = CreateTextBox(1);
                var txtGw = CreateTextBox(2);
                var txtDns = CreateTextBox(3);

                var btnApply = new Button
                {
                    Content = string.Format(LanguageManager.Instance.GetString("ApplyPatternButton"), patternNo),
                    Style = (Style)FindResource("ModernButton"),
                    Height = 30,
                    Margin = new Thickness(5, 0, 2, 0)
                };
                btnApply.Click += (_, _) => ApplySettings(txtIp.Text, txtSub.Text, txtGw.Text, txtDns.Text, patternNo);
                Grid.SetColumn(btnApply, 4);
                grid.Children.Add(btnApply);

                pnlPatterns.Children.Add(grid);
                _patternRows.Add(new PatternRow
                {
                    Root = grid,
                    GwColumn = gwColumn,
                    DnsColumn = dnsColumn,
                    Ip = txtIp,
                    Sub = txtSub,
                    Gw = txtGw,
                    Dns = txtDns,
                    ApplyButton = btnApply
                });
            }
        }

        private void LoadSettings()
        {
            var s = Properties.Settings.Default;
            _patternRowCount = Math.Clamp(s.PatternRowCount, MinPatternRows, MaxPatternRows);

            for (var i = 0; i < _patternRows.Count; i++)
            {
                var no = i + 1;
                var row = _patternRows[i];
                row.Ip.Text = (string?)s[$"IP{no}"] ?? string.Empty;
                row.Sub.Text = (string?)s[$"Sub{no}"] ?? string.Empty;
                row.Gw.Text = (string?)s[$"GW{no}"] ?? string.Empty;
                row.Dns.Text = (string?)s[$"DNS{no}"] ?? string.Empty;
            }

            ApplyRowCountVisibility();
            UpdatePatternRowTexts();
        }

        private void SyncPatternRowCountFromSettings()
        {
            _patternRowCount = Math.Clamp(Properties.Settings.Default.PatternRowCount, MinPatternRows, MaxPatternRows);
            ApplyRowCountVisibility();
        }

        private void txt_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;

            var s = Properties.Settings.Default;
            for (var i = 0; i < _patternRows.Count; i++)
            {
                var no = i + 1;
                var row = _patternRows[i];
                s[$"IP{no}"] = row.Ip.Text;
                s[$"Sub{no}"] = row.Sub.Text;
                s[$"GW{no}"] = row.Gw.Text;
                s[$"DNS{no}"] = row.Dns.Text;
            }
            s.Save();
        }

        #endregion

        #region ネットワークアダプター操作

        private void RefreshAdapterList()
        {
            var lastAdapter = Properties.Settings.Default.LastAdapter;
            cmbAdapters.Items.Clear();

            var scope = (AdapterScope)Properties.Settings.Default.AdapterScope;
            var adapters = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                         && n.OperationalStatus == OperationalStatus.Up
                         && HasUnicastAddress(n)
                         && (scope == AdapterScope.All
                             || n.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                             || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211))
                .OrderByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                .ThenBy(n => n.Name);

            foreach (var adapter in adapters)
            {
                cmbAdapters.Items.Add(adapter.Name);
            }

            if (cmbAdapters.Items.Count > 0)
            {
                var index = cmbAdapters.Items.IndexOf(lastAdapter);
                cmbAdapters.SelectedIndex = index >= 0 ? index : 0;
            }
        }

        private static bool HasUnicastAddress(NetworkInterface adapter)
        {
            try
            {
                // .NET 10 では NDIS のフィルタードライバーや WAN Miniport も
                // 一覧に含まれるため、IP アドレスを持つ実際のアダプターのみを対象にする
                return adapter.GetIPProperties().UnicastAddresses.Count > 0;
            }
            catch (NetworkInformationException)
            {
                return false;
            }
        }

        private void cmbAdapters_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbAdapters.SelectedItem == null) return;
            
            Properties.Settings.Default.LastAdapter = cmbAdapters.SelectedItem.ToString();
            Properties.Settings.Default.Save();
            UpdateCurrentIpDisplay();
        }

        private void UpdateCurrentIpDisplay()
        {
            if (cmbAdapters.SelectedItem == null) return;

            var adapter = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.Name == cmbAdapters.SelectedItem.ToString());

            if (adapter != null)
            {
                var ip = adapter.GetIPProperties().UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);

                var ipText = ip != null ? ip.Address.ToString() : LanguageManager.Instance.GetString("NotAcquired");
                lblCurrentIp.Text = LanguageManager.Instance.GetString("CurrentIpFormat", ipText);
            }
        }

        private void btnRefresh_Click(object sender, RoutedEventArgs e)
        {
            RefreshAdapterList();
            UpdateCurrentIpDisplay();
        }

        #endregion

        #region IP適用ロジック (netsh)

        private async void ApplySettings(string ip, string sub, string gw, string dns, int patternNo)
        {
            if (cmbAdapters.SelectedItem == null || string.IsNullOrWhiteSpace(ip)) return;

            var adapterName = cmbAdapters.SelectedItem.ToString();
            var isGwMode = chkGwMode.IsChecked ?? false;

            try
            {
                SetStatus(LanguageManager.Instance.GetString("StatusApplying"), Brushes.OrangeRed);

                await Task.Run(() => {
                    var ipArgs = (isGwMode && !string.IsNullOrWhiteSpace(gw))
                        ? $"interface ip set address name=\"{adapterName}\" static {ip} {sub} {gw} 1"
                        : $"interface ip set address name=\"{adapterName}\" static {ip} {sub} none";
                    RunNetsh(ipArgs);

                    var dnsArgs = (isGwMode && !string.IsNullOrWhiteSpace(dns))
                        ? $"interface ip set dns name=\"{adapterName}\" static {dns} primary"
                        : $"interface ip set dns name=\"{adapterName}\" dhcp";
                    RunNetsh(dnsArgs);
                });

                await Task.Delay(1000);
                UpdateCurrentIpDisplay();
                SetStatus(LanguageManager.Instance.GetString("StatusAppliedPattern", patternNo, DateTime.Now.ToString("HH:mm:ss")), Brushes.Green);
            }
            catch (Exception ex)
            {
                MessageBox.Show(LanguageManager.Instance.GetString("ApplyErrorFormat", ex.Message));
                SetStatus(LanguageManager.Instance.GetString("StatusError"), Brushes.Red);
            }
        }

        private async void btnSetDhcp_Click(object sender, RoutedEventArgs e)
        {
            if (cmbAdapters.SelectedItem == null) return;
            var adapterName = cmbAdapters.SelectedItem.ToString();

            try
            {
                SetStatus(LanguageManager.Instance.GetString("StatusSettingDhcp"), Brushes.OrangeRed);
                lblCurrentIp.Text = LanguageManager.Instance.GetString("CurrentIpFormat", LanguageManager.Instance.GetString("UpdatingIp"));

                await Task.Run(() => {
                    RunNetsh($"interface ip set address name=\"{adapterName}\" dhcp");
                    RunNetsh($"interface ip set dns name=\"{adapterName}\" dhcp");
                });

                for (var i = 0; i < 10; i++)
                {
                    await Task.Delay(1000);
                    UpdateCurrentIpDisplay();
                    if (!lblCurrentIp.Text.Contains(LanguageManager.Instance.GetString("NotAcquired")) &&
                        !lblCurrentIp.Text.Contains(LanguageManager.Instance.GetString("UpdatingIp"))) break;
                }
                SetStatus(LanguageManager.Instance.GetString("StatusDhcpCompleted"), Brushes.Green);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex?.Message ?? LanguageManager.Instance.GetString("UnknownError"));
                SetStatus(LanguageManager.Instance.GetString("StatusError"), Brushes.Red);
            }
        }

        private void RunNetsh(string args)
        {
            ProcessStartInfo psi = new("netsh", args)
            {
                CreateNoWindow = true,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var p = Process.Start(psi);
            p?.WaitForExit();
        }

        #endregion

        #region UIレイアウト制御

        private void btnSettings_Click(object sender, RoutedEventArgs e)
        {
            var settingsWindow = new SettingsWindow { Owner = this };
            settingsWindow.PatternRowCountChanged += (_, _) => SyncPatternRowCountFromSettings();
            settingsWindow.AdapterScopeChanged += (_, _) =>
            {
                RefreshAdapterList();
                UpdateCurrentIpDisplay();
            };
            settingsWindow.WindowPositionModeChanged += (_, _) => ApplyWindowPositionMode();
            settingsWindow.ShowDialog();
        }

        private void chkGwMode_Click(object sender, RoutedEventArgs e)
        {
            Properties.Settings.Default.IsGatewayMode = chkGwMode.IsChecked ?? false;
            Properties.Settings.Default.Save();
            ApplyGwModeVisibility();
        }

        private void ApplyRowCountVisibility()
        {
            for (var i = 0; i < _patternRows.Count; i++)
            {
                var row = _patternRows[i];
                var isVisible = i < _patternRowCount;
                row.Root.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
                row.Root.Margin = new Thickness(0, 0, 0, i == _patternRowCount - 1 ? 0 : 10);
            }
        }

        private void UpdatePatternRowTexts()
        {
            for (var i = 0; i < _patternRows.Count; i++)
            {
                _patternRows[i].ApplyButton.Content = string.Format(LanguageManager.Instance.GetString("ApplyPatternButton"), i + 1);
            }
        }

        private void ApplyGwModeVisibility()
        {
            var isVisible = chkGwMode.IsChecked == true;
            var v = isVisible ? Visibility.Visible : Visibility.Collapsed;
            GridLength gl = new(isVisible ? 1 : 0, GridUnitType.Star);

            colHeaderGw.Width = gl; txtHeaderGw.Visibility = v;
            colHeaderDns.Width = gl; txtHeaderDns.Visibility = v;

            foreach (var row in _patternRows)
            {
                row.GwColumn.Width = gl;
                row.DnsColumn.Width = gl;
                row.Gw.Visibility = v;
                row.Dns.Visibility = v;
            }
        }

        private void SetStatus(string text, Brush color)
        {
            txtStatus.Text = text;
            txtStatus.Foreground = color;
        }

        #endregion

        #region メモ帳・ウィンドウ管理

        private void btnPingWindow_Click(object sender, RoutedEventArgs e)
        {
            if (btnPingWindow.IsChecked == true) OpenPingWindow();
            else ClosePingWindow();
        }

        private void OpenPingWindow()
        {
            if (_pingWindow != null) return;

            _pingWindow = new()
            {
                Owner = this
            };
            _pingWindow.WindowClosedByUI += (s, e) => {
                _pingWindow = null;
                if (!_isShuttingDown)
                {
                    btnPingWindow.IsChecked = false;
                    SavePingState(false);
                }
            };

            _pingWindow.Show();
            PlacePingWindow();
            SavePingState(true);
        }

        private void ClosePingWindow()
        {
            if (_pingWindow != null)
            {
                _pingWindow.Close();
                _pingWindow = null;
            }
            if (!_isShuttingDown) SavePingState(false);
        }

        private void SavePingState(bool isOpen)
        {
            Properties.Settings.Default.IsPingOpen = isOpen;
            Properties.Settings.Default.Save();
        }

        private static bool IsWindowPositionFixed =>
            Properties.Settings.Default.WindowPositionMode == (int)ToolWindowPositionMode.Fixed;

        private void ApplyWindowPositionMode()
        {
            SyncMemoPosition();
            SyncPingPosition();
        }

        private void PlacePingWindow()
        {
            if (_pingWindow != null && _pingWindow.IsVisible)
            {
                _pingWindow.Left = Left + Width - 7;
                _pingWindow.Top = Top;
            }
        }

        private void SyncPingPosition()
        {
            if (!IsWindowPositionFixed) return;
            PlacePingWindow();
        }

        private void btnMemo_Click(object sender, RoutedEventArgs e)
        {
            if (btnMemo.IsChecked == true) OpenMemoWindow();
            else CloseMemoWindow();
        }

        private void OpenMemoWindow()
        {
            if (_memoWindow != null) return;

            _memoWindow = new()
            {
                Owner = this
            };
            _memoWindow.WindowClosedByUI += (s, e) => {
                _memoWindow = null;
                if (!_isShuttingDown)
                {
                    btnMemo.IsChecked = false;
                    SaveMemoState(false);
                }
            };

            _memoWindow.Show();
            PlaceMemoWindow();
            SaveMemoState(true);
        }

        private void CloseMemoWindow()
        {
            if (_memoWindow != null)
            {
                _memoWindow.Close();
                _memoWindow = null;
            }
            if (!_isShuttingDown) SaveMemoState(false);
        }

        private void SaveMemoState(bool isOpen)
        {
            Properties.Settings.Default.IsMemoOpen = isOpen;
            Properties.Settings.Default.Save();
        }

        private void PlaceMemoWindow()
        {
            if (_memoWindow != null && _memoWindow.IsVisible)
            {
                _memoWindow.Left = Left - _memoWindow.ActualWidth + 7; 
                _memoWindow.Top = Top;
            }
        }

        private void SyncMemoPosition()
        {
            if (!IsWindowPositionFixed) return;
            PlaceMemoWindow();
        }

        private void OnWindowActivated(object? sender, EventArgs e)
        {
            if (_memoWindow != null && _memoWindow.IsVisible)
            {
                _memoWindow.Topmost = true;
                _memoWindow.Topmost = false;
            }
            if (_pingWindow != null && _pingWindow.IsVisible)
            {
                _pingWindow.Topmost = true;
                _pingWindow.Topmost = false;
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _isShuttingDown = true;
            CloseMemoWindow();
            ClosePingWindow();

            if (WindowState == WindowState.Normal)
            {
                Properties.Settings.Default.WindowWidth = Width;
                Properties.Settings.Default.WindowHeight = Height;
                Properties.Settings.Default.Save();
            }
        }

        #endregion
    }
}