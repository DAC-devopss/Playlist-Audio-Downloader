using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace PlaylistAudioDownloader;

internal sealed class MacApp : Application
{
    private static bool smoke;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--verify-dependencies", var home])
        {
            MacDownloads.SelfTest();
            VerifyDependencies(home).GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--verify-live-download", var testHome])
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(80));
            var engine = new MacDownloads(testHome, useSystemTools: false);
            try
            {
                engine.VerifyLiveDownloadAsync(Path.Combine(testHome, "live-audio"), timeout.Token).GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        if (args is ["--verify-download-workflow", var offlineHome])
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            new MacDownloads(offlineHome, useSystemTools: false).VerifyDownloadWorkflowAsync(timeout.Token).GetAwaiter().GetResult();
            return 0;
        }
        smoke = args is ["--smoke-test"];
        if (smoke) MacDownloads.SelfTest();
        return AppBuilder.Configure<MacApp>().UsePlatformDetect().StartWithClassicDesktopLifetime([]);
    }

    private static async Task VerifyDependencies(string home)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var tools = new MacDownloads(home, useSystemTools: false);
        await tools.PrepareAsync(Console.WriteLine, limit.Token);
        await tools.InstallDenoAsync(Console.WriteLine, limit.Token);
    }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            if (smoke)
            {
                window.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    if (!window.IsVisible) { desktop.Shutdown(1); return; }
                    Console.WriteLine("Ventana principal de Playlist Audio Downloader abierta en " + RuntimeInformation.ProcessArchitecture);
                    desktop.Shutdown();
                }, DispatcherPriority.Background);
            }
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class MainWindow : Window
{
    private static readonly IBrush Ink = SolidColorBrush.Parse("#0B1019");
    private static readonly IBrush Panel = SolidColorBrush.Parse("#151F2F");
    private static readonly IBrush Blue = SolidColorBrush.Parse("#74BDFF");
    private static readonly IBrush Light = SolidColorBrush.Parse("#E8F1FC");
    private static readonly IBrush Muted = SolidColorBrush.Parse("#ACBED8");
    private static readonly Regex Counts = new(@"\b(\d{1,8})/(\d{1,8}) complete\b");
    private static readonly int[] Rates = [8, 16, 24, 32, 40, 48, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
    private static readonly string[] Formats = ["MP3", "FLAC", "OGG", "OPUS", "M4A", "WAV"];
    private readonly MacDownloads engine = new();
    private readonly TextBox link = new() { Watermark = "https://open.spotify.com/playlist/…" };
    private readonly TextBox folder = new() { IsReadOnly = true };
    private readonly ComboBox format = new() { ItemsSource = Formats, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox bitrate = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown threads = new() { Minimum = 1, Maximum = 16, Value = 2, FormatString = "0" };
    private readonly ComboBox provider = new() {
        ItemsSource = new[] { "Configuración de spotDL", "YouTube Music", "YouTube", "SoundCloud" },
        SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly TextBlock status = new() { Text = "Listo para descargar", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock summary = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar bar = new() { Maximum = 100 };
    private readonly Button start = new() { Content = "Descargar", Background = Blue, Foreground = Ink };
    private readonly Button cancel = new() { Content = "Cancelar", IsEnabled = false };
    private readonly Button retry = new() { Content = "Reintentar fallidas", IsEnabled = false };
    private readonly Button browse = new() { Content = "Elegir carpeta" };
    private readonly HashSet<string> failures = new(StringComparer.Ordinal);
    private readonly System.Text.StringBuilder history = new();
    private CancellationTokenSource? active;
    private DownloadOptions? lastOptions;
    private TextBox? logText;
    private int downloaded, skipped, completed;

    public MainWindow()
    {
        Title = "Playlist Audio Downloader";
        Width = 720;
        Height = 655;
        MinWidth = 535;
        MinHeight = 550;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ink;
        Foreground = Light;
        folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music", "Playlist Audio Downloader");
        format.SelectionChanged += (_, _) => UpdateRates();
        UpdateRates();
        UpdateSummary();

        var settings = new Grid { ColumnDefinitions = new("*,1.4*,*"), ColumnSpacing = 14 };
        Place(settings, Field("Formato de audio", format), 0);
        Place(settings, Field("Bitrate", bitrate), 1);
        Place(settings, Field("Descargas simultáneas", threads), 2);
        var destination = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        Place(destination, folder, 0);
        Place(destination, browse, 1);
        var logs = new Button { Content = "Ver logs" };
        var actions = new WrapPanel { ItemSpacing = 9, LineSpacing = 8 };
        foreach (var button in new[] { start, cancel, logs, retry }) actions.Children.Add(button);

        var page = new StackPanel { Spacing = 16, Margin = new Thickness(28, 24) };
        page.Children.Add(new TextBlock { Text = "DAC", FontSize = 23, FontWeight = FontWeight.Bold, Foreground = Blue });
        page.Children.Add(new TextBlock { Text = Title, FontSize = 25, FontWeight = FontWeight.Bold, Foreground = Light });
        page.Children.Add(Card(Field("Enlace de Spotify", link), settings, Field("Proveedor de audio", provider),
            Field("Carpeta de destino", destination)));
        page.Children.Add(Card(new TextBlock { Text = "Monitor de descarga", Foreground = Blue }, status, bar, summary));
        page.Children.Add(actions);
        Content = new ScrollViewer { Content = page };

        browse.Click += async (_, _) =>
        {
            var chosen = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions {
                Title = "Carpeta de destino", AllowMultiple = false
            });
            if (chosen.Count > 0 && chosen[0].TryGetLocalPath() is { } path) folder.Text = path;
        };
        start.Click += async (_, _) =>
        {
            var url = link.Text?.Trim() ?? "";
            if (!MacDownloads.ValidLink(url)) { status.Text = "Pega un enlace de una pista, álbum o lista de Spotify."; return; }
            await Download([url], MakeOptions(), retrying: false);
        };
        retry.Click += async (_, _) =>
        {
            if (lastOptions is not null && failures.Count > 0)
                await Download(failures.ToArray(), lastOptions with { Provider = SelectedProvider() }, retrying: true);
        };
        cancel.Click += (_, _) => active?.Cancel();
        logs.Click += (_, _) => ShowLogs();
        Closing += (_, e) =>
        {
            if (active is null) return;
            e.Cancel = true;
            active.Cancel();
            status.Text = "Cancelando… Cierra el programa cuando termine.";
        };
    }

    private static void Place(Grid grid, Control control, int column)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    private static StackPanel Field(string title, Control control) => new()
    {
        Spacing = 5, Children = { new TextBlock { Text = title, Foreground = Muted }, control }
    };

    private static Border Card(params Control[] content)
    {
        var body = new StackPanel { Spacing = 12 };
        foreach (var control in content) body.Children.Add(control);
        return new Border { Background = Panel, CornerRadius = new CornerRadius(8), Padding = new Thickness(16), Child = body };
    }

    private void UpdateRates()
    {
        var selected = format.SelectedItem as string ?? "MP3";
        var previous = bitrate.SelectedItem as string;
        var values = new List<string>();
        if (selected is "FLAC" or "WAV") values.Add("Sin pérdida");
        else
        {
            values.AddRange(["Automático", "Sin forzar bitrate"]);
            foreach (var rate in Rates)
            {
                if (selected == "OGG" && (rate < 48 || rate > 224) || selected == "OPUS" && rate == 320) continue;
                values.Add(rate + " kbps");
            }
            if (selected is "MP3" or "OGG")
                for (int level = 0; level <= 9; level++) values.Add("VBR " + level);
        }
        bitrate.ItemsSource = values;
        bitrate.SelectedItem = previous is not null && values.Contains(previous) ? previous :
            values.Count == 1 ? values[0] : selected == "MP3" ? "320 kbps" : "128 kbps";
        bitrate.IsEnabled = values.Count > 1 && active is null;
    }

    private DownloadOptions MakeOptions()
    {
        var rate = bitrate.SelectedItem?.ToString() ?? "Automático";
        rate = rate switch
        {
            "Automático" => "auto",
            "Sin forzar bitrate" or "Sin pérdida" => "disable",
            _ when rate.StartsWith("VBR ", StringComparison.Ordinal) => rate[4..],
            _ => rate.Replace(" kbps", "k")
        };
        return new(folder.Text!, format.SelectedItem!.ToString()!.ToLowerInvariant(), rate, (int)(threads.Value ?? 2),
            SelectedProvider());
    }

    private string? SelectedProvider() => provider.SelectedIndex switch
    {
        1 => "youtube-music",
        2 => "youtube",
        3 => "soundcloud",
        _ => null
    };

    private async Task Download(string[] urls, DownloadOptions options, bool retrying)
    {
        if (active is not null) return;
        using var cancellation = new CancellationTokenSource();
        active = cancellation;
        SetBusy(true);
        try
        {
            if ((engine.SpotDl is null || engine.FFmpeg is null) &&
                !await Confirm("Preparar dependencias", "Para descargar hacen falta spotDL y FFmpeg. ¿Quieres instalar los que falten en tu perfil?"))
            {
                status.Text = "Instalación cancelada.";
                return;
            }
            if (!retrying)
            {
                failures.Clear();
                downloaded = skipped = 0;
                lastOptions = options;
                UpdateSummary();
            }
            status.Text = "Preparando la descarga…";
            bar.IsIndeterminate = true;
            Action<string> dependencyLog = line => Dispatcher.UIThread.Post(() => AppendLog(line));
            await engine.PrepareAsync(dependencyLog, cancellation.Token);
            var denoNotice = false;
            foreach (var batch in urls.Chunk(100))
            {
                var report = new DownloadReport();
                status.Text = retrying ? "Reintentando solo las pistas fallidas…" : "Buscando pistas y descargando…";
                completed = 0;
                bar.Value = 0;
                bar.IsIndeterminate = true;
                Action<string> log = line => Dispatcher.UIThread.Post(() =>
                {
                    report.ReadLog(line);
                    AppendLog(line);
                    var match = Counts.Match(line);
                    if (!match.Success || !int.TryParse(match.Groups[1].Value, out var done) ||
                        !int.TryParse(match.Groups[2].Value, out var total) || done < completed || total < 1 || done > total) return;
                    completed = done;
                    bar.IsIndeterminate = false;
                    bar.Value = 100.0 * done / total;
                });
                var results = await engine.DownloadAsync(batch, options, retrying, log, cancellation.Token);
                foreach (var url in batch) failures.Remove(url);
                failures.UnionWith(results);
                downloaded += report.Downloaded;
                skipped += report.Skipped;
                denoNotice |= report.NeedsDeno;
                UpdateSummary();
            }
            status.Text = failures.Count == 0 ? "Descarga finalizada. Consulta los logs para ver los detalles."
                : "Hay pistas fallidas. Puedes cambiar de proveedor y reintentar solo esas pistas.";
            if (failures.Count > 0 && denoNotice && engine.Deno is null &&
                await Confirm("Instalar Deno", "spotDL indicó que algunas pistas pueden necesitar Deno. ¿Quieres instalarlo en tu perfil?"))
            {
                status.Text = "Instalando Deno…";
                await engine.InstallDenoAsync(dependencyLog, cancellation.Token);
                status.Text = "Deno instalado. Pulsa Reintentar fallidas para volver a intentarlo.";
            }
        }
        catch (OperationCanceledException) { status.Text = "Descarga cancelada."; }
        catch (Exception ex) { AppendLog(ex.Message); status.Text = "Error. Abre los logs para ver los detalles."; }
        finally
        {
            active = null;
            bar.IsIndeterminate = false;
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        start.IsEnabled = browse.IsEnabled = link.IsEnabled = format.IsEnabled = threads.IsEnabled = provider.IsEnabled = !busy;
        bitrate.IsEnabled = !busy && (format.SelectedItem as string) is not ("FLAC" or "WAV");
        retry.IsEnabled = !busy && failures.Count > 0;
        cancel.IsEnabled = busy;
    }

    private void UpdateSummary() =>
        summary.Text = $"Descargadas: {downloaded}    Omitidas: {skipped}    Fallidas registradas: {failures.Count}";

    private async Task<bool> Confirm(string title, string message)
    {
        var yes = new Button { Content = "Instalar" };
        var no = new Button { Content = "Cancelar" };
        var dialog = new Window {
            Title = title, Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel {
                Margin = new Thickness(20), Spacing = 15,
                Children = {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8, Children = { no, yes } }
                }
            }
        };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        return await dialog.ShowDialog<bool>(this);
    }

    private void AppendLog(string line)
    {
        history.AppendLine(line);
        if (history.Length > 120000) history.Remove(0, history.Length - 100000);
        if (logText is not null) logText.Text = history.ToString();
    }

    private void ShowLogs()
    {
        if (logText is not null) return;
        logText = new TextBox { Text = history.ToString(), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var window = new Window {
            Title = "Playlist Audio Downloader · Logs", Width = 780, Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = logText
        };
        window.Closed += (_, _) => logText = null;
        window.Show(this);
    }
}
