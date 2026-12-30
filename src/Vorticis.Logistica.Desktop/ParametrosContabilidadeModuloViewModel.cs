using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Seguranca;
using Vorticis.Infra;

namespace Vorticis.Logistica.Desktop;

/// <summary>
/// Aba "Contabilidade" dentro de Cadastros › Parâmetros de cada módulo operacional (Frotas, Transporte, Faturamento,
/// Compras e Financeiro): reúne os atalhos de ligação com a Contabilidade (plano de contas, lançamentos, saldos,
/// contabilização em lote e, nos módulos fiscais, regras de contabilização e contabilização de notas fiscais).
/// </summary>
public sealed class ParametrosContabilidadeModuloViewModel(
    IContexto contexto,
    IReadOnlyList<(string Titulo, string ChaveTela)> funcoesContabeis) : ParametrosViewModel(contexto)
{
    public const string ChaveTela = "parametroscontabilidade";

    public override string Titulo => "Contabilidade do módulo";

    public override string Descricao =>
        "Funções contábeis ligadas a este módulo: plano de contas, consulta de lançamentos, saldos, regras de contabilização e contabilização em lote.";

    public IReadOnlyList<(string Titulo, string ChaveTela)> FuncoesContabeis => funcoesContabeis;

    protected override Permissao PermissaoGravar => Permissao.FiscalDocumentosConsultar;

    public override bool PodeGravar => false;

    protected override IReadOnlyList<GrupoParametros> MontarGrupos()
    {
        var atalhos = funcoesContabeis.Select(f => Atalho(f.Titulo, f.ChaveTela)).ToArray();
        return
        [
            new GrupoParametros(
                "Integração e consultas contábeis",
                "Abra as telas de consulta do plano de contas, lançamentos gerados, saldos e rotinas de contabilização deste módulo.",
                [],
                atalhos),
        ];
    }

    protected override Task CarregarValoresAsync(VorticisApp app, long empresa, long usuario) => Task.CompletedTask;

    protected override Task GravarValoresAsync(VorticisApp app, long empresa, long usuario) => Task.CompletedTask;
}
