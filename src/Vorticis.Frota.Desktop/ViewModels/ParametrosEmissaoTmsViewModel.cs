using System.Globalization;
using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Cadastros;
using Vorticis.Domain.Seguranca;
using Vorticis.Infra;

namespace Vorticis.Frota.Desktop.ViewModels;

/// <summary>
/// Configurações › Parâmetros de emissão (CT-e e MDF-e): ambiente da SEFAZ, RNTRC, contingência automática SVC-RS/SVC-SP
/// e seguro da carga para o MDF-e. Seu grupo também compõe a tela unificada de parâmetros de emissão da Suite Logística.
/// </summary>
public sealed class ParametrosEmissaoTmsViewModel(IContexto contexto) : ParametrosViewModel(contexto)
{
    private int _ambOriginal = 2;

    public override string Titulo => "Parâmetros de emissão (CT-e e MDF-e)";

    public override string Descricao =>
        "Configurações de transmissão direta do CT-e 4.00 (com IBS/CBS) e do MDF-e 3.00 à SEFAZ para a transportadora ativa. " +
        "O ambiente padrão é Homologação (testes); mude para Produção quando for emitir documentos com validade jurídica.";

    protected override Permissao PermissaoGravar => Permissao.FrotaTms;

    public override bool PodeGravar => Contexto.Pode(Permissao.FrotaCadastros) || Contexto.Pode(Permissao.FrotaTms);

    public static readonly IReadOnlyList<OpcaoParametro> Ambientes =
        [new("2", "Homologação (testes na SEFAZ)"), new("1", "Produção (com validade jurídica)")];

    public static (GrupoParametros Grupo, IReadOnlyList<CampoParametro> Campos) CriarGrupoCteMdfe(IContexto ctx, Func<string, string, AtalhoParametro> atalho)
    {
        var campos = new CampoParametro[]
        {
            new("cte_ambiente", "Ambiente de transmissão (CT-e e MDF-e)", TipoCampoParametro.Escolha,
                "Comece em Homologação para testes na SEFAZ; mude para Produção quando for emitir conhecimentos e manifestos reais.", Ambientes),
            new("cte_rntrc", "RNTRC da transportadora", TipoCampoParametro.Texto,
                "Registro Nacional de Transportadores Rodoviários de Cargas (8 ou 9 dígitos). Exigido na transmissão de CT-e e MDF-e."),
            new("cte_svc", "Contingência automática SVC-RS / SVC-SP", TipoCampoParametro.SimNao,
                "Quando a SEFAZ da UF estiver fora do ar, transmite automaticamente pela Sefaz Virtual de Contingência."),
            new("cte_seg_nome", "Seguradora da carga (MDF-e)", TipoCampoParametro.Texto,
                "Nome da seguradora do RCTR-C/RCF-DC para preencher automaticamente o seguro do MDF-e."),
            new("cte_seg_cnpj", "CNPJ da seguradora (MDF-e)", TipoCampoParametro.Texto),
            new("cte_apolice", "Número da apólice de seguro", TipoCampoParametro.Texto),
            new("cte_averbacao", "Averbação padrão", TipoCampoParametro.Texto),
        };
        var atalhos = new List<AtalhoParametro> { atalho("Abrir Certificados digitais", TelasComuns.Certificados) };
        if (ctx is MainViewModelBase m)
        {
            if (m.ConheceTela(FrotaTelas.Ctes)) atalhos.Add(atalho("Abrir CT-e", FrotaTelas.Ctes));
            if (m.ConheceTela(FrotaTelas.Manifestos)) atalhos.Add(atalho("Abrir MDF-e", FrotaTelas.Manifestos));
        }
        var grupo = new GrupoParametros(
            "CT-e e MDF-e (SEFAZ)",
            "Transmissão direta do CT-e 4.00 (com IBS/CBS EC 132/2023) e MDF-e 3.00 com o certificado digital da transportadora.",
            campos, atalhos);
        return (grupo, campos);
    }

    public static async Task<int> CarregarCteMdfeAsync(VorticisApp app, long empresa, Func<string, CampoParametro> campo)
    {
        var s = await app.Frota().ConfiguracaoSefazAsync(empresa);
        campo("cte_ambiente").DefinirEscolha(s.Ambiente.ToString(CultureInfo.InvariantCulture));
        campo("cte_rntrc").Texto = s.Rntrc ?? "";
        campo("cte_svc").Marcado = s.ContingenciaSvcAutomatica;
        campo("cte_seg_nome").Texto = s.SeguradoraNome ?? "";
        campo("cte_seg_cnpj").Texto = s.SeguradoraCnpj is { } sc ? Cnpj.Formatar(sc) : "";
        campo("cte_apolice").Texto = s.ApoliceSeguro ?? "";
        campo("cte_averbacao").Texto = s.AverbacaoPadrao ?? "";
        return s.Ambiente;
    }

    public static bool PassouParaProducaoTms(Func<string, CampoParametro> campo, int ambOriginal)
        => campo("cte_ambiente").ValorEscolha == "1" && ambOriginal != 1;

    public static async Task GravarCteMdfeAsync(VorticisApp app, long empresa, long usuario, Func<string, CampoParametro> campo, IList<string> erros)
    {
        var amb = campo("cte_ambiente").ValorEscolha == "1" ? 1 : 2;
        var rs = await app.Frota().GravarConfiguracaoSefazAsync(empresa,
            new ConfiguracaoSefazTms(amb, campo("cte_rntrc").Texto, campo("cte_svc").Marcado, campo("cte_seg_nome").Texto,
                                     campo("cte_seg_cnpj").Texto, campo("cte_apolice").Texto, campo("cte_averbacao").Texto), usuario);
        if (!rs.Sucesso) foreach (var e in rs.Erros) erros.Add(e);
    }

    protected override IReadOnlyList<GrupoParametros> MontarGrupos()
    {
        var (g, c) = CriarGrupoCteMdfe(Contexto, Atalho);
        Observar(c);
        return [g];
    }

    protected override async Task CarregarValoresAsync(VorticisApp app, long empresa, long usuario)
        => _ambOriginal = await CarregarCteMdfeAsync(app, empresa, Campo);

    protected override async Task GravarValoresAsync(VorticisApp app, long empresa, long usuario)
    {
        if (PassouParaProducaoTms(Campo, _ambOriginal) &&
            !await Contexto.ConfirmarAsync("Emitir em produção",
                "Em produção os CT-e e MDF-e têm validade jurídica real na SEFAZ. Confirma gravar o ambiente de Produção?",
                "Usar produção", "Cancelar"))
        {
            Erros.Add("Gravação cancelada: o ambiente permaneceu o anterior.");
            return;
        }
        await GravarCteMdfeAsync(app, empresa, usuario, Campo, Erros);
        if (Erros.Count == 0) _ambOriginal = Campo("cte_ambiente").ValorEscolha == "1" ? 1 : 2;
    }
}
