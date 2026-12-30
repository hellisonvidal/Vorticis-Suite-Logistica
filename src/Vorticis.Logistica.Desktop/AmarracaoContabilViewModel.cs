using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Npgsql;
using Vorticis.Application.Contabil;
using Vorticis.Desktop.Comum.ViewModels;

namespace Vorticis.Logistica.Desktop;

/// <summary>Linha exibida na grade da Central de Amarração Contábil.</summary>
public sealed record RegraAmarracaoLinha(RegraAmarracaoContabil Regra, string NomeEvento)
{
    public long Id => Regra.Id;
    public string Modulo => Regra.Modulo;
    public string Evento => NomeEvento;
    public string Filtro => string.IsNullOrWhiteSpace(Regra.Filtro) ? "(padrão)" : Regra.Filtro;
    public string ContaDebito => Regra.ContaDebito;
    public string ContaCredito => Regra.ContaCredito;
    public string Modo => Regra.ModoIntegracao == MotorAmarracaoContabil.ModoOnline ? "On-line" : "Em lote";
    public string CcVeiculo => Regra.UsarCentroCustoVeiculo ? "Sim" : "Não";
    public int Prioridade => Regra.Prioridade;
    public string Ativa => Regra.Ativa ? "Sim" : "Não";
}

/// <summary>
/// Configurações › Contabilidade › Central de amarração contábil:
/// unifica em um só lugar as regras de reflexo contábil de todos os módulos operacionais
/// (Compras, Faturamento, Transporte, Financeiro, Frotas e Imobilizado), com validação no Plano de Contas e simulador.
/// </summary>
public partial class AmarracaoContabilViewModel : ModuloViewModel
{
    public const string ChaveTela = "amarracaocontabil";

    public static IReadOnlyList<string> FiltrosModulo { get; } = ["Todos", .. MotorAmarracaoContabil.Modulos];
    public static IReadOnlyList<string> ModulosDisponiveis => MotorAmarracaoContabil.Modulos;
    public static IReadOnlyList<string> ModosIntegracao { get; } = ["Em lote (revisão)", "On-line (tempo real)"];

    private long _editandoId;
    private readonly List<RegraAmarracaoContabil> _todasRegras = [];

    public ObservableCollection<RegraAmarracaoLinha> Regras { get; } = [];
    public ObservableCollection<EventoContabilDefinicao> EventosDoModulo { get; } = [];

    [ObservableProperty] private string _filtroModulo = "Todos";
    [ObservableProperty] private RegraAmarracaoLinha? _regraSelecionada;
    [ObservableProperty] private string _moduloSelecionado = "Compras";
    [ObservableProperty] private EventoContabilDefinicao? _eventoSelecionado;
    [ObservableProperty] private string _filtro = "";
    [ObservableProperty] private string _contaDebito = "";
    [ObservableProperty] private string _contaCredito = "";
    [ObservableProperty] private string _historicoPadrao = "";
    [ObservableProperty] private int _indiceModoIntegracao;
    [ObservableProperty] private bool _usarCentroCustoVeiculo;
    [ObservableProperty] private string _prioridadeTexto = "100";
    [ObservableProperty] private bool _ativa = true;
    [ObservableProperty] private string _dicaEvento = "";

    // Simulador
    [ObservableProperty] private string _simFiltro = "";
    [ObservableProperty] private string _simContaCadastro = "";
    [ObservableProperty] private string _simDocumento = "NF 1234";
    [ObservableProperty] private string _simParticipante = "Fornecedor Exemplo";
    [ObservableProperty] private string _simVeiculo = "ABC1D23";
    [ObservableProperty] private string _resultadoSimulacao = "Escolha um módulo e evento acima e clique em \"Simular lançamento\" para conferir qual regra será aplicada.";

    public AmarracaoContabilViewModel(IContexto contexto) : base(contexto)
    {
        AtualizarEventosDoModulo(null);
    }

    public Task CarregarAsync() => CarregarRegrasAsync();

    partial void OnFiltroModuloChanged(string value) => AplicarFiltroGrade();

    partial void OnModuloSelecionadoChanged(string value) => AtualizarEventosDoModulo(null);

    partial void OnEventoSelecionadoChanged(EventoContabilDefinicao? value)
    {
        if (value is null) { DicaEvento = ""; return; }
        DicaEvento = $"{value.Descricao}  |  Sugestão: Débito = {value.DicaDebito} · Crédito = {value.DicaCredito}";
        if (_editandoId == 0)
        {
            HistoricoPadrao = value.HistoricoSugerido;
            UsarCentroCustoVeiculo = value.UsaCentroCustoVeiculoPadrao;
        }
    }

    partial void OnRegraSelecionadaChanged(RegraAmarracaoLinha? value)
    {
        if (value is null) return;
        var r = value.Regra;
        _editandoId = r.Id;
        if (ModuloSelecionado != r.Modulo) ModuloSelecionado = r.Modulo;
        AtualizarEventosDoModulo(r.Evento);
        Filtro = r.Filtro ?? "";
        ContaDebito = r.ContaDebito;
        ContaCredito = r.ContaCredito;
        HistoricoPadrao = r.HistoricoPadrao;
        IndiceModoIntegracao = r.ModoIntegracao == MotorAmarracaoContabil.ModoOnline ? 1 : 0;
        UsarCentroCustoVeiculo = r.UsarCentroCustoVeiculo;
        PrioridadeTexto = r.Prioridade.ToString();
        Ativa = r.Ativa;
        Erros.Clear();
        Mensagem = null;
    }

    private void AtualizarEventosDoModulo(string? codigoPreferido)
    {
        EventosDoModulo.Clear();
        foreach (var ev in MotorAmarracaoContabil.Eventos.Where(e => e.Modulo == ModuloSelecionado))
            EventosDoModulo.Add(ev);
        EventoSelecionado = (codigoPreferido is not null ? EventosDoModulo.FirstOrDefault(e => e.Codigo == codigoPreferido) : null)
                            ?? EventosDoModulo.FirstOrDefault();
    }

    private void AplicarFiltroGrade()
    {
        Regras.Clear();
        var lista = FiltroModulo == "Todos"
            ? _todasRegras
            : _todasRegras.Where(r => r.Modulo.Equals(FiltroModulo, StringComparison.OrdinalIgnoreCase));
        foreach (var r in lista)
        {
            var nome = MotorAmarracaoContabil.BuscarEvento(r.Modulo, r.Evento)?.Nome ?? r.Evento;
            Regras.Add(new RegraAmarracaoLinha(r, nome));
        }
    }

    private async Task CarregarRegrasAsync()
    {
        if (Contexto?.App is not { } app || Contexto.EmpresaId is not { } empresa) return;
        await using var conn = await app.DataSource.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("""
            SELECT id, modulo, evento, filtro, conta_debito, conta_credito, historico_padrao,
                   usar_centro_custo_veiculo, modo_integracao, prioridade, ativa
              FROM contabil.amarracao_modulo
             WHERE empresa_id = @e
             ORDER BY modulo, evento, prioridade, id
            """, conn);
        cmd.Parameters.AddWithValue("e", empresa);
        _todasRegras.Clear();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            _todasRegras.Add(new RegraAmarracaoContabil(
                r.GetInt64(0),
                r.GetString(1),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetString(6),
                r.GetBoolean(7),
                r.GetString(8),
                r.GetInt32(9),
                r.GetBoolean(10)));
        }
        AplicarFiltroGrade();
    }

    [RelayCommand]
    private void NovaRegra()
    {
        _editandoId = 0;
        RegraSelecionada = null;
        Filtro = "";
        ContaDebito = "";
        ContaCredito = "";
        HistoricoPadrao = EventoSelecionado?.HistoricoSugerido ?? "";
        IndiceModoIntegracao = 0;
        UsarCentroCustoVeiculo = EventoSelecionado?.UsaCentroCustoVeiculoPadrao ?? false;
        PrioridadeTexto = "100";
        Ativa = true;
        Erros.Clear();
        Mensagem = null;
    }

    private static async Task<string?> ValidarContaAnaliticaAsync(NpgsqlConnection conn, long empresa, string codigo, string rotulo)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT nome FROM contabil.plano_contas
             WHERE empresa_id = @e AND codigo = @c AND tipo = 'A' AND ativa
            """, conn);
        cmd.Parameters.AddWithValue("e", empresa);
        cmd.Parameters.AddWithValue("c", codigo);
        var nome = await cmd.ExecuteScalarAsync() as string;
        if (nome is not null) return null;

        // Só exige existência se a empresa já possuir plano de contas cadastrado
        await using var temPlano = new NpgsqlCommand("SELECT 1 FROM contabil.plano_contas WHERE empresa_id = @e LIMIT 1", conn);
        temPlano.Parameters.AddWithValue("e", empresa);
        return await temPlano.ExecuteScalarAsync() is null
            ? null
            : $"{rotulo} \"{codigo}\" não encontrada como conta analítica ativa no Plano de Contas desta empresa.";
    }

    [RelayCommand]
    private async Task SalvarAsync()
    {
        Erros.Clear();
        Mensagem = null;
        if (Contexto.App is not { } app || Contexto.EmpresaId is not { } empresa) { Erros.Add("Selecione uma empresa."); return; }
        if (EventoSelecionado is not { } ev) { Erros.Add("Selecione o módulo e o evento contábil."); return; }
        var deb = ContaDebito.Trim();
        var cre = ContaCredito.Trim();
        if (string.IsNullOrWhiteSpace(deb)) { Erros.Add("Informe o código da conta de débito."); return; }
        if (string.IsNullOrWhiteSpace(cre)) { Erros.Add("Informe o código da conta de crédito."); return; }
        if (deb.Equals(cre, StringComparison.OrdinalIgnoreCase)) { Erros.Add("A conta de débito e a conta de crédito não podem ser iguais."); return; }
        if (!int.TryParse(PrioridadeTexto.Trim(), out var prioridade) || prioridade < 1 || prioridade > 9999)
        {
            Erros.Add("Informe uma prioridade válida (número de 1 a 9999; menor = maior prioridade).");
            return;
        }
        var hist = string.IsNullOrWhiteSpace(HistoricoPadrao) ? ev.HistoricoSugerido : HistoricoPadrao.Trim();
        var modo = IndiceModoIntegracao == 1 ? MotorAmarracaoContabil.ModoOnline : MotorAmarracaoContabil.ModoLote;
        var filtroLimpo = string.IsNullOrWhiteSpace(Filtro) ? null : Filtro.Trim();

        await using var conn = await app.DataSource.OpenConnectionAsync();
        if (await ValidarContaAnaliticaAsync(conn, empresa, deb, "Conta de débito") is { } errD) { Erros.Add(errD); return; }
        if (await ValidarContaAnaliticaAsync(conn, empresa, cre, "Conta de crédito") is { } errC) { Erros.Add(errC); return; }

        if (_editandoId == 0)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO contabil.amarracao_modulo
                    (empresa_id, modulo, evento, filtro, conta_debito, conta_credito, historico_padrao,
                     usar_centro_custo_veiculo, modo_integracao, prioridade, ativa)
                VALUES (@e, @m, @ev, @f, @d, @c, @h, @cc, @modo, @p, @a)
                RETURNING id
                """, conn);
            cmd.Parameters.AddWithValue("e", empresa);
            cmd.Parameters.AddWithValue("m", ModuloSelecionado);
            cmd.Parameters.AddWithValue("ev", ev.Codigo);
            cmd.Parameters.AddWithValue("f", filtroLimpo is null ? (object)DBNull.Value : filtroLimpo);
            cmd.Parameters.AddWithValue("d", deb);
            cmd.Parameters.AddWithValue("c", cre);
            cmd.Parameters.AddWithValue("h", hist);
            cmd.Parameters.AddWithValue("cc", UsarCentroCustoVeiculo);
            cmd.Parameters.AddWithValue("modo", modo);
            cmd.Parameters.AddWithValue("p", prioridade);
            cmd.Parameters.AddWithValue("a", Ativa);
            _editandoId = (long)(await cmd.ExecuteScalarAsync())!;
        }
        else
        {
            await using var cmd = new NpgsqlCommand("""
                UPDATE contabil.amarracao_modulo
                   SET modulo = @m, evento = @ev, filtro = @f, conta_debito = @d, conta_credito = @c,
                       historico_padrao = @h, usar_centro_custo_veiculo = @cc, modo_integracao = @modo,
                       prioridade = @p, ativa = @a, atualizado_em = now()
                 WHERE id = @id AND empresa_id = @e
                """, conn);
            cmd.Parameters.AddWithValue("id", _editandoId);
            cmd.Parameters.AddWithValue("e", empresa);
            cmd.Parameters.AddWithValue("m", ModuloSelecionado);
            cmd.Parameters.AddWithValue("ev", ev.Codigo);
            cmd.Parameters.AddWithValue("f", filtroLimpo is null ? (object)DBNull.Value : filtroLimpo);
            cmd.Parameters.AddWithValue("d", deb);
            cmd.Parameters.AddWithValue("c", cre);
            cmd.Parameters.AddWithValue("h", hist);
            cmd.Parameters.AddWithValue("cc", UsarCentroCustoVeiculo);
            cmd.Parameters.AddWithValue("modo", modo);
            cmd.Parameters.AddWithValue("p", prioridade);
            cmd.Parameters.AddWithValue("a", Ativa);
            await cmd.ExecuteNonQueryAsync();
        }

        await CarregarRegrasAsync();
        RegraSelecionada = Regras.FirstOrDefault(x => x.Id == _editandoId);
        Mensagem = $"Amarração contábil salva para {ModuloSelecionado} › {ev.Nome}.";
    }

    [RelayCommand]
    private async Task ExcluirAsync()
    {
        Erros.Clear();
        Mensagem = null;
        if (RegraSelecionada is not { } sel) { Erros.Add("Selecione uma amarração na grade para excluir."); return; }
        if (Contexto.App is not { } app || Contexto.EmpresaId is not { } empresa) return;
        if (!await Contexto.ConfirmarAsync("Excluir amarração", $"Excluir a amarração de {sel.Modulo} › {sel.Evento}?")) return;
        await using var conn = await app.DataSource.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("DELETE FROM contabil.amarracao_modulo WHERE id = @id AND empresa_id = @e", conn);
        cmd.Parameters.AddWithValue("id", sel.Id);
        cmd.Parameters.AddWithValue("e", empresa);
        await cmd.ExecuteNonQueryAsync();
        NovaRegra();
        await CarregarRegrasAsync();
        Mensagem = "Amarração excluída.";
    }

    [RelayCommand]
    private void Simular()
    {
        Erros.Clear();
        if (EventoSelecionado is not { } ev)
        {
            ResultadoSimulacao = "Selecione um módulo e um evento para simular.";
            return;
        }
        var res = MotorAmarracaoContabil.Resolver(
            _todasRegras,
            ModuloSelecionado,
            ev.Codigo,
            filtro: SimFiltro,
            contaCadastroVinculado: SimContaCadastro,
            substituirCreditoPeloCadastro: ModuloSelecionado is "Compras" or "Frotas",
            documento: SimDocumento,
            participante: SimParticipante,
            veiculo: SimVeiculo);

        if (!res.Sucesso)
        {
            ResultadoSimulacao = $"[PENDENTE] {string.Join(" ", res.Erros)}";
            return;
        }

        var r = res.Valor;
        var modo = r.ModoIntegracao == MotorAmarracaoContabil.ModoOnline ? "On-line (tempo real)" : "Em lote (revisão)";
        var cc = r.UsarCentroCustoVeiculo ? $"Sim ({SimVeiculo})" : "Não";
        ResultadoSimulacao = $"Origem: {r.OrigemResolucao}  |  Modo: {modo}  |  CC Veículo: {cc}\n" +
                             $"D {r.ContaDebito}   /   C {r.ContaCredito}\n" +
                             $"Histórico: {r.Historico}";
    }
}
