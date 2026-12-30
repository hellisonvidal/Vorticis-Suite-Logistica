using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Documentos;

namespace Vorticis.Fiscal.Desktop.ViewModels;

public sealed partial class NotaLoteLinha(DocumentoFiscal doc) : ObservableObject
{
    public DocumentoFiscal Doc { get; } = doc;
    public long Id => Doc.Id;
    [ObservableProperty] private bool _marcada;
    public string Data => Doc.DataLivro.ToString("dd/MM/yyyy");
    public string Modelo => Doc.Modelo.Codigo();
    public string Numero => string.IsNullOrEmpty(Doc.Serie) ? Doc.Numero : $"{Doc.Numero}/{Doc.Serie}";
    public string Participante => Doc.NomeParticipante ?? "";
    public string ValorTotal => Numeros.Moeda(Doc.Totais.Total);
    public string BcIcms => Numeros.Moeda(Doc.Totais.BcIcms);
    public string Icms => Numeros.Moeda(Doc.Totais.Icms);
    public string Ipi => Numeros.Moeda(Doc.Totais.Ipi);
    public string Pis => Numeros.Moeda(Doc.Totais.Pis);
    public string Cofins => Numeros.Moeda(Doc.Totais.Cofins);
    public string Iss => Numeros.Moeda(Doc.Totais.Iss);
}

/// <summary>
/// Compras › Utilitários › Manutenção em lote de notas fiscais:
/// permite selecionar notas em lote e zerar bases/valores de ICMS, ICMS-ST, IPI, PIS, COFINS, ISS, retenções ou ajustar CFOP/CST.
/// </summary>
public partial class ManutencaoNotasLoteViewModel(IContexto contexto) : ModuloViewModel(contexto)
{
    public static IReadOnlyList<string> Operacoes { get; } = ["Entradas (Compras)", "Saídas (Vendas)", "Todas"];

    public ObservableCollection<NotaLoteLinha> Lista { get; } = [];

    [ObservableProperty] private DateTime? _inicio = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private DateTime? _fim = DateTime.Today;
    [ObservableProperty] private int _operacaoFiltro;
    [ObservableProperty] private string _participanteFiltro = "";
    [ObservableProperty] private bool _selecionarTodas;
    [ObservableProperty] private string _resumo = "";

    // Opções de zerar bases/impostos
    [ObservableProperty] private bool _zerarIcms;
    [ObservableProperty] private bool _zerarIcmsSt;
    [ObservableProperty] private bool _zerarIpi;
    [ObservableProperty] private bool _zerarPis;
    [ObservableProperty] private bool _zerarCofins;
    [ObservableProperty] private bool _zerarIss;
    [ObservableProperty] private bool _zerarRetencoes;
    [ObservableProperty] private bool _recalcularValorContabil;

    // Ajustes opcionais em lote
    [ObservableProperty] private string _novoCfop = "";
    [ObservableProperty] private string _novoCstIcms = "";
    [ObservableProperty] private string _novoCstPis = "";
    [ObservableProperty] private string _novoCstCofins = "";

    public bool PodeAlterar => Contexto.Pode(Permissao.FiscalDocumentosImportar);

    public void AtualizarPermissoes() => OnPropertyChanged(nameof(PodeAlterar));

    partial void OnSelecionarTodasChanged(bool value)
    {
        foreach (var l in Lista) l.Marcada = value;
        AtualizarResumo();
    }

    public Task CarregarAsync() => ConsultarAsync();

    private void AtualizarResumo()
    {
        var marcadas = Lista.Where(l => l.Marcada).ToList();
        Resumo = $"{Lista.Count} nota(s) listada(s) · {marcadas.Count} selecionada(s) (total selecionado: {Numeros.Moeda(marcadas.Sum(m => m.Doc.Totais.Total))}).";
    }

    [RelayCommand]
    private Task ConsultarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var ini = Data(Inicio, new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1));
        var fim = Data(Fim, ini);
        TipoOperacao? op = OperacaoFiltro switch { 0 => TipoOperacao.Entrada, 1 => TipoOperacao.Saida, _ => null };
        var r = await app.Fiscal().Documentos.ConsultarAsync(empresa, new FiltroDocumentos(ini, fim, op, Limite: 10000), usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        IEnumerable<DocumentoFiscal> docs = r.Valor;
        if (!string.IsNullOrWhiteSpace(ParticipanteFiltro))
        {
            var termo = ParticipanteFiltro.Trim();
            docs = docs.Where(d => (d.NomeParticipante?.Contains(termo, StringComparison.OrdinalIgnoreCase) ?? false)
                                || (d.DocumentoParticipante?.Contains(termo, StringComparison.OrdinalIgnoreCase) ?? false)
                                || d.Numero.Contains(termo, StringComparison.OrdinalIgnoreCase));
        }
        Lista.Clear();
        SelecionarTodas = false;
        foreach (var d in docs.OrderBy(x => x.DataLivro).ThenBy(x => x.Numero))
        {
            var linha = new NotaLoteLinha(d);
            linha.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(NotaLoteLinha.Marcada)) AtualizarResumo(); };
            Lista.Add(linha);
        }
        AtualizarResumo();
    }, Permissao.FiscalDocumentosConsultar);

    [RelayCommand]
    private void MarcarTodosImpostos()
    {
        ZerarIcms = ZerarIcmsSt = ZerarIpi = ZerarPis = ZerarCofins = ZerarIss = ZerarRetencoes = true;
    }

    [RelayCommand]
    private void LimparOpcoes()
    {
        ZerarIcms = ZerarIcmsSt = ZerarIpi = ZerarPis = ZerarCofins = ZerarIss = ZerarRetencoes = RecalcularValorContabil = false;
        NovoCfop = NovoCstIcms = NovoCstPis = NovoCstCofins = "";
    }

    [RelayCommand]
    private Task AplicarManutencaoAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var ids = Lista.Where(l => l.Marcada).Select(l => l.Id).ToList();
        if (ids.Count == 0) { Erros.Add("Selecione ao menos uma nota fiscal na grade."); return; }
        var op = new OpcoesManutencaoNotas(
            ZerarIcms, ZerarIcmsSt, ZerarIpi, ZerarPis, ZerarCofins, ZerarIss, ZerarRetencoes, RecalcularValorContabil,
            NovoCfop, NovoCstIcms, NovoCstPis, NovoCstCofins);
        if (!op.TemAlgumaAcao) { Erros.Add("Marque ao menos um imposto para zerar ou preencha CFOP/CST."); return; }
        if (!await Contexto.ConfirmarAsync("Manutenção em lote de notas fiscais",
                $"Aplicar as alterações selecionadas em {ids.Count} nota(s) fiscal(is)? Esta operação altera as bases e valores tributários no banco de dados.",
                "Aplicar manutenção", "Cancelar")) return;

        var r = await app.Fiscal().ManutencaoLote.AplicarAsync(empresa, ids, op, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        await ConsultarAsync();
        Mensagem = r.Valor.Resumo;
    }, Permissao.FiscalDocumentosImportar);
}
