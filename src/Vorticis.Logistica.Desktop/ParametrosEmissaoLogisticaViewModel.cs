using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Desktop.ViewModels;
using Vorticis.Frota.Desktop.ViewModels;
using Vorticis.Infra;

namespace Vorticis.Logistica.Desktop;

/// <summary>
/// Configurações › Parâmetros de emissão (NF-e, NFS-e e CT-e): centraliza em um só lugar do menu Configurações
/// todos os parâmetros de transmissão eletrônica da transportadora ativa (NF-e modelo 55, NFS-e Emissor Nacional e CT-e/MDF-e).
/// </summary>
public sealed class ParametrosEmissaoLogisticaViewModel(IContexto contexto) : ParametrosViewModel(contexto)
{
    private int _ambNfeOriginal = 2;
    private int _ambNfseOriginal = 2;
    private int _ambCteOriginal = 2;

    public override string Titulo => "Parâmetros de emissão (NF-e, NFS-e e CT-e)";

    public override string Descricao =>
        "Configurações de transmissão da NF-e (SEFAZ, modelo 55), da NFS-e (Emissor Nacional) e do CT-e / MDF-e (SEFAZ) da transportadora ativa. " +
        "Todos os ambientes começam em Homologação (testes); mude para Produção apenas quando for emitir documentos com validade fiscal.";

    protected override Permissao PermissaoGravar => Permissao.FiscalDocumentosImportar;

    private bool PodeFiscal => Contexto.Pode(Permissao.FiscalDocumentosImportar);
    private bool PodeTms => Contexto.Pode(Permissao.FrotaCadastros) || Contexto.Pode(Permissao.FrotaTms);

    public override bool PodeGravar => PodeFiscal || PodeTms;

    protected override IReadOnlyList<GrupoParametros> MontarGrupos()
    {
        var (gNfe, cNfe) = ParametrosEmissaoFiscalViewModel.CriarGrupoNfe(Contexto, Atalho);
        var (gNfse, cNfse) = ParametrosEmissaoFiscalViewModel.CriarGrupoNfse(Contexto, Atalho);
        var (gCte, cCte) = ParametrosEmissaoTmsViewModel.CriarGrupoCteMdfe(Contexto, Atalho);
        Observar([.. cNfe, .. cNfse, .. cCte]);
        return [gNfe, gNfse, gCte];
    }

    protected override async Task CarregarValoresAsync(VorticisApp app, long empresa, long usuario)
    {
        (_ambNfeOriginal, _ambNfseOriginal) = await ParametrosEmissaoFiscalViewModel.CarregarNfeNfseAsync(app, empresa, usuario, Campo);
        _ambCteOriginal = await ParametrosEmissaoTmsViewModel.CarregarCteMdfeAsync(app, empresa, Campo);
    }

    protected override async Task GravarValoresAsync(VorticisApp app, long empresa, long usuario)
    {
        var virouProducao =
            (PodeFiscal && ParametrosEmissaoFiscalViewModel.PassouParaProducaoFiscal(Campo, _ambNfeOriginal, _ambNfseOriginal)) ||
            (PodeTms && ParametrosEmissaoTmsViewModel.PassouParaProducaoTms(Campo, _ambCteOriginal));

        if (virouProducao && !await Contexto.ConfirmarAsync("Emitir em produção",
                "Em produção os documentos fiscais têm validade jurídica real e geram obrigação tributária. Confirma gravar o ambiente de Produção?",
                "Usar produção", "Cancelar"))
        {
            Erros.Add("Gravação cancelada: o ambiente permaneceu o anterior.");
            return;
        }

        if (PodeFiscal)
            await ParametrosEmissaoFiscalViewModel.GravarNfeNfseAsync(app, empresa, usuario, Campo, Erros);
        if (PodeTms)
            await ParametrosEmissaoTmsViewModel.GravarCteMdfeAsync(app, empresa, usuario, Campo, Erros);

        if (Erros.Count == 0)
        {
            if (PodeFiscal)
            {
                _ambNfeOriginal = Campo("nfe_ambiente").ValorEscolha == "1" ? 1 : 2;
                _ambNfseOriginal = Campo("nfse_ambiente").ValorEscolha == "1" ? 1 : 2;
            }
            if (PodeTms)
                _ambCteOriginal = Campo("cte_ambiente").ValorEscolha == "1" ? 1 : 2;
        }
    }
}
