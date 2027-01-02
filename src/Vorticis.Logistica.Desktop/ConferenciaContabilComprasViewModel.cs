using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Npgsql;
using Vorticis.Desktop.Comum;
using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal;
using Vorticis.Fiscal.Documentos;
using Vorticis.Fiscal.Postgres;

namespace Vorticis.Logistica.Desktop;

/// <summary>Linha de documento na tela de conferência e contabilização de compras, com cores distintas para contabilizados e pendentes.</summary>
public sealed partial class DocumentoConferenciaLinha(DocumentoFiscal documento) : ObservableObject
{
    private static readonly IBrush FundoContabilizada = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#DCFCE7"));
    private static readonly IBrush TextoContabilizada = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#166534"));
    private static readonly IBrush FundoPendente = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#FEF3C7"));
    private static readonly IBrush TextoPendente = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#92400E"));

    public DocumentoFiscal Documento { get; } = documento;
    [ObservableProperty] private bool _marcada;

    public long Id => Documento.Id;
    public string Data => Documento.DataLivro.ToString("dd/MM/yyyy");
    public string Nota => Documento.Numero;
    public string Serie => Documento.Serie;
    public string Fornecedor => Documento.NomeParticipante ?? "";
    public string Valor => Numeros.Moeda(Documento.Totais.Total);
    public string ContaDebito => Documento.ContaDebito ?? "";
    public string ContaCredito => Documento.ContaCredito ?? "";
    public bool Contabilizado => Documento.Contabilizado;
    public string Status => Contabilizado ? "Contabilizada" : "Pendente";
    public IBrush CorFundoStatus => Contabilizado ? FundoContabilizada : FundoPendente;
    public IBrush CorTextoStatus => Contabilizado ? TextoContabilizada : TextoPendente;
}

/// <summary>
/// Compras › Utilitários › Conferência e contabilização de documentos:
/// exibe visualmente por cores quais notas de entrada já estão contabilizadas (verde) e quais estão pendentes (amarelo),
/// permitindo atribuir Conta Débito e Conta Crédito individualmente ou em lote e contabilizar diretamente.
/// </summary>
public partial class ConferenciaContabilComprasViewModel(IContexto contexto) : ModuloViewModel(contexto)
{
    public const string ChaveTela = "conferenciacontabilcompras";

    public static IReadOnlyList<string> FiltrosSituacao { get; } = ["Todos", "Somente pendentes", "Somente contabilizadas"];

    public ObservableCollection<DocumentoConferenciaLinha> Documentos { get; } = [];

    [ObservableProperty] private DateTime? _inicio = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private DateTime? _fim = DateTime.Today;
    [ObservableProperty] private int _situacaoFiltro;
    [ObservableProperty] private string _textoFiltro = "";
    [ObservableProperty] private DocumentoConferenciaLinha? _selecionado;
    [ObservableProperty] private string _contaDebito = "";
    [ObservableProperty] private string _contaCredito = "";
    [ObservableProperty] private string _resumo = "Clique em Consultar para listar as notas fiscais de entrada.";

    public Task CarregarAsync() => ConsultarAsync();

    partial void OnSelecionadoChanged(DocumentoConferenciaLinha? value)
    {
        if (value is null) return;
        ContaDebito = value.ContaDebito;
        ContaCredito = value.ContaCredito;
    }

    [RelayCommand]
    private Task ConsultarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var ini = Inicio is { } d1 ? DateOnly.FromDateTime(d1) : DateOnly.FromDateTime(DateTime.Today.AddMonths(-1));
        var fim = Fim is { } d2 ? DateOnly.FromDateTime(d2) : DateOnly.FromDateTime(DateTime.Today);
        bool? contab = SituacaoFiltro switch { 1 => false, 2 => true, _ => null };
        var r = await app.Fiscal().Documentos.ConsultarAsync(empresa,
            new FiltroDocumentos(ini, fim, TipoOperacao.Entrada, Situacao: SituacaoDocumento.Autorizada,
                Texto: string.IsNullOrWhiteSpace(TextoFiltro) ? null : TextoFiltro.Trim(),
                Contabilizado: contab, Limite: 5000), usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        Documentos.Clear();
        foreach (var d in r.Valor) Documentos.Add(new DocumentoConferenciaLinha(d));
        var qtdCont = Documentos.Count(x => x.Contabilizado);
        var qtdPend = Documentos.Count - qtdCont;
        Resumo = $"{Documentos.Count} documento(s) · {qtdCont} contabilizado(s) (verde) · {qtdPend} pendente(s) (amarelo) · Total {Numeros.Moeda(Documentos.Sum(x => x.Documento.Totais.Total))}";
    }, Permissao.FiscalDocumentosConsultar);

    [RelayCommand]
    private void SelecionarPendentes()
    {
        foreach (var d in Documentos) d.Marcada = !d.Contabilizado;
    }

    [RelayCommand]
    private void LimparSelecao()
    {
        foreach (var d in Documentos) d.Marcada = false;
    }

    private List<DocumentoConferenciaLinha> ObterPendentesAlvo()
    {
        var marcadas = Documentos.Where(d => d.Marcada && !d.Contabilizado).ToList();
        if (marcadas.Count == 0 && Selecionado is { Contabilizado: false } sel) marcadas.Add(sel);
        return marcadas;
    }

    [RelayCommand]
    private Task AplicarContasAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var alvos = ObterPendentesAlvo();
        if (alvos.Count == 0) { Erros.Add("Marque ou selecione ao menos uma nota pendente (amarela) para definir a conta contábil."); return; }
        var deb = ContaDebito.Trim();
        var cre = ContaCredito.Trim();
        if (string.IsNullOrWhiteSpace(deb) && string.IsNullOrWhiteSpace(cre))
        {
            Erros.Add("Informe ao menos a Conta Débito ou a Conta Crédito para aplicar.");
            return;
        }

        await using var conn = await app.DataSource.OpenConnectionAsync();
        async Task<string?> ValidarAsync(string cod, string nome)
        {
            if (string.IsNullOrWhiteSpace(cod)) return null;
            await using var c = new NpgsqlCommand("SELECT 1 FROM contabil.plano_contas WHERE empresa_id = @e AND codigo = @c AND tipo = 'A' AND ativa", conn);
            c.Parameters.AddWithValue("e", empresa);
            c.Parameters.AddWithValue("c", cod);
            return await c.ExecuteScalarAsync() is null ? $"{nome} \"{cod}\" não encontrada como conta analítica ativa no Plano de Contas." : null;
        }

        if (await ValidarAsync(deb, "Conta Débito") is { } ed) { Erros.Add(ed); return; }
        if (await ValidarAsync(cre, "Conta Crédito") is { } ec) { Erros.Add(ec); return; }

        var ids = alvos.Select(a => a.Id).ToArray();
        await using var upd = new NpgsqlCommand("""
            UPDATE fiscal.documento d
               SET conta_debito  = COALESCE(NULLIF(@d, ''), conta_debito),
                   conta_credito = COALESCE(NULLIF(@c, ''), conta_credito),
                   atualizado_em = now()
             WHERE d.empresa_id = @e AND d.id = ANY(@ids)
               AND (d.lancamento_id IS NULL OR NOT EXISTS (
                   SELECT 1 FROM contabil.lancamento l WHERE l.id = d.lancamento_id AND l.status = 'EFETIVADO'
               ))
            """, conn);
        upd.Parameters.AddWithValue("e", empresa);
        upd.Parameters.AddWithValue("d", deb);
        upd.Parameters.AddWithValue("c", cre);
        upd.Parameters.AddWithValue("ids", ids);
        var afetados = await upd.ExecuteNonQueryAsync();
        await ConsultarAsync();
        Mensagem = $"Contas contábeis atualizadas em {afetados} documento(s) pendente(s).";
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task ContabilizarSelecionadasAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var alvos = ObterPendentesAlvo();
        if (alvos.Count == 0) { Erros.Add("Marque ou selecione ao menos uma nota pendente (amarela) para contabilizar."); return; }
        if (!await Contexto.ConfirmarAsync("Contabilizar documentos", $"Contabilizar {alvos.Count} nota(s) pendente(s) selecionada(s)?")) return;

        var minData = alvos.Min(a => a.Documento.DataLivro);
        var maxData = alvos.Max(a => a.Documento.DataLivro);
        var ids = alvos.Select(a => a.Id).ToHashSet();
        var r = await app.Fiscal().Contabilizacao.ContabilizarAsync(empresa, minData, maxData, TipoOperacao.Entrada, ids, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        await ConsultarAsync();
        foreach (var f in r.Valor.Falhas.Take(20)) Erros.Add($"NF {f.Documento}: {string.Join(" ", f.Erros)}");
        Mensagem = $"{r.Valor.Contabilizados} documento(s) contabilizado(s) ({Numeros.Moeda(r.Valor.Valor)})."
                 + (r.Valor.Falhas.Count > 0 ? $" {r.Valor.Falhas.Count} pendente(s) com pendência de regra/conta." : "");
    }, Permissao.FiscalContabilizar);
}
