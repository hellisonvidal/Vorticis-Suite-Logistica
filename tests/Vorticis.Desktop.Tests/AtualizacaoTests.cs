using Vorticis.Application.Sistema;

namespace Vorticis.Desktop.Tests;

public sealed class AtualizacaoTests
{
    private sealed class ClienteFalso(string json, byte[]? bytesInstalador = null) : IClienteAtualizacao
    {
        public string? UltimaUrlBaixada { get; private set; }

        public Task<string> ObterJsonUltimaReleaseAsync(CancellationToken ct = default) => Task.FromResult(json);

        public async Task BaixarArquivoAsync(string url, string caminhoDestino, CancellationToken ct = default)
        {
            UltimaUrlBaixada = url;
            Directory.CreateDirectory(Path.GetDirectoryName(caminhoDestino)!);
            await File.WriteAllBytesAsync(caminhoDestino, bytesInstalador ?? [0x4D, 0x5A], ct);
        }
    }

    [Theory]
    [InlineData("0.7.0", "0.8.0", true)]
    [InlineData("0.8.0", "v0.8.1", true)]
    [InlineData("0.8.0", "0.8.0", false)]
    [InlineData("0.9.0", "0.8.0", false)]
    public void Comparacao_de_versoes_identifica_quando_ha_atualizacao(string atual, string disponivel, bool esperado) =>
        Assert.Equal(esperado, ServicoAtualizacao.EhMaisNova(atual, disponivel));

    [Fact]
    public async Task Verifica_ultima_release_e_baixa_instalador_exe()
    {
        const string json = """
        {
          "tag_name": "v0.8.0",
          "name": "Vorticis Suite Logística v0.8.0",
          "body": "Novidades da versão 0.8.0",
          "html_url": "https://github.com/hellisonvidal/Vorticis-Suite-Logistica/releases/tag/v0.8.0",
          "assets": [
            { "name": "notas.txt", "browser_download_url": "https://example.invalid/notas.txt" },
            { "name": "Setup-VorticisSuiteLogistica-0.8.0.exe", "browser_download_url": "https://example.invalid/Setup-VorticisSuiteLogistica-0.8.0.exe" }
          ]
        }
        """;
        var cliente = new ClienteFalso(json);

        var ver = await ServicoAtualizacao.VerificarAsync("0.7.0", cliente, TestContext.Current.CancellationToken);
        Assert.True(ver.Sucesso);
        var info = ver.Valor!;
        Assert.True(info.HaNovaVersao);
        Assert.Equal("0.8.0", info.VersaoDisponivel);
        Assert.Equal("Setup-VorticisSuiteLogistica-0.8.0.exe", info.NomeInstalador);
        Assert.Equal("https://example.invalid/Setup-VorticisSuiteLogistica-0.8.0.exe", info.UrlInstalador);

        var pasta = Path.Combine(Path.GetTempPath(), $"vorticis-upd-{Guid.NewGuid():N}");
        try
        {
            var dl = await ServicoAtualizacao.BaixarInstaladorAsync(info, pasta, cliente, TestContext.Current.CancellationToken);
            Assert.True(dl.Sucesso);
            Assert.True(File.Exists(dl.Valor!));
            Assert.Equal("https://example.invalid/Setup-VorticisSuiteLogistica-0.8.0.exe", cliente.UltimaUrlBaixada);
        }
        finally
        {
            if (Directory.Exists(pasta)) Directory.Delete(pasta, true);
        }
    }
}
