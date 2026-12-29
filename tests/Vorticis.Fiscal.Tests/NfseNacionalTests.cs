using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Vorticis.Fiscal.Nfse;
using Vorticis.Fiscal.Sefaz;

namespace Vorticis.Fiscal.Tests;

public class NfseNacionalTests
{
    private const string CnpjPrestador = "04252011000110";

    private static X509Certificate2 Certificado()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Transportadora Teste LTDA, OU=" + CnpjPrestador, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static DadosDps Dados(int simples = 3, decimal aliquota = 0, decimal valor = 1500m, string doc = "11144477735") => new(
        Ambiente: 2, CodigoMunicipioEmissor: "3509502", Serie: 1, Numero: 42, Emissao: new DateTimeOffset(2026, 12, 29, 10, 30, 0, TimeSpan.FromHours(-3)),
        Competencia: new DateOnly(2026, 12, 29), Prestador: new PrestadorDps(CnpjPrestador, "123456", simples),
        Tomador: new TomadorDps(doc, "Cliente Teste", "3509502", "13010-000", "Rua A", "10", "Centro", "c@teste.com"),
        CodigoMunicipioPrestacao: "3509502", CodigoTributacaoNacional: "070101", Descricao: "Serviço de teste", ValorServico: valor, AliquotaIss: aliquota);

    [Fact]
    public void IdDps_tem_45_caracteres_na_ordem_do_leiaute()
    {
        var id = GeradorNfseNacional.IdDps("3509502", CnpjPrestador, 1, 42);
        Assert.Equal(45, id.Length);
        Assert.Equal("DPS3509502204252011000110" + "00001" + "000000000000042", id);
    }

    [Fact]
    public void Dps_do_Simples_nao_leva_aliquota_e_traz_totTrib()
    {
        var (id, xml) = GeradorNfseNacional.GerarDps(Dados(simples: 3));
        var doc = XDocument.Parse(xml);
        XNamespace ns = GeradorNfseNacional.Ns;
        Assert.Equal(id, doc.Descendants(ns + "infDPS").Single().Attribute("Id")!.Value);
        Assert.Equal("1500.00", doc.Descendants(ns + "vServ").Single().Value);
        Assert.Equal("3", doc.Descendants(ns + "opSimpNac").Single().Value);
        Assert.Empty(doc.Descendants(ns + "pAliq"));
        Assert.Single(doc.Descendants(ns + "totTrib"));
        Assert.Equal("11144477735", doc.Descendants(ns + "CPF").Single().Value);
        Assert.Equal("13010000", doc.Descendants(ns + "CEP").Single().Value);
    }

    [Fact]
    public void Dps_fora_do_Simples_exige_e_grava_a_aliquota()
    {
        Assert.Contains(GeradorNfseNacional.Validar(Dados(simples: 1, aliquota: 0)), e => e.Contains("alíquota"));
        var (_, xml) = GeradorNfseNacional.GerarDps(Dados(simples: 1, aliquota: 2.5m));
        XNamespace ns = GeradorNfseNacional.Ns;
        Assert.Equal("2.50", XDocument.Parse(xml).Descendants(ns + "pAliq").Single().Value);
        Assert.Empty(XDocument.Parse(xml).Descendants(ns + "totTrib"));
    }

    [Fact]
    public void Validacao_recusa_dados_incompletos()
    {
        var ruim = Dados(valor: 0, doc: "123") with { CodigoTributacaoNacional = "07", Descricao = " " };
        var erros = GeradorNfseNacional.Validar(ruim);
        Assert.Contains(erros, e => e.Contains("tomador"));
        Assert.Contains(erros, e => e.Contains("6 dígitos"));
        Assert.Contains(erros, e => e.Contains("Descrição"));
        Assert.Contains(erros, e => e.Contains("maior que zero"));
        Assert.Throws<ArgumentException>(() => GeradorNfseNacional.GerarDps(ruim));
    }

    [Fact]
    public void Assinatura_da_dps_confere_e_detecta_adulteracao()
    {
        using var cert = Certificado();
        var (_, xml) = GeradorNfseNacional.GerarDps(Dados());
        var assinado = GeradorNfseNacional.Assinar(xml, "infDPS", cert);
        Assert.True(GeradorNfseNacional.VerificarAssinatura(assinado));
        Assert.False(GeradorNfseNacional.VerificarAssinatura(assinado.Replace("1500.00", "1.00")));
    }

    [Fact]
    public void Pedido_de_cancelamento_segue_o_leiaute_e_valida_a_justificativa()
    {
        var chave = new string('1', 50);
        var (id, xml) = GeradorNfseNacional.GerarPedidoCancelamento(2, CnpjPrestador, chave, 1, "Emitida com valor incorreto", DateTimeOffset.UtcNow);
        Assert.Equal($"PRE{chave}101101", id);
        Assert.Equal(59, id.Length);
        XNamespace ns = GeradorNfseNacional.Ns;
        var doc = XDocument.Parse(xml);
        Assert.Equal(chave, doc.Descendants(ns + "chNFSe").Single().Value);
        Assert.Single(doc.Descendants(ns + "e101101"));
        Assert.Throws<ArgumentException>(() => GeradorNfseNacional.GerarPedidoCancelamento(2, CnpjPrestador, chave, 1, "curta", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => GeradorNfseNacional.GerarPedidoCancelamento(2, CnpjPrestador, "123", 1, "Justificativa longa o bastante", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Enderecos_trocam_entre_producao_e_producao_restrita()
    {
        Assert.Equal("https://sefin.producaorestrita.nfse.gov.br/SefinNacional/nfse", EndpointsNfseNacional.Emissao(2).ToString());
        Assert.Equal("https://sefin.nfse.gov.br/SefinNacional/nfse", EndpointsNfseNacional.Emissao(1).ToString());
        Assert.EndsWith("/nfse/ABC/eventos", EndpointsNfseNacional.Eventos(2, "ABC").ToString());
    }

    private sealed class SefinFalsa(Func<HttpRequestMessage, string, (HttpStatusCode, string)> resposta) : HttpMessageHandler
    {
        public List<(Uri Url, string Corpo)> Chamadas { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var corpo = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Chamadas.Add((request.RequestUri!, corpo));
            var (status, json) = resposta(request, corpo);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task Emissao_autorizada_devolve_chave_e_xml_da_nfse()
    {
        using var cert = Certificado();
        var (_, dps) = GeradorNfseNacional.GerarDps(Dados());
        var assinada = GeradorNfseNacional.Assinar(dps, "infDPS", cert);
        var chave = "35095022" + new string('7', 42);
        var nfse = $"<NFSe xmlns=\"{GeradorNfseNacional.Ns}\"><infNFSe Id=\"NFS{chave}\"><nNFSe>1</nNFSe></infNFSe></NFSe>";
        var falsa = new SefinFalsa((_, _) => (HttpStatusCode.Created, JsonSerializer.Serialize(new
        {
            nfseXmlGZipB64 = GeradorNfseNacional.CompactarBase64Gzip(nfse), chaveAcesso = chave, idDps = "DPS1"
        })));
        using var cliente = new ClienteNfseNacional(new HttpClient(falsa));

        var r = await cliente.EmitirAsync(2, assinada, TestContext.Current.CancellationToken);

        Assert.True(r.Sucesso);
        Assert.Equal(chave, r.ChaveAcesso);
        Assert.Contains("<nNFSe>1</nNFSe>", r.XmlNfse);
        var enviado = Assert.Single(falsa.Chamadas);
        Assert.Equal("https://sefin.producaorestrita.nfse.gov.br/SefinNacional/nfse", enviado.Url.ToString());
        var dpsEnviada = GeradorNfseNacional.DescompactarBase64Gzip(JsonDocument.Parse(enviado.Corpo).RootElement.GetProperty("dpsXmlGZipB64").GetString()!);
        Assert.Equal(assinada, dpsEnviada);
    }

    [Fact]
    public async Task Rejeicao_de_negocio_vira_resultado_com_os_erros_e_nao_excecao()
    {
        var falsa = new SefinFalsa((_, _) => (HttpStatusCode.BadRequest,
            """{"erros":[{"codigo":"E0312","descricao":"CNPJ do prestador não habilitado","complemento":"verifique o cadastro"}]}"""));
        using var cliente = new ClienteNfseNacional(new HttpClient(falsa));

        var r = await cliente.EmitirAsync(2, "<DPS/>", TestContext.Current.CancellationToken);

        Assert.False(r.Sucesso);
        Assert.Contains("E0312", Assert.Single(r.Erros));
        Assert.Contains("CNPJ do prestador não habilitado", r.Erros[0]);
    }

    [Fact]
    public async Task Falha_de_servidor_sem_json_vira_ErroComunicacaoSefaz()
    {
        var falsa = new SefinFalsa((_, _) => (HttpStatusCode.BadGateway, "<html>Bad Gateway</html>"));
        using var cliente = new ClienteNfseNacional(new HttpClient(falsa));
        await Assert.ThrowsAsync<ErroComunicacaoSefaz>(() => cliente.EmitirAsync(2, "<DPS/>", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cancelamento_envia_o_pedido_para_a_chave_e_le_o_evento()
    {
        var chave = new string('3', 50);
        var evento = $"<evento xmlns=\"{GeradorNfseNacional.Ns}\"><infEvento><cStat>135</cStat></infEvento></evento>";
        var falsa = new SefinFalsa((_, _) => (HttpStatusCode.OK, JsonSerializer.Serialize(new { eventoXmlGZipB64 = GeradorNfseNacional.CompactarBase64Gzip(evento) })));
        using var cliente = new ClienteNfseNacional(new HttpClient(falsa));

        var r = await cliente.CancelarAsync(2, chave, "<pedRegEvento/>", TestContext.Current.CancellationToken);

        Assert.True(r.Sucesso);
        Assert.Contains("135", r.XmlEvento);
        Assert.EndsWith($"/nfse/{chave}/eventos", falsa.Chamadas.Single().Url.ToString());
        Assert.True(JsonDocument.Parse(falsa.Chamadas.Single().Corpo).RootElement.TryGetProperty("pedidoRegistroEventoXmlGZipB64", out _));
    }
}
