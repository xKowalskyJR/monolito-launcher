using System.IO.Compression;
using System.Text.Json;

namespace Monolito;

/// <summary>Biblioteca, horas, capas e perfil num arquivo só. Os jogos não vão junto.</summary>
public static class Backup
{
    private static readonly string[] Images = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"];
    private const long MaxImage = 30_000_000, MaxTotal = 2_000_000_000;

    public static void Export(Store store, string file)
    {
        var temp = file + ".tmp";
        using (var zip = new ZipArchive(File.Create(temp), ZipArchiveMode.Create))
        {
            void Json(string name, object value)
            {
                using var stream = zip.CreateEntry(name).Open();
                JsonSerializer.Serialize(stream, value, Store.Json);
            }
            Json("library.json", store.Games);
            // a chave do SteamGridDB é pessoal: não vai no arquivo
            var settings = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(store.Settings, Store.Json), Store.Json)!;
            settings.GridDbKey = "";
            Json("settings.json", settings);
            foreach (var image in Directory.EnumerateFiles(store.ArtDir))
                if (Images.Contains(Path.GetExtension(image).ToLowerInvariant()))
                    zip.CreateEntryFromFile(image, "art/" + Path.GetFileName(image), CompressionLevel.NoCompression);
        }
        File.Move(temp, file, true);
    }

    public static void Import(Store store, string file)
    {
        var wrong = new InvalidOperationException("Esse arquivo não é um backup do Monólito.");
        List<Game> games;
        Settings settings;
        ZipArchive zip;
        try { zip = ZipFile.OpenRead(file); }
        catch (InvalidDataException) { throw wrong; }
        using (zip)
        {
            T Read<T>(string name)
            {
                var entry = zip.GetEntry(name);
                if (entry == null || entry.Length > MaxImage) throw wrong;
                using var stream = entry.Open();
                try { return JsonSerializer.Deserialize<T>(stream, Store.Json) ?? throw wrong; }
                catch (JsonException) { throw wrong; }
            }
            games = Read<List<Game>>("library.json");
            settings = Read<Settings>("settings.json");

            // só imagens, direto na pasta de capas: nada de caminho vindo do arquivo
            var images = zip.Entries.Where(e => e.FullName == "art/" + e.Name && e.Name == Path.GetFileName(e.Name)
                && Images.Contains(Path.GetExtension(e.Name).ToLowerInvariant()) && e.Length <= MaxImage).ToList();
            if (images.Sum(e => e.Length) > MaxTotal) throw wrong;

            // o que existe hoje fica guardado, caso o arquivo escolhido seja o errado
            Export(store, Path.Combine(store.DataDir, "antes-de-importar.zip"));
            foreach (var image in images) image.ExtractToFile(Path.Combine(store.ArtDir, image.Name), true);
        }
        settings.GridDbKey = store.Settings.GridDbKey;
        settings.Autostart = store.Settings.Autostart;
        store.Replace(games, settings);
    }
}
