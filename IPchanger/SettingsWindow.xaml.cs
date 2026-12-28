using System;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace IPchanger
{
    /// <summary>
    /// 設定ウィンドウ（言語・行数・アダプター表示範囲・ウィンドウ位置・更新確認）
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private const int MinPatternRows = 2;
        private const int MaxPatternRows = 10;
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/OtabiHirohito/IPchanger/releases/latest";
        private const string ReleasesPageUrl = "https://github.com/OtabiHirohito/IPchanger/releases";

        private static readonly HttpClient HttpClient = CreateHttpClient();

        private bool _isInitializing;

        public event EventHandler? PatternRowCountChanged;
        public event EventHandler? AdapterScopeChanged;
        public event EventHandler? WindowPositionModeChanged;

        public SettingsWindow()
        {
            InitializeComponent();
            LoadSettings();
            txtVersion.Text = $"v{GetCurrentVersion()}";
        }

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IPchanger");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        private static string GetCurrentVersion()
        {
            var assembly = Assembly.GetExecutingAssembly();
            var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var plusIndex = info.IndexOf('+');
                return plusIndex >= 0 ? info[..plusIndex] : info;
            }

            var version = assembly.GetName().Version;
            return version != null ? $"{version.Major}.{version.Minor}" : "0.0";
        }

        private static bool TryParseVersion(string? text, out Version version)
        {
            version = new Version(0, 0, 0);
            if (string.IsNullOrWhiteSpace(text)) return false;

            var value = text.Trim();
            if (value.StartsWith('v') || value.StartsWith('V')) value = value[1..];
            var suffixIndex = value.IndexOfAny(new[] { '-', '+' });
            if (suffixIndex >= 0) value = value[..suffixIndex];

            var parts = value.Split('.');
            var numbers = new int[3];
            for (var i = 0; i < numbers.Length; i++)
            {
                if (i < parts.Length)
                {
                    if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                    {
                        return false;
                    }
                }
            }

            version = new Version(numbers[0], numbers[1], numbers[2]);
            return true;
        }

        private void LoadSettings()
        {
            _isInitializing = true;
            try
            {
                var s = Properties.Settings.Default;

                var language = s.Language;
                if (string.IsNullOrWhiteSpace(language))
                {
                    language = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "ja" ? "ja" : "en";
                }
                cmbLanguage.SelectedIndex = language == "en" ? 1 : 0;

                cmbRowCount.Items.Clear();
                for (var i = MinPatternRows; i <= MaxPatternRows; i++)
                {
                    cmbRowCount.Items.Add(i);
                }
                cmbRowCount.SelectedItem = Math.Clamp(s.PatternRowCount, MinPatternRows, MaxPatternRows);

                cmbAdapterScope.SelectedIndex = Math.Clamp(s.AdapterScope, (int)AdapterScope.EthernetAndWireless, (int)AdapterScope.All);

                cmbWindowPosition.SelectedIndex = Math.Clamp(s.WindowPositionMode, (int)ToolWindowPositionMode.Fixed, (int)ToolWindowPositionMode.Free);
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void cmbLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;

            var language = cmbLanguage.SelectedIndex == 1 ? "en" : "ja";
            var s = Properties.Settings.Default;
            s.Language = language;
            s.IsEnglishMode = language == "en";
            s.Save();
            LanguageManager.Instance.ChangeLanguage(language);
        }

        private void cmbRowCount_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            if (cmbRowCount.SelectedItem is not int count) return;

            var s = Properties.Settings.Default;
            s.PatternRowCount = Math.Clamp(count, MinPatternRows, MaxPatternRows);
            s.Save();
            PatternRowCountChanged?.Invoke(this, EventArgs.Empty);
        }

        private void cmbAdapterScope_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;

            var s = Properties.Settings.Default;
            s.AdapterScope = Math.Clamp(cmbAdapterScope.SelectedIndex, (int)AdapterScope.EthernetAndWireless, (int)AdapterScope.All);
            s.Save();
            AdapterScopeChanged?.Invoke(this, EventArgs.Empty);
        }

        private void cmbWindowPosition_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;

            var s = Properties.Settings.Default;
            s.WindowPositionMode = Math.Clamp(cmbWindowPosition.SelectedIndex, (int)ToolWindowPositionMode.Fixed, (int)ToolWindowPositionMode.Free);
            s.Save();
            WindowPositionModeChanged?.Invoke(this, EventArgs.Empty);
        }

        private async void btnCheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            btnCheckUpdate.IsEnabled = false;
            txtUpdateStatus.Text = LanguageManager.Instance.GetString("CheckingUpdate");

            try
            {
                using var response = await HttpClient.GetAsync(LatestReleaseApiUrl);
                if (!response.IsSuccessStatusCode)
                {
                    txtUpdateStatus.Text = LanguageManager.Instance.GetString("UpdateCheckHttpErrorFormat", (int)response.StatusCode);
                    return;
                }

                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                }
                catch (JsonException)
                {
                    txtUpdateStatus.Text = LanguageManager.Instance.GetString("UpdateCheckInvalidResponse");
                    return;
                }

                using (document)
                {
                    var root = document.RootElement;
                    var tagName = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
                    var releaseUrl = root.TryGetProperty("html_url", out var urlElement) ? urlElement.GetString() : null;

                    if (string.IsNullOrWhiteSpace(tagName)
                        || !TryParseVersion(tagName, out var latestVersion)
                        || !TryParseVersion(GetCurrentVersion(), out var currentVersion))
                    {
                        txtUpdateStatus.Text = LanguageManager.Instance.GetString("UpdateVersionParseError");
                        return;
                    }

                    if (latestVersion.CompareTo(currentVersion) > 0)
                    {
                        txtUpdateStatus.Text = LanguageManager.Instance.GetString("UpdateAvailableFormat", tagName);
                        var targetUrl = string.IsNullOrWhiteSpace(releaseUrl) ? ReleasesPageUrl : releaseUrl;
                        try
                        {
                            Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true });
                        }
                        catch (Exception ex)
                        {
                            txtUpdateStatus.Text = LanguageManager.Instance.GetString("OpenReleasePageErrorFormat", ex.Message);
                        }
                    }
                    else
                    {
                        txtUpdateStatus.Text = LanguageManager.Instance.GetString("UpdateLatest");
                    }
                }
            }
            catch (TaskCanceledException)
            {
                txtUpdateStatus.Text = LanguageManager.Instance.GetString("UpdateCheckTimeout");
            }
            catch (HttpRequestException ex)
            {
                var detail = ex.InnerException?.Message ?? ex.Message;
                txtUpdateStatus.Text = LanguageManager.Instance.GetString("UpdateCheckNetworkErrorFormat", detail);
            }
            catch (Exception ex)
            {
                txtUpdateStatus.Text = LanguageManager.Instance.GetString("UpdateCheckErrorFormat", ex.Message);
            }
            finally
            {
                btnCheckUpdate.IsEnabled = true;
            }
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
