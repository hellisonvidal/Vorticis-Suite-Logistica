using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Vorticis.Fiscal.Documentos;
using Vorticis.Fiscal.Nfe;
using Vorticis.Fiscal.Sefaz;

namespace Vorticis.Fiscal.Tests;

internal sealed class ClienteNfeSefazFalso : IClienteNfeSefaz
{
    public List<(int TipoEmissao, string Xml)> Envios { get; } = [];
    public List<string> Eventos { get; } = [];
    public bool FalharEmissaoNormal { get; set; }
    public int CStatAutorizacao { get; set; } = 100;
    public int CStatEvento { get; set; } = 135;
    public int CStatConsulta { get; set; } = 100;
    public int CStatInutilizacao { get; set; } = 102;

    public Task<RespostaAutorizacaoNfe> AutorizarAsync(string uf, int ambiente, int tipoEmissao, string xmlEnviNfe, CancellationToken ct = default)
    {
        Envios.Add((tipoEmissao, xmlEnviNfe));
        if (FalharEmissaoNormal && tipoEmissao == EndpointsNfeSefaz.EmissaoNormal)
            throw new ErroComunicacaoSefaz("SEFAZ da UF indisponível.");

        var doc = XDocument.Parse(xmlEnviNfe);
        var inf = doc.Descendants().Single(e => e.Name.LocalName == "infNFe");
        var chave = inf.Attribute("Id")!.Value["NFe".Length..];
        if (CStatAutorizacao != 100)
            return Task.FromResult(new RespostaAutorizacaoNfe(CStatAutorizacao, "Rejeicao simulada na SEFAZ", null, chave, null, null, "<retEnviNFe/>"));

        var prot = $"<protNFe xmlns=\"{GeradorNfeSefaz.Ns}\" versao=\"4.00\"><infProt><tpAmb>{ambiente}</tpAmb><chNFe>{chave}</chNFe><dhRecbto>2026-06-15T14:00:00-03:00</dhRecbto><nProt>135260000012345</nProt><cStat>100</cStat><xMotivo>Autorizado o uso da NF-e</xMotivo></infProt></protNFe>";
        return Task.FromResult(new RespostaAutorizacaoNfe(100, "Autorizado o uso da NF-e", "135260000012345", chave, DateTimeOffset.Now, prot, "<retEnviNFe/>"));
    }

    public Task<RespostaEventoNfe> EnviarEventoAsync(string uf, int ambiente, int tipoEmissao, string xmlEnvEvento, CancellationToken ct = default)
    {
        Eventos.Add(xmlEnvEvento);
        return Task.FromResult(new RespostaEventoNfe(CStatEvento, CStatEvento == 135 ? "Evento registrado e vinculado a NF-e" : "Rejeicao no evento",
                                                     "135260000099999", "<retEvento/>", "<retEnvEvento/>"));
    }

    public Task<RespostaConsultaNfe> ConsultarSituacaoAsync(string uf, int ambiente, int tipoEmissao, string xmlConsSit, CancellationToken ct = default)
        => Task.FromResult(new RespostaConsultaNfe(CStatConsulta, CStatConsulta == 101 ? "Cancelamento de NF-e homologado" : "Autorizado o uso da NF-e",
                                                   "135260000077777", "<retConsSitNFe/>"));

    public Task<RespostaInutilizacaoNfe> InutilizarAsync(string uf, int ambiente, string xmlInutilizacaoAssinado, CancellationToken ct = default)
        => Task.FromResult(new RespostaInutilizacaoNfe(CStatInutilizacao, CStatInutilizacao == 102 ? "Inutilizacao de numero homologado" : "Rejeicao na inutilizacao",
                                                       "135260000066666", "<retInutNFe/>"));
}

public class ServicoNfeSefazTests(BancoDeTeste db) : IClassFixture<BancoDeTeste>
{
    private static X509Certificate2 Certificado()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Empresa NF-e Integracao LTDA", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static NovaNfe Pedido(decimal valorUnitario = 1000m) => new(
        new ParteNfe("11222333000181", "Cliente Transportes S/A", null, null, "SP", "3550308", "SAO PAULO", Email: "nf@cliente.com"),
        [new Nfe.ItemNfe("001", "Peca de reposicao", "87089990", "5102", "UN", 1m, valorUnitario)]);

    [Fact]
    public async Task Emite_com_ibscbs_escritura_no_fiscal_e_cancela_com_evento_110111()
    {
        BancoDeTeste.ExigirBanco();
        var ct = TestContext.Current.CancellationToken;
        var empresa = await db.CriarEmpresaAsync("33000167000101");
        var admin = await db.AdminAsync();
        var fiscal = db.App.Fiscal();
        using var cert = Certificado();
        var sefaz = new ClienteNfeSefazFalso();

        var padrao = (await fiscal.Nfe.ConfiguracaoAsync(empresa, admin, ct)).Valor;
        Assert.Equal(2, padrao.Ambiente);
        Assert.True((await fiscal.Nfe.GravarConfiguracaoAsync(empresa, padrao with { Serie = 2, ProximoNumero = 10 }, admin, ct)).Sucesso);

        var r = await fiscal.Nfe.EmitirAsync(empresa, Pedido(2000m), cert, admin, sefaz, ct);
        Assert.True(r.Sucesso, string.Join("; ", r.Erros));
        Assert.False(r.Valor.UsouContingenciaSvc);
        Assert.Null(r.Valor.Aviso);
        Assert.Equal((2, 10L, 2.00m, 18.00m), (r.Valor.Nota.Serie, r.Valor.Nota.Numero, r.Valor.Nota.Ibs, r.Valor.Nota.Cbs));
        Assert.Equal(11L, (await fiscal.Nfe.ConfiguracaoAsync(empresa, admin, ct)).Valor.ProximoNumero);

        var escriturada = (await fiscal.Documentos.ConsultarAsync(empresa, new FiltroDocumentos(), admin, ct)).Valor
            .Single(d => d.Chave == r.Valor.Nota.Chave);
        Assert.Equal(ModeloDocumento.NFe55, escriturada.Modelo);
        Assert.Equal("Cliente Transportes S/A", escriturada.NomeParticipante);
        Assert.Equal(2000m, escriturada.Totais.Total);

        var canc = await fiscal.Nfe.CancelarAsync(empresa, r.Valor.Nota.Id, "Cancelamento por erro nos dados do pedido", cert, admin, sefaz, ct);
        Assert.True(canc.Sucesso, string.Join("; ", canc.Erros));
        Assert.True(Assert.Single((await fiscal.Nfe.ListarAsync(empresa, admin, ct: ct)).Valor).Cancelada);
        var aposCanc = (await fiscal.Documentos.ConsultarAsync(empresa, new FiltroDocumentos(), admin, ct)).Valor
            .Single(d => d.Chave == r.Valor.Nota.Chave);
        Assert.Equal(SituacaoDocumento.Cancelada, aposCanc.Situacao);
    }

    [Fact]
    public async Task Aciona_contingencia_svc_automatica_e_preserva_numeracao_em_rejeicao()
    {
        BancoDeTeste.ExigirBanco();
        var ct = TestContext.Current.CancellationToken;
        var empresa = await db.CriarEmpresaAsync("60701190000104");
        var admin = await db.AdminAsync();
        var fiscal = db.App.Fiscal();
        using var cert = Certificado();

        // 1. Rejeição: não consome o número
        var rej = await fiscal.Nfe.EmitirAsync(empresa, Pedido(500m), cert, admin, new ClienteNfeSefazFalso { CStatAutorizacao = 539 }, ct);
        Assert.False(rej.Sucesso);
        Assert.Equal(1L, (await fiscal.Nfe.ConfiguracaoAsync(empresa, admin, ct)).Valor.ProximoNumero);

        // 2. Falha na SEFAZ da UF (SP) -> retransmite automaticamente via SVC-AN (tpEmis = 6)
        var sefazSvc = new ClienteNfeSefazFalso { FalharEmissaoNormal = true };
        var okSvc = await fiscal.Nfe.EmitirAsync(empresa, Pedido(1000m), cert, admin, sefazSvc, ct);
        Assert.True(okSvc.Sucesso, string.Join("; ", okSvc.Erros));
        Assert.True(okSvc.Valor.UsouContingenciaSvc);
        Assert.Equal(EndpointsNfeSefaz.ContingenciaSvcAn, okSvc.Valor.Nota.TipoEmissao);
        Assert.Equal([1, 6], sefazSvc.Envios.Select(e => e.TipoEmissao));
    }

    [Fact]
    public async Task Carta_correcao_consulta_e_inutilizacao_da_nfe()
    {
        BancoDeTeste.ExigirBanco();
        var ct = TestContext.Current.CancellationToken;
        var empresa = await db.CriarEmpresaAsync("55443322000105");
        var admin = await db.AdminAsync();
        var fiscal = db.App.Fiscal();
        using var cert = Certificado();
        var sefaz = new ClienteNfeSefazFalso();

        var em = await fiscal.Nfe.EmitirAsync(empresa, Pedido(1000m), cert, admin, sefaz, ct);
        Assert.True(em.Sucesso, string.Join("; ", em.Erros));
        var nota = em.Valor.Nota;

        // Carta de correção (110110)
        var cce = await fiscal.Nfe.CartaCorrecaoAsync(empresa, nota.Id, "Correcao do endereco de entrega do destinatario.", cert, admin, sefaz, ct);
        Assert.True(cce.Sucesso, string.Join("; ", cce.Erros));
        Assert.Equal(1, cce.Valor);

        // Inutilização de faixa livre (10..15) funciona; faixa que inclui o nº 1 autorizado falha
        Assert.False((await fiscal.Nfe.InutilizarAsync(empresa, 1, 1, 5, "Tentativa sobre numero ja emitido.", cert, admin, sefaz, ct)).Sucesso);
        var inut = await fiscal.Nfe.InutilizarAsync(empresa, 1, 10, 15, "Salto de numeracao por falha de comunicacao.", cert, admin, sefaz, ct);
        Assert.True(inut.Sucesso, string.Join("; ", inut.Erros));
        Assert.Single((await fiscal.Nfe.ListarInutilizacoesAsync(empresa, admin, ct)).Valor);

        // DANFE em PDF gerado com assinatura %PDF
        var pdf = await fiscal.Nfe.DanfePdfAsync(empresa, nota.Id, "Empresa Teste", "Admin", admin, ct);
        Assert.True(pdf.Sucesso, string.Join("; ", pdf.Erros));
        Assert.True(pdf.Valor.Pdf.Length > 500);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Valor.Pdf, 0, 4));

        // Consulta retornando 101 sincroniza o cancelamento localmente e no Fiscal
        sefaz.CStatConsulta = 101;
        var cons = await fiscal.Nfe.ConsultarSituacaoAsync(empresa, nota.Id, cert, admin, sefaz, ct);
        Assert.True(cons.Sucesso);
        Assert.True(cons.Valor.Cancelada);
        Assert.True(Assert.Single((await fiscal.Nfe.ListarAsync(empresa, admin, ct: ct)).Valor).Cancelada);
    }
}
