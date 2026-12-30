using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Vorticis.Fiscal.Bancario;
using Vorticis.Fiscal.Comunicacao;
using Vorticis.Fiscal.Nfe;
using Vorticis.Fiscal.Sefaz;
using Vorticis.Fiscal.Sistema;

namespace Vorticis.Fiscal.Tests;

public class ExpansaoOperacionalTests(BancoDeTeste db) : IClassFixture<BancoDeTeste>
{
    private sealed class TransporteEmailFalso : ITransporteEmail
    {
        public List<(string Dest, string Assunto, int Anexos)> Enviados { get; } = [];
        public Task EnviarAsync(ConfiguracaoEmailSmtp cfg, string destinatario, string assunto, string corpo, IReadOnlyList<AnexoEmail> anexos, CancellationToken ct = default)
        {
            Enviados.Add((destinatario, assunto, anexos.Count));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void Bancario_gera_pix_emv_cnab_240_400_e_le_extrato_ofx_csv()
    {
        var pix = IntegracaoBancaria.GerarPixBrCode("financeiro@vorticis.com.br", "Vorticis Logistica", "Sao Paulo", 250.50m, "FAT001");
        Assert.True(IntegracaoBancaria.ValidarPixBrCode(pix));
        Assert.Contains("br.gov.bcb.pix", pix);
        Assert.Contains("5406250.50", pix);

        var titulos = new[] { new TituloCnab("1001", "NF-55", new DateOnly(2026, 7, 15), 1250.40m, "11222333000181", "Cliente Alfa LTDA", new DateOnly(2026, 6, 15)) };
        var c400 = IntegracaoBancaria.GerarRemessaCnab400("341", "1234", "56789", "33000167000101", "Vorticis Transp", 1, titulos, new DateOnly(2026, 6, 15));
        Assert.All(c400.Split("\r\n", StringSplitOptions.RemoveEmptyEntries), l => Assert.Equal(400, l.Length));

        var c240 = IntegracaoBancaria.GerarRemessaCnab240("341", "1234", "56789", "33000167000101", "Vorticis Transp", 1, titulos, new DateOnly(2026, 6, 15));
        Assert.All(c240.Split("\r\n", StringSplitOptions.RemoveEmptyEntries), l => Assert.Equal(240, l.Length));

        var ofx = """
            <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKTRANLIST>
            <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20260615120000<TRNAMT>1500.00<FITID>FIT-9001<MEMO>PIX CLIENTE ALFA</STMTTRN>
            <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20260616120000<TRNAMT>-320.50<FITID>FIT-9002<MEMO>POSTO DIESEL</STMTTRN>
            </BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
            """;
        var movsOfx = IntegracaoBancaria.LerExtratoOfx(ofx);
        Assert.Equal(2, movsOfx.Count);
        Assert.Equal('C', movsOfx[0].Tipo);
        Assert.Equal(1500m, movsOfx[0].Valor);
        Assert.Equal('D', movsOfx[1].Tipo);

        var csv = "Data;Historico;Valor\n15/06/2026;Recebimento Frete;1.200,50\n16/06/2026;Pedagio;-85,00";
        var movsCsv = IntegracaoBancaria.LerExtratoCsv(csv);
        Assert.Equal(2, movsCsv.Count);
        Assert.Equal(1200.50m, movsCsv[0].Valor);
        Assert.Equal('D', movsCsv[1].Tipo);
    }

    [Fact]
    public void Status_sefaz_e_validador_xml_pre_envio()
    {
        var reqNfe = StatusSefazValidador.MontarStatusNfe(35, 2);
        Assert.Contains("<consStatServ", reqNfe);
        var reqCte = StatusSefazValidador.MontarStatusCte(2);
        Assert.Contains("<consStatServCTe", reqCte);

        var soap = """
            <soap:Envelope xmlns:soap="http://www.w3.org/2003/05/soap-envelope"><soap:Body>
            <retConsStatServ xmlns="http://www.portalfiscal.inf.br/nfe" versao="4.00">
              <cStat>107</cStat><xMotivo>Servico em Operacao</xMotivo><tMed>1</tMed>
            </retConsStatServ></soap:Body></soap:Envelope>
            """;
        var resp = StatusSefazValidador.LerRetornoStatus("NF-e 4.00", "SP", 2, soap);
        Assert.True(resp.EmOperacao);
        Assert.Equal(1, resp.TempoMedioSeg);

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Vorticis", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var (_, xmlNfe, _) = GeradorNfeSefaz.GerarXmlNfe(new DadosXmlNfe(2, 1, DateTimeOffset.Now, "12345678", 1, 1, "VENDA", 1,
            new ParteNfe("11222333000181", "Emit", null, "110042490114", "SP", "3550308", "SAO PAULO"),
            new ParteNfe("33000167000101", "Dest", null, null, "SP", "3550308", "SAO PAULO"),
            [new Nfe.ItemNfe("1", "Item", "00000000", "5102", "UN", 1m, 100m)]));
        Assert.NotEmpty(StatusSefazValidador.ValidarXmlPreEnvio(xmlNfe, exigirAssinatura: true));
        var assinada = GeradorNfeSefaz.Assinar(xmlNfe, "infNFe", cert);
        Assert.Empty(StatusSefazValidador.ValidarXmlPreEnvio(assinada, exigirAssinatura: true));
    }

    [Fact]
    public async Task Servicos_bancario_email_backup_e_alertas_funcionam_no_banco()
    {
        BancoDeTeste.ExigirBanco();
        var ct = TestContext.Current.CancellationToken;
        var empresa = await db.CriarEmpresaAsync("11222333000181");
        var admin = await db.AdminAsync();
        var fiscal = ServicosFiscais.De(db.App);

        // Bancário
        Assert.True((await fiscal.Bancario.GravarConfiguracaoAsync(empresa, new ConfiguracaoBancaria("341", "1234", "56789", "109", null, "pix@vorticis.com.br"), admin, ct)).Sucesso);
        var pix = await fiscal.Bancario.GerarPixAsync(empresa, 500m, "FAT99", "Frete", admin, ct);
        Assert.True(pix.Sucesso && IntegracaoBancaria.ValidarPixBrCode(pix.Valor));
        var imp1 = await fiscal.Bancario.ImportarExtratoAsync(empresa, "CSV", "15/06/2026;PIX FRETE;500,00", admin, ct);
        Assert.True(imp1.Sucesso && imp1.Valor.Importados == 1);
        Assert.Single((await fiscal.Bancario.ListarExtratoAsync(empresa, admin, ct: ct)).Valor);

        // E-mail SMTP
        Assert.True((await fiscal.Email.GravarConfiguracaoAsync(empresa, new ConfiguracaoEmailSmtp("smtp.teste.local", 587, true, "u", "s", "fiscal@vorticis.com.br", "Vorticis"), admin, ct)).Sucesso);
        var txFalso = new TransporteEmailFalso();
        var env = await fiscal.Email.EnviarDocumentoAsync(empresa, "cliente@teste.com.br", "DANFE 1-1", "Em anexo", "NFE", null,
                                                          [new AnexoEmail("DANFE.pdf", [1, 2, 3], "application/pdf")], admin, txFalso, ct);
        Assert.True(env.Sucesso);
        Assert.Single(txFalso.Enviados);

        // Backup + Retenção + Alertas
        var pasta = Path.Combine(Path.GetTempPath(), "vorticis-bkp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        try
        {
            for (var i = 0; i < 4; i++)
            {
                var arq = Path.Combine(pasta, $"vorticis-{i}.dump");
                File.WriteAllText(arq, "dump");
                File.SetLastWriteTimeUtc(arq, DateTime.UtcNow.AddDays(-i));
            }
            Assert.Equal(2, ServicoAutomacaoAlertas.AplicarRetencaoBackups(pasta, 2));
        }
        finally { Directory.Delete(pasta, true); }

        Assert.True((await fiscal.Automacao.GravarAgendamentoAsync(empresa, new AgendamentoBackup("/tmp/bkp", 12, 7, 4, true), admin, ct)).Sucesso);
        var ag = await fiscal.Automacao.AgendamentoAsync(empresa, admin, ct);
        Assert.True(ag.Sucesso && ag.Valor.Ativo && ag.Valor.IntervaloHoras == 12);

        var alertas = await fiscal.Automacao.AlertasVencimentoAsync(empresa, admin, 30, ct);
        Assert.True(alertas.Sucesso);
    }
}
