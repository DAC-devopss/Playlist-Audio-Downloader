using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace PlaylistAudioDownloader;

internal sealed record DownloadOptions(string Destination, string Format, string Bitrate, int Threads,
    string? Provider = null);

internal sealed class DownloadReport
{
    public int Downloaded { get; private set; }
    public int Skipped { get; private set; }
    public bool NeedsDeno { get; private set; }

    public void ReadLog(string line)
    {
        line = line.Trim();
        if (line.StartsWith("Downloaded \"", StringComparison.Ordinal)) Downloaded++;
        if (Regex.IsMatch(line, @"^Skipping (?:explicit song:|.*\((?:file already exists|skip file found)\))"))
            Skipped++;
        NeedsDeno |= line.Contains("require Deno", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("--download-deno", StringComparison.OrdinalIgnoreCase);
    }

    public static HashSet<string> FailedTracks(IEnumerable<string> lines)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var match = Regex.Match(line.Trim(),
                @"^https?://open\.spotify\.com/(?:intl-[a-zA-Z-]+/)?track/([A-Za-z0-9]+)(?:\?\S+)?\s+-\s+");
            if (match.Success) result.Add("https://open.spotify.com/track/" + match.Groups[1].Value);
        }
        return result;
    }
}

internal sealed class MacDownloads(string? home = null, bool useSystemTools = true)
{
    private const string SpotUrl = "https://github.com/spotDL/spotify-downloader/releases/download/v4.6.0/spotdl-4.6.0-darwin";
    private const string SpotSha256 = "957BB335E773AB67FC7A65574B0465AD828849944025A84CDFC9466A4336E3BB";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private readonly string home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private string RuntimeFolder => Path.Combine(home, "Library", "Application Support", "Playlist Audio Downloader");
    private string SpotFolder => Path.Combine(home, ".spotdl");

    public static bool ValidLink(string value) => Regex.IsMatch(value,
        @"\Ahttps://open\.spotify\.com/(?:intl-[a-zA-Z-]+/)?(?:track|album|playlist)/[A-Za-z0-9]+/?(?:\?[^\s""<>]*)?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public string? SpotDl => FindTool("spotdl") ?? Existing(Path.Combine(RuntimeFolder, "spotdl-4.6.0"));
    public string? FFmpeg => FindTool("ffmpeg") ?? Existing(Path.Combine(SpotFolder, "ffmpeg"));
    public string? Deno => FindTool("deno") ?? Existing(Path.Combine(SpotFolder, "deno"));

    private string? FindTool(string name)
    {
        if (!useSystemTools) return null;
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "") + ":/opt/homebrew/bin:/usr/local/bin";
        foreach (var directory in path.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Path.IsPathFullyQualified(directory)) continue;
            var candidate = Existing(Path.Combine(directory, name));
            if (candidate is not null) return candidate;
        }
        return null;
    }

    private static string? Existing(string path) => File.Exists(path) ? path : null;

    public async Task PrepareAsync(Action<string> log, CancellationToken token)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("Esta compilación requiere macOS.");
        Directory.CreateDirectory(RuntimeFolder);
        if (SpotDl is null)
        {
            log("Descargando spotDL 4.6.0…");
            var temporary = Path.Combine(RuntimeFolder, "spotdl-" + Guid.NewGuid().ToString("N") + ".download");
            try
            {
                using var response = await Http.GetAsync(SpotUrl, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                await using (var output = File.Create(temporary))
                    await response.Content.CopyToAsync(output, token);
                await using (var input = File.OpenRead(temporary))
                {
                    if (Convert.ToHexString(await SHA256.HashDataAsync(input, token)) != SpotSha256)
                        throw new IOException("El SHA-256 de spotDL no coincide con el publicado.");
                }
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.Move(temporary, Path.Combine(RuntimeFolder, "spotdl-4.6.0"), overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
        if (FFmpeg is null)
        {
            log("Instalando FFmpeg…");
            await RunAsync(SpotDl!, ["--download-ffmpeg"], RuntimeFolder, log, token);
        }
        if (FFmpeg is not { } ffmpeg) throw new IOException("FFmpeg no apareció tras la instalación.");
        await RunAsync(ffmpeg, ["-version"], RuntimeFolder, log, token);
    }

    public async Task InstallDenoAsync(Action<string> log, CancellationToken token)
    {
        await RunAsync(SpotDl ?? throw new IOException("Falta spotDL."), ["--download-deno"], RuntimeFolder, log, token);
        if (Deno is not { } deno) throw new IOException("Deno no apareció tras la instalación.");
        await RunAsync(deno, ["--version"], RuntimeFolder, log, token);
    }

    internal static List<string> Arguments(IEnumerable<string> urls, DownloadOptions options,
        string ffmpeg, string errors, bool retry)
    {
        var args = new List<string> { "download" };
        args.AddRange(urls);
        args.AddRange(["--simple-tui", "--log-level", "INFO", "--format", options.Format, "--bitrate",
            options.Bitrate, "--threads", options.Threads.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--ffmpeg", ffmpeg, "--output", "{artists} - {title}.{output-ext}", "--save-errors", errors]);
        if (retry) args.AddRange(["--overwrite", "skip"]);
        if (options.Provider is { } provider) args.AddRange(["--audio", provider]);
        return args;
    }

    public async Task<HashSet<string>> DownloadAsync(string[] urls, DownloadOptions options, bool retry,
        Action<string> log, CancellationToken token)
    {
        Directory.CreateDirectory(options.Destination);
        var errors = Path.Combine(RuntimeFolder, "errors-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            await RunAsync(SpotDl ?? throw new IOException("Falta spotDL."),
                Arguments(urls, options, FFmpeg ?? throw new IOException("Falta FFmpeg."), errors, retry),
                options.Destination, log, token);
            if (!File.Exists(errors))
                throw new IOException("spotDL no generó un informe de la descarga. Revisa los logs antes de reintentar.");
            var report = await File.ReadAllLinesAsync(errors, token);
            foreach (var line in report.Where(line => line.Contains("Error:", StringComparison.Ordinal)))
                log(line);
            return DownloadReport.FailedTracks(report);
        }
        finally { File.Delete(errors); }
    }

    private async Task RunAsync(string executable, IEnumerable<string> args, string directory,
        Action<string> log, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(executable) {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var value in args) info.ArgumentList.Add(value);
        info.Environment["HOME"] = home;
        info.Environment["PATH"] = (info.Environment["PATH"] ?? "") + ":/opt/homebrew/bin:/usr/local/bin";
        info.Environment["NO_COLOR"] = "1";
        info.Environment["COLUMNS"] = "4096";
        info.Environment["PYTHONUNBUFFERED"] = "1";
        using var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log(e.Data); };
        if (!process.Start()) throw new IOException("No se pudo iniciar " + Path.GetFileName(executable));
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var cancellation = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        await process.WaitForExitAsync();
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new IOException($"{Path.GetFileName(executable)} terminó con código {process.ExitCode}.");
    }

    internal static void SelfTest()
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new InvalidOperationException("La prueba requiere macOS arm64.");
        if (!ValidLink("https://open.spotify.com/intl-es/playlist/TestList?si=demo") ||
            ValidLink("https://open.spotify.com.example/track/Other"))
            throw new InvalidOperationException("Validación de enlaces incorrecta.");
        var report = new DownloadReport();
        report.ReadLog("Downloaded \"Artist - Track\": example");
        report.ReadLog("Skipping Artist - Existing (file already exists)");
        report.ReadLog("Some YouTube downloads require Deno. Run spotdl --download-deno");
        var failure = "https://open.spotify.com/track/FailedTest";
        var urls = DownloadReport.FailedTracks([failure + " - error",
            failure + " - duplicate", "https://open.spotify.com/playlist/TestList - not a track"]);
        var args = Arguments(urls, new("/tmp/test with spaces", "mp3", "320k", 2), "/ffmpeg path", "/errors path", true);
        if (report.Downloaded != 1 || report.Skipped != 1 || !report.NeedsDeno ||
            args[1] != failure || args[2] != "--simple-tui" || args[^1] != "skip")
            throw new InvalidOperationException("Resumen y reintento incorrectos.");
        Console.WriteLine("macOS arm64: enlaces, resumen y reintento verificados.");
    }

    internal async Task VerifyLiveDownloadAsync(string destination, CancellationToken token)
    {
        var album = "https://open.spotify.com/album/7KncgJeqzF8dsFaiMHd9cH";
        var options = new DownloadOptions(destination, "mp3", "320k", 2);
        var report = new DownloadReport();
        void Read(string line) { report.ReadLog(line); Console.WriteLine(line.Trim()); }
        var result = await DownloadAsync([album], options, false, Read, token);
        if (result.Count > 0)
        {
            Console.WriteLine("YouTube Music devolvió un error; probando solo la pista fallida con SoundCloud.");
            report = new DownloadReport();
            result = await DownloadAsync(result.ToArray(), options with { Provider = "soundcloud" }, true, Read, token);
        }
        var mp3 = Directory.GetFiles(destination, "*.mp3").SingleOrDefault();
        if (result.Count > 0 || report.Downloaded != 1 || mp3 is null)
            throw new IOException("La pista de prueba no se descargó correctamente.");
        await RunAsync(FFmpeg!, ["-v", "error", "-xerror", "-i", mp3, "-f", "null", "-"],
            destination, Console.WriteLine, token);
        report = new DownloadReport();
        result = await DownloadAsync([album], options, true, Read, token);
        if (result.Count > 0 || report.Skipped != 1 || report.Downloaded != 0)
            throw new IOException("No se detectó la omisión de la pista existente.");
        Console.WriteLine("Prueba en vivo: MP3 descargado, decodificado y omitido al repetir.");
    }

    internal async Task VerifyDownloadWorkflowAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        Directory.CreateDirectory(RuntimeFolder);
        Directory.CreateDirectory(SpotFolder);
        var spot = Path.Combine(RuntimeFolder, "spotdl-4.6.0");
        var ffmpeg = Path.Combine(SpotFolder, "ffmpeg");
        const string failed = "https://open.spotify.com/track/FailedTest";
        const string sample = "https://open.spotify.com/playlist/TestList";
        await File.WriteAllTextAsync(ffmpeg, "#!/bin/sh\nexit 0\n", token);
        await File.WriteAllTextAsync(spot, """
            #!/bin/sh
            set -eu
            [ "$1" = download ]
            requested=$2
            shift 2
            [ "$1" = --simple-tui ]
            while [ "$1" != --save-errors ]; do shift; done
            errors=$2
            if [ "$requested" = 'https://open.spotify.com/playlist/TestList' ]; then
                printf '%s\n' 'Downloaded "Artist - New": example' 'Skipping Artist - Existing (file already exists)' 'Some YouTube downloads require Deno.'
                printf '%s\n' 'https://open.spotify.com/track/FailedTest - AudioProviderError: test' > "$errors"
            else
                [ "$requested" = 'https://open.spotify.com/track/FailedTest' ]
                [ "$3" = --overwrite ] && [ "$4" = skip ]
                [ "$5" = --audio ] && [ "$6" = soundcloud ]
                printf '%s\n' 'Downloaded "Artist - Retried": example'
                : > "$errors"
            fi
            """ + "\n", token);
        File.SetUnixFileMode(spot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var options = new DownloadOptions(Path.Combine(home, "offline-audio"), "mp3", "320k", 2);
        var first = new DownloadReport();
        var failures = await DownloadAsync([sample], options, false, first.ReadLog, token);
        if (first.Downloaded != 1 || first.Skipped != 1 || !first.NeedsDeno || !failures.SetEquals([failed]))
            throw new InvalidOperationException("La prueba de resumen no coincide con los resultados simulados.");
        var second = new DownloadReport();
        var remaining = await DownloadAsync(failures.ToArray(), options with { Provider = "soundcloud" }, true, second.ReadLog, token);
        if (remaining.Count != 0 || second.Downloaded != 1 || second.Skipped != 0)
            throw new InvalidOperationException("Falló la prueba de reintento de la pista errónea.");
        Console.WriteLine("motor macOS: recuento 1 descargada / 1 omitida / 1 fallida; reintento solo de la fallida con otro proveedor correcto.");
    }
}
