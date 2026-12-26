using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Monolito;

public sealed record Release(Version Version, string AssetUrl, long Size, string? Sha256);

/// <summary>
/// Atualização de quem não tem o código do projeto (versão portátil): baixa o zip da última release,
/// confere, e troca os arquivos. Repositório privado: usa o login que o git já guarda neste PC.
/// </summary>
public static class Releases
{
    private const string Latest = "https://api.github.com/repos/xKowalskyJR/monolito-launcher/releases/latest";
    private const string Package = "Monolito-portable.zip"; // nome antigo, sem a versão
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static Release? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var version)) return null;
        // primeiro o zip com a versão da própria tag, depois o nome antigo; nunca o de outra versão
        var assets = doc.RootElement.GetProperty("assets").EnumerateArray().ToList();
        foreach (var name in new[] { $"Monolito-portable-{tag.TrimStart('v')}.zip", Package })
        foreach (var asset in assets)
        {
            if (asset.GetProperty("name").GetString() != name) continue;
            var digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()! : "";
            return new Release(version, asset.GetProperty("url").GetString()!, asset.GetProperty("size").GetInt64(),
                digest.StartsWith("sha256:") ? digest[7..] : null);
        }
        return null;
    }

    public static async Task<Release> LatestAsync()
    {
        try
        {
            using var response = await GetAsync(Latest, "application/vnd.github+json", CancellationToken.None);
            return Parse(await response.Content.ReadAsStringAsync())
                ?? throw new InvalidOperationException("A última versão publicada não tem o pacote portátil.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException("Sem resposta do GitHub. Confira a internet.");
        }
    }

    /// <summary>Baixa o pacote, confere tamanho, assinatura SHA-256 e versão, e só então troca os arquivos.</summary>
    public static async Task InstallAsync(Release release, string folder, Action<int, string> progress)
    {
        var work = Path.Combine(Path.GetTempPath(), "monolito-att-" + Guid.NewGuid().ToString("n")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            var zip = Path.Combine(work, Package);
            try { await DownloadAsync(release, zip, progress); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
            {
                throw new InvalidOperationException("O download parou no meio. Tento de novo na próxima abertura.");
            }

            progress(88, "Conferindo o pacote…");
            var files = Path.Combine(work, "novo");
            await Task.Run(() => Unpack(release, zip, files));
            var exe = Directory.GetFiles(files, "Monolito.exe", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new InvalidOperationException("O pacote baixado não tem o Monólito.");
            var inside = FileVersionInfo.GetVersionInfo(exe);
            if (new Version(inside.FileMajorPart, inside.FileMinorPart, inside.FileBuildPart) != release.Version)
                throw new InvalidOperationException("O pacote baixado não é da versão anunciada.");

            progress(94, "Instalando…");
            Updater.Swap(Path.GetDirectoryName(exe)!, folder);
            progress(100, "Reiniciando…");
        }
        finally
        {
            try { Directory.Delete(work, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // sobra no TEMP
        }
    }

    private static void Unpack(Release release, string zip, string to)
    {
        using (var stream = File.OpenRead(zip))
        {
            if (stream.Length != release.Size
                || (release.Sha256 != null && !Convert.ToHexString(SHA256.HashData(stream)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("O download veio incompleto ou alterado. Nada foi trocado.");
        }
        ZipFile.ExtractToDirectory(zip, to);
    }

    private static async Task DownloadAsync(Release release, string to, Action<int, string> progress)
    {
        // o prazo recomeça a cada pedaço: internet lenta pode, parada não
        using var stall = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response = await GetAsync(release.AssetUrl, "application/octet-stream", stall.Token);
        await using var from = await response.Content.ReadAsStreamAsync(stall.Token);
        await using var file = File.Create(to);
        var buffer = new byte[128 * 1024];
        long done = 0, shown = -1;
        int read;
        while ((read = await from.ReadAsync(buffer, stall.Token)) > 0)
        {
            stall.CancelAfter(TimeSpan.FromSeconds(30));
            await file.WriteAsync(buffer.AsMemory(0, read), stall.Token);
            done += read;
            var percent = release.Size > 0 ? Math.Min(100, done * 100 / release.Size) : 0;
            if (percent == shown) continue;
            shown = percent;
            progress(5 + (int)(percent * 0.8), $"Baixando… {done / 1048576.0:0} de {release.Size / 1048576.0:0} MB");
        }
    }

    // sem login primeiro; se o GitHub recusar (repositório privado), tenta com o login do git
    private static async Task<HttpResponseMessage> GetAsync(string url, string accept, CancellationToken cancel)
    {
        async Task<HttpResponseMessage> Send(string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Monolito");
            request.Headers.Accept.ParseAdd(accept);
            // o login só vai para a API do GitHub (o .NET o retira em redirecionamentos)
            if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        }

        var response = await Send(null);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound
            && new Uri(url) is { Scheme: "https", Host: "api.github.com" })
        {
            var token = await Updater.GitLoginAsync();
            if (token != null)
            {
                response.Dispose();
                response = await Send(token);
            }
        }
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new InvalidOperationException(status == HttpStatusCode.NotFound
            ? "Não consegui ver as versões no GitHub. Entre na sua conta pelo git neste PC."
            : $"O GitHub recusou o pedido ({(int)status}). Tente mais tarde.");
    }
}
