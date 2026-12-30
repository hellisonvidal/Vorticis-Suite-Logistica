using System.Net.Http.Headers;
using System.Text.Json;
using Vorticis.Domain.Comum;

namespace Vorticis.Application.Sistema;

public sealed record InfoAtualizacao(
    string VersaoAtual,
    string VersaoDisponivel,
    bool HaNovaVersao,
    string Titulo,
    string Notas,
    string UrlPagina,
    string? UrlInstalador,
    string? NomeInstalador);

public interface IClienteAtualizacao
{
    Task<string> ObterJsonUltimaReleaseAsync(CancellationToken ct = default);
    Task BaixarArquivoAsync(string url, string caminhoDestino, CancellationToken ct = default);
}

public sealed class ClienteAtualizacaoGitHub(HttpClient? http = null) : IClienteAtualizacao
{
    public const string UrlUltimaRelease = "https://api.github.com/repos/hellisonvidal/Vorticis-Suite-Logistica/releases/latest";

    private HttpClient CriarHttp()
    {
        var cli = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        if (cli.DefaultRequestHeaders.UserAgent.Count == 0)
            cli.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("VorticisSuiteLogistica", "1.0"));
        if (!cli.DefaultRequestHeaders.Accept.Any(a => a.MediaType == "application/vnd.github+json"))
            cli.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return cli;
    }

    public async Task<string> ObterJsonUltimaReleaseAsync(CancellationToken ct = default)
    {
        var proprio = http is null;
        var cli = CriarHttp();
        try
        {
            using var r = await cli.GetAsync(UrlUltimaRelease, ct);
            r.EnsureSuccessStatusCode();
            return await r.Content.ReadAsStringAsync(ct);
        }
        finally { if (proprio) cli.Dispose(); }
    }

    public async Task BaixarArquivoAsync(string url, string caminhoDestino, CancellationToken ct = default)
    {
        var proprio = http is null;
        var cli = CriarHttp();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(caminhoDestino)!);
            using var r = await cli.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            r.EnsureSuccessStatusCode();
            await using var origem = await r.Content.ReadAsStreamAsync(ct);
            await using var destino = File.Create(caminhoDestino);
            await origem.CopyToAsync(destino, ct);
        }
        finally { if (proprio) cli.Dispose(); }
    }
}

/// <summary>
/// Verifica novas versões publicadas no GitHub Releases (hellisonvidal/Vorticis-Suite-Logistica),
/// compara versões semânticas e baixa o instalador para atualização por dentro do próprio sistema.
/// </summary>
public static class ServicoAtualizacao
{
    public static bool EhMaisNova(string versaoAtual, string versaoDisponivel)
    {
        static Version? Parse(string s)
        {
            var limpa = (s ?? "").Trim().TrimStart('v', 'V').Split('-', '+')[0];
            return Version.TryParse(limpa, out var v) ? v : null;
        }
        var a = Parse(versaoAtual);
        var d = Parse(versaoDisponivel);
        return a is not null && d is not null && d > a;
    }

    public static InfoAtualizacao LerReleaseGitHub(string versaoAtual, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        var disp = tag.Trim().TrimStart('v', 'V');
        var titulo = root.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString()) ? n.GetString()! : tag;
        var notas = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        var html = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? "https://github.com/hellisonvidal/Vorticis-Suite-Logistica/releases" : "";

        string? urlExe = null, nomeExe = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var nome = a.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                var dl = a.TryGetProperty("browser_download_url", out var au) ? au.GetString() : null;
                if (!string.IsNullOrWhiteSpace(dl) && nome.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    urlExe = dl;
                    nomeExe = nome;
                    break;
                }
            }
        }

        return new InfoAtualizacao(versaoAtual, disp, EhMaisNova(versaoAtual, disp), titulo, notas, html, urlExe, nomeExe);
    }

    public static async Task<Resultado<InfoAtualizacao>> VerificarAsync(
        string versaoAtual, IClienteAtualizacao? cliente = null, CancellationToken ct = default)
    {
        try
        {
            var cli = cliente ?? new ClienteAtualizacaoGitHub();
            var json = await cli.ObterJsonUltimaReleaseAsync(ct);
            return Resultado<InfoAtualizacao>.Ok(LerReleaseGitHub(versaoAtual, json));
        }
        catch (Exception ex)
        {
            return Resultado<InfoAtualizacao>.Falha($"Não foi possível verificar atualizações: {ex.Message}");
        }
    }

    public static async Task<Resultado<string>> BaixarInstaladorAsync(
        InfoAtualizacao info, string? pastaDestino = null, IClienteAtualizacao? cliente = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.UrlInstalador))
            return Resultado<string>.Falha("Esta versão ainda não possui instalador anexado; abra a página da versão para baixar manualmente.");
        try
        {
            var pasta = pastaDestino ?? Path.Combine(Path.GetTempPath(), "VorticisAtualizacao");
            var nome = string.IsNullOrWhiteSpace(info.NomeInstalador) ? $"Setup-VorticisSuiteLogistica-{info.VersaoDisponivel}.exe" : info.NomeInstalador;
            var caminho = Path.Combine(pasta, nome);
            await (cliente ?? new ClienteAtualizacaoGitHub()).BaixarArquivoAsync(info.UrlInstalador, caminho, ct);
            return Resultado<string>.Ok(caminho);
        }
        catch (Exception ex)
        {
            return Resultado<string>.Falha($"Falha ao baixar o instalador: {ex.Message}");
        }
    }
}
