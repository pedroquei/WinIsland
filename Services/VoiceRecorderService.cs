using Microsoft.UI.Dispatching;
using WinIsland.Interop;

namespace WinIsland.Services;

/// <summary>
/// Lightweight native Win32 (winmm.dll MCI waveaudio) microphone recorder that saves WAV files
/// directly to the user's configured folder without external dependencies.
/// </summary>
internal sealed class VoiceRecorderService : IDisposable
{
    private const string Alias = "winisland_rec";

    private readonly DispatcherQueueTimer _timer;
    private DateTimeOffset _startedAtUtc;
    private bool _disposed;

    public bool IsRecording { get; private set; }
    public TimeSpan Elapsed => IsRecording ? DateTimeOffset.UtcNow - _startedAtUtc : TimeSpan.Zero;
    public string? LastSavedFilePath { get; private set; }

    public event Action? StateChanged;

    public VoiceRecorderService(DispatcherQueue dispatcherQueue)
    {
        _timer = dispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => StateChanged?.Invoke();
    }

    public static string GetDefaultRecordingsFolder() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "WinIsland",
            "Gravacoes");

    public static string ResolveFolder(string? configuredFolder) =>
        string.IsNullOrWhiteSpace(configuredFolder)
            ? GetDefaultRecordingsFolder()
            : configuredFolder.Trim();

    public bool StartRecording(out string? errorMessage)
    {
        errorMessage = null;
        if (_disposed || IsRecording)
        {
            return IsRecording;
        }

        try
        {
            _ = NativeMethods.mciSendStringW($"close {Alias}", 0, 0, 0);

            int hrOpen = NativeMethods.mciSendStringW($"open new type waveaudio alias {Alias}", 0, 0, 0);
            if (hrOpen != 0)
            {
                errorMessage = "Nenhum microfone disponível.";
                return false;
            }

            _ = NativeMethods.mciSendStringW(
                $"set {Alias} time format ms bitspersample 16 channels 1 samplespersec 44100",
                0,
                0,
                0);

            int hrRec = NativeMethods.mciSendStringW($"record {Alias}", 0, 0, 0);
            if (hrRec != 0)
            {
                _ = NativeMethods.mciSendStringW($"close {Alias}", 0, 0, 0);
                errorMessage = "Falha ao iniciar gravação.";
                return false;
            }

            IsRecording = true;
            _startedAtUtc = DateTimeOffset.UtcNow;
            _timer.Start();
            StateChanged?.Invoke();
            return true;
        }
        catch
        {
            errorMessage = "Erro ao acessar microfone.";
            return false;
        }
    }

    public string? StopAndSave(string? configuredFolder)
    {
        if (!IsRecording)
        {
            return null;
        }

        IsRecording = false;
        _timer.Stop();

        string folder = ResolveFolder(configuredFolder);
        try
        {
            Directory.CreateDirectory(folder);
            string fileName = $"Gravacao_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.wav";
            string fullPath = Path.Combine(folder, fileName);

            _ = NativeMethods.mciSendStringW($"stop {Alias}", 0, 0, 0);
            int hrSave = NativeMethods.mciSendStringW($"save {Alias} \"{fullPath}\"", 0, 0, 0);
            _ = NativeMethods.mciSendStringW($"close {Alias}", 0, 0, 0);

            if (hrSave == 0 && File.Exists(fullPath))
            {
                LastSavedFilePath = fullPath;
                StateChanged?.Invoke();
                return fullPath;
            }
        }
        catch
        {
            _ = NativeMethods.mciSendStringW($"close {Alias}", 0, 0, 0);
        }

        StateChanged?.Invoke();
        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _timer.Stop();

        if (IsRecording)
        {
            IsRecording = false;
            _ = NativeMethods.mciSendStringW($"stop {Alias}", 0, 0, 0);
            _ = NativeMethods.mciSendStringW($"close {Alias}", 0, 0, 0);
        }
    }
}
