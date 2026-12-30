using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Vorticis.Fiscal.Documentos;
using Vorticis.Fiscal.Nfe;
using Vorticis.Fiscal.Sefaz;

namespace Vorticis.Fiscal.Tests;

public class NfeSefazTests
{
    private const string CnpjEmit = "04252011000110";
    private const string CnpjDest = "11222333000181";

    private static X509Certificate2 Certificado()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Empresa NF-e Teste LTDA", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static DadosXmlNfe DadosPadrao(int ambiente = 1, int tipoEmissao = 1, int crt = 3)
        => new(
            ambiente, tipoEmissao, new DateTimeOffset(2026, 6, 15, 14, 0, 0, TimeSpan.FromHours(-3)), "12345678",
            1, 42, "VENDA DE MERCADORIA", crt,
            new ParteNfe(CnpjEmit, "Emitente Teste LTDA", "Emitente", "110042490114", "SP", "3550308", "SAO PAULO", "01001000", "Rua A", "100", "Centro"),
            new ParteNfe(CnpjDest, "Cliente Destino S/A", null, "111222333444", "RJ", "3304557", "RIO DE JANEIRO", "20040020", "Av Rio Branco", "200", "Centro", "fiscal@cliente.com"),
            [new Nfe.ItemNfe("P01", "Freio a ar", "87083090", "6102", "UN", 2m, 500m, 12m, 1.65m, 7.60m)],
            new ParametrosIbsCbsFiscal("000", "000001", 0.10m, 0.00m, 0.90m, true),
            "Pedido 123");

    [Fact]
    public void Endpoints_roteiam_ufs_e_contingencia_svc_an_e_svc_rs()
    {
        Assert.Equal(EndpointsNfeSefaz.ContingenciaSvcAn, EndpointsNfeSefaz.TipoContingenciaSvc("SP"));
        Assert.Equal(EndpointsNfeSefaz.ContingenciaSvcRs, EndpointsNfeSefaz.TipoContingenciaSvc("PR"));
        Assert.Contains("homologacao.nfe.fazenda.sp.gov.br", EndpointsNfeSefaz.UrlAutorizacao("SP", 2).Host);
        Assert.Contains("nfe.fazenda.sp.gov.br", EndpointsNfeSefaz.UrlAutorizacao("SP", 1).Host);
        Assert.Contains("hom.sefazvirtual.fazenda.gov.br", EndpointsNfeSefaz.UrlAutorizacao("SP", 2, EndpointsNfeSefaz.ContingenciaSvcAn).Host);
        Assert.Contains("nfe-homologacao.svrs.rs.gov.br", EndpointsNfeSefaz.UrlAutorizacao("PR", 2, EndpointsNfeSefaz.ContingenciaSvcRs).Host);
        Assert.Contains("nfe.svrs.rs.gov.br", EndpointsNfeSefaz.UrlAutorizacao("SC", 1).Host);
    }

    [Fact]
    public void Gera_assina_monta_nfeProc_com_ibscbs_e_importador_le_documento()
    {
        using var cert = Certificado();
        var (chave, xml, totais) = GeradorNfeSefaz.GerarXmlNfe(DadosPadrao());

        Assert.Equal(44, chave.Length);
        Assert.Equal("55", chave.Substring(20, 2));
        Assert.Equal((1000m, 120m, 16.50m, 76m, 1.00m, 9.00m),
                     (totais.ValorTotal, totais.Icms, totais.Pis, totais.Cofins, totais.Ibs, totais.Cbs));
        Assert.Contains("<IBSCBS>", xml);
        Assert.Contains("<IBSCBSTot>", xml);
        Assert.Contains("<idDest>2</idDest>", xml);

        var assinada = GeradorNfeSefaz.Assinar(xml, "infNFe", cert);
        Assert.True(GeradorNfeSefaz.VerificarAssinatura(assinada));

        var prot = $"<protNFe xmlns=\"{GeradorNfeSefaz.Ns}\" versao=\"4.00\"><infProt><tpAmb>1</tpAmb><chNFe>{chave}</chNFe><nProt>135260000001234</nProt><cStat>100</cStat><xMotivo>Autorizado o uso da NF-e</xMotivo></infProt></protNFe>";
        var proc = GeradorNfeSefaz.MontarNfeProc(assinada, prot);

        var lido = Assert.IsType<LeituraDocumento>(LeitorXmlFiscal.Ler(Encoding.UTF8.GetBytes(proc))).Documento;
        Assert.Equal(ModeloDocumento.NFe55, lido.Modelo);
        Assert.Equal(chave, lido.Chave);
        Assert.Equal("42", lido.Numero);
        Assert.Equal(1000m, lido.Totais.Total);
        Assert.Equal(120m, lido.Totais.Icms);
    }

    [Fact]
    public void Homologacao_e_contingencia_svc_aplicam_regras_da_sefaz()
    {
        var (_, xmlHom, _) = GeradorNfeSefaz.GerarXmlNfe(DadosPadrao(ambiente: 2, tipoEmissao: EndpointsNfeSefaz.ContingenciaSvcAn, crt: 1));
        Assert.Contains(GeradorNfeSefaz.NomeHomologacao, xmlHom);
        Assert.Contains("<dhCont>", xmlHom);
        Assert.Contains("<ICMSSN102>", xmlHom);
    }

    [Fact]
    public void Evento_de_cancelamento_110111_valida_justificativa_e_assina()
    {
        using var cert = Certificado();
        var chave = new string('3', 44);
        Assert.Throws<ArgumentException>(() =>
            GeradorNfeSefaz.GerarEventoCancelamento(35, 2, CnpjEmit, chave, "1352600001", "curta", DateTimeOffset.Now));

        var (id, evt) = GeradorNfeSefaz.GerarEventoCancelamento(35, 2, CnpjEmit, chave, "1352600001", "Erro de digitacao nos valores da nota", DateTimeOffset.Now);
        Assert.Equal($"ID110111{chave}01", id);
        var assinado = GeradorNfeSefaz.Assinar(evt, "infEvento", cert);
        Assert.True(GeradorNfeSefaz.VerificarAssinatura(assinado));
    }

    [Fact]
    public async Task Cliente_soap_interpreta_autorizacao_e_evento_da_sefaz()
    {
        var ct = TestContext.Current.CancellationToken;
        var chave = new string('5', 44);
        var soapAut = $"""
            <soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope">
              <soap:Body>
                <nfeResultMsg xmlns="http://www.portalfiscal.inf.br/nfe/wsdl/NFeAutorizacao4">
                  <retEnviNFe xmlns="http://www.portalfiscal.inf.br/nfe" versao="4.00">
                    <cStat>104</cStat><xMotivo>Lote processado</xMotivo>
                    <protNFe versao="4.00">
                      <infProt><cStat>100</cStat><xMotivo>Autorizado o uso da NF-e</xMotivo><chNFe>{chave}</chNFe><nProt>13526000999</nProt></infProt>
                    </protNFe>
                  </retEnviNFe>
                </nfeResultMsg>
              </soap:Body>
            </soap:Envelope>
            """;
        var soapEvt = """
            <soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope">
              <soap:Body>
                <nfeResultMsg xmlns="http://www.portalfiscal.inf.br/nfe/wsdl/NFeRecepcaoEvento4">
                  <retEnvEvento xmlns="http://www.portalfiscal.inf.br/nfe" versao="1.00">
                    <cStat>128</cStat>
                    <retEvento versao="1.00"><infEvento><cStat>135</cStat><xMotivo>Evento registrado e vinculado a NF-e</xMotivo><nProt>13526000888</nProt></infEvento></retEvento>
                  </retEnvEvento>
                </nfeResultMsg>
              </soap:Body>
            </soap:Envelope>
            """;

        var handler = new ManipuladorSoapFalso(req => req.RequestUri!.AbsolutePath.Contains("Evento", StringComparison.OrdinalIgnoreCase) ? soapEvt : soapAut);
        using var cli = new ClienteNfeSefaz(new HttpClient(handler), ownsHttp: true);

        var rAut = await cli.AutorizarAsync("SP", 2, 1, "<enviNFe/>", ct);
        Assert.True(rAut.Autorizado);
        Assert.Equal("13526000999", rAut.Protocolo);

        var rEvt = await cli.EnviarEventoAsync("SP", 2, 1, "<envEvento/>", ct);
        Assert.True(rEvt.Registrado);
        Assert.Equal("13526000888", rEvt.Protocolo);
    }

    [Fact]
    public void Calcula_frete_ipi_e_icms_st_no_xml_da_nfe()
    {
        var itens = new[]
        {
            new Nfe.ItemNfe("1", "Peca industrial", "84818099", "5401", "UN", 10m, 100m,
                            AliquotaIcms: 12m, AliquotaPis: 1.65m, AliquotaCofins: 7.60m,
                            AliquotaIpi: 5m, AliquotaIcmsSt: 18m, MvaSt: 40m),
        };
        var dados = new DadosXmlNfe(2, 1, new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.FromHours(-3)),
            "12345678", 1, 77, "VENDA COM ST", 3,
            new ParteNfe("11222333000181", "Ind Ltda", null, "110042490114", "SP", "3550308", "SAO PAULO"),
            new ParteNfe("33000167000101", "Cliente Ltda", null, "110042490114", "SP", "3550308", "SAO PAULO"),
            itens, null, null, "01", Frete: 100m, ModalidadeFrete: 0);

        var (_, xml, tot) = GeradorNfeSefaz.GerarXmlNfe(dados);
        Assert.Equal(1000m, tot.ValorProdutos);
        Assert.Equal(100m, tot.Frete);
        Assert.Equal(50m, tot.Ipi);
        Assert.Equal(132m, tot.Icms);       // 12% sobre (1000 + 100)
        // BC ST = (1100 + 50) * 1.40 = 1610; ST = 1610 * 18% - 132 = 289.80 - 132 = 157.80
        Assert.Equal(157.80m, tot.IcmsSt);
        Assert.Equal(1307.80m, tot.ValorTotal);
        Assert.Contains("<ICMS10>", xml);
        Assert.Contains("<IPITrib>", xml);
        Assert.Contains("<vFrete>100.00</vFrete>", xml);
        Assert.Contains("<modFrete>0</modFrete>", xml);
    }

    [Fact]
    public void Gera_e_assina_cce_consulta_e_inutilizacao_da_nfe()
    {
        using var cert = Certificado();
        var chave = new string('3', 44);

        var (idCce, xmlCce) = GeradorNfeSefaz.GerarEventoCartaCorrecao(35, 2, "11222333000181", chave, 1, "Correcao do endereco de entrega do destinatario.", DateTimeOffset.Now);
        Assert.Equal("ID110110" + chave + "01", idCce);
        Assert.True(GeradorNfeSefaz.VerificarAssinatura(GeradorNfeSefaz.Assinar(xmlCce, "infEvento", cert)));

        var cons = GeradorNfeSefaz.MontarConsSit(2, chave);
        Assert.Contains("<consSitNFe", cons);
        Assert.Contains(chave, cons);

        var (idInut, xmlInut) = GeradorNfeSefaz.GerarInutilizacao(35, 2, 2026, "11222333000181", 1, 10, 12, "Salto de numeracao por falha de rede.");
        Assert.Equal("ID35261122233300018155001000000010000000012", idInut);
        Assert.True(GeradorNfeSefaz.VerificarAssinatura(GeradorNfeSefaz.Assinar(xmlInut, "infInut", cert)));

        Assert.Contains("Consulta", EndpointsNfeSefaz.UrlServico("SP", 2, 1, EndpointsNfeSefaz.ServicoConsulta).ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Inutilizacao", EndpointsNfeSefaz.UrlServico("SP", 2, 1, EndpointsNfeSefaz.ServicoInutilizacao).ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Gera_nfe_devolucao_com_desconto_seguro_duplicatas_transportadora_e_manifestacao()
    {
        var refChave = new string('7', 44);
        var dados = new DadosXmlNfe(2, 1, new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.FromHours(-3)),
            "12345678", 1, 88, "DEVOLUCAO DE MERCADORIA", 3,
            new ParteNfe("11222333000181", "Ind Ltda", null, "110042490114", "SP", "3550308", "SAO PAULO"),
            new ParteNfe("33000167000101", "Fornecedor Ltda", null, "110042490114", "SP", "3550308", "SAO PAULO"),
            [new Nfe.ItemNfe("1", "Item devolvido", "84818099", "5202", "UN", 1m, 1000m, AliquotaIcms: 12m)],
            null, null, "15", Frete: 50m, ModalidadeFrete: 0, Desconto: 30m, Seguro: 20m, OutrasDespesas: 10m,
            Finalidade: 4, ChaveReferenciada: refChave,
            Duplicatas: [new DuplicataNfe("001", new DateOnly(2026, 7, 15), 1050m)],
            Transportadora: new TransportadoraNfe("33000167000101", "Transp Expresso LTDA", "110042490114", "Av Logistica 10", "SAO PAULO", "SP"));

        var (_, xml, tot) = GeradorNfeSefaz.GerarXmlNfe(dados);
        Assert.Equal(1050m, tot.ValorTotal);
        Assert.Contains("<finNFe>4</finNFe>", xml);
        Assert.Contains($"<refNFe>{refChave}</refNFe>", xml);
        Assert.Contains("<vDesc>30.00</vDesc>", xml);
        Assert.Contains("<vSeg>20.00</vSeg>", xml);
        Assert.Contains("<vOutro>10.00</vOutro>", xml);
        Assert.Contains("<cobr>", xml);
        Assert.Contains("<nDup>001</nDup>", xml);
        Assert.Contains("<transporta>", xml);

        var conf = ClienteNfe.MontarManifestacao("11222333000181", refChave, TipoManifestacaoDestinatario.Confirmacao, null, DateTimeOffset.Now, false);
        Assert.Contains("<tpEvento>210200</tpEvento>", conf);
        var desc = ClienteNfe.MontarManifestacao("11222333000181", refChave, TipoManifestacaoDestinatario.Desconhecimento, null, DateTimeOffset.Now, false);
        Assert.Contains("<tpEvento>210220</tpEvento>", desc);
        Assert.Throws<ArgumentException>(() => ClienteNfe.MontarManifestacao("11222333000181", refChave, TipoManifestacaoDestinatario.OperacaoNaoRealizada, "curta", DateTimeOffset.Now, false));
        var naoReal = ClienteNfe.MontarManifestacao("11222333000181", refChave, TipoManifestacaoDestinatario.OperacaoNaoRealizada, "Mercadoria devolvida integralmente no recebimento.", DateTimeOffset.Now, false);
        Assert.Contains("<tpEvento>210240</tpEvento>", naoReal);
        Assert.Contains("<xJust>", naoReal);
    }

    private sealed class ManipuladorSoapFalso(Func<HttpRequestMessage, string> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responder(request), Encoding.UTF8, "application/soap+xml"),
            });
    }
}
