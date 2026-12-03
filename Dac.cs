using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyProduct("Playlist Audio Downloader")]
[assembly: System.Reflection.AssemblyTitle("Playlist Audio Downloader")]
[assembly: System.Reflection.AssemblyCompany("DAC")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var app = new Station())
        {
            if (args.Length == 1 && args[0] == "--smoke-test")
            {
                var handle = app.Handle;
                bool checks = Environment.Is64BitProcess && handle != IntPtr.Zero
                    && Station.SpotifyLink("https://open.spotify.com/intl-es/playlist/Ab123?si=xyz")
                    && !Station.SpotifyLink("https://open.spotify.com.example/track/Ab123")
                    && !Station.SpotifyLink("https://open.spotify.com/track/Ab123\" --web")
                    && app.CheckAudioOptions() && DownloadReport.Check();
                Environment.ExitCode = checks ? 0 : 1;
                return;
            }
            bool firstInstance;
            using (var instance = new Mutex(true, @"Local\DAC.AudioDownloadStation", out firstInstance))
            {
                if (firstInstance) Application.Run(app);
                else MessageBox.Show("Playlist Audio Downloader ya está abierto.", "Playlist Audio Downloader");
            }
        }
    }

}

internal sealed class Station : Form
{
    private static readonly Color Ink = Color.FromArgb(11, 16, 25);
    private static readonly Color PanelColor = Color.FromArgb(21, 31, 47);
    private static readonly Color Blue = Color.FromArgb(116, 189, 255);
    private static readonly Color Light = Color.FromArgb(232, 241, 252);
    private static readonly Color Muted = Color.FromArgb(172, 190, 216);
    private static readonly string Data = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DAC");
    private static readonly string Spot = Path.Combine(Data, "spotdl-4.6.0.exe");
    private const string SpotUrl = "https://github.com/spotDL/spotify-downloader/releases/download/v4.6.0/spotdl-4.6.0-win32.exe";
    private const string SpotHash = "E674030C3337CD74120A3A086887CE1A5195765CFC17E1971A2807E0A398B505";
    private static readonly Regex Counts = new Regex(@"\b(\d{1,8})/(\d{1,8}) complete\b");
    private static readonly int[] Rates = { 8, 16, 24, 32, 40, 48, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
    private const string Automatic = "Automático";
    private const string NoLimit = "Sin forzar bitrate";
    private const string Lossless = "Sin pérdida";
    private readonly TextBox link = new TextBox();
    private readonly TextBox folder = new TextBox();
    private readonly ComboBox format = new ComboBox();
    private readonly ComboBox bitrate = new ComboBox();
    private readonly NumericUpDown threads = new NumericUpDown();
    private readonly Label status = new Label();
    private readonly Label count = new Label();
    private readonly Label summary = new Label();
    private readonly ProgressBar bar = new ProgressBar();
    private readonly Button start = new Button();
    private readonly Button cancel = new Button();
    private readonly Button browse = new Button();
    private readonly Button retry = new Button();
    private readonly StringBuilder history = new StringBuilder();
    private readonly HashSet<string> failures = new HashSet<string>(StringComparer.Ordinal);
    private CancellationTokenSource operation;
    private Form logWindow;
    private TextBox logText;
    private int completed;
    private int downloaded;
    private int skipped;
    private string retryFolder;
    private string retryAudio;
    private string retryRate;
    private string retryJobs;

    public Station()
    {
        Text = "Playlist Audio Downloader";
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(720, 575);
        MinimumSize = new Size(660, 610);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        BackColor = Ink;
        ForeColor = Light;

        var page = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28, 16, 28, 20), ColumnCount = 1, RowCount = 4 };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 207));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 154));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(page);

        var header = new Panel { Dock = DockStyle.Fill, AccessibleName = "Playlist Audio Downloader, por DAC" };
        header.Paint += DrawBrand;
        page.Controls.Add(header);
        var input = new TableLayoutPanel { BackColor = PanelColor, Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 8), ColumnCount = 3, RowCount = 6 };
        input.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        input.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37));
        input.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        foreach (int height in new[] { 24, 37, 24, 39, 24, 37 })
            input.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        page.Controls.Add(input);
        AddCaption(input, "Enlace de Spotify", 0, 0);
        ConfigureField(link, "Enlace de Spotify");
        input.Controls.Add(link, 0, 1);
        input.SetColumnSpan(link, 3);
        AddCaption(input, "Formato de audio", 0, 2);
        AddCaption(input, "Bitrate", 1, 2);
        AddCaption(input, "Descargas simultáneas", 2, 2);
        ConfigureField(format, "Formato de audio");
        format.DropDownStyle = ComboBoxStyle.DropDownList;
        format.Items.AddRange(new[] { "MP3", "FLAC", "OGG", "OPUS", "M4A", "WAV" });
        input.Controls.Add(format, 0, 3);
        ConfigureField(bitrate, "Bitrate");
        bitrate.DropDownStyle = ComboBoxStyle.DropDownList;
        bitrate.MaxDropDownItems = 12;
        input.Controls.Add(bitrate, 1, 3);
        format.SelectedIndexChanged += delegate { UpdateBitrates(); };
        format.SelectedIndex = 0;
        ConfigureField(threads, "Descargas simultáneas");
        threads.Minimum = 1;
        threads.Maximum = 16;
        threads.Value = 2;
        input.Controls.Add(threads, 2, 3);
        AddCaption(input, "Carpeta de destino", 0, 4);
        ConfigureField(folder, "Carpeta de destino");
        folder.ReadOnly = true;
        folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "DAC");
        input.Controls.Add(folder, 0, 5);
        input.SetColumnSpan(folder, 2);
        ConfigureButton(browse, "Elegir carpeta", false);
        browse.Height = 30;
        browse.Click += delegate
        {
            using (var picker = new FolderBrowserDialog { SelectedPath = folder.Text })
                if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath;
        };
        input.Controls.Add(browse, 2, 5);

        var monitor = new TableLayoutPanel { BackColor = PanelColor, Dock = DockStyle.Fill, Margin = new Padding(3, 12, 3, 3), Padding = new Padding(16, 9, 16, 8), ColumnCount = 1, RowCount = 5 };
        foreach (int height in new[] { 22, 28, 26, 22, 24 })
            monitor.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        page.Controls.Add(monitor);
        AddCaption(monitor, "MONITOR DE DESCARGA", 0, 0);
        status.Text = "Listo para descargar";
        status.Dock = DockStyle.Fill;
        monitor.Controls.Add(status, 0, 1);
        bar.Dock = DockStyle.Fill;
        bar.AccessibleName = "Progreso de descarga";
        monitor.Controls.Add(bar, 0, 2);
        count.ForeColor = Muted;
        count.AutoSize = true;
        monitor.Controls.Add(count, 0, 3);
        summary.AutoSize = true;
        summary.ForeColor = Light;
        monitor.Controls.Add(summary, 0, 4);
        DisplaySummary();

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 9, 0, 0), WrapContents = false };
        page.Controls.Add(actions);
        ConfigureButton(start, "Descargar", true);
        ConfigureButton(cancel, "Cancelar", false);
        var logs = new Button();
        ConfigureButton(logs, "Ver logs", false);
        ConfigureButton(retry, "Reintentar fallidas", false);
        retry.Width = 152;
        actions.Controls.AddRange(new Control[] { start, cancel, logs, retry });
        AcceptButton = start;
        cancel.Enabled = false;
        retry.Enabled = false;
        start.Click += StartDownload;
        retry.Click += async delegate
        {
            if (operation != null || failures.Count == 0) return;
            var requests = new string[failures.Count];
            failures.CopyTo(requests);
            await RunDownload(requests, retryFolder, retryAudio, retryRate, retryJobs, true);
        };
        cancel.Click += delegate { if (operation != null) operation.Cancel(); };
        logs.Click += delegate { ShowLogs(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (operation == null) return;
            e.Cancel = true;
            operation.Cancel();
            status.Text = "Cancelando… Cierra el programa cuando termine.";
        };
    }

    private void DrawBrand(object sender, PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float scale = e.Graphics.DpiX / 96f;
        using (var outline = new Pen(Blue, 1.6f * scale))
        using (var wave = new Pen(Blue, 2.4f * scale))
        using (var chipFace = new SolidBrush(PanelColor))
        using (var brand = new Font("Segoe UI", 23, FontStyle.Bold))
        {
            var chip = new RectangleF(11 * scale, 9 * scale, 167 * scale, 49 * scale);
            e.Graphics.FillRectangle(chipFace, chip);
            e.Graphics.DrawRectangle(outline, chip.X, chip.Y, chip.Width, chip.Height);
            for (int x = 25; x < 170; x += 16)
            {
                e.Graphics.DrawLine(outline, x * scale, 3 * scale, x * scale, chip.Top);
                e.Graphics.DrawLine(outline, x * scale, chip.Bottom, x * scale, 64 * scale);
            }
            wave.StartCap = wave.EndCap = System.Drawing.Drawing2D.LineCap.Round;
            wave.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
            e.Graphics.DrawLines(wave, new[] {
                new PointF(107 * scale, 34 * scale), new PointF(116 * scale, 34 * scale),
                new PointF(122 * scale, 26 * scale), new PointF(130 * scale, 43 * scale),
                new PointF(139 * scale, 20 * scale), new PointF(148 * scale, 40 * scale),
                new PointF(154 * scale, 34 * scale), new PointF(166 * scale, 34 * scale)
            });
            TextRenderer.DrawText(e.Graphics, "DAC", brand, new Point((int)(19 * scale), (int)(12 * scale)), Light, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(e.Graphics, "PLAYLIST AUDIO DOWNLOADER", Font, new Point((int)(10 * scale), (int)(68 * scale)), Blue);
        }
    }

    private static void AddCaption(TableLayoutPanel layout, string text, int column, int row)
    {
        layout.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = Muted }, column, row);
    }

    private static void ConfigureField(Control control, string name)
    {
        control.AccessibleName = name;
        control.BackColor = Ink;
        control.ForeColor = Light;
        control.Dock = DockStyle.Top;
    }

    private static void ConfigureButton(Button button, string text, bool primary)
    {
        button.Text = text;
        button.Width = 122;
        button.Height = 36;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = primary ? Blue : Color.FromArgb(65, 92, 123);
        button.BackColor = primary ? Blue : PanelColor;
        button.ForeColor = primary ? Ink : Light;
    }

    internal static bool SpotifyLink(string value)
    {
        return Regex.IsMatch(value,
            @"\Ahttps://open\.spotify\.com/(?:intl-[a-zA-Z-]+/)?(?:track|album|playlist)/[A-Za-z0-9]+/?(?:\?[^\s""<>]*)?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private void UpdateBitrates()
    {
        string audio = format.Text;
        string previous = bitrate.Text;
        bitrate.Items.Clear();
        bool lossless = audio == "FLAC" || audio == "WAV";
        bitrate.Enabled = !lossless && operation == null;
        if (lossless)
        {
            bitrate.Items.Add(Lossless);
            bitrate.SelectedIndex = 0;
            return;
        }

        bitrate.Items.Add(Automatic);
        bitrate.Items.Add(NoLimit);
        foreach (int rate in Rates)
        {
            if (audio == "OGG" && (rate < 48 || rate > 224)) continue;
            if (audio == "OPUS" && rate == 320) continue;
            bitrate.Items.Add(rate + " kbps");
        }
        if (audio == "MP3" || audio == "OGG")
            for (int level = 0; level <= 9; level++)
                bitrate.Items.Add("VBR " + level);

        string fallback = audio == "MP3" ? "320 kbps" : "128 kbps";
        bitrate.SelectedItem = bitrate.Items.Contains(previous) ? previous : fallback;
    }

    private string SelectedBitrate()
    {
        string option = bitrate.Text;
        if (option == Automatic) return "auto";
        if (option == NoLimit || option == Lossless) return "disable";
        if (option.StartsWith("VBR ", StringComparison.Ordinal)) return option.Substring(4);
        return option.Replace(" kbps", "k");
    }

    internal bool CheckAudioOptions()
    {
        if (threads.Value != 2 || format.Items.Count != 6 || format.Text != "MP3" || SelectedBitrate() != "320k")
            return false;
        format.SelectedItem = "FLAC";
        if (bitrate.Enabled || SelectedBitrate() != "disable") return false;
        format.SelectedItem = "OPUS";
        if (!bitrate.Enabled || bitrate.Items.Contains("320 kbps") || SelectedBitrate() != "128k")
            return false;
        format.SelectedItem = "OGG";
        bitrate.SelectedItem = "VBR 4";
        return SelectedBitrate() == "4";
    }

    private async void StartDownload(object sender, EventArgs e)
    {
        string url = link.Text.Trim();
        if (!SpotifyLink(url))
        {
            status.Text = "Pega un enlace de una canción, álbum o lista de Spotify.";
            link.Focus();
            return;
        }
        await RunDownload(new[] { url }, folder.Text, format.Text.ToLowerInvariant(), SelectedBitrate(),
            threads.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), false);
    }

    private async Task RunDownload(string[] requests, string destination, string audio, string rate, string jobs, bool retrying)
    {
        if (operation != null) return;
        string existing = FindOnPath("spotdl.exe");
        string engine = existing ?? Spot;
        string ffmpeg = FindFfmpeg();
        bool installSpot = existing == null && !File.Exists(Spot);
        if ((installSpot || ffmpeg == null) && MessageBox.Show(this,
            "Para descargar, hay que preparar " + (installSpot ? "spotDL 4.6.0" : "") +
            (installSpot && ffmpeg == null ? " y " : "") + (ffmpeg == null ? "FFmpeg" : "") +
            ". La instalación se realiza en tu perfil y requiere Internet. ¿Continuar?",
            "Preparar dependencias", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        if (!retrying)
        {
            failures.Clear();
            downloaded = skipped = 0;
            retryFolder = destination;
            retryAudio = audio;
            retryRate = rate;
            retryJobs = jobs;
            DisplaySummary();
        }
        operation = new CancellationTokenSource();
        var token = operation.Token;
        start.Enabled = browse.Enabled = link.Enabled = format.Enabled = bitrate.Enabled = threads.Enabled = retry.Enabled = false;
        cancel.Enabled = true;
        ResetProgress();
        status.Text = "Preparando la descarga…";
        var progress = new Progress<string>(OnLog);
        try
        {
            Directory.CreateDirectory(Data);
            Directory.CreateDirectory(destination);
            if (installSpot)
            {
                status.Text = "Descargando spotDL 4.6.0…";
                await InstallSpot(token);
            }
            if (ffmpeg == null)
            {
                status.Text = "Instalando FFmpeg…";
                await Run(engine, "--download-ffmpeg", Data, progress, token);
                ffmpeg = FindFfmpeg();
                if (ffmpeg == null) throw new IOException("FFmpeg no apareció tras la instalación.");
            }
            await Run(ffmpeg, "-version", Data, progress, token);
            bool needsDeno = false;
            const int batchSize = 100;
            for (int offset = 0; offset < requests.Length; offset += batchSize)
            {
                var batch = new ArraySegment<string>(requests, offset, Math.Min(batchSize, requests.Length - offset));
                ResetProgress();
                status.Text = retrying ? "Reintentando solo las pistas fallidas…" : "Buscando pistas y descargando…";
                var report = new DownloadReport();
                var batchProgress = new Progress<string>(line => { report.ReadLog(line); OnLog(line); });
                string path = Path.Combine(Data, "errors-" + Guid.NewGuid().ToString("N") + ".txt");
                bool recorded = false;
                try
                {
                    string options = DownloadArguments(batch) + " --simple-tui --log-level INFO --format " + audio
                        + " --threads " + jobs + " --ffmpeg " + Quote(ffmpeg)
                        + " --output " + Quote("{artists} - {title}.{output-ext}") + " --bitrate " + rate
                        + " --save-errors " + Quote(path);
                    if (retrying) options += " --overwrite skip";
                    await Run(engine, options, destination, batchProgress, token);
                    if (File.Exists(path))
                    {
                        var batchFailures = DownloadReport.ReadFailures(File.ReadLines(path, Encoding.UTF8));
                        foreach (string request in batch) failures.Remove(request);
                        failures.UnionWith(batchFailures);
                        recorded = true;
                    }
                    needsDeno |= report.DenoNotice;
                }
                finally
                {
                    if (!retrying || recorded)
                    {
                        downloaded += report.Downloaded;
                        skipped += report.Skipped;
                    }
                    DisplaySummary();
                    if (File.Exists(path)) File.Delete(path);
                }
            }
            status.Text = failures.Count == 0 ? "Descarga finalizada. Consulta los logs si necesitas más detalles."
                : "Descarga finalizada con fallos. Puedes reintentar esas pistas.";
            if (needsDeno && failures.Count > 0 && FindSpotDependency("deno.exe") == null)
            {
                token.ThrowIfCancellationRequested();
                if (MessageBox.Show(this,
                    "spotDL indicó que algunas pistas pueden necesitar Deno. ¿Quieres instalarlo en tu perfil?",
                    "Instalar Deno", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    status.Text = "Instalando Deno…";
                    await Run(engine, "--download-deno", Data, progress, token);
                    string deno = FindSpotDependency("deno.exe");
                    if (deno == null) throw new IOException("Deno no apareció tras la instalación.");
                    await Run(deno, "--version", Data, progress, token);
                    status.Text = "Deno instalado. Pulsa Reintentar fallidas para volver a intentarlo.";
                }
            }
        }
        catch (OperationCanceledException) { status.Text = "Descarga cancelada."; }
        catch (Exception ex)
        {
            status.Text = "Error. Abre los logs para ver los detalles.";
            OnLog(ex.Message);
        }
        finally
        {
            bar.Style = ProgressBarStyle.Blocks;
            operation.Dispose();
            operation = null;
            start.Enabled = browse.Enabled = link.Enabled = format.Enabled = threads.Enabled = true;
            bitrate.Enabled = bitrate.Text != Lossless;
            cancel.Enabled = false;
            retry.Enabled = failures.Count > 0;
        }
    }

    private void ResetProgress()
    {
        count.Text = "";
        completed = 0;
        bar.Value = 0;
        bar.Style = ProgressBarStyle.Marquee;
    }

    private void DisplaySummary()
    {
        summary.Text = String.Format("Descargadas: {0}    Omitidas: {1}    Fallidas registradas: {2}",
            downloaded, skipped, failures.Count);
    }

    internal static string DownloadArguments(IEnumerable<string> requests)
    {
        var arguments = new StringBuilder("download");
        foreach (string request in requests) arguments.Append(' ').Append(Quote(request));
        return arguments.ToString();
    }

    private static string FindFfmpeg()
    {
        return FindSpotDependency("ffmpeg.exe");
    }

    private static string FindSpotDependency(string name)
    {
        string managed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".spotdl", name);
        return FindOnPath(name) ?? (File.Exists(managed) ? managed : null);
    }

    private static string FindOnPath(string name)
    {
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            string path = entry.Trim().Trim('"');
            if (path.Length < 3 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
                !Regex.IsMatch(path, @"\A[A-Za-z]:[\\/]"))
                continue;
            string candidate = Path.Combine(path, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static async Task InstallSpot(CancellationToken token)
    {
        string temporary = Spot + ".download";
        try
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
            using (var client = new WebClient())
            using (token.Register(client.CancelAsync))
            {
                token.ThrowIfCancellationRequested();
                await client.DownloadFileTaskAsync(new Uri(SpotUrl), temporary);
            }
            token.ThrowIfCancellationRequested();
            using (var input = File.OpenRead(temporary))
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != SpotHash)
                    throw new IOException("El archivo de spotDL no coincide con el SHA-256 publicado.");
            File.Move(temporary, Spot);
        }
        catch (WebException ex)
        {
            token.ThrowIfCancellationRequested();
            throw new IOException("No se pudo descargar spotDL desde GitHub (" +
                ex.Status + "). " + ex.Message, ex);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static string Quote(string value)
    {
        return "\"" + Regex.Replace(value, "(\\\\*)(\"|$)", match =>
            match.Groups[1].Value + match.Groups[1].Value + (match.Groups[2].Value == "\"" ? "\\\"" : "")) + "\"";
    }

    private static Task Run(string executable, string arguments, string directory, IProgress<string> progress, CancellationToken token)
    {
        return Task.Run(delegate
        {
            token.ThrowIfCancellationRequested();
            var settings = new ProcessStartInfo(executable, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            settings.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            settings.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
            settings.EnvironmentVariables["NO_COLOR"] = "1";
            settings.EnvironmentVariables["COLUMNS"] = "4096";
            using (var process = new Process { StartInfo = settings })
            {
                DataReceivedEventHandler read = delegate(object sender, DataReceivedEventArgs line)
                {
                    if (!String.IsNullOrWhiteSpace(line.Data)) progress.Report(line.Data);
                };
                process.OutputDataReceived += read;
                process.ErrorDataReceived += read;
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                while (!process.WaitForExit(150))
                {
                    if (!token.IsCancellationRequested) continue;
                    using (var stop = Process.Start(new ProcessStartInfo(
                        Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/PID " + process.Id + " /T /F")
                        { UseShellExecute = false, CreateNoWindow = true }))
                        stop.WaitForExit();
                    if (!process.HasExited) process.Kill();
                    break;
                }
                process.WaitForExit();
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                    throw new IOException(Path.GetFileName(executable) + " terminó con el código " + process.ExitCode + ".");
            }
        }, token);
    }

    private void OnLog(string line)
    {
        history.AppendLine(line);
        if (history.Length > 120000) history.Remove(0, history.Length - 100000);
        if (logText != null)
        {
            if (logText.TextLength > 120000) logText.Text = history.ToString();
            else logText.AppendText(line + Environment.NewLine);
        }
        Match match = Counts.Match(line);
        if (operation == null || !match.Success) return;
        int done = Int32.Parse(match.Groups[1].Value);
        int total = Int32.Parse(match.Groups[2].Value);
        if (total < 1 || done > total || done < completed) return;
        completed = done;
        bar.Style = ProgressBarStyle.Blocks;
        bar.Value = (int)(100L * done / total);
        count.Text = String.Format("{0} / {1} procesadas · {2} %", done, total, bar.Value);
    }

    private void ShowLogs()
    {
        if (logWindow != null) { logWindow.Activate(); return; }
        logWindow = new Form { Text = "Playlist Audio Downloader · Logs", Icon = Icon, Size = new Size(820, 470), StartPosition = FormStartPosition.CenterParent };
        logText = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false,
            ScrollBars = ScrollBars.Both, BackColor = Ink, ForeColor = Light,
            Font = new Font("Consolas", 10), Text = history.ToString()
        };
        logWindow.Controls.Add(logText);
        logWindow.FormClosed += delegate { logWindow = null; logText = null; };
        logWindow.Show(this);
        logText.SelectionStart = logText.TextLength;
        logText.ScrollToCaret();
    }
}

internal sealed class DownloadReport
{
    private static readonly Regex Failure = new Regex(
        @"^https?://open\.spotify\.com/(?:intl-[a-zA-Z-]+/)?track/([A-Za-z0-9]+)(?:\?\S+)?\s+-\s+");
    private static readonly Regex SkippedLine = new Regex(
        @"^Skipping (?:explicit song:|.*\((?:file already exists|skip file found)\))");

    internal int Downloaded { get; private set; }
    internal int Skipped { get; private set; }
    internal bool DenoNotice { get; private set; }

    internal void ReadLog(string line)
    {
        line = line.Trim();
        if (line.StartsWith("Downloaded \"", StringComparison.Ordinal)) Downloaded++;
        if (SkippedLine.IsMatch(line)) Skipped++;
        if (line.IndexOf("require Deno", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("--download-deno", StringComparison.OrdinalIgnoreCase) >= 0)
            DenoNotice = true;
    }

    internal static HashSet<string> ReadFailures(IEnumerable<string> lines)
    {
        var urls = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            Match match = Failure.Match(line.Trim());
            if (match.Success) urls.Add("https://open.spotify.com/track/" + match.Groups[1].Value);
        }
        return urls;
    }

    internal static bool Check()
    {
        var report = new DownloadReport();
        report.ReadLog("1/3 complete");
        report.ReadLog("Downloaded \"Artist - New track\": https://music.youtube.com/watch?v=example");
        report.ReadLog("Skipping Artist - Existing track (file already exists) (duplicate)");
        report.ReadLog("Some YouTube downloads require Deno. Run spotdl --download-deno");
        var failures = ReadFailures(new[] { "2026-12-03-00-00-00",
            "https://open.spotify.com/track/TestFailed?si=1 - AudioProviderError: test",
            "http://open.spotify.com/track/TestFailed - AudioProviderError: duplicate",
            "https://open.spotify.com/playlist/TestList - ignored",
            "https://example.com/track/TestOther - ignored" });
        return report.Downloaded == 1 && report.Skipped == 1 && report.DenoNotice && failures.Count == 1 &&
            Station.DownloadArguments(failures) == "download \"https://open.spotify.com/track/TestFailed\"";
    }
}
