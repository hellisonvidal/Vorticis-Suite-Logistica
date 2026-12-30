using System.Globalization;
using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Nfe;
using Vorticis.Fiscal.Nfse;
using Vorticis.Infra;

namespace Vorticis.Fiscal.Desktop.ViewModels;

/// <summary>
/// Configurações › Parâmetros de emissão (NF-e e NFS-e): ambiente (homologação por padrão), série, numeração, regime tributário,
/// contingência SVC e inclusão de IBS/CBS para a empresa ativa. Seus grupos também compõem a tela unificada da Suite Logística.
/// </summary>
public sealed class ParametrosEmissaoFiscalViewModel(IContexto contexto) : ParametrosViewModel(contexto)
{
    private int _ambNfeOriginal = 2;
    private int _ambNfseOriginal = 2;

    public override string Titulo => "Parâmetros de emissão (NF-e e NFS-e)";

    public override string Descricao =>
        "Configurações de transmissão da NF-e (SEFAZ, modelo 55) e da NFS-e (Emissor Nacional) da empresa ativa. " +
        "O ambiente padrão é Homologação (testes sem valor fiscal); só mude para Produção quando estiver pronto para emitir notas reais.";

    protected override Permissao PermissaoGravar => Permissao.FiscalDocumentosImportar;

    public static readonly IReadOnlyList<OpcaoParametro> AmbientesNfe =
        [new("2", "Homologação (testes na SEFAZ)"), new("1", "Produção (com validade fiscal)")];

    public static readonly IReadOnlyList<OpcaoParametro> AmbientesNfse =
        [new("2", "Homologação (produção restrita)"), new("1", "Produção (com validade fiscal)")];

    public static readonly IReadOnlyList<OpcaoParametro> CrtsNfe =
    [
        new("1", "1 – Simples Nacional"),
        new("2", "2 – Simples Nacional (excesso de sublimite)"),
        new("3", "3 – Regime Normal (Lucro Presumido ou Real)"),
        new("4", "4 – Simples Nacional – MEI"),
    ];

    public static readonly IReadOnlyList<OpcaoParametro> OpcoesSimplesNfse =
    [
        new("1", "1 – Não optante"),
        new("2", "2 – Optante – MEI"),
        new("3", "3 – Optante – ME/EPP"),
    ];

    public static (GrupoParametros Grupo, IReadOnlyList<CampoParametro> Campos) CriarGrupoNfe(IContexto ctx, Func<string, string, AtalhoParametro> atalho)
    {
        var campos = new CampoParametro[]
        {
            new("nfe_ambiente", "Ambiente de transmissão (NF-e)", TipoCampoParametro.Escolha,
                "Comece em Homologação para validar o certificado e os tributos; mude para Produção apenas quando for emitir notas reais.", AmbientesNfe),
            new("nfe_serie", "Série padrão (1 a 999)", TipoCampoParametro.Texto),
            new("nfe_proximo", "Próximo número da NF-e", TipoCampoParametro.Texto,
                "Avança automaticamente somente quando a NF-e é autorizada pela SEFAZ."),
            new("nfe_crt", "Regime tributário (CRT)", TipoCampoParametro.Escolha, null, CrtsNfe),
            new("nfe_natureza", "Natureza da operação padrão", TipoCampoParametro.Texto, "Ex.: VENDA DE MERCADORIA, PRESTACAO DE SERVICO."),
            new("nfe_svc", "Contingência automática SVC-AN / SVC-RS", TipoCampoParametro.SimNao,
                "Quando a SEFAZ da UF estiver indisponível, retransmite automaticamente pela Sefaz Virtual de Contingência."),
            new("nfe_ibscbs", "Incluir grupo IBS/CBS no XML (EC 132/2023)", TipoCampoParametro.SimNao,
                "Calcula e inclui o grupo IBSCBS conforme as alíquotas vigentes nos parâmetros legais do sistema."),
        };
        var atalhos = new List<AtalhoParametro> { atalho("Abrir Certificados digitais", TelasComuns.Certificados) };
        if (ctx is MainViewModelBase m && m.ConheceTela(Telas.EmissaoNfe))
            atalhos.Add(atalho("Abrir Emissão de NF-e", Telas.EmissaoNfe));
        var grupo = new GrupoParametros(
            "NF-e (SEFAZ – modelo 55)",
            "Autorização síncrona da NF-e 4.00 na SEFAZ da UF (ou SVRS/SVAN), cancelamento (110111) e escrituração automática no Fiscal.",
            campos, atalhos);
        return (grupo, campos);
    }

    public static (GrupoParametros Grupo, IReadOnlyList<CampoParametro> Campos) CriarGrupoNfse(IContexto ctx, Func<string, string, AtalhoParametro> atalho)
    {
        var campos = new CampoParametro[]
        {
            new("nfse_ambiente", "Ambiente de transmissão (NFS-e)", TipoCampoParametro.Escolha,
                "Comece em Homologação (produção restrita da Sefin Nacional); mude para Produção quando o contador liberar.", AmbientesNfse),
            new("nfse_serie", "Série da DPS (1 a 99999)", TipoCampoParametro.Texto),
            new("nfse_proximo", "Próximo número da DPS", TipoCampoParametro.Texto,
                "Avança automaticamente somente quando a DPS é autorizada pelo Emissor Nacional."),
            new("nfse_municipio", "Município emissor (código IBGE – 7 dígitos)", TipoCampoParametro.Texto,
                "Código IBGE de 7 dígitos do município do prestador conveniado ao padrão nacional."),
            new("nfse_im", "Inscrição municipal", TipoCampoParametro.Texto),
            new("nfse_simples", "Opção pelo Simples Nacional", TipoCampoParametro.Escolha, null, OpcoesSimplesNfse),
            new("nfse_ctrib", "Código de tributação nacional padrão (6 dígitos)", TipoCampoParametro.Texto,
                "Item/subitem/desdobro da LC 116 em 6 dígitos (ex.: 160101 para serviços de transporte municipal). Pode ser ajustado na emissão."),
            new("nfse_aliquota", "Alíquota padrão do ISS (%)", TipoCampoParametro.Texto,
                "De 0 a 5%. Obrigatória para empresas fora do Simples Nacional."),
            new("nfse_ibscbs", "Incluir grupo IBS/CBS na DPS (EC 132/2023)", TipoCampoParametro.SimNao,
                "Calcula e inclui o grupo IBSCBS na DPS conforme as alíquotas vigentes nos parâmetros legais."),
        };
        var atalhos = new List<AtalhoParametro> { atalho("Abrir Certificados digitais", TelasComuns.Certificados) };
        if (ctx is MainViewModelBase m && m.ConheceTela(Telas.EmissaoNfse))
            atalhos.Add(atalho("Abrir Emissão de NFS-e", Telas.EmissaoNfse));
        var grupo = new GrupoParametros(
            "NFS-e (Emissor Nacional)",
            "Transmissão da DPS assinada à Sefin Nacional (ADN), cancelamento (101101) e escrituração automática no Fiscal.",
            campos, atalhos);
        return (grupo, campos);
    }

    public static async Task<(int AmbNfe, int AmbNfse)> CarregarNfeNfseAsync(VorticisApp app, long empresa, long usuario, Func<string, CampoParametro> campo)
    {
        var rn = await app.Fiscal().Nfe.ConfiguracaoAsync(empresa, usuario);
        var cn = rn.Sucesso ? rn.Valor : new ConfiguracaoNfe();
        campo("nfe_ambiente").DefinirEscolha(cn.Ambiente.ToString(CultureInfo.InvariantCulture));
        campo("nfe_serie").Texto = cn.Serie.ToString(CultureInfo.InvariantCulture);
        campo("nfe_proximo").Texto = cn.ProximoNumero.ToString(CultureInfo.InvariantCulture);
        campo("nfe_crt").DefinirEscolha(cn.Crt.ToString(CultureInfo.InvariantCulture));
        campo("nfe_natureza").Texto = cn.NaturezaOperacao;
        campo("nfe_svc").Marcado = cn.ContingenciaSvcAutomatica;
        campo("nfe_ibscbs").Marcado = cn.IncluirIbsCbs;

        var rs = await app.Fiscal().Nfse.ConfiguracaoAsync(empresa, usuario);
        var cs = rs.Sucesso ? rs.Valor : new ConfiguracaoNfse();
        campo("nfse_ambiente").DefinirEscolha(cs.Ambiente.ToString(CultureInfo.InvariantCulture));
        campo("nfse_serie").Texto = cs.Serie.ToString(CultureInfo.InvariantCulture);
        campo("nfse_proximo").Texto = cs.ProximoNumero.ToString(CultureInfo.InvariantCulture);
        campo("nfse_municipio").Texto = cs.CodigoMunicipioEmissor ?? "";
        campo("nfse_im").Texto = cs.InscricaoMunicipal ?? "";
        campo("nfse_simples").DefinirEscolha(cs.OptanteSimples.ToString(CultureInfo.InvariantCulture));
        campo("nfse_ctrib").Texto = cs.CodigoTribNacional ?? "";
        campo("nfse_aliquota").Texto = cs.AliquotaIss.ToString("0.00", CultureInfo.CurrentCulture);
        campo("nfse_ibscbs").Marcado = cs.IncluirIbsCbs;

        return (cn.Ambiente, cs.Ambiente);
    }

    public static bool PassouParaProducaoFiscal(Func<string, CampoParametro> campo, int ambNfeOriginal, int ambNfseOriginal)
        => (campo("nfe_ambiente").ValorEscolha == "1" && ambNfeOriginal != 1) ||
           (campo("nfse_ambiente").ValorEscolha == "1" && ambNfseOriginal != 1);

    public static async Task GravarNfeNfseAsync(VorticisApp app, long empresa, long usuario, Func<string, CampoParametro> campo, IList<string> erros)
    {
        var ambNfe = campo("nfe_ambiente").ValorEscolha == "1" ? 1 : 2;
        if (!int.TryParse(campo("nfe_serie").Texto.Trim(), out var serieNfe)) { erros.Add("NF-e: informe a série em número inteiro (1 a 999)."); return; }
        if (!long.TryParse(campo("nfe_proximo").Texto.Trim(), out var proxNfe)) { erros.Add("NF-e: informe o próximo número em inteiro maior que zero."); return; }
        var crt = int.TryParse(campo("nfe_crt").ValorEscolha, out var c) ? c : 1;
        var rn = await app.Fiscal().Nfe.GravarConfiguracaoAsync(empresa,
            new ConfiguracaoNfe(ambNfe, serieNfe, proxNfe, crt, campo("nfe_natureza").Texto.Trim(),
                                campo("nfe_svc").Marcado, campo("nfe_ibscbs").Marcado), usuario);
        if (!rn.Sucesso) { foreach (var e in rn.Erros) erros.Add(e); return; }

        var munTexto = campo("nfse_municipio").Texto.Trim();
        var ctribTexto = campo("nfse_ctrib").Texto.Trim();
        var imTexto = campo("nfse_im").Texto.Trim();
        // Se o município ainda estiver em branco e nenhum campo específico da NFS-e foi preenchido, não impede salvar a NF-e.
        if (munTexto.Length == 0 && ctribTexto.Length == 0 && imTexto.Length == 0 && campo("nfse_ambiente").ValorEscolha != "1") return;

        var ambNfse = campo("nfse_ambiente").ValorEscolha == "1" ? 1 : 2;
        if (!int.TryParse(campo("nfse_serie").Texto.Trim(), out var serieNfse)) { erros.Add("NFS-e: informe a série em número inteiro (1 a 99999)."); return; }
        if (!long.TryParse(campo("nfse_proximo").Texto.Trim(), out var proxNfse)) { erros.Add("NFS-e: informe o próximo número da DPS em inteiro maior que zero."); return; }
        var textoAliq = campo("nfse_aliquota").Texto.Trim().Replace(',', '.');
        if (!decimal.TryParse(textoAliq, NumberStyles.Number, CultureInfo.InvariantCulture, out var aliq))
        {
            erros.Add("NFS-e: informe a alíquota do ISS em número (0 a 5).");
            return;
        }
        var simples = int.TryParse(campo("nfse_simples").ValorEscolha, out var op) ? op : 3;
        var rs = await app.Fiscal().Nfse.GravarConfiguracaoAsync(empresa,
            new ConfiguracaoNfse(ambNfse, serieNfse, proxNfse, munTexto, string.IsNullOrWhiteSpace(imTexto) ? null : imTexto,
                                 simples, 0, string.IsNullOrWhiteSpace(ctribTexto) ? null : ctribTexto, aliq, campo("nfse_ibscbs").Marcado), usuario);
        if (!rs.Sucesso) foreach (var e in rs.Erros) erros.Add(e);
    }

    protected override IReadOnlyList<GrupoParametros> MontarGrupos()
    {
        var (gNfe, cNfe) = CriarGrupoNfe(Contexto, Atalho);
        var (gNfse, cNfse) = CriarGrupoNfse(Contexto, Atalho);
        Observar([.. cNfe, .. cNfse]);
        return [gNfe, gNfse];
    }

    protected override async Task CarregarValoresAsync(VorticisApp app, long empresa, long usuario)
        => (_ambNfeOriginal, _ambNfseOriginal) = await CarregarNfeNfseAsync(app, empresa, usuario, Campo);

    protected override async Task GravarValoresAsync(VorticisApp app, long empresa, long usuario)
    {
        if (PassouParaProducaoFiscal(Campo, _ambNfeOriginal, _ambNfseOriginal) &&
            !await Contexto.ConfirmarAsync("Emitir em produção",
                "Em produção as notas têm validade fiscal real e geram obrigação de imposto. Confirma gravar o ambiente de Produção?",
                "Usar produção", "Cancelar"))
        {
            Erros.Add("Gravação cancelada: o ambiente permaneceu o anterior.");
            return;
        }
        await GravarNfeNfseAsync(app, empresa, usuario, Campo, Erros);
        if (Erros.Count == 0)
        {
            _ambNfeOriginal = Campo("nfe_ambiente").ValorEscolha == "1" ? 1 : 2;
            _ambNfseOriginal = Campo("nfse_ambiente").ValorEscolha == "1" ? 1 : 2;
        }
    }
}
