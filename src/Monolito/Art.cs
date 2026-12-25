using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Monolito;

public sealed record ArtChoice(string Source, string Id, string Name, string? Thumb);

/// <summary>Capas: cache local da Steam, PlayStation Store, loja da Steam e (com a sua chave) SteamGridDB.</summary>
public static class Art
{
    public const string Host = "art.monolito";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string Cdn = "https://cdn.cloudflare.steamstatic.com/steam/apps/";
    private const string GridDb = "https://www.steamgriddb.com/api/v2/";
    private const string Psn = "https://store.playstation.com/store/api/chihiro/00_09_000/";
    private const string Still = "types=static&nsfw=false&mimes=image/png,image/jpeg";

    private static string Url(string file) => $"https://{Host}/{file}";

    private static bool NetworkError(Exception e) =>
        e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or IOException;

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

    /// <summary>Preenche sozinho o que falta (ou tudo, com replace). Devolve se achou algo.</summary>
    public static async Task<bool> FetchAsync(Store store, Game game, bool replace)
    {
        var found = false;
        // com chave, o SteamGridDB vem primeiro porque tem capa quadrada
        if (store.Settings.GridDbKey.Length > 0)
        {
            try
            {
                var path = game.Source == "steam" ? "steam/" + game.AppId : null;
                if (path == null)
                {
                    var match = Best(await GridDbGamesAsync(store, game.Title), game.Title);
                    if (match != null) path = "game/" + match.Id;
                }
                if (path != null) found = await FromGridDbAsync(store, game, path, replace);
            }
            catch (Exception e) when (NetworkError(e)) { /* segue com a loja da Steam */ }
        }

        try
        {
            var match = Best(await PsnSearchAsync(game.Title), game.Title);
            if (match != null) found |= await FromPsnAsync(store, game, match.Id, replace && !found);
        }
        catch (Exception e) when (NetworkError(e)) { }

        var appId = game.Source == "steam" ? game.AppId : null;
        if (appId == null)
        {
            try { appId = Best(await SteamSearchAsync(game.Title), game.Title)?.Id; }
            catch (Exception e) when (NetworkError(e)) { }
        }
        if (appId == null) return found;
        // o que o SteamGridDB já trocou não é trocado de novo
        return await FromSteamAsync(store, game, appId, replace && !found) || found;
    }

    /// <summary>Jogos parecidos com o nome, para você escolher de qual vêm as imagens.</summary>
    public static async Task<(List<ArtChoice> Items, string? Warning)> ChoicesAsync(Store store, string term)
    {
        var items = new List<ArtChoice>();
        string? warning = null;
        if (term.Trim().Length == 0) return (items, null);
        if (store.Settings.GridDbKey.Length > 0)
        {
            try
            {
                var games = (await GridDbGamesAsync(store, term)).Take(6);
                items.AddRange(await Task.WhenAll(games.Select(async g =>
                    g with { Thumb = await GridDbImageAsync(store, $"grids/game/{g.Id}?dimensions=512x512,1024x1024&{Still}", "thumb") })));
            }
            catch (Exception e) when (NetworkError(e))
            {
                warning = e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized }
                    ? "A chave do SteamGridDB não foi aceita" : "O SteamGridDB não respondeu";
            }
        }
        // as duas lojas ao mesmo tempo; se uma falhar, a outra aparece
        var psn = SearchShorteningAsync(PsnSearchAsync, term);
        var steam = SearchShorteningAsync(SteamSearchAsync, term);
        try { items.AddRange((await psn).Take(40)); }
        catch (Exception e) when (NetworkError(e)) { warning ??= "Sem resposta da PlayStation Store"; }
        try { items.AddRange((await steam).Take(10)); }
        catch (Exception e) when (NetworkError(e)) { warning ??= "Sem resposta da Steam. Confira a internet"; }
        return (Ranked(items, term), warning);
    }

    /// <summary>Troca as imagens pelas do resultado que você escolheu.</summary>
    public static async Task<bool> ApplyAsync(Store store, Game game, string source, string id)
    {
        // o código do produto vai parar num endereço: só letras, números, - e _
        if (id.Length == 0 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return false;
        try
        {
            if (source == "psn")
            {
                game.Logo = null; // o logo antigo podia ser de outro jogo
                if (!await FromPsnAsync(store, game, id, replace: true)) return false;
                if (game.Logo == null) await LogoFromSteamAsync(store, game);
                return true;
            }
            return source == "griddb"
                ? await FromGridDbAsync(store, game, "game/" + id, replace: true)
                : await FromSteamAsync(store, game, id, replace: true);
        }
        catch (Exception e) when (NetworkError(e)) { return false; }
    }

    /// <summary>Quando a PlayStation não tem o logo, pega o da Steam, só se o nome bater.</summary>
    private static async Task LogoFromSteamAsync(Store store, Game game)
    {
        game.Logo = null; // o logo antigo podia ser de outro jogo
        try
        {
            var match = Best(await SteamSearchAsync(game.Title), game.Title);
            if (match != null) game.Logo = await DownloadAsync(store, game.Id, "logo", $"{Cdn}{match.Id}/logo.png");
        }
        catch (Exception e) when (NetworkError(e)) { }
    }

    private static async Task<bool> FromPsnAsync(Store store, Game game, string id, bool replace)
    {
        var (square, wide) = PsnImages(await Http.GetStringAsync(Psn + "container/BR/pt/999/" + id));
        var found = false;

        async Task<string?> Get(string? current, string kind, string? url)
        {
            if (url == null || (current != null && !replace)) return current;
            var result = await DownloadAsync(store, game.Id, kind, url);
            if (result == null) return current;
            found = true;
            return result;
        }

        game.Cover = await Get(game.Cover, "cover", square);
        var page = await PsnPageAsync(id);
        // a arte que o PS5 usa na tela do jogo (com os personagens) vale mais que o fundo liso
        game.Hero = await Get(game.Hero, "hero", PsnHubArt(page) ?? wide);
        if (game.Logo == null || replace) game.Logo = await Get(game.Logo, "logo", PsnLogo(page));
        return found;
    }

    // o logo e a arte da tela do jogo só aparecem na página do produto (jogos de PS4 e PS5)
    private static async Task<string> PsnPageAsync(string id)
    {
        try { return await Http.GetStringAsync("https://store.playstation.com/pt-br/product/" + id); }
        catch (Exception e) when (NetworkError(e)) { return ""; }
    }

    private static string? PsnMedia(string page, string role)
    {
        var match = Regex.Match(page, "\"role\":\"" + role + "\",\"type\":\"IMAGE\",\"url\":\"(https://image\\.api\\.playstation\\.com/[^\"\\\\?]+)\"");
        return match.Success ? match.Groups[1].Value : null;
    }

    public static string? PsnLogo(string page) => PsnMedia(page, "LOGO") is { } url ? url + "?w=800" : null;

    public static string? PsnHubArt(string page) => PsnMedia(page, "GAMEHUB_COVER_ART") is { } url ? url + "?w=1920" : null;
    private static async Task<List<ArtChoice>> PsnSearchAsync(string title)
    {
        var term = CleanTerm(title).Replace("/", " ");
        if (term.Length == 0) return [];
        // a loja entrega uns 20 por vez: pede três páginas juntas
        var url = Psn + "tumbler/BR/pt/999/" + Uri.EscapeDataString(term) + "?suggested_size=30&mode=game&start=";
        var pages = await Task.WhenAll(new[] { 0, 20, 40 }.Select(start => Http.GetStringAsync(url + start)));
        return pages.SelectMany(page => ParsePsnSearch(page, term))
            .OrderByDescending(c => Relevance(c.Name, term))
            .DistinctBy(c => Normalize(c.Name))
            .ToList();
    }

    // tipo 10 é a arte quadrada do console; 12 e 13 são as artes de fundo
    private static string? Image(JsonElement item, params int[] types)
    {
        if (!item.TryGetProperty("images", out var images)) return null;
        foreach (var type in types)
            foreach (var image in images.EnumerateArray())
                if (image.GetProperty("type").GetInt32() == type) return image.GetProperty("url").GetString();
        return null;
    }

    public static (string? Square, string? Wide) PsnImages(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return (Image(doc.RootElement, 10), Image(doc.RootElement, 12, 13));
    }

    /// <summary>Só o que tem arte quadrada; um por nome. Primeiro quem tem o nome buscado, depois o jogo completo de PS5.</summary>
    public static List<ArtChoice> ParsePsnSearch(string json, string term = "")
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("links", out var links)) return [];
        string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        bool Ps5(JsonElement e) => e.TryGetProperty("playable_platform", out var list) && list.EnumerateArray().Any(x => x.GetString()?.StartsWith("PS5") == true);

        return links.EnumerateArray()
            .Where(e => Image(e, 10) != null)
            .OrderByDescending(e => Relevance(Text(e, "name"), term))
            .ThenByDescending(e => Text(e, "game_contentType") == "Jogo completo")
            .ThenByDescending(Ps5)
            .Select(e => new ArtChoice("psn", Text(e, "id"), Text(e, "name"), Psn + "container/BR/pt/999/" + Text(e, "id") + "/image?w=240&h=240"))
            .DistinctBy(c => Normalize(c.Name))
            .ToList();
    }

    // a loja nem sempre traz o nome exato primeiro (o GTA VI vinha em 16º): 2 = igual, 1 = começa igual
    private static int Relevance(string name, string term)
    {
        var wanted = Normalize(CleanTerm(term));
        if (wanted.Length == 0) return 0;
        if (Normalize(CleanTerm(name)) == wanted) return 1000;
        if (StartsWithWords(name, wanted)) return 900;
        // senão, vale quantas das palavras buscadas o nome tem
        var asked = Words(term);
        var found = Words(name).ToHashSet();
        return asked.Length == 0 ? 0 : 800 * asked.Count(found.Contains) / asked.Length;
    }

    private static string[] Words(string text) =>
        Regex.Split(CleanTerm(text), @"[^\p{L}\p{Nd}]+").Select(Normalize).Where(w => w.Length > 0).ToArray();

    /// <summary>Os nomes mais parecidos com o buscado primeiro, venham de que loja vierem.</summary>
    public static List<ArtChoice> Ranked(IEnumerable<ArtChoice> items, string term) =>
        items.OrderByDescending(i => Relevance(i.Name, term)).ToList(); // empate mantém a ordem da loja
    // o nome começa pelas palavras buscadas? "vi" não pode casar com o começo de "Vice City"
    private static bool StartsWithWords(string name, string wanted)
    {
        var start = "";
        foreach (var word in Regex.Split(CleanTerm(name), @"[^\p{L}\p{Nd}]+"))
        {
            start += Normalize(word);
            if (start.Length >= wanted.Length) return start == wanted;
        }
        return false;
    }

    /// <summary>Tira do nome o que atrapalha a busca: ™, versão do executável, abreviações.</summary>
    public static string CleanTerm(string title)
    {
        var text = Regex.Replace(title, @"[™®©℠]|\([^)]*\)", " ");
        text = Regex.Replace(text, @"[_.]|(?i)-?(win64|win32|x64|x86|shipping|launcher|client)\b", " ");
        text = Regex.Replace(text, @"(?i)\bgta\b", "Grand Theft Auto");
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    // sem resultado? tenta com menos palavras no fim
    private static async Task<List<ArtChoice>> SearchShorteningAsync(Func<string, Task<List<ArtChoice>>> search, string term)
    {
        var words = CleanTerm(term).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var count = words.Length; count > 0 && count >= words.Length - 2; count--)
        {
            var found = await search(string.Join(' ', words.Take(count)));
            if (found.Count > 0) return found;
        }
        return [];
    }

    private static async Task<bool> FromSteamAsync(Store store, Game game, string appId, bool replace)
    {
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

        var before = (game.Cover, game.Hero);
        game.Cover = await Get(game.Cover, "cover", $"{Cdn}{appId}/library_600x900_2x.jpg", $"{Cdn}{appId}/library_600x900.jpg");
        game.Hero = await Get(game.Hero, "hero", $"{Cdn}{appId}/library_hero.jpg");
        game.Logo = await Get(game.Logo, "logo", $"{Cdn}{appId}/logo.png");

        // Jogos novos guardam as imagens em outro endereço; usa os dados da loja.
        if (game.Cover == null || game.Hero == null || (replace && (game.Cover, game.Hero) == before))
        {
            var (header, background) = await DetailsAsync(appId);
            if (header != null && (game.Cover == null || game.Cover == before.Cover)) game.Cover = await Get(game.Cover, "cover", header);
            if (background != null && (game.Hero == null || game.Hero == before.Hero)) game.Hero = await Get(game.Hero, "hero", background);
        }
        return found;
    }

    private static async Task<bool> FromGridDbAsync(Store store, Game game, string path, bool replace)
    {
        var found = false;

        async Task<string?> Get(string? current, string kind, string query)
        {
            if (current != null && !replace) return current;
            var url = await GridDbImageAsync(store, query, "url");
            var result = url == null ? null : await DownloadAsync(store, game.Id, kind, url);
            if (result == null) return current;
            found = true;
            return result;
        }

        game.Cover = await Get(game.Cover, "cover", $"grids/{path}?dimensions=512x512,1024x1024&{Still}");
        game.Hero = await Get(game.Hero, "hero", $"heroes/{path}?{Still}");
        game.Logo = await Get(game.Logo, "logo", $"logos/{path}?types=static&nsfw=false&mimes=image/png");
        return found;
    }

    public static string Normalize(string s) =>
        new(s.Normalize(NormalizationForm.FormD).ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    // só aceita nome igual ou que comece igual, para não pôr a capa de outro jogo
    public static ArtChoice? Best(IReadOnlyList<ArtChoice> items, string title)
    {
        var wanted = Normalize(CleanTerm(title));
        if (wanted.Length == 0) return null;
        return items.FirstOrDefault(i => Normalize(i.Name) == wanted)
            ?? items.FirstOrDefault(i => StartsWithWords(i.Name, wanted));
    }

    private static async Task<List<ArtChoice>> SteamSearchAsync(string title) =>
        ParseSteamSearch(await Http.GetStringAsync("https://store.steampowered.com/api/storesearch/?l=portuguese&cc=BR&term=" + Uri.EscapeDataString(CleanTerm(title))));

    public static List<ArtChoice> ParseSteamSearch(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("items").EnumerateArray()
            .Select(i => new ArtChoice("steam", i.GetProperty("id").GetInt64().ToString(), i.GetProperty("name").GetString() ?? "",
                i.TryGetProperty("tiny_image", out var t) ? t.GetString() : null))
            .ToList();
    }

    private static async Task<string> GridDbAsync(Store store, string query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, GridDb + query);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", store.Settings.GridDbKey);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<List<ArtChoice>> GridDbGamesAsync(Store store, string title) =>
        ParseGridDbGames(await GridDbAsync(store, "search/autocomplete/" + Uri.EscapeDataString(title)));

    public static List<ArtChoice> ParseGridDbGames(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(i => new ArtChoice("griddb", i.GetProperty("id").GetInt64().ToString(), i.GetProperty("name").GetString() ?? "", null))
            .ToList();
    }

    /// <summary>Primeira imagem da lista (campo "url" ou "thumb"), ou nada.</summary>
    public static string? FirstImage(string json, string field)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
            if (item.TryGetProperty(field, out var value)) return value.GetString();
        return null;
    }

    private static async Task<string?> GridDbImageAsync(Store store, string query, string field)
    {
        try { return FirstImage(await GridDbAsync(store, query), field); }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return null; }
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
        catch (Exception e) when (NetworkError(e))
        {
            return (null, null);
        }
    }

    private static async Task<string?> DownloadAsync(Store store, string gameId, string kind, string url)
    {
        try
        {
            using var response = await Http.GetAsync(url);
            var type = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || type?.StartsWith("image/") != true) return null;
            var extension = type == "image/png" ? ".png" : ".jpg";
            // nome novo a cada download para a tela não mostrar a imagem antiga em cache
            var name = $"{gameId}-{kind}-{DateTime.UtcNow.Ticks:x}{extension}";
            await File.WriteAllBytesAsync(Path.Combine(store.ArtDir, name), await response.Content.ReadAsByteArrayAsync());
            return Url(name);
        }
        catch (Exception e) when (NetworkError(e))
        {
            return null;
        }
    }
}
