using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LarpLauncher;

public partial class MainWindow : Window
{
    private Process? _runningProcess;
    private string? _runtimeRoot;
    private static readonly string ConfigPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     "hermes", "launcher", "config.json");

    public MainWindow()
    {
        InitializeComponent();
        LoadOptionalBackground();
        LoadSavedRuntimePath();
        _runtimeRoot = FindRuntime();
        GpuText.Text = GetGpuName();
        ShowRuntimeInfo();
    }

    private static string GetGpuName()
    {
        try
        {
            const string classKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
            using var key = Registry.LocalMachine.OpenSubKey(classKey);
            if (key is null)
                return "GPU não identificada";

            var names = new List<string>();
            foreach (var name in key.GetSubKeyNames())
            {
                if (name.Length != 4 || !name.All(char.IsDigit))
                    continue;

                try
                {
                    using var subKey = key.OpenSubKey(name);
                    if (subKey?.GetValue("DriverDesc") is string description &&
                        !string.IsNullOrWhiteSpace(description))
                    {
                        names.Add(description);
                    }
                }
                catch
                {
                    // Algumas subchaves restringem leitura; ignora e segue.
                }
            }

            var preferred = names.FirstOrDefault(name => name!.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                ?? names.FirstOrDefault(name => name!.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
                ?? names.FirstOrDefault(name => name!.Contains("Intel", StringComparison.OrdinalIgnoreCase))
                ?? names.FirstOrDefault();

            return preferred ?? "GPU não identificada";
        }
        catch
        {
            return "GPU não identificada";
        }
    }

    private void LoadSavedRuntimePath()
    {
        try
        {
            if (!File.Exists(ConfigPath))
                return;
            var config = JsonSerializer.Deserialize<LauncherConfig>(File.ReadAllText(ConfigPath));
            if (config?.RuntimePath is not null && Directory.Exists(config.RuntimePath))
            {
                RuntimePathTextBox.Text = config.RuntimePath;
            }
        }
        catch
        {
            // Ignora config corrompida; o usuário pode selecionar novamente.
        }
    }

    private void SaveRuntimePath(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new LauncherConfig { RuntimePath = path }));
        }
        catch
        {
            // Falha silenciosa: não bloqueia o launcher por erro de gravação de config.
        }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Selecione a pasta raiz do Larp (que contém bin\\launch.ps1)",
            ShowNewFolderButton = false
        };
        if (!string.IsNullOrWhiteSpace(RuntimePathTextBox.Text) &&
            Directory.Exists(RuntimePathTextBox.Text))
        {
            dialog.SelectedPath = RuntimePathTextBox.Text;
        }

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            RuntimePathTextBox.Text = dialog.SelectedPath;
            _runtimeRoot = FindRuntime();
            ShowRuntimeInfo();
            SaveRuntimePath(dialog.SelectedPath);
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        SettingsOverlay.Visibility = Visibility.Visible;
    }

    private void SettingsClose_Click(object sender, RoutedEventArgs e)
    {
        SettingsOverlay.Visibility = Visibility.Collapsed;
    }

    private void SettingsOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Source == sender)
            SettingsOverlay.Visibility = Visibility.Collapsed;
    }

    private async void NvProfile1024_Click(object sender, RoutedEventArgs e) => await ApplyNvProfileAsync(1024);

    private async void NvProfile2048_Click(object sender, RoutedEventArgs e) => await ApplyNvProfileAsync(2048);

    private async Task ApplyNvProfileAsync(int mb)
    {
        if (_runtimeRoot is null)
        {
            NvProfileStatusText.Text = "Runtime não encontrado. Selecione a pasta do Larp.";
            return;
        }

        var larpExe = Path.Combine(_runtimeRoot, "bin", "larp.exe");
        if (!File.Exists(larpExe))
        {
            NvProfileStatusText.Text = "bin\\larp.exe não encontrado nessa pasta.";
            return;
        }

        var logPath = Path.Combine(Path.GetTempPath(), "larp-nv-profile.log");
        var scriptPath = Path.Combine(Path.GetTempPath(), "larp-nv-profile.ps1");
        var script = "$ErrorActionPreference = 'Stop'\r\n" +
                     $"& '{larpExe.Replace("'", "''")}' nv-profile --mb {mb} *>&1 | Out-File -FilePath '{logPath.Replace("'", "''")}' -Encoding utf8\r\n" +
                     "exit $LASTEXITCODE\r\n";

        try
        {
            if (File.Exists(logPath))
                File.Delete(logPath);
            File.WriteAllText(scriptPath, script);

            SetNvProfileResult(null);
            NvProfileStatusText.Text = "Aguardando permissão de administrador…";
            SetNvProfileButtons(false);

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                WorkingDirectory = _runtimeRoot,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Não foi possível iniciar o PowerShell elevado.");

            await process.WaitForExitAsync();
            var exitCode = process.ExitCode;
            var output = File.Exists(logPath) ? File.ReadAllText(logPath).Trim() : "";

            if (exitCode == 0)
            {
                SetNvProfileResult(true);
                NvProfileStatusText.Text = $"Shader heap aplicado: {mb} MiB." +
                    (string.IsNullOrWhiteSpace(output) ? "" : $" {output}");
            }
            else
            {
                SetNvProfileResult(false);
                NvProfileStatusText.Text = $"Falhou (código {exitCode})." +
                    (string.IsNullOrWhiteSpace(output) ? "" : $" {output}");
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            SetNvProfileResult(false);
            NvProfileStatusText.Text = "Cancelado: permissão de administrador não concedida.";
        }
        catch (Exception ex)
        {
            SetNvProfileResult(false);
            NvProfileStatusText.Text = $"Falha ao aplicar: {ex.Message}";
        }
        finally
        {
            SetNvProfileButtons(true);
            try { File.Delete(scriptPath); } catch { }
        }
    }

    private void SetNvProfileButtons(bool enabled)
    {
        NvProfile1024Button.IsEnabled = enabled;
        NvProfile2048Button.IsEnabled = enabled;
    }

    private void SetNvProfileResult(bool? success)
    {
        if (success is null)
        {
            NvProfileResult.Visibility = Visibility.Collapsed;
            return;
        }

        NvProfileResult.Visibility = Visibility.Visible;
        NvProfileResultText.Text = success.Value ? "Success" : "Fail";
        NvProfileResultDot.Fill = new SolidColorBrush(success.Value
            ? System.Windows.Media.Color.FromRgb(0x5E, 0xD4, 0x7A)
            : System.Windows.Media.Color.FromRgb(0xE0, 0x6C, 0x5F));
    }

    private void LoadOptionalBackground()
    {
        var customBackground = Path.Combine(AppContext.BaseDirectory, "background.jpg");
        if (!File.Exists(customBackground))
            return;

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(customBackground);
            image.EndInit();
            image.Freeze();
            BackgroundImage.Source = image;
        }
        catch
        {
            // The embedded artwork remains in place if the external image is invalid.
        }
    }

    private static string? FindRuntime()
    {
        var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var candidates = new List<string?>();

        // Caminho salvo pelo usuário tem prioridade.
        var configPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "hermes", "launcher", "config.json");
        if (File.Exists(configPath))
        {
            try
            {
                var config = JsonSerializer.Deserialize<LauncherConfig>(File.ReadAllText(configPath));
                if (!string.IsNullOrWhiteSpace(config?.RuntimePath) &&
                    Directory.Exists(config.RuntimePath))
                {
                    candidates.Add(config.RuntimePath);
                }
            }
            catch { }
        }

        candidates.AddRange(new[]
        {
            baseDirectory,
            Path.GetFullPath(Path.Combine(baseDirectory, "..")),
            Path.Combine(baseDirectory, "runtime"),
            @"C:\larp"
        });

        return candidates.FirstOrDefault(path =>
            path is not null && File.Exists(Path.Combine(path, "bin", "launch.ps1")));
    }

    private void ShowRuntimeInfo()
    {
        if (_runtimeRoot is null)
        {
            RuntimeText.Text = "Runtime não encontrado";
            StatusText.Text = "Configure o Larp para começar";
            StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE0, 0x6C, 0x5F));
            PlayButton.IsEnabled = false;
            return;
        }

        RuntimeText.Text = _runtimeRoot;
        var buildFile = Path.Combine(_runtimeRoot, "BUILD.txt");
        if (!File.Exists(buildFile))
            return;

        var firstLine = File.ReadLines(buildFile).FirstOrDefault();
        var match = firstLine is null ? null : Regex.Match(firstLine, @"LARP\s+v?([^\s]+)");
        if (match?.Success == true)
            VersionText.Text = $"Larp v{match.Groups[1].Value}";
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Profile_Checked(object sender, RoutedEventArgs e)
    {
        if (SelectionText is null)
            return;

        SelectionText.Text = SeriesX.IsChecked == true
            ? "Series X selecionado"
            : "Series S selecionado";
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_runningProcess is not null || _runtimeRoot is null)
            return;

        var launchScript = Path.Combine(_runtimeRoot, "bin", "launch.ps1");
        var gameFile = Path.Combine(_runtimeRoot, "game-dir.txt");

        if (!File.Exists(gameFile))
        {
            ShowError("Execute configure.cmd antes de jogar.");
            return;
        }

        var gameDirectory = File.ReadLines(gameFile).FirstOrDefault()?.Trim();
        if (string.IsNullOrWhiteSpace(gameDirectory) ||
            !File.Exists(Path.Combine(gameDirectory, "game_scarlett_master.exe")))
        {
            ShowError("Pasta do jogo inválida. Execute configure.cmd novamente.");
            return;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            WorkingDirectory = _runtimeRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(launchScript);
        if (SeriesS.IsChecked == true)
            startInfo.ArgumentList.Add("-SeriesS");

        try
        {
            SetRunningState(true);
            _runningProcess = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Não foi possível iniciar o PowerShell.");

            await _runningProcess.WaitForExitAsync();
            var exitCode = _runningProcess.ExitCode;

            if (exitCode == 0)
            {
                StatusText.Text = "Jogo encerrado";
                StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0xC4, 0x51));
            }
            else
            {
                StatusText.Text = $"O Larp fechou com código {exitCode}";
                StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE0, 0x6C, 0x5F));
            }
        }
        catch (Exception ex)
        {
            ShowError($"Falha ao iniciar: {ex.Message}");
        }
        finally
        {
            _runningProcess?.Dispose();
            _runningProcess = null;
            SetRunningState(false);
        }
    }

    private void SetRunningState(bool running)
    {
        PlayButton.IsEnabled = !running;
        SeriesS.IsEnabled = !running;
        SeriesX.IsEnabled = !running;
        PlayButtonText.Text = running ? "Em execução" : "Jogar";

        if (running)
        {
            StatusText.Text = SeriesS.IsChecked == true
                ? "Iniciando no perfil Series S…"
                : "Iniciando no perfil Series X…";
            StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0xC4, 0x51));
        }
    }

    private void ShowError(string message)
    {
        StatusText.Text = message;
        StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE0, 0x6C, 0x5F));
        System.Windows.MessageBox.Show(this, message, "Larp Launcher", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
    }

    protected override void OnClosed(EventArgs e)
    {
        _runningProcess?.Dispose();
        base.OnClosed(e);
    }
}

internal sealed class LauncherConfig
{
    public string? RuntimePath { get; set; }
}