using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Kms.Web.Camera;

public sealed record NvrClipRequest(
    long JobId,
    int AttemptCount,
    string RequestCode,
    string RecorderKey,
    string ChannelKey,
    DateTime IncidentStartsAtUtc,
    DateTime IncidentEndsAtUtc,
    string StudentCode,
    string ClassroomCode,
    string SchoolName,
    DateTime ExportedAtUtc,
    string OutputDirectory);

public sealed record NvrClipResult(
    string StorageKey,
    string FilePath,
    string ContentType,
    long SizeBytes,
    string Sha256,
    bool IsSimulated);

public sealed class NvrAdapterException(string message, bool isTransient, Exception? inner = null)
    : Exception(message, inner)
{
    public bool IsTransient { get; } = isTransient;
}

public interface INvrAdapter
{
    Task<NvrClipResult> ExportWatermarkedClipAsync(NvrClipRequest request, CancellationToken ct);
}

public sealed class SimulatedNvrAdapter(IConfiguration configuration, ILogger<SimulatedNvrAdapter> logger) : INvrAdapter
{
    private static readonly string[] FontCandidates =
    [
        @"C:\Windows\Fonts\arial.ttf",
        @"C:\Windows\Fonts\segoeui.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
        "/usr/share/fonts/TTF/DejaVuSans.ttf"
    ];

    public async Task<NvrClipResult> ExportWatermarkedClipAsync(NvrClipRequest request, CancellationToken ct)
    {
        if (request.ChannelKey.EndsWith("-FAIL-PERM", StringComparison.OrdinalIgnoreCase))
            throw new NvrAdapterException("Đầu ghi NVR không tìm thấy kênh hoặc không có dữ liệu ghi hình.", isTransient: false);

        if (request.ChannelKey.EndsWith("-FAIL-ONCE", StringComparison.OrdinalIgnoreCase) && request.AttemptCount <= 1)
            throw new NvrAdapterException("Kết nối LAN tới đầu ghi NVR bị gián đoạn tạm thời.", isTransient: true);

        Directory.CreateDirectory(request.OutputDirectory);
        var storageKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var finalPath = Path.Combine(request.OutputDirectory, storageKey);
        var tempPath = Path.Combine(request.OutputDirectory, $"{storageKey}.tmp.mp4");

        var startLocal = CameraScope.ToLocalTime(request.IncidentStartsAtUtc);
        var endLocal = CameraScope.ToLocalTime(request.IncidentEndsAtUtc);
        var exportLocal = CameraScope.ToLocalTime(request.ExportedAtUtc);

        var line1 = $"DEMO MO PHONG NVR | {ToAscii(request.SchoolName)}";
        var line2 = $"Ma yeu cau: {ToAscii(request.RequestCode)} | Ma HS: {ToAscii(request.StudentCode)} | Lop: {ToAscii(request.ClassroomCode)}";
        var line3 = $"Khung gio: {startLocal:dd/MM/yyyy HH:mm}-{endLocal:HH:mm} | Xuat: {exportLocal:dd/MM/yyyy HH:mm} UTC+7";

        try
        {
            var ffmpegPath = ResolveFfmpegPath();
            var fontFile = ResolveFontFile();
            var durationSeconds = Math.Clamp(configuration.GetValue("Camera:SimulatedClipSeconds", 4), 1, 15);
            await RunFfmpegAsync(ffmpegPath, fontFile, line1, line2, line3, durationSeconds, tempPath, ct);

            File.Move(tempPath, finalPath, overwrite: true);
            await using var stream = File.OpenRead(finalPath);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
            var size = new FileInfo(finalPath).Length;
            return new NvrClipResult(storageKey, finalPath, "video/mp4", size, hash, IsSimulated: true);
        }
        catch (NvrAdapterException)
        {
            TryDelete(tempPath);
            TryDelete(finalPath);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDelete(tempPath);
            TryDelete(finalPath);
            logger.LogError(ex, "FFmpeg export failed for camera request {RequestCode}.", request.RequestCode);
            throw new NvrAdapterException($"Không thể trích xuất và đóng watermark clip: {ex.Message}", isTransient: true, ex);
        }
    }

    private async Task RunFfmpegAsync(
        string ffmpegPath, string? fontFile, string line1, string line2, string line3,
        int durationSeconds, string outputPath, CancellationToken ct)
    {
        var fontPrefix = fontFile is null ? string.Empty : $"fontfile='{EscapeFilterValue(fontFile)}':";
        var filter = string.Join(",",
            "drawbox=x=0:y=0:w=iw:h=86:color=black@0.62:t=fill",
            $"drawtext={fontPrefix}text='{EscapeFilterValue(line1)}':fontcolor=white:fontsize=16:x=12:y=10",
            $"drawtext={fontPrefix}text='{EscapeFilterValue(line2)}':fontcolor=white:fontsize=13:x=12:y=36",
            $"drawtext={fontPrefix}text='{EscapeFilterValue(line3)}':fontcolor=#cfe8ff:fontsize=12:x=12:y=58");

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("lavfi");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add($"testsrc2=size=640x360:rate=15:duration={durationSeconds}");
        startInfo.ArgumentList.Add("-vf");
        startInfo.ArgumentList.Add(filter);
        startInfo.ArgumentList.Add("-c:v");
        startInfo.ArgumentList.Add("libx264");
        startInfo.ArgumentList.Add("-preset");
        startInfo.ArgumentList.Add("ultrafast");
        startInfo.ArgumentList.Add("-pix_fmt");
        startInfo.ArgumentList.Add("yuv420p");
        startInfo.ArgumentList.Add("-movflags");
        startInfo.ArgumentList.Add("+faststart");
        startInfo.ArgumentList.Add(outputPath);

        using var process = Process.Start(startInfo)
            ?? throw new NvrAdapterException("Không khởi động được tiến trình FFmpeg.", isTransient: true);

        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(configuration.GetValue("Camera:FfmpegTimeoutSeconds", 45)));
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new NvrAdapterException("Quá thời gian chờ FFmpeg khi chèn watermark.", isTransient: true);
        }

        var stderr = (await stderrTask).Trim();
        _ = await stdoutTask;
        if (process.ExitCode != 0 || !File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
        {
            var detail = string.IsNullOrEmpty(stderr) ? $"exit code {process.ExitCode}" : stderr;
            throw new NvrAdapterException($"FFmpeg trích xuất thất bại ({detail}).", isTransient: true);
        }
    }

    private string ResolveFfmpegPath() =>
        configuration["Camera:FfmpegPath"] is { Length: > 0 } configured ? configured : "ffmpeg";

    private string? ResolveFontFile()
    {
        var configured = configuration["Camera:WatermarkFontFile"];
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;
        return FontCandidates.FirstOrDefault(File.Exists);
    }

    private static string EscapeFilterValue(string value) =>
        value
            .Replace("\\", "/")
            .Replace(":", "\\:")
            .Replace("'", "\\'")
            .Replace("%", "\\%");

    private static string ToAscii(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
                continue;
            builder.Append(ch switch
            {
                'đ' => 'd',
                'Đ' => 'D',
                _ when ch is >= ' ' and <= '~' => ch,
                _ => ' '
            });
        }
        return builder.ToString().Trim();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}
