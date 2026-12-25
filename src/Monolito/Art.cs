using System.Text.Json;

namespace Monolito;

/// <summary>Capas: cache local da Steam e, se permitido, a loja pública.</summary>
public static class Art
{
    public const string Host = "art.monolito";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string Cdn = "https://cdn.cloudflare.steamstatic.com/steam/apps/";

    private static string Url(string file) => $"https://{Host}/{file}";

    /// <summary>Copia uma imagem escolhida por você para a pasta do launcher.</summary>
    public static string Import(Store store, string source)
    {
        var name = Guid.NewGuid().ToString("n") + Path.GetExtension(source).ToLowerInvariant();
        File.Copy(source, Path.Combine(store.ArtDir, name));
        return Url(name);
    }

    public static void FromSteamCache(Store store, string steamRoot, Game game)
    {
        var folder = Path.Combine(steamRoot, "appcache", "librarycache", game.AppId!);
        if (!Directory.Exists(folder)) return;
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .GroupBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        string? Copy(string kind, params string[] names)
        {
            var source = names.Select(n => files.GetValueOrDefault(n)).FirstOrDefault(f => f != null);
            if (source == null) return null;
            var name = $"{game.Id}-{kind}{Path.GetExtension(source)}";
            var target = Path.Combine(store.ArtDir, name);
            if (!File.Exists(target)) File.Copy(source, target);
            return Url(name);
        }

        game.Cover = Copy("cover", "library_600x900.jpg", "library_capsule.jpg");
        game.Hero = Copy("hero", "library_hero.jpg");
        game.Logo = Copy("logo", "logo.png");
    }

    /// <summary>Preenche o que falta (ou tudo, com replace). Devolve se achou algo.</summary>
    public static async Task<bool> FetchAsync(Store store, Game game, bool replace)
    {
        var appId = game.Source == "steam" ? game.AppId : await SearchAsync(game.Title);
        if (appId == null) return false;
        var found = false;

        async Task<string?> Get(string? current, string kind, params string[] urls)
        {
            if (current != null && !replace) return current;
            foreach (var url in urls)
            {
                var result = await DownloadAsync(store, game.Id, kind, url);
                if (result == null) continue;
                found = true;
                return result;
            }
            return current;
        }

        game.Cover = await Get(game.Cover, "cover", $"{Cdn}{appId}/library_600x900_2x.jpg", $"{Cdn}{appId}/library_600x900.jpg");
        game.Hero = await Get(game.Hero, "hero", $"{Cdn}{appId}/library_hero.jpg");
        game.Logo = await Get(game.Logo, "logo", $"{Cdn}{appId}/logo.png");

        // Jogos novos guardam as imagens em outro endereço; usa os dados da loja.
        if (game.Cover == null || game.Hero == null)
        {
            var (header, background) = await DetailsAsync(appId);
            if (header != null) game.Cover = await Get(game.Cover, "cover", header);
            if (background != null) game.Hero = await Get(game.Hero, "hero", background);
        }
        return found;
    }

    public static string Normalize(string s) =>
        new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static async Task<string?> SearchAsync(string title)
    {
        var url = "https://store.steampowered.com/api/storesearch/?l=portuguese&cc=BR&term=" + Uri.EscapeDataString(title);
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var items = doc.RootElement.GetProperty("items").EnumerateArray()
                .Select(i => (Id: i.GetProperty("id").GetInt64().ToString(), Name: Normalize(i.GetProperty("name").GetString() ?? "")))
                .ToList();
            var wanted = Normalize(title);
            if (wanted.Length == 0) return null;
            // só aceita nome igual ou que comece igual, para não pôr a capa de outro jogo
            return items.FirstOrDefault(i => i.Name == wanted).Id
                ?? items.FirstOrDefault(i => i.Name.StartsWith(wanted, StringComparison.Ordinal)).Id;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<(string?, string?)> DetailsAsync(string appId)
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://store.steampowered.com/api/appdetails?appids=" + appId));
            var data = doc.RootElement.GetProperty(appId).GetProperty("data");
            string? Get(string key) => data.TryGetProperty(key, out var v) ? v.GetString() : null;
            return (Get("header_image"), Get("background_raw"));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, null);
        }
    }

    private static async Task<string?> DownloadAsync(Store store, string gameId, string kind, string url)
    {
        try
        {
            using var response = await Http.GetAsync(url);
            if (!response.IsSuccessStatusCode
                || response.Content.Headers.ContentType?.MediaType?.StartsWith("image/") != true) return null;
            var extension = response.Content.Headers.ContentType.MediaType == "image/png" ? ".png" : ".jpg";
            // nome novo a cada download para a tela não mostrar a imagem antiga em cache
            var name = $"{gameId}-{kind}-{DateTime.UtcNow.Ticks:x}{extension}";
            await File.WriteAllBytesAsync(Path.Combine(store.ArtDir, name), await response.Content.ReadAsByteArrayAsync());
            return Url(name);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
    }
}
