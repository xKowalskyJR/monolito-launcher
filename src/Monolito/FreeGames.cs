using System.Text.Json;

namespace Monolito;

public sealed record FreeGame(string Title, string Image, string Url, DateTimeOffset Until, string? Price);

/// <summary>Jogos de graça na Epic, pela lista pública que a própria loja usa.</summary>
public static class FreeGames
{
    private const string Address = "https://store-site-backend-static.ak.epicgames.com/freeGamesPromotions?locale=pt-BR&country=BR&allowCountries=BR";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static (DateTimeOffset At, List<FreeGame> Games)? _kept;

    public static async Task<List<FreeGame>> FetchAsync()
    {
        // a lista muda poucas vezes por semana
        if (_kept is not { } kept || DateTimeOffset.UtcNow - kept.At > TimeSpan.FromHours(3))
        {
            var json = await Http.GetStringAsync(Address);
            _kept = kept = (DateTimeOffset.UtcNow, Parse(json, DateTimeOffset.UtcNow));
        }
        return kept.Games.Where(g => g.Until > DateTimeOffset.UtcNow).ToList();
    }

    /// <summary>Só o que está de graça agora (100% de desconto dentro do prazo).</summary>
    public static List<FreeGame> Parse(string json, DateTimeOffset now)
    {
        var games = new List<FreeGame>();
        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.GetProperty("data").GetProperty("Catalog").GetProperty("searchStore").GetProperty("elements").EnumerateArray())
        {
            if (Until(e, now) is not { } until) continue;
            var title = Text(e, "title");
            if (title == null) continue;
            var images = e.TryGetProperty("keyImages", out var keys) && keys.ValueKind == JsonValueKind.Array
                ? keys.EnumerateArray().ToList() : [];
            var image = new[] { "OfferImageWide", "DieselStoreFrontWide", "Thumbnail", "OfferImageTall" }
                .Select(type => images.FirstOrDefault(i => Text(i, "type") == type))
                .Select(i => i.ValueKind == JsonValueKind.Object ? Text(i, "url") : null)
                .FirstOrDefault(u => u != null) ?? "";
            string? price = null;
            if (e.TryGetProperty("price", out var p) && p.TryGetProperty("totalPrice", out var total)
                && total.TryGetProperty("fmtPrice", out var fmt) && Text(fmt, "originalPrice") is { } original
                && original.Any(c => c is >= '1' and <= '9')) price = original.Replace(' ', ' ');
            games.Add(new FreeGame(title, image, Page(e), until, price));
        }
        return games;
    }

    private static DateTimeOffset? Until(JsonElement e, DateTimeOffset now)
    {
        if (!e.TryGetProperty("promotions", out var promotions) || promotions.ValueKind != JsonValueKind.Object
            || !promotions.TryGetProperty("promotionalOffers", out var groups)) return null;
        foreach (var group in groups.EnumerateArray())
            foreach (var offer in group.GetProperty("promotionalOffers").EnumerateArray())
                if (offer.GetProperty("discountSetting").GetProperty("discountPercentage").GetInt32() == 0 // 0 = paga 0%
                    && DateTimeOffset.TryParse(Text(offer, "startDate"), out var start) && start <= now
                    && DateTimeOffset.TryParse(Text(offer, "endDate"), out var end) && end > now)
                    return end;
        return null;
    }

    private static string Page(JsonElement e)
    {
        string? Slug(JsonElement list) => list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(m => Text(m, "pageSlug")).FirstOrDefault(s => !string.IsNullOrEmpty(s)) : null;
        var slug = e.TryGetProperty("catalogNs", out var ns) && ns.TryGetProperty("mappings", out var mappings) ? Slug(mappings) : null;
        slug ??= e.TryGetProperty("offerMappings", out var offers) ? Slug(offers) : null;
        slug ??= Text(e, "productSlug")?.Replace("/home", "");
        // nada de "[]" ou endereço estranho vindo de fora
        return slug != null && slug.Length > 0 && slug.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? "https://store.epicgames.com/pt-BR/p/" + slug
            : "https://store.epicgames.com/pt-BR/free-games";
    }

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
