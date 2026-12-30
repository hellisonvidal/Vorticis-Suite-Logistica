using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vorticis.Desktop.Comum;
using Vorticis.Domain.Comum;
using Vorticis.Domain.Seguranca;

namespace Vorticis.Frota.Desktop.ViewModels;

public sealed record AgendaColetaItem(Coleta C)
{
    public int Numero => C.Numero;
    public string NotaFiscal => C.NotaFiscal ?? "";
    public string Data => C.AgendadaEm.ToString("dd/MM/yyyy");
    public string Hora => C.AgendadaEm.ToString("HH:mm");
    public string DataHora => C.AgendadaEm.ToString("dd/MM HH:mm");
    public string Remetente => C.Remetente ?? "";
    public string Destinatario => C.Destinatario ?? "";
    public string Endereco => C.EnderecoColeta;
    public string Mercadoria => C.Mercadoria ?? "";
    public string VolumesPeso => $"{C.Volumes} vol · {C.PesoKg.ToString("N1", Formato.PtBr)} kg";
    public string Placa => RegrasFrota.FormatarPlaca(C.Placa ?? "");
    public string Motorista => C.MotoristaNome ?? "";
    public string Rota => C.RotaNome ?? "";
    public string Situacao => RegrasFrota.Rotulo(C.Situacao);
    public bool PodeAlterar => C.Situacao is "AGENDADA" or "EM_COLETA";
}

/// <summary>
/// Transporte › Coletas › Agenda de coletas: calendário diário e semanal das ordens de coleta,
/// filtros por situação/motorista/veículo, andamento rápido (iniciar, concluir, cancelar), reagendamento e impressão.
/// </summary>
public partial class AgendaColetasViewModel(IContexto contexto) : FrotaBase(contexto, Permissao.FrotaOperacao)
{
    public ObservableCollection<AgendaColetaItem> Itens { get; } = [];
    public ObservableCollection<Opcao> FiltroMotoristas { get; } = [];
    public ObservableCollection<Opcao> FiltroVeiculos { get; } = [];
    public static IReadOnlyList<OpcaoFiltro> FiltroSituacoes => ColetasViewModel.FiltroSituacoes;

    [ObservableProperty] private DateTime? _dataSelecionada = DateTime.Today;
    [ObservableProperty] private bool _modoSemana = true;
    [ObservableProperty] private OpcaoFiltro? _filtroSituacao = ColetasViewModel.FiltroSituacoes[0];
    [ObservableProperty] private Opcao? _filtroMotorista;
    [ObservableProperty] private Opcao? _filtroVeiculo;
    [ObservableProperty] private AgendaColetaItem? _selecionada;
    [ObservableProperty] private DateTime? _novaData = DateTime.Today;
    [ObservableProperty] private string _novaHora = "08:00";
    [ObservableProperty] private string _notaFiscal = "";

    [ObservableProperty] private string _periodoTexto = "";
    [ObservableProperty] private int _totalColetas;
    [ObservableProperty] private int _totalAgendadas;
    [ObservableProperty] private int _totalEmColeta;
    [ObservableProperty] private int _totalColetadas;
    [ObservableProperty] private int _totalCanceladas;
    [ObservableProperty] private string _pesoTotalTexto = "0,0 kg";

    partial void OnDataSelecionadaChanged(DateTime? value) => _ = CarregarAsync();
    partial void OnModoSemanaChanged(bool value) => _ = CarregarAsync();
    partial void OnFiltroSituacaoChanged(OpcaoFiltro? value) => _ = CarregarAsync();
    partial void OnFiltroMotoristaChanged(Opcao? value) => _ = CarregarAsync();
    partial void OnFiltroVeiculoChanged(Opcao? value) => _ = CarregarAsync();

    partial void OnSelecionadaChanged(AgendaColetaItem? value)
    {
        if (value?.C is not { } c) { NotaFiscal = ""; return; }
        NovaData = c.AgendadaEm.Date;
        NovaHora = c.AgendadaEm.ToString("HH:mm");
        NotaFiscal = c.NotaFiscal ?? "";
    }

    /// <summary>Calcula o intervalo (início e fim) para visualização diária ou semanal (segunda a domingo).</summary>
    public static (DateOnly Inicio, DateOnly Fim) CalcularIntervalo(DateOnly referencia, bool semana)
    {
        if (!semana) return (referencia, referencia);
        var deslocamento = ((int)referencia.DayOfWeek + 6) % 7; // segunda = 0 ... domingo = 6
        var inicio = referencia.AddDays(-deslocamento);
        return (inicio, inicio.AddDays(6));
    }

    public async Task CarregarAsync()
    {
        if (Contexto.App is not { } app || Contexto.Sessao is not { } sessao || Contexto.EmpresaId is not { } empresa) return;
        var g = NovaGeracao();
        var referencia = Ext.Dia(DataSelecionada);
        var (inicio, fim) = CalcularIntervalo(referencia, ModoSemana);

        await CarregarCombosAsync(app, empresa, sessao.Id, "(todos)");
        var coletas = await app.Frota().ColetasAsync(empresa, inicio, fim, FiltroSituacao?.Valor, sessao.Id);
        if (!EhAtual(g)) return;

        var motSel = FiltroMotorista?.Id;
        var veiSel = FiltroVeiculo?.Id;
        FiltroMotoristas.Clear();
        foreach (var m in MotoristasOpcoes) FiltroMotoristas.Add(m);
        FiltroVeiculos.Clear();
        foreach (var v in VeiculosOpcoes) FiltroVeiculos.Add(v);
        FiltroMotorista = Escolher(FiltroMotoristas, motSel) ?? FiltroMotoristas.FirstOrDefault();
        FiltroVeiculo = Escolher(FiltroVeiculos, veiSel) ?? FiltroVeiculos.FirstOrDefault();

        IEnumerable<Coleta> filtradas = coletas;
        if (FiltroMotorista?.Id is { } motId) filtradas = filtradas.Where(c => c.MotoristaId == motId);
        if (FiltroVeiculo?.Id is { } veiId) filtradas = filtradas.Where(c => c.VeiculoId == veiId);
        var ordenadas = filtradas.OrderBy(c => c.AgendadaEm).ThenBy(c => c.Numero).ToList();

        var selId = Selecionada?.C.Id;
        Itens.Clear();
        foreach (var c in ordenadas) Itens.Add(new AgendaColetaItem(c));
        Selecionada = selId is { } id ? Itens.FirstOrDefault(i => i.C.Id == id) : Itens.FirstOrDefault();

        PeriodoTexto = ModoSemana
            ? $"Semana de {Ext.Data(inicio)} a {Ext.Data(fim)}"
            : $"Dia {Ext.Data(referencia)} ({referencia.ToDateTime(TimeOnly.MinValue).ToString("dddd", Formato.PtBr)})";
        TotalColetas = ordenadas.Count;
        TotalAgendadas = ordenadas.Count(c => c.Situacao == "AGENDADA");
        TotalEmColeta = ordenadas.Count(c => c.Situacao == "EM_COLETA");
        TotalColetadas = ordenadas.Count(c => c.Situacao == "COLETADA");
        TotalCanceladas = ordenadas.Count(c => c.Situacao == "CANCELADA");
        PesoTotalTexto = $"{ordenadas.Sum(c => c.PesoKg).ToString("N1", Formato.PtBr)} kg";
    }

    [RelayCommand]
    private void Hoje() => DataSelecionada = DateTime.Today;

    [RelayCommand]
    private void Anterior() => DataSelecionada = (DataSelecionada ?? DateTime.Today).AddDays(ModoSemana ? -7 : -1);

    [RelayCommand]
    private void Proximo() => DataSelecionada = (DataSelecionada ?? DateTime.Today).AddDays(ModoSemana ? 7 : 1);

    [RelayCommand]
    private void VerDia() => ModoSemana = false;

    [RelayCommand]
    private void VerSemana() => ModoSemana = true;

    [RelayCommand]
    private Task IniciarColetaAsync() => AlterarSituacaoAsync("EM_COLETA", "em coleta");

    [RelayCommand]
    private Task ConcluirColetaAsync() => AlterarSituacaoAsync("COLETADA", "coletada");

    [RelayCommand]
    private async Task CancelarColetaAsync()
    {
        if (Selecionada?.C is not { } c) { Erros.Clear(); Erros.Add("Selecione uma coleta na agenda."); return; }
        if (!await Contexto.ConfirmarAsync("Cancelar coleta", $"Cancelar a ordem de coleta nº {c.Numero}?")) return;
        await AlterarSituacaoAsync("CANCELADA", "cancelada");
    }

    private Task AlterarSituacaoAsync(string novaSituacao, string descricao) => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.C is not { } c) { Erros.Add("Selecione uma coleta na agenda."); return; }
        var atualizada = c with { Situacao = novaSituacao };
        var r = await app.Frota().GravarColetaAsync(empresa, atualizada, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        await CarregarAsync();
        Mensagem = $"Coleta nº {c.Numero} marcada como {descricao}.";
    }, Permissao.FrotaOperacao);

    [RelayCommand]
    private Task SalvarNotaFiscalAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.C is not { } c) { Erros.Add("Selecione uma coleta na agenda."); return; }
        var atualizada = c with { NotaFiscal = NotaFiscal };
        var r = await app.Frota().GravarColetaAsync(empresa, atualizada, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        await CarregarAsync();
        Mensagem = $"Nota fiscal da coleta nº {c.Numero} atualizada.";
    }, Permissao.FrotaOperacao);

    [RelayCommand]
    private Task ReagendarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.C is not { } c) { Erros.Add("Selecione uma coleta na agenda."); return; }
        if (!TimeOnly.TryParse(NovaHora, out var hora)) { Erros.Add("Informe a hora no formato 08:30."); return; }
        var novaDataHora = Ext.Dia(NovaData).ToDateTime(hora);
        var atualizada = c with { AgendadaEm = novaDataHora, NotaFiscal = NotaFiscal };
        var r = await app.Frota().GravarColetaAsync(empresa, atualizada, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        DataSelecionada = novaDataHora.Date;
        await CarregarAsync();
        Mensagem = $"Coleta nº {c.Numero} reagendada para {novaDataHora:dd/MM/yyyy HH:mm}.";
    }, Permissao.FrotaOperacao);

    [RelayCommand]
    private void ImprimirOrdem()
    {
        Erros.Clear();
        Mensagem = null;
        if (Selecionada?.C is not { } c) { Erros.Add("Selecione uma coleta na agenda."); return; }
        try
        {
            var arquivo = ArquivosGerados.Salvar($"ordem_de_coleta_{c.Numero}.pdf", ServicoFrota.OrdemColetaPdf(c, Contexto.DescricaoEmpresa, Contexto.Sessao?.Nome ?? ""));
            Mensagem = $"Ordem de coleta salva em PDF: {arquivo}";
        }
        catch (Exception ex)
        {
            Erros.Add($"Não foi possível gerar o PDF: {ex.Message}");
        }
    }

    [RelayCommand]
    private void AbrirOrdens() => Contexto.AbrirTela(FrotaTelas.Coletas);
}
