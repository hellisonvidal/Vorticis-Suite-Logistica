using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Npgsql;
using Vorticis.Application.Relatorios;
using Vorticis.Desktop.Comum;
using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Comum;
using Vorticis.Infra.Relatorios;

namespace Vorticis.Logistica.Desktop;

public sealed record ColunaFonteRelatorio(string Chave, string Titulo, string ExpressaoSql, TipoColuna Tipo = TipoColuna.Texto, bool Padrao = true);

public sealed record FonteRelatorioCustomizado(
    string Modulo,
    string Chave,
    string Nome,
    string TabelaFromSql,
    string? ColunaDataSql,
    string OrderBySql,
    IReadOnlyList<ColunaFonteRelatorio> Colunas);

public sealed record RelatorioCustomizadoSalvo(
    long Id,
    string Modulo,
    string FonteDados,
    string Nome,
    string? Descricao,
    IReadOnlyList<string> Colunas)
{
    public override string ToString() => $"[{Modulo}] {Nome}";
}

public sealed partial class ColunaSelecaoItem(ColunaFonteRelatorio coluna, bool marcada) : ObservableObject
{
    public ColunaFonteRelatorio Coluna { get; } = coluna;
    public string Chave => Coluna.Chave;
    public string Titulo => Coluna.Titulo;
    [ObservableProperty] private bool _marcada = marcada;
}

/// <summary>
/// Configurações › Relatórios › Relatórios customizados por módulo:
/// permite criar, salvar, editar, executar e exportar (PDF, Excel, CSV) relatórios personalizados para qualquer módulo da Suite.
/// </summary>
public partial class RelatoriosCustomizadosViewModel(IContexto contexto) : ModuloViewModel(contexto)
{
    public const string ChaveTela = "relatorioscustomizados";

    public static IReadOnlyList<string> ModulosDisponiveis { get; } =
        ["Frotas", "Transporte", "Faturamento", "Compras", "Financeiro", "Gestão", "Contabilidade"];

    public static IReadOnlyList<FonteRelatorioCustomizado> Fontes { get; } =
    [
        new("Frotas", "frota_veiculos", "Veículos cadastrados",
            "frota.veiculo v LEFT JOIN frota.frota f ON f.id = v.frota_id",
            null, "v.placa",
            [
                new("placa", "Placa", "v.placa"),
                new("modelo", "Modelo", "COALESCE(v.modelo, '')"),
                new("marca", "Marca", "COALESCE(v.marca, '')"),
                new("ano", "Ano", "COALESCE(v.ano_modelo::text, '')"),
                new("frota", "Frota", "COALESCE(f.descricao, '')"),
                new("situacao", "Situação", "CASE WHEN v.ativo THEN 'Ativo' ELSE 'Inativo' END"),
                new("hodometro", "Hodômetro", "v.km_atual", TipoColuna.Valor),
            ]),
        new("Frotas", "frota_abastecimentos", "Abastecimentos",
            "frota.abastecimento a JOIN frota.veiculo v ON v.id = a.veiculo_id",
            "a.data", "a.data DESC, a.id DESC",
            [
                new("data", "Data", "a.data", TipoColuna.Data),
                new("placa", "Placa", "v.placa"),
                new("combustivel", "Combustível", "a.combustivel"),
                new("litros", "Litros", "a.litros", TipoColuna.Valor),
                new("valor_total", "Valor total", "a.valor_total", TipoColuna.Valor),
                new("hodometro", "Hodômetro", "a.km", TipoColuna.Valor),
            ]),
        new("Frotas", "frota_ordens", "Ordens de serviço (Manutenção)",
            "frota.ordem_servico o JOIN frota.veiculo v ON v.id = o.veiculo_id",
            "o.data", "o.data DESC, o.numero DESC",
            [
                new("numero", "Nº OS", "o.numero", TipoColuna.Inteiro),
                new("data", "Abertura", "o.data", TipoColuna.Data),
                new("placa", "Placa", "v.placa"),
                new("tipo", "Tipo", "o.tipo"),
                new("situacao", "Situação", "o.situacao"),
                new("total", "Valor total", "(o.valor_pecas + o.valor_mao_obra)", TipoColuna.Valor),
            ]),
        new("Transporte", "tms_coletas", "Coletas e agendamentos",
            "frota.coleta c LEFT JOIN core.participante rm ON rm.id = c.remetente_id LEFT JOIN core.participante ds ON ds.id = c.destinatario_id LEFT JOIN frota.veiculo v ON v.id = c.veiculo_id LEFT JOIN frota.motorista m ON m.id = c.motorista_id",
            "c.agendada_em::date", "c.agendada_em DESC, c.numero DESC",
            [
                new("numero", "Nº", "c.numero", TipoColuna.Inteiro),
                new("data", "Data", "c.agendada_em::date", TipoColuna.Data),
                new("nota_fiscal", "Nota fiscal", "COALESCE(c.nota_fiscal, '')"),
                new("remetente", "Remetente", "COALESCE(rm.nome, '')"),
                new("destinatario", "Destinatário", "COALESCE(ds.nome, '')"),
                new("endereco", "Endereço", "c.endereco_coleta", Padrao: false),
                new("peso", "Peso (kg)", "c.peso_kg", TipoColuna.Valor),
                new("valor", "Valor mercadoria", "c.valor_mercadoria", TipoColuna.Valor),
                new("motorista", "Motorista", "COALESCE(m.nome, '')"),
                new("placa", "Placa", "COALESCE(v.placa, '')"),
                new("situacao", "Situação", "c.situacao"),
            ]),
        new("Transporte", "tms_ctes", "Conhecimentos de transporte (CT-e)",
            "tms.cte t LEFT JOIN core.participante tom ON tom.id = t.tomador_id",
            "t.emissao", "t.emissao DESC, t.numero DESC",
            [
                new("numero", "Número", "t.numero", TipoColuna.Inteiro),
                new("emissao", "Emissão", "t.emissao", TipoColuna.Data),
                new("tomador", "Tomador", "COALESCE(tom.nome, '')"),
                new("valor_frete", "Valor frete", "t.valor_total", TipoColuna.Valor),
                new("icms", "ICMS", "t.icms", TipoColuna.Valor),
                new("situacao", "Situação", "t.situacao"),
            ]),
        new("Faturamento", "fiscal_saidas", "Notas fiscais de saída",
            "fiscal.documento d LEFT JOIN core.participante p ON p.id = d.participante_id",
            "d.data_entrada_saida", "d.data_entrada_saida DESC, d.numero DESC",
            [
                new("data", "Data", "d.data_entrada_saida", TipoColuna.Data),
                new("modelo", "Modelo", "d.modelo"),
                new("numero", "Número", "d.numero"),
                new("cliente", "Cliente", "COALESCE(p.nome, d.destinatario_nome, '')"),
                new("valor_total", "Valor total", "d.valor_total", TipoColuna.Valor),
                new("bc_icms", "BC ICMS", "d.vl_bc_icms", TipoColuna.Valor, Padrao: false),
                new("icms", "ICMS", "d.vl_icms", TipoColuna.Valor),
                new("pis", "PIS", "d.vl_pis", TipoColuna.Valor),
                new("cofins", "COFINS", "d.vl_cofins", TipoColuna.Valor),
                new("iss", "ISS", "d.vl_iss", TipoColuna.Valor),
                new("situacao", "Situação", "d.situacao"),
            ]),
        new("Compras", "fiscal_entradas", "Notas fiscais de entrada (Compras)",
            "fiscal.documento d LEFT JOIN core.participante p ON p.id = d.participante_id",
            "d.data_entrada_saida", "d.data_entrada_saida DESC, d.numero DESC",
            [
                new("data", "Data", "d.data_entrada_saida", TipoColuna.Data),
                new("modelo", "Modelo", "d.modelo"),
                new("numero", "Número", "d.numero"),
                new("fornecedor", "Fornecedor", "COALESCE(p.nome, d.emitente_nome, '')"),
                new("valor_total", "Valor total", "d.valor_total", TipoColuna.Valor),
                new("bc_icms", "BC ICMS", "d.vl_bc_icms", TipoColuna.Valor),
                new("icms", "ICMS", "d.vl_icms", TipoColuna.Valor),
                new("ipi", "IPI", "d.vl_ipi", TipoColuna.Valor),
                new("pis", "PIS", "d.vl_pis", TipoColuna.Valor),
                new("cofins", "COFINS", "d.vl_cofins", TipoColuna.Valor),
                new("situacao", "Situação", "d.situacao"),
            ]),
        new("Financeiro", "fin_pagar", "Contas a pagar",
            "fiscal.duplicata d LEFT JOIN core.participante p ON p.id = d.participante_id",
            "d.vencimento", "d.vencimento, d.numero_documento",
            [
                new("vencimento", "Vencimento", "d.vencimento", TipoColuna.Data),
                new("emissao", "Emissão", "d.emissao", TipoColuna.Data, Padrao: false),
                new("documento", "Documento", "d.numero_documento || '/' || d.parcela"),
                new("fornecedor", "Fornecedor", "COALESCE(p.nome, '')"),
                new("valor", "Valor", "d.valor", TipoColuna.Valor),
                new("saldo", "Saldo", "d.saldo", TipoColuna.Valor),
                new("situacao", "Situação", "d.situacao"),
            ]),
        new("Financeiro", "fin_receber", "Contas a receber",
            "fiscal.duplicata d LEFT JOIN core.participante p ON p.id = d.participante_id",
            "d.vencimento", "d.vencimento, d.numero_documento",
            [
                new("vencimento", "Vencimento", "d.vencimento", TipoColuna.Data),
                new("emissao", "Emissão", "d.emissao", TipoColuna.Data, Padrao: false),
                new("documento", "Documento", "d.numero_documento || '/' || d.parcela"),
                new("cliente", "Cliente", "COALESCE(p.nome, '')"),
                new("valor", "Valor", "d.valor", TipoColuna.Valor),
                new("saldo", "Saldo", "d.saldo", TipoColuna.Valor),
                new("situacao", "Situação", "d.situacao"),
            ]),
        new("Gestão", "gestao_notas_mes", "Consolidado de documentos fiscais",
            "fiscal.documento d",
            "d.data_entrada_saida", "d.data_entrada_saida DESC, d.numero DESC",
            [
                new("data", "Data", "d.data_entrada_saida", TipoColuna.Data),
                new("operacao", "Operação", "CASE WHEN d.tipo_operacao = 'E' THEN 'Entrada' ELSE 'Saída' END"),
                new("modelo", "Modelo", "d.modelo"),
                new("numero", "Número", "d.numero"),
                new("valor_total", "Valor total", "d.valor_total", TipoColuna.Valor),
                new("icms", "ICMS", "d.vl_icms", TipoColuna.Valor),
                new("pis_cofins", "PIS+COFINS", "(d.vl_pis + d.vl_cofins)", TipoColuna.Valor),
                new("situacao", "Situação", "d.situacao"),
            ]),
        new("Contabilidade", "contab_plano", "Plano de contas",
            "contabil.plano_contas c",
            null, "c.codigo",
            [
                new("codigo", "Código", "c.codigo"),
                new("nome", "Descrição", "c.descricao"),
                new("tipo", "Tipo", "c.tipo"),
                new("natureza", "Natureza", "c.natureza_saldo"),
                new("sintetica", "Classificação", "CASE WHEN c.tipo = 'A' THEN 'Analítica' ELSE 'Sintética' END"),
            ]),
    ];

    public ObservableCollection<RelatorioCustomizadoSalvo> ModelosSalvos { get; } = [];
    public ObservableCollection<FonteRelatorioCustomizado> FontesDoModulo { get; } = [];
    public ObservableCollection<ColunaSelecaoItem> ColunasDisponiveis { get; } = [];
    public ObservableCollection<Vorticis.Fiscal.Desktop.ViewModels.TabelaExibida> Exibidas { get; } = [];

    [ObservableProperty] private string _moduloSelecionado = ModulosDisponiveis[0];
    [ObservableProperty] private FonteRelatorioCustomizado? _fonteSelecionada;
    [ObservableProperty] private RelatorioCustomizadoSalvo? _modeloSelecionado;
    [ObservableProperty] private string _nomeRelatorio = "";
    [ObservableProperty] private string _descricaoRelatorio = "";
    [ObservableProperty] private DateTime? _inicio = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private DateTime? _fim = DateTime.Today;
    [ObservableProperty] private string _resumoExecucao = "";

    private long _editandoId;
    private TabelaRelatorio? _ultimaTabela;

    public RelatoriosCustomizadosViewModel() : this(null!) { }

    public Task CarregarAsync() => CarregarModelosAsync();

    partial void OnModuloSelecionadoChanged(string value)
    {
        AtualizarFontesDoModulo(null);
    }

    partial void OnFonteSelecionadaChanged(FonteRelatorioCustomizado? value)
    {
        CarregarColunasDaFonte(value, null);
    }

    partial void OnModeloSelecionadoChanged(RelatorioCustomizadoSalvo? value)
    {
        if (value is null) return;
        _editandoId = value.Id;
        ModuloSelecionado = value.Modulo;
        AtualizarFontesDoModulo(value.FonteDados);
        CarregarColunasDaFonte(FonteSelecionada, value.Colunas);
        NomeRelatorio = value.Nome;
        DescricaoRelatorio = value.Descricao ?? "";
    }

    private void AtualizarFontesDoModulo(string? chaveFonte)
    {
        FontesDoModulo.Clear();
        foreach (var f in Fontes.Where(x => x.Modulo == ModuloSelecionado)) FontesDoModulo.Add(f);
        FonteSelecionada = chaveFonte is not null
            ? FontesDoModulo.FirstOrDefault(f => f.Chave == chaveFonte) ?? FontesDoModulo.FirstOrDefault()
            : FontesDoModulo.FirstOrDefault();
    }

    private void CarregarColunasDaFonte(FonteRelatorioCustomizado? fonte, IReadOnlyList<string>? selecionadas)
    {
        ColunasDisponiveis.Clear();
        if (fonte is null) return;
        var set = selecionadas is { Count: > 0 } ? selecionadas.ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        foreach (var c in fonte.Colunas)
            ColunasDisponiveis.Add(new ColunaSelecaoItem(c, set is not null ? set.Contains(c.Chave) : c.Padrao));
    }

    private async Task CarregarModelosAsync()
    {
        if (FontesDoModulo.Count == 0) AtualizarFontesDoModulo(null);
        if (Contexto?.App is not { } app || Contexto.EmpresaId is not { } empresa) return;
        try
        {
            await using var conn = await app.DataSource.OpenConnectionAsync();
            await using var cmd = new NpgsqlCommand("""
                SELECT id, modulo, fonte_dados, nome, descricao, colunas_json
                  FROM core.relatorio_customizado
                 WHERE empresa_id = @e
                 ORDER BY modulo, nome
                """, conn);
            cmd.Parameters.AddWithValue("e", empresa);
            ModelosSalvos.Clear();
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                var cols = JsonSerializer.Deserialize<List<string>>(r.GetString(5)) ?? [];
                ModelosSalvos.Add(new RelatorioCustomizadoSalvo(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), cols));
            }
        }
        catch (Exception ex) { Erros.Add($"Erro ao carregar modelos salvos: {ex.Message}"); }
    }

    [RelayCommand]
    private void NovoModelo()
    {
        _editandoId = 0;
        ModeloSelecionado = null;
        NomeRelatorio = "";
        DescricaoRelatorio = "";
        CarregarColunasDaFonte(FonteSelecionada, null);
        Erros.Clear();
        Mensagem = null;
    }

    [RelayCommand]
    private async Task SalvarModeloAsync()
    {
        Erros.Clear(); Mensagem = null;
        if (Contexto.App is not { } app || Contexto.EmpresaId is not { } empresa) { Erros.Add("Selecione uma empresa."); return; }
        if (FonteSelecionada is not { } fonte) { Erros.Add("Escolha o módulo e a fonte de dados."); return; }
        if (string.IsNullOrWhiteSpace(NomeRelatorio)) { Erros.Add("Informe o nome do relatório customizado."); return; }
        var cols = ColunasDisponiveis.Where(c => c.Marcada).Select(c => c.Chave).ToList();
        if (cols.Count == 0) { Erros.Add("Marque ao menos uma coluna para o relatório."); return; }

        try
        {
            var json = JsonSerializer.Serialize(cols);
            await using var conn = await app.DataSource.OpenConnectionAsync();
            if (_editandoId == 0)
            {
                await using var cmd = new NpgsqlCommand("""
                    INSERT INTO core.relatorio_customizado (empresa_id, modulo, fonte_dados, nome, descricao, colunas_json)
                    VALUES (@e, @m, @f, @n, @d, @c) RETURNING id
                    """, conn);
                cmd.Parameters.AddWithValue("e", empresa);
                cmd.Parameters.AddWithValue("m", ModuloSelecionado);
                cmd.Parameters.AddWithValue("f", fonte.Chave);
                cmd.Parameters.AddWithValue("n", NomeRelatorio.Trim());
                cmd.Parameters.AddWithValue("d", string.IsNullOrWhiteSpace(DescricaoRelatorio) ? DBNull.Value : DescricaoRelatorio.Trim());
                cmd.Parameters.AddWithValue("c", json);
                _editandoId = (long)(await cmd.ExecuteScalarAsync())!;
            }
            else
            {
                await using var cmd = new NpgsqlCommand("""
                    UPDATE core.relatorio_customizado
                       SET modulo = @m, fonte_dados = @f, nome = @n, descricao = @d, colunas_json = @c, atualizado_em = now()
                     WHERE id = @id AND empresa_id = @e
                    """, conn);
                cmd.Parameters.AddWithValue("id", _editandoId);
                cmd.Parameters.AddWithValue("e", empresa);
                cmd.Parameters.AddWithValue("m", ModuloSelecionado);
                cmd.Parameters.AddWithValue("f", fonte.Chave);
                cmd.Parameters.AddWithValue("n", NomeRelatorio.Trim());
                cmd.Parameters.AddWithValue("d", string.IsNullOrWhiteSpace(DescricaoRelatorio) ? DBNull.Value : DescricaoRelatorio.Trim());
                cmd.Parameters.AddWithValue("c", json);
                await cmd.ExecuteNonQueryAsync();
            }
            await CarregarModelosAsync();
            ModeloSelecionado = ModelosSalvos.FirstOrDefault(m => m.Id == _editandoId);
            Mensagem = $"Modelo \"{NomeRelatorio.Trim()}\" salvo para o módulo {ModuloSelecionado}.";
        }
        catch (Exception ex) { Erros.Add($"Erro ao salvar modelo: {ex.Message}"); }
    }

    [RelayCommand]
    private async Task ExcluirModeloAsync()
    {
        Erros.Clear(); Mensagem = null;
        if (Contexto.App is not { } app || Contexto.EmpresaId is not { } empresa || ModeloSelecionado is not { } sel)
        {
            Erros.Add("Selecione um modelo salvo para excluir.");
            return;
        }
        if (!await Contexto.ConfirmarAsync("Excluir relatório customizado", $"Excluir o modelo \"{sel.Nome}\"?")) return;
        try
        {
            await using var conn = await app.DataSource.OpenConnectionAsync();
            await using var cmd = new NpgsqlCommand("DELETE FROM core.relatorio_customizado WHERE id = @id AND empresa_id = @e", conn);
            cmd.Parameters.AddWithValue("id", sel.Id);
            cmd.Parameters.AddWithValue("e", empresa);
            await cmd.ExecuteNonQueryAsync();
            NovoModelo();
            await CarregarModelosAsync();
            Mensagem = "Modelo excluído.";
        }
        catch (Exception ex) { Erros.Add($"Erro ao excluir modelo: {ex.Message}"); }
    }

    [RelayCommand]
    private async Task GerarAsync()
    {
        Erros.Clear(); Mensagem = null;
        if (Contexto.App is not { } app || Contexto.EmpresaId is not { } empresa) { Erros.Add("Selecione uma empresa."); return; }
        if (FonteSelecionada is not { } fonte) { Erros.Add("Escolha o módulo e a fonte de dados."); return; }
        var cols = ColunasDisponiveis.Where(c => c.Marcada).Select(c => c.Coluna).ToList();
        if (cols.Count == 0) { Erros.Add("Marque ao menos uma coluna para gerar o relatório."); return; }

        try
        {
            var ini = Inicio is { } di ? DateOnly.FromDateTime(di) : new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
            var fim = Fim is { } df ? DateOnly.FromDateTime(df) : DateOnly.FromDateTime(DateTime.Today);

            var aliasBase = fonte.TabelaFromSql.Split(' ')[1];
            var whereExtra = fonte.Chave switch
            {
                "fiscal_entradas" => " AND d.tipo_operacao = 'E'",
                "fiscal_saidas" => " AND d.tipo_operacao = 'S'",
                "fin_pagar" => " AND d.tipo = 'PAGAR'",
                "fin_receber" => " AND d.tipo = 'RECEBER'",
                _ => "",
            };
            var filtroData = fonte.ColunaDataSql is not null ? $" AND {fonte.ColunaDataSql} BETWEEN @ini AND @fim" : "";
            var sql = $"SELECT {string.Join(", ", cols.Select(c => c.ExpressaoSql))} FROM {fonte.TabelaFromSql} WHERE {aliasBase}.empresa_id = @e{whereExtra}{filtroData} ORDER BY {fonte.OrderBySql} LIMIT 2000";

            await using var conn = await app.DataSource.OpenConnectionAsync();
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("e", empresa);
            if (fonte.ColunaDataSql is not null)
            {
                cmd.Parameters.AddWithValue("ini", ini);
                cmd.Parameters.AddWithValue("fim", fim);
            }

            var linhas = new List<LinhaRelatorio>();
            var totais = new decimal[cols.Count];
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                var valores = new object?[cols.Count];
                for (var i = 0; i < cols.Count; i++)
                {
                    if (r.IsDBNull(i)) { valores[i] = ""; continue; }
                    var v = r.GetValue(i);
                    valores[i] = v;
                    if (cols[i].Tipo == TipoColuna.Valor && v is decimal dec) totais[i] += dec;
                }
                linhas.Add(new LinhaRelatorio(valores));
            }
            if (linhas.Count > 0 && cols.Any(c => c.Tipo == TipoColuna.Valor))
            {
                var totLinha = new object?[cols.Count];
                totLinha[0] = "TOTAL";
                for (var i = 1; i < cols.Count; i++) totLinha[i] = cols[i].Tipo == TipoColuna.Valor ? totais[i] : "";
                linhas.Add(new LinhaRelatorio(totLinha, Destaque: true));
            }

            var titulo = string.IsNullOrWhiteSpace(NomeRelatorio) ? $"{ModuloSelecionado} – {fonte.Nome}" : NomeRelatorio.Trim();
            var tabela = new TabelaRelatorio(titulo, [.. cols.Select(c => new ColunaRelatorio(c.Titulo, c.Tipo))], linhas);
            _ultimaTabela = tabela;
            Exibidas.Clear();
            Exibidas.Add(new Vorticis.Fiscal.Desktop.ViewModels.TabelaExibida(tabela));
            ResumoExecucao = $"{linhas.Count - (linhas.Any(l => l.Destaque) ? 1 : 0)} registro(s) encontrado(s).";
            Mensagem = linhas.Count == 0 ? "Nenhum registro encontrado no período." : "Relatório gerado. Você pode exportar para PDF, Excel (.xlsx) ou CSV.";
        }
        catch (Exception ex) { Erros.Add($"Erro ao gerar relatório: {ex.Message}"); }
    }

    private void SalvarExportacao(string ext, byte[] conteudo)
    {
        var nomeBase = string.Concat((_ultimaTabela!.Titulo).ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
        var arquivo = ArquivosGerados.Salvar($"{nomeBase}_{DateTime.Now:yyyyMMdd_HHmm}.{ext}", conteudo);
        Mensagem = $"Arquivo exportado: {arquivo}";
    }

    [RelayCommand]
    private void ExportarPdf()
    {
        Erros.Clear(); Mensagem = null;
        if (_ultimaTabela is null) { Erros.Add("Gere o relatório antes de exportar."); return; }
        var ini = Inicio is { } di ? DateOnly.FromDateTime(di) : DateOnly.FromDateTime(DateTime.Today);
        var fim = Fim is { } df ? DateOnly.FromDateTime(df) : DateOnly.FromDateTime(DateTime.Today);
        var doc = ExportacaoRelatorio.ParaPdf(_ultimaTabela.Titulo,
            [Contexto.DescricaoEmpresa, $"Módulo: {ModuloSelecionado} · Período: {ini:dd/MM/yyyy} a {fim:dd/MM/yyyy}"], [_ultimaTabela], false);
        SalvarExportacao("pdf", new GeradorPdf().Gerar(doc).Conteudo);
    }

    [RelayCommand]
    private void ExportarExcel()
    {
        Erros.Clear(); Mensagem = null;
        if (_ultimaTabela is null) { Erros.Add("Gere o relatório antes de exportar."); return; }
        SalvarExportacao("xlsx", ExportadorExcel.Gerar([_ultimaTabela]));
    }

    [RelayCommand]
    private void ExportarCsv()
    {
        Erros.Clear(); Mensagem = null;
        if (_ultimaTabela is null) { Erros.Add("Gere o relatório antes de exportar."); return; }
        static string Esc(string s) => s.Contains(';') || s.Contains('"') || s.Contains('\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        var linhas = new List<string> { string.Join(';', _ultimaTabela.Colunas.Select(c => Esc(c.Titulo))) };
        foreach (var l in _ultimaTabela.Linhas)
            linhas.Add(string.Join(';', l.Valores.Select(v => Esc(v?.ToString() ?? ""))));
        var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(string.Join(Environment.NewLine, linhas))).ToArray();
        SalvarExportacao("csv", bytes);
    }
}
