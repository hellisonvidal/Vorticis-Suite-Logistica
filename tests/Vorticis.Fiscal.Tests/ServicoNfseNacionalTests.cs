using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Vorticis.Fiscal.Nfse;
using Vorticis.Fiscal.Sefaz;

namespace Vorticis.Fiscal.Tests;

/// <summary>Sefin Nacional simulada: autoriza devolvendo uma NFS-e com a DPS recebida dentro (como a real), ou rejeita.</summary>
internal sealed class ClienteNfseFalso : IClienteNfseNacional
{
    public List<string> DpsEnviadas { get; } = [];
    public List<string> Pedidos { get; } = [];
    public string[]? Rejeitar { get; set; }
    public bool SemComunicacao { get; set; }
    private int _n;

    public Task<RespostaNfse> EmitirAsync(int ambiente, string dpsAssinada, CancellationToken ct = default)
    {
        DpsEnviadas.Add(dpsAssinada);
        if (SemComunicacao) throw new ErroComunicacaoSefaz("Sem comunicação com a NFS-e nacional.");
        if (Rejeitar is { } erros) return Task.FromResult(new RespostaNfse(false, null, null, null, erros, "{}"));
        var dps = XElement.Parse(dpsAssinada);
        XNamespace ns = GeradorNfseNacional.Ns;
        var cnpj = dps.Descendants(ns + "prest").Single().Element(ns + "CNPJ")!.Value;
        var numero = ++_n;
        var chave = "35095022" + cnpj + numero.ToString("D28");
        chave = chave[..50];
        var nfse = new XElement(ns + "NFSe", new XAttribute("versao", "1.00"),
            new XElement(ns + "infNFSe", new XAttribute("Id", "NFS" + chave),
                new XElement(ns + "xLocEmi", "Campinas"), new XElement(ns + "nNFSe", numero),
                new XElement(ns + "dhProc", DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz")), new XElement(ns + "cStat", 100),
                new XElement(ns + "emit", new XElement(ns + "CNPJ", cnpj), new XElement(ns + "xNome", "Empresa de Teste LTDA")),
                dps));
        return Task.FromResult(new RespostaNfse(true, chave, nfse.ToString(SaveOptions.DisableFormatting), "DPS", [], "{}"));
    }

    public Task<RespostaEventoNfse> CancelarAsync(int ambiente, string chave, string pedidoAssinado, CancellationToken ct = default)
    {
        Pedidos.Add(pedidoAssinado);
        if (Rejeitar is { } erros) return Task.FromResult(new RespostaEventoNfse(false, null, erros, "{}"));
        return Task.FromResult(new RespostaEventoNfse(true, "<evento><cStat>135</cStat></evento>", [], "{}"));
    }
}

public class ServicoNfseNacionalTests(BancoDeTeste db) : IClassFixture<BancoDeTeste>
{
    private const string CnpjEmpresa = "04252011000110";

    private static X509Certificate2 Certificado()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Empresa de Teste LTDA, OU=" + CnpjEmpresa, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static NovaNfse Pedido(decimal valor = 1500m) => new(
        new TomadorDps("11144477735", "Cliente Teste", "3550308", "01001-000", "Rua A", "10", "Centro", "cliente@teste.com"),
        "Serviço de transporte intermunicipal", valor, new DateOnly(2026, 12, 29), "070101");

    private async Task<(long Empresa, long Usuario)> PrepararAsync(string cnpj = CnpjEmpresa, bool configurar = true)
    {
        BancoDeTeste.ExigirBanco();
        var empresa = await db.CriarEmpresaAsync(cnpj);
        var admin = await db.AdminAsync();
        if (configurar)
        {
            var r = await db.App.Fiscal().Nfse.GravarConfiguracaoAsync(empresa, new ConfiguracaoNfse(CodigoMunicipioEmissor: "3550308", OptanteSimples: 3, CodigoTribNacional: "070101"),
                                                                     admin, TestContext.Current.CancellationToken);
            Assert.True(r.Sucesso, string.Join("; ", r.Erros));
        }
        return (empresa, admin);
    }

    [Fact]
    public async Task Configuracao_sugere_o_municipio_da_empresa_e_valida_o_que_grava()
    {
        var (empresa, admin) = await PrepararAsync(configurar: false);
        var nfse = db.App.Fiscal().Nfse;
        var ct = TestContext.Current.CancellationToken;

        var padrao = (await nfse.ConfiguracaoAsync(empresa, admin, ct)).Valor;
        Assert.Equal("3550308", padrao.CodigoMunicipioEmissor);
        Assert.Equal(2, padrao.Ambiente);   // homologação (produção restrita) por padrão

        var ruim = await nfse.GravarConfiguracaoAsync(empresa, padrao with { Ambiente = 3, Serie = 0, CodigoMunicipioEmissor = "12", CodigoTribNacional = "07", AliquotaIss = 9 }, admin, ct);
        Assert.False(ruim.Sucesso);
        Assert.Contains(ruim.Erros, e => e.Contains("Ambiente"));
        Assert.Contains(ruim.Erros, e => e.Contains("série"));
        Assert.Contains(ruim.Erros, e => e.Contains("município"));
        Assert.Contains(ruim.Erros, e => e.Contains("6 dígitos"));
        Assert.Contains(ruim.Erros, e => e.Contains("alíquota"));

        Assert.True((await nfse.GravarConfiguracaoAsync(empresa, padrao with { Serie = 7, ProximoNumero = 100 }, admin, ct)).Sucesso);
        var gravada = (await nfse.ConfiguracaoAsync(empresa, admin, ct)).Valor;
        Assert.Equal((7, 100L), (gravada.Serie, gravada.ProximoNumero));
    }

    [Fact]
    public async Task Emissao_autorizada_grava_avanca_a_numeracao_e_escritura_no_fiscal()
    {
        var (empresa, admin) = await PrepararAsync("11222333000181");
        var fiscal = db.App.Fiscal();
        var ct = TestContext.Current.CancellationToken;
        using var cert = Certificado();
        var sefin = new ClienteNfseFalso();

        var r = await fiscal.Nfse.EmitirAsync(empresa, Pedido(), cert, admin, sefin, ct);

        Assert.True(r.Sucesso, string.Join("; ", r.Erros));
        Assert.Null(r.Valor.Aviso);
        Assert.Equal(1, r.Valor.Nota.NumeroDps);
        Assert.Equal(50, r.Valor.Nota.Chave.Length);
        Assert.Equal((1.50m, 13.50m), (r.Valor.Nota.Ibs, r.Valor.Nota.Cbs));
        var dpsEnviada = Assert.Single(sefin.DpsEnviadas);
        Assert.True(GeradorNfseNacional.VerificarAssinatura(dpsEnviada));
        Assert.Contains("<IBSCBS>", dpsEnviada);
        Assert.Contains("<vIBS>1.50</vIBS>", dpsEnviada);
        Assert.Contains("<vCBS>13.50</vCBS>", dpsEnviada);
        Assert.Equal(2L, (await fiscal.Nfse.ConfiguracaoAsync(empresa, admin, ct)).Valor.ProximoNumero);

        var notas = (await fiscal.Nfse.ListarAsync(empresa, admin, ct: ct)).Valor;
        var listada = Assert.Single(notas);
        Assert.Equal(r.Valor.Nota.Chave, listada.Chave);
        Assert.Equal((1.50m, 13.50m), (listada.Ibs, listada.Cbs));

        var escriturada = (await fiscal.Documentos.ConsultarAsync(empresa, new Vorticis.Fiscal.Documentos.FiltroDocumentos(), admin, ct)).Valor
            .Single(d => d.Chave == r.Valor.Nota.Chave);
        Assert.Equal(Vorticis.Fiscal.Documentos.ModeloDocumento.NFSe, escriturada.Modelo);
        Assert.Equal(Vorticis.Fiscal.Documentos.TipoOperacao.Saida, escriturada.Operacao);
        Assert.Equal(1500m, escriturada.Totais.Total);

        var xml = await fiscal.Nfse.ObterXmlAsync(empresa, r.Valor.Nota.Id, admin, ct);
        Assert.Contains("<nNFSe>1</nNFSe>", xml.Valor.Xml);

        var segunda = await fiscal.Nfse.EmitirAsync(empresa, Pedido(200m), cert, admin, sefin, ct);
        Assert.Equal(2, segunda.Valor.Nota.NumeroDps);
        Assert.Equal(1, await db.EscalarAsync<long>("SELECT count(*) FROM fiscal.nfse_transmissao WHERE empresa_id = @e AND sucesso", ("e", empresa)) - 1);
    }

    [Fact]
    public async Task Rejeicao_nao_grava_nem_avanca_a_numeracao_mas_fica_no_historico()
    {
        var (empresa, admin) = await PrepararAsync("45997418000153");
        var fiscal = db.App.Fiscal();
        var ct = TestContext.Current.CancellationToken;
        using var cert = Certificado();

        var r = await fiscal.Nfse.EmitirAsync(empresa, Pedido(), cert, admin, new ClienteNfseFalso { Rejeitar = ["E0312 – CNPJ do prestador não habilitado"] }, ct);

        Assert.False(r.Sucesso);
        Assert.Contains(r.Erros, e => e.Contains("E0312"));
        Assert.Empty((await fiscal.Nfse.ListarAsync(empresa, admin, ct: ct)).Valor);
        Assert.Equal(1L, (await fiscal.Nfse.ConfiguracaoAsync(empresa, admin, ct)).Valor.ProximoNumero);
        Assert.Equal(1L, await db.EscalarAsync<long>("SELECT count(*) FROM fiscal.nfse_transmissao WHERE empresa_id = @e AND NOT sucesso", ("e", empresa)));

        var semRede = await fiscal.Nfse.EmitirAsync(empresa, Pedido(), cert, admin, new ClienteNfseFalso { SemComunicacao = true }, ct);
        Assert.False(semRede.Sucesso);
        Assert.Contains("Sem comunicação", semRede.Erros[0]);
    }

    [Fact]
    public async Task Dados_invalidos_sao_recusados_antes_de_transmitir_e_exigem_configuracao()
    {
        var (empresa, admin) = await PrepararAsync("34028316000103", configurar: false);
        var fiscal = db.App.Fiscal();
        var ct = TestContext.Current.CancellationToken;
        using var cert = Certificado();
        var sefin = new ClienteNfseFalso();

        // a configuração sugere o município, mas falta gravar: o código de tributação não existe ainda
        var r = await fiscal.Nfse.EmitirAsync(empresa, Pedido() with { CodigoTribNacional = null }, cert, admin, sefin, ct);
        Assert.False(r.Sucesso);
        Assert.Contains(r.Erros, e => e.Contains("6 dígitos"));
        Assert.Empty(sefin.DpsEnviadas);

        var tomadorRuim = await fiscal.Nfse.EmitirAsync(empresa, Pedido() with { Tomador = new TomadorDps("123", "") }, cert, admin, sefin, ct);
        Assert.Contains(tomadorRuim.Erros, e => e.Contains("tomador"));
        Assert.Empty(sefin.DpsEnviadas);
    }

    [Fact]
    public async Task Cancelamento_registra_o_evento_cancela_a_nota_e_o_documento_fiscal()
    {
        var (empresa, admin) = await PrepararAsync("60746948000112");
        var fiscal = db.App.Fiscal();
        var ct = TestContext.Current.CancellationToken;
        using var cert = Certificado();
        var sefin = new ClienteNfseFalso();
        var nota = (await fiscal.Nfse.EmitirAsync(empresa, Pedido(), cert, admin, sefin, ct)).Valor.Nota;

        var curta = await fiscal.Nfse.CancelarAsync(empresa, nota.Id, 1, "curta", cert, admin, sefin, ct);
        Assert.False(curta.Sucesso);
        Assert.Empty(sefin.Pedidos);

        var ok = await fiscal.Nfse.CancelarAsync(empresa, nota.Id, 1, "Valor do serviço digitado errado", cert, admin, sefin, ct);
        Assert.True(ok.Sucesso, string.Join("; ", ok.Erros));
        Assert.True(GeradorNfseNacional.VerificarAssinatura(Assert.Single(sefin.Pedidos)));
        Assert.True((await fiscal.Nfse.ListarAsync(empresa, admin, ct: ct)).Valor.Single().Cancelada);
        Assert.Equal("CANCELADA", await db.EscalarAsync<string>("SELECT situacao FROM fiscal.documento WHERE empresa_id = @e AND chave_acesso = @c", ("e", empresa), ("c", nota.Chave)));

        var denovo = await fiscal.Nfse.CancelarAsync(empresa, nota.Id, 1, "Valor do serviço digitado errado", cert, admin, sefin, ct);
        Assert.Contains("já está cancelada", denovo.Erros[0]);
    }

    [Fact]
    public async Task Sem_acesso_a_empresa_nada_e_permitido()
    {
        var (empresa, _) = await PrepararAsync("07526557000100");
        var intruso = await db.EscalarAsync<long>("INSERT INTO core.usuario (login, nome, senha_hash) VALUES ('intruso_nfse', 'Intruso', 'x') RETURNING id");
        var nfse = db.App.Fiscal().Nfse;
        var ct = TestContext.Current.CancellationToken;
        using var cert = Certificado();

        Assert.False((await nfse.EmitirAsync(empresa, Pedido(), cert, intruso, new ClienteNfseFalso(), ct)).Sucesso);
        Assert.False((await nfse.ListarAsync(empresa, intruso, ct: ct)).Sucesso);
        Assert.False((await nfse.GravarConfiguracaoAsync(empresa, new ConfiguracaoNfse(CodigoMunicipioEmissor: "3550308"), intruso, ct)).Sucesso);
    }
}
