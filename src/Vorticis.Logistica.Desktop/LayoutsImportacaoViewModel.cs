using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Npgsql;
using Vorticis.Desktop.Comum;
using Vorticis.Desktop.Comum.Modulos;
using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Comum;
using Vorticis.Infra.Importacao;

namespace Vorticis.Logistica.Desktop;

/// <summary>Destino de importação sugerido pelo sistema para um módulo (entidade + variáveis sugeridas + gravador opcional).</summary>
public sealed record DestinoImportacaoModulo(
    string Modulo,
    string Chave,
    string Nome,
    IReadOnlyList<CampoImportacao> Variaveis,
    DefinicaoImportacao? Definicao = null)
{
    public bool SuportaImportacaoDireta => Definicao is not null;
    public override string ToString() => Nome;
}

/// <summary>Definição serializada de uma coluna dentro de um layout customizado de importação.</summary>
public sealed record ColunaLayoutSalva(
    string Chave,
    string NomeColunaPlanilha,
    bool Incluir = true,
    bool Obrigatorio = false,
    string ValorExemplo = "");

/// <summary>Layout de importação salvo no banco de dados para a empresa e módulo.</summary>
public sealed record LayoutImportacaoSalvo(
    long Id,
    string Modulo,
    string Destino,
    string Nome,
    string? Descricao,
    string Separador,
    IReadOnlyList<ColunaLayoutSalva> Colunas)
{
    public override string ToString() => Nome;
}

/// <summary>Linha editável de variável/coluna na tela de configuração do layout.</summary>
public sealed partial class ColunaLayoutImportacaoItem(
    string chave,
    string rotuloSistema,
    bool obrigatorio,
    string nomeColunaPlanilha,
    string valorExemplo,
    bool incluir) : ObservableObject
{
    public string Chave { get; } = chave;
    public string RotuloSistema { get; } = rotuloSistema;
    public bool Obrigatorio { get; } = obrigatorio;
    public string VariavelExibicao => Obrigatorio ? $"{RotuloSistema} *" : RotuloSistema;

    [ObservableProperty] private bool _incluir = incluir;
    [ObservableProperty] private string _nomeColunaPlanilha = nomeColunaPlanilha;
    [ObservableProperty] private string _valorExemplo = valorExemplo;
}

/// <summary>
/// Menu Integrações › Layouts de importação de planilhas (disponível em todos os módulos operacionais, exceto Configurações):
/// permite montar layouts de importação a partir das variáveis sugeridas pelo sistema para cada módulo, salvar modelos,
/// exportar o formato em Excel (.xlsx) ou CSV (.csv) para o usuário alimentar com dados e importar a planilha preenchida.
/// </summary>
public partial class LayoutsImportacaoViewModel : ModuloViewModel
{
    public const string ChaveTela = "layoutsimportacao";

    public static IReadOnlyList<string> ModulosDisponiveis { get; } =
        ["Frotas", "Transporte", "Faturamento", "Compras", "Financeiro", "Gestão", "Contabilidade"];

    public static IReadOnlyList<string> SeparadoresCsv { get; } = [";", ","];

    private static readonly CampoImportacao[] VariaveisDuplicata =
    [
        new("documento", "Nº Documento / NF", true, "1025", "nf", "nota", "numero_documento"),
        new("parcela", "Parcela", false, "1/1", "parc"),
        new("participante", "Cliente / Fornecedor", true, "Transportes Exemplo Ltda", "cliente", "fornecedor", "nome", "razao_social"),
        new("cpfcnpj", "CPF/CNPJ", false, "11.222.333/0001-81", "cnpj", "cpf"),
        new("emissao", "Data de emissão", true, "01/12/2026", "data_emissao"),
        new("vencimento", "Vencimento", true, "30/12/2026", "data_vencimento"),
        new("valor", "Valor", true, "1500.00", "valor_total", "principal"),
        new("historico", "Histórico / Observação", false, "Fatura mensal de frete", "observacao", "descricao"),
    ];

    private static readonly CampoImportacao[] VariaveisColeta =
    [
        new("data", "Data / Hora agendada", true, "30/12/2026 08:30", "agendada_em", "data_coleta"),
        new("nota_fiscal", "Nota fiscal", false, "NF-e 45210", "nf", "numero_nf"),
        new("remetente", "Remetente", true, "Indústria Alpha Ltda", "cliente"),
        new("destinatario", "Destinatário", false, "Distribuidora Beta Ltda"),
        new("endereco", "Endereço de coleta", true, "Av. das Nações, 500 - São Paulo/SP", "endereco_coleta"),
        new("peso", "Peso (kg)", false, "1250.50", "peso_kg"),
        new("valor", "Valor mercadoria", false, "18500.00", "valor_mercadoria"),
        new("observacoes", "Observações", false, "Coleta com agendamento na portaria 2", "obs"),
    ];

    private static readonly Lazy<IReadOnlyList<DestinoImportacaoModulo>> DestinosLazy = new(ConstruirDestinos);
    public static IReadOnlyList<DestinoImportacaoModulo> Destinos => DestinosLazy.Value;

    private static IReadOnlyList<DestinoImportacaoModulo> ConstruirDestinos()
    {
        var defs = new Dictionary<string, DefinicaoImportacao>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in ImportacoesComuns.Todas
            .Concat(Vorticis.Frota.Desktop.ImportacoesFrota.Todas)
            .Concat(Vorticis.Fiscal.Desktop.ImportacoesFiscais.Todas)
            .Concat(Vorticis.Desktop.ImportacoesContabeis.Todas))
        {
            defs.TryAdd(d.Chave, d);
        }

        DestinoImportacaoModulo De(string modulo, string chave, string? nomeCustom = null)
        {
            var d = defs[chave];
            return new DestinoImportacaoModulo(modulo, d.Chave, nomeCustom ?? d.Titulo, d.Campos, d);
        }

        return
        [
            // Frotas
            De("Frotas", "veiculos"),
            De("Frotas", "motoristas"),
            De("Frotas", "frotas"),
            De("Frotas", "abastecimentos"),
            De("Frotas", "multas"),
            // Transporte
            De("Transporte", "rotas"),
            De("Transporte", "tabelasfrete"),
            new("Transporte", "coletas", "Agenda de coletas", VariaveisColeta),
            De("Transporte", "clientes"),
            // Faturamento
            De("Faturamento", "clientes"),
            De("Faturamento", "produtos"),
            De("Faturamento", "regrasfiscais"),
            // Compras
            De("Compras", "fornecedores"),
            De("Compras", "produtos"),
            De("Compras", "regrasfiscais"),
            // Financeiro
            De("Financeiro", "clientes"),
            De("Financeiro", "fornecedores"),
            new("Financeiro", "duplicatas_receber", "Contas a receber (títulos)", VariaveisDuplicata),
            new("Financeiro", "duplicatas_pagar", "Contas a pagar (títulos)", VariaveisDuplicata),
            // Gestão
            De("Gestão", "clientes"),
            De("Gestão", "fornecedores"),
            De("Gestão", "produtos"),
            De("Gestão", "centroscusto"),
            De("Gestão", "veiculos"),
            // Contabilidade
            De("Contabilidade", "centroscusto"),
            De("Contabilidade", "historicos"),
            De("Contabilidade", "clientes"),
            De("Contabilidade", "fornecedores"),
        ];
    }

    private long _editandoId;
    private TabelaImportada? _tabelaCarregada;

    public ObservableCollection<LayoutImportacaoSalvo> LayoutsSalvos { get; } = [];
    public ObservableCollection<DestinoImportacaoModulo> DestinosDoModulo { get; } = [];
    public ObservableCollection<ColunaLayoutImportacaoItem> Colunas { get; } = [];
    public ObservableCollection<string> PreviaImportacao { get; } = [];

    [ObservableProperty] private string _moduloSelecionado = "Frotas";
    [ObservableProperty] private DestinoImportacaoModulo? _destinoSelecionado;
    [ObservableProperty] private LayoutImportacaoSalvo? _layoutSelecionado;
    [ObservableProperty] private ColunaLayoutImportacaoItem? _colunaSelecionada;
    [ObservableProperty] private string _nomeLayout = "";
    [ObservableProperty] private string _descricaoLayout = "";
    [ObservableProperty] private string _separadorSelecionado = ";";
    [ObservableProperty] private bool _incluirLinhaExemplo = true;
    [ObservableProperty] private string _novaColunaNome = "";
    [ObservableProperty] private string _arquivoImportacao = "";
    [ObservableProperty] private string _resumoImportacao = "Exporte o modelo (.xlsx ou .csv), preencha com os dados e escolha o arquivo para importar.";

    public bool PodeImportarDados => _tabelaCarregada is not null && DestinoSelecionado?.SuportaImportacaoDireta == true;

    public LayoutsImportacaoViewModel(IContexto contexto, string? moduloInicial = null) : base(contexto)
    {
        if (!string.IsNullOrWhiteSpace(moduloInicial) && ModulosDisponiveis.Contains(moduloInicial))
            _moduloSelecionado = moduloInicial;
        AtualizarDestinosDoModulo(null);
    }

    public Task CarregarAsync() => CarregarLayoutsAsync();

    partial void OnModuloSelecionadoChanged(string value)
    {
        AtualizarDestinosDoModulo(null);
        _ = CarregarLayoutsAsync();
    }

    partial void OnDestinoSelecionadoChanged(DestinoImportacaoModulo? value)
    {
        CarregarColunasDoDestino(value, null);
        _tabelaCarregada = null;
        ArquivoImportacao = "";
        PreviaImportacao.Clear();
        OnPropertyChanged(nameof(PodeImportarDados));
    }

    partial void OnLayoutSelecionadoChanged(LayoutImportacaoSalvo? value)
    {
        if (value is null) return;
        _editandoId = value.Id;
        if (ModuloSelecionado != value.Modulo) ModuloSelecionado = value.Modulo;
        AtualizarDestinosDoModulo(value.Destino);
        NomeLayout = value.Nome;
        DescricaoLayout = value.Descricao ?? "";
        SeparadorSelecionado = SeparadoresCsv.Contains(value.Separador) ? value.Separador : ";";
        CarregarColunasDoDestino(DestinoSelecionado, value.Colunas);
        Erros.Clear();
        Mensagem = null;
    }

    private void AtualizarDestinosDoModulo(string? chavePreferida)
    {
        DestinosDoModulo.Clear();
        foreach (var d in Destinos.Where(x => x.Modulo == ModuloSelecionado))
            DestinosDoModulo.Add(d);
        DestinoSelecionado = (chavePreferida is not null ? DestinosDoModulo.FirstOrDefault(d => d.Chave == chavePreferida) : null)
                             ?? DestinosDoModulo.FirstOrDefault();
    }

    private void CarregarColunasDoDestino(DestinoImportacaoModulo? destino, IReadOnlyList<ColunaLayoutSalva>? salvas)
    {
        Colunas.Clear();
        if (destino is null) return;

        if (salvas is { Count: > 0 })
        {
            var porChave = destino.Variaveis.ToDictionary(v => v.Chave, StringComparer.OrdinalIgnoreCase);
            var usadas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in salvas)
            {
                usadas.Add(s.Chave);
                if (porChave.TryGetValue(s.Chave, out var v))
                    Colunas.Add(new ColunaLayoutImportacaoItem(v.Chave, v.Rotulo, v.Obrigatorio, s.NomeColunaPlanilha, s.ValorExemplo, s.Incluir));
                else
                    Colunas.Add(new ColunaLayoutImportacaoItem(s.Chave, s.NomeColunaPlanilha, s.Obrigatorio, s.NomeColunaPlanilha, s.ValorExemplo, s.Incluir));
            }
            foreach (var v in destino.Variaveis.Where(v => !usadas.Contains(v.Chave)))
                Colunas.Add(new ColunaLayoutImportacaoItem(v.Chave, v.Rotulo, v.Obrigatorio, v.Rotulo, v.Exemplo, v.Obrigatorio));
            return;
        }

        foreach (var v in destino.Variaveis)
            Colunas.Add(new ColunaLayoutImportacaoItem(v.Chave, v.Rotulo, v.Obrigatorio, v.Rotulo, v.Exemplo, true));
    }

    private async Task CarregarLayoutsAsync()
    {
        if (DestinosDoModulo.Count == 0) AtualizarDestinosDoModulo(null);
        if (Contexto?.App is not { } app || Contexto.EmpresaId is not { } empresa) return;
        await using var conn = await app.DataSource.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("""
            SELECT id, modulo, destino, nome, descricao, separador, colunas_json
              FROM core.layout_importacao_customizado
             WHERE empresa_id = @e AND modulo = @m
             ORDER BY nome
            """, conn);
        cmd.Parameters.AddWithValue("e", empresa);
        cmd.Parameters.AddWithValue("m", ModuloSelecionado);
        LayoutsSalvos.Clear();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var cols = JsonSerializer.Deserialize<List<ColunaLayoutSalva>>(r.GetString(6)) ?? [];
            LayoutsSalvos.Add(new LayoutImportacaoSalvo(
                r.GetInt64(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                r.GetString(5),
                cols));
        }
    }

    [RelayCommand]
    private void NovoLayout()
    {
        _editandoId = 0;
        LayoutSelecionado = null;
        NomeLayout = "";
        DescricaoLayout = "";
        SeparadorSelecionado = ";";
        CarregarColunasDoDestino(DestinoSelecionado, null);
        Erros.Clear();
        Mensagem = null;
    }

    [RelayCommand]
    private void RestaurarSugestao()
    {
        CarregarColunasDoDestino(DestinoSelecionado, null);
        Erros.Clear();
        Mensagem = "Variáveis sugeridas pelo sistema restauradas.";
    }

    [RelayCommand]
    private void AdicionarColunaPersonalizada()
    {
        Erros.Clear();
        var nome = NovaColunaNome.Trim();
        if (string.IsNullOrWhiteSpace(nome)) { Erros.Add("Informe o nome da coluna extra."); return; }
        var chave = "custom_" + TabelaImportada.Normalizar(nome);
        if (Colunas.Any(c => c.Chave.Equals(chave, StringComparison.OrdinalIgnoreCase)))
        {
            Erros.Add("Já existe uma coluna com esse nome no layout.");
            return;
        }
        Colunas.Add(new ColunaLayoutImportacaoItem(chave, nome, false, nome, "", true));
        NovaColunaNome = "";
    }

    [RelayCommand]
    private void SubirColuna()
    {
        if (ColunaSelecionada is not { } item) return;
        var idx = Colunas.IndexOf(item);
        if (idx > 0) Colunas.Move(idx, idx - 1);
    }

    [RelayCommand]
    private void DescerColuna()
    {
        if (ColunaSelecionada is not { } item) return;
        var idx = Colunas.IndexOf(item);
        if (idx >= 0 && idx < Colunas.Count - 1) Colunas.Move(idx, idx + 1);
    }

    [RelayCommand]
    private async Task SalvarLayoutAsync()
    {
        Erros.Clear();
        Mensagem = null;
        if (Contexto.App is not { } app || Contexto.EmpresaId is not { } empresa) { Erros.Add("Selecione uma empresa."); return; }
        if (DestinoSelecionado is not { } destino) { Erros.Add("Escolha o destino de importação."); return; }
        if (string.IsNullOrWhiteSpace(NomeLayout)) { Erros.Add("Informe o nome do layout de importação."); return; }
        var ativas = Colunas.Where(c => c.Incluir).ToList();
        if (ativas.Count == 0) { Erros.Add("Marque ao menos uma variável/coluna para compor o layout."); return; }
        if (ativas.Any(c => string.IsNullOrWhiteSpace(c.NomeColunaPlanilha))) { Erros.Add("Todas as colunas marcadas devem ter um nome de cabeçalho na planilha."); return; }

        var lista = Colunas.Select(c => new ColunaLayoutSalva(c.Chave, c.NomeColunaPlanilha.Trim(), c.Incluir, c.Obrigatorio, c.ValorExemplo)).ToList();
        var json = JsonSerializer.Serialize(lista);

        await using var conn = await app.DataSource.OpenConnectionAsync();
        if (_editandoId == 0)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO core.layout_importacao_customizado (empresa_id, modulo, destino, nome, descricao, separador, colunas_json)
                VALUES (@e, @m, @d, @n, @desc, @sep, @c) RETURNING id
                """, conn);
            cmd.Parameters.AddWithValue("e", empresa);
            cmd.Parameters.AddWithValue("m", ModuloSelecionado);
            cmd.Parameters.AddWithValue("d", destino.Chave);
            cmd.Parameters.AddWithValue("n", NomeLayout.Trim());
            cmd.Parameters.AddWithValue("desc", string.IsNullOrWhiteSpace(DescricaoLayout) ? (object)DBNull.Value : DescricaoLayout.Trim());
            cmd.Parameters.AddWithValue("sep", SeparadorSelecionado);
            cmd.Parameters.AddWithValue("c", json);
            _editandoId = (long)(await cmd.ExecuteScalarAsync())!;
        }
        else
        {
            await using var cmd = new NpgsqlCommand("""
                UPDATE core.layout_importacao_customizado
                   SET modulo = @m, destino = @d, nome = @n, descricao = @desc, separador = @sep, colunas_json = @c, atualizado_em = now()
                 WHERE id = @id AND empresa_id = @e
                """, conn);
            cmd.Parameters.AddWithValue("id", _editandoId);
            cmd.Parameters.AddWithValue("e", empresa);
            cmd.Parameters.AddWithValue("m", ModuloSelecionado);
            cmd.Parameters.AddWithValue("d", destino.Chave);
            cmd.Parameters.AddWithValue("n", NomeLayout.Trim());
            cmd.Parameters.AddWithValue("desc", string.IsNullOrWhiteSpace(DescricaoLayout) ? (object)DBNull.Value : DescricaoLayout.Trim());
            cmd.Parameters.AddWithValue("sep", SeparadorSelecionado);
            cmd.Parameters.AddWithValue("c", json);
            await cmd.ExecuteNonQueryAsync();
        }

        await CarregarLayoutsAsync();
        LayoutSelecionado = LayoutsSalvos.FirstOrDefault(x => x.Id == _editandoId);
        Mensagem = $"Layout \"{NomeLayout.Trim()}\" salvo para o módulo {ModuloSelecionado}.";
    }

    [RelayCommand]
    private async Task ExcluirLayoutAsync()
    {
        Erros.Clear();
        Mensagem = null;
        if (LayoutSelecionado is not { } layout) { Erros.Add("Selecione um layout salvo para excluir."); return; }
        if (Contexto.App is not { } app || Contexto.EmpresaId is not { } empresa) return;
        if (!await Contexto.ConfirmarAsync("Excluir layout", $"Excluir o layout \"{layout.Nome}\"?")) return;
        await using var conn = await app.DataSource.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("DELETE FROM core.layout_importacao_customizado WHERE id = @id AND empresa_id = @e", conn);
        cmd.Parameters.AddWithValue("id", layout.Id);
        cmd.Parameters.AddWithValue("e", empresa);
        await cmd.ExecuteNonQueryAsync();
        NovoLayout();
        await CarregarLayoutsAsync();
        Mensagem = "Layout excluído.";
    }

    private (IReadOnlyList<string> Titulos, IReadOnlyList<string> Exemplos)? ObterColunasExportacao()
    {
        var ativas = Colunas.Where(c => c.Incluir && !string.IsNullOrWhiteSpace(c.NomeColunaPlanilha)).ToList();
        if (ativas.Count == 0)
        {
            Erros.Add("Marque ao menos uma coluna com nome para exportar o modelo.");
            return null;
        }
        return ([.. ativas.Select(c => c.NomeColunaPlanilha.Trim())], [.. ativas.Select(c => c.ValorExemplo)]);
    }

    private string NomeArquivoBase()
    {
        var baseNome = string.IsNullOrWhiteSpace(NomeLayout)
            ? $"layout_{ModuloSelecionado}_{DestinoSelecionado?.Chave ?? "planilha"}"
            : $"layout_{NomeLayout.Trim()}";
        var limpo = new string([.. baseNome.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')]);
        return limpo.Trim('_');
    }

    /// <summary>Gera os bytes de uma planilha Excel (.xlsx) no formato configurado (com ou sem linha de exemplo).</summary>
    public static byte[] GerarExcel(IReadOnlyList<string> titulos, IReadOnlyList<string> exemplos, bool incluirExemplo) =>
        LeitorPlanilha.Modelo(titulos, incluirExemplo ? exemplos : [.. titulos.Select(_ => "")]);

    /// <summary>Gera os bytes de um arquivo CSV (UTF-8 com BOM) no formato configurado.</summary>
    public static byte[] GerarCsv(IReadOnlyList<string> titulos, IReadOnlyList<string> exemplos, string separador, bool incluirExemplo)
    {
        var sep = string.IsNullOrEmpty(separador) ? ";" : separador;
        string Escapar(string v) => v.Contains(sep) || v.Contains('"') || v.Contains('\n') || v.Contains('\r')
            ? "\"" + v.Replace("\"", "\"\"") + "\""
            : v;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(sep, titulos.Select(Escapar)));
        if (incluirExemplo)
            sb.AppendLine(string.Join(sep, titulos.Select((_, i) => Escapar(i < exemplos.Count ? exemplos[i] : ""))));
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    [RelayCommand]
    private void ExportarExcel()
    {
        Erros.Clear();
        Mensagem = null;
        if (ObterColunasExportacao() is not var (titulos, exemplos)) return;
        try
        {
            var arq = ArquivosGerados.Salvar($"{NomeArquivoBase()}.xlsx", GerarExcel(titulos, exemplos, IncluirLinhaExemplo));
            Mensagem = $"Planilha modelo Excel exportada em: {arq}. Preencha os dados e importe pelo botão abaixo.";
        }
        catch (Exception ex) { Erros.Add($"Erro ao exportar Excel: {ex.Message}"); }
    }

    [RelayCommand]
    private void ExportarCsv()
    {
        Erros.Clear();
        Mensagem = null;
        if (ObterColunasExportacao() is not var (titulos, exemplos)) return;
        try
        {
            var arq = ArquivosGerados.Salvar($"{NomeArquivoBase()}.csv", GerarCsv(titulos, exemplos, SeparadorSelecionado, IncluirLinhaExemplo));
            Mensagem = $"Planilha modelo CSV exportada em: {arq}. Preencha os dados e importe pelo botão abaixo.";
        }
        catch (Exception ex) { Erros.Add($"Erro ao exportar CSV: {ex.Message}"); }
    }

    /// <summary>Monta o mapa (chave da variável do sistema → nome da coluna na planilha) a partir do layout atual.</summary>
    public Dictionary<string, string> ConstruirMapaParaTabela(TabelaImportada tabela)
    {
        var mapa = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var colunasPorNorm = tabela.Colunas
            .GroupBy(TabelaImportada.Normalizar)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var c in Colunas.Where(x => x.Incluir && !string.IsNullOrWhiteSpace(x.NomeColunaPlanilha)))
        {
            var exata = tabela.Colunas.FirstOrDefault(col => col.Equals(c.NomeColunaPlanilha.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exata is not null)
            {
                mapa[c.Chave] = exata;
                continue;
            }
            if (colunasPorNorm.TryGetValue(TabelaImportada.Normalizar(c.NomeColunaPlanilha), out var norm))
                mapa[c.Chave] = norm;
        }
        return mapa;
    }

    public void CarregarPlanilha(string caminho)
    {
        Erros.Clear();
        Mensagem = null;
        PreviaImportacao.Clear();
        _tabelaCarregada = null;
        ArquivoImportacao = "";
        OnPropertyChanged(nameof(PodeImportarDados));

        if (DestinoSelecionado is not { } destino) { Erros.Add("Selecione o destino de importação."); return; }
        var r = LeitorPlanilha.Ler(caminho);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }

        _tabelaCarregada = r.Valor;
        ArquivoImportacao = caminho;
        var mapa = ConstruirMapaParaTabela(_tabelaCarregada);
        var linhas = ImportacaoPlanilha.Linhas(_tabelaCarregada, mapa);
        foreach (var l in linhas.Take(10))
        {
            var resumo = string.Join(" · ", destino.Variaveis.Where(v => l.Texto(v.Chave) is not null).Select(v => $"{v.Rotulo}: {l.Texto(v.Chave)}"));
            PreviaImportacao.Add($"Linha {l.Numero}: {resumo}");
        }

        var faltam = ImportacaoPlanilha.Faltam(destino.Variaveis, mapa);
        ResumoImportacao = $"{System.IO.Path.GetFileName(caminho)}: {linhas.Count} linha(s) carregada(s)."
            + (faltam.Count > 0 ? $" Colunas obrigatórias não encontradas: {string.Join(", ", faltam)}." : " Clique em \"Validar dados\" para conferir antes de gravar.")
            + (!destino.SuportaImportacaoDireta ? " (Modelo pronto para exportação; importação direta disponível nos cadastros suportados.)" : "");
        OnPropertyChanged(nameof(PodeImportarDados));
    }

    [RelayCommand]
    private void ValidarPlanilha()
    {
        Erros.Clear();
        Mensagem = null;
        if (_tabelaCarregada is null || DestinoSelecionado is not { } destino) { Erros.Add("Carregue uma planilha (.xlsx ou .csv) primeiro."); return; }
        var mapa = ConstruirMapaParaTabela(_tabelaCarregada);
        if (ImportacaoPlanilha.Faltam(destino.Variaveis, mapa) is { Count: > 0 } faltam)
        {
            Erros.Add($"Colunas obrigatórias ausentes na planilha: {string.Join(", ", faltam)}.");
            return;
        }
        var linhas = ImportacaoPlanilha.Linhas(_tabelaCarregada, mapa);
        if (linhas.Count == 0) { Erros.Add("A planilha não possui linhas com dados."); return; }
        var obrigatorios = destino.Variaveis.Where(v => v.Obrigatorio).ToList();
        var invalidas = new List<string>();
        foreach (var l in linhas)
        {
            var vazios = obrigatorios.Where(v => string.IsNullOrWhiteSpace(l.Texto(v.Chave))).Select(v => v.Rotulo).ToList();
            if (vazios.Count > 0)
                invalidas.Add($"Linha {l.Numero}: campo(s) obrigatório(s) em branco ({string.Join(", ", vazios)}).");
        }
        foreach (var e in invalidas.Take(30)) Erros.Add(e);
        if (invalidas.Count > 30) Erros.Add($"... e mais {invalidas.Count - 30} linha(s) com pendência.");
        var validas = linhas.Count - invalidas.Count;
        ResumoImportacao = $"{System.IO.Path.GetFileName(ArquivoImportacao)}: validação concluída — {validas} válida(s) de {linhas.Count} linha(s)"
            + (invalidas.Count > 0 ? $", {invalidas.Count} com pendência." : ". Dados conferidos e prontos para gravar no sistema.");
        if (invalidas.Count == 0)
            Mensagem = $"Validação OK: todas as {linhas.Count} linha(s) estão válidas. Clique em \"Gravar dados no sistema\" para importar.";
    }

    [RelayCommand]
    private Task ImportarPlanilhaAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (_tabelaCarregada is null || DestinoSelecionado is not { } destino) { Erros.Add("Escolha uma planilha preenchida primeiro."); return; }
        if (destino.Definicao is not { } def) { Erros.Add("Este destino está disponível para criação e exportação de modelo de planilha."); return; }

        var mapa = ConstruirMapaParaTabela(_tabelaCarregada);
        if (ImportacaoPlanilha.Faltam(def.Campos, mapa) is { Count: > 0 } faltam)
        {
            Erros.Add($"Colunas obrigatórias ausentes na planilha: {string.Join(", ", faltam)}.");
            return;
        }
        var linhas = ImportacaoPlanilha.Linhas(_tabelaCarregada, mapa);
        if (linhas.Count == 0) { Erros.Add("A planilha não possui linhas com dados para importar."); return; }
        if (!await Contexto.ConfirmarAsync("Importar planilha", $"Importar {linhas.Count} linha(s) para {destino.Nome} usando este layout?")) return;

        var ctx = new ContextoImportacao(app, empresa, usuario);
        var (ok, falhas) = (0, new List<string>());
        foreach (var l in linhas)
        {
            Resultado res;
            try { res = await def.Gravar(ctx, l); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { res = Resultado.Falha(ex.Message); }
            if (res.Sucesso) ok++; else falhas.Add($"Linha {l.Numero}: {string.Join(" ", res.Erros)}");
        }
        foreach (var f in falhas.Take(50)) Erros.Add(f);
        if (falhas.Count > 50) Erros.Add($"... e mais {falhas.Count - 50} linha(s) com erro.");
        Mensagem = $"{ok} de {linhas.Count} linha(s) importada(s) para {destino.Nome}."
            + (falhas.Count > 0 ? $" {falhas.Count} linha(s) com erro ficaram de fora." : "");
    });
}
