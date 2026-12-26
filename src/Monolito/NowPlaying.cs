using Windows.Media.Control;

namespace Monolito;

public sealed record Track(string Title, string Artist, string App, bool Playing, string? Art);

/// <summary>A música ou o vídeo tocando no Windows (Spotify, navegador...), sem login em nada.</summary>
public static class NowPlaying
{
    private static async Task<GlobalSystemMediaTransportControlsSession?> SessionAsync() =>
        (await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).GetCurrentSession();

    public static async Task<Track?> GetAsync()
    {
        try
        {
            if (await SessionAsync() is not { } session) return null;
            var info = await session.TryGetMediaPropertiesAsync();
            if (string.IsNullOrWhiteSpace(info?.Title)) return null;
            var playing = session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            string? art = null;
            if (info.Thumbnail != null)
            {
                using var stream = await info.Thumbnail.OpenReadAsync();
                if (stream.Size is > 0 and < 3_000_000 && stream.ContentType.StartsWith("image/", StringComparison.Ordinal))
                {
                    using var bytes = new MemoryStream();
                    await stream.AsStreamForRead().CopyToAsync(bytes);
                    art = $"data:{stream.ContentType};base64,{Convert.ToBase64String(bytes.ToArray())}";
                }
            }
            return new Track(info.Title, info.Artist ?? "", AppName(session.SourceAppUserModelId), playing, art);
        }
        catch (Exception) { return null; } // programa de música fechando no meio da pergunta
    }

    public static async Task ControlAsync(string action)
    {
        if (await SessionAsync() is not { } session) return;
        if (action == "next") await session.TrySkipNextAsync();
        else if (action == "prev") await session.TrySkipPreviousAsync();
        else await session.TryTogglePlayPauseAsync();
    }

    public static string AppName(string id)
    {
        foreach (var (part, name) in new[] { ("spotify", "Spotify"), ("chrome", "Chrome"), ("msedge", "Edge"), ("firefox", "Firefox"), ("brave", "Brave"), ("opera", "Opera") })
            if (id.Contains(part, StringComparison.OrdinalIgnoreCase)) return name;
        return "";
    }
}
