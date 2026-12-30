using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vorticis.Desktop.Comum;
using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Nfe;

namespace Vorticis.Fiscal.Desktop.ViewModels;

public sealed record ItemNfeLinha(ItemNfe Item)
{
    public string Codigo => Item.Codigo;
    public string Descricao => Item.Descricao;
    public string Ncm => Item.Ncm;
    public string Cfop => Item.Cfop;
    public string Unidade => Item.Unidade;
    public string Quantidade => Item.Quantidade.ToString("N2", CultureInfo.CurrentCulture);
    public string ValorUnitario => Item.ValorUnitario.ToString("N2", CultureInfo.CurrentCulture);
    public string Total => Item.ValorBruto.ToString("N2", CultureInfo.CurrentCulture);
}

public sealed record NfeLinha(NfeEmitida N)
{
    public string Numero => $"{N.Serie}-{N.Numero}";
    public string Emissao => N.Emissao.LocalDateTime.ToString("dd/MM/yyyy HH:mm");
    public string Destinatario => $"{N.DestinatarioNome} ({N.DestinatarioDocumento})";
    public string Uf => N.DestinatarioUf;
    public string Valor => N.ValorTotal.ToString("N2", CultureInfo.CurrentCulture);
    public string IbsCbs => N.Ibs + N.Cbs > 0
        ? $"IBS {N.Ibs.ToString("N2", CultureInfo.CurrentCulture)} · CBS {N.Cbs.ToString("N2", CultureInfo.CurrentCulture)}"
        : "—";
    public string Ambiente => (N.Ambiente == 1 ? "Produção" : "Homologação") + (N.TipoEmissao != 1 ? $" (SVC-{(N.TipoEmissao == 6 ? "AN" : "RS")})" : "");
    public string Situacao => N.Cancelada ? "Cancelada" : "Autorizada";
    public string Protocolo => N.Protocolo;
    public string Chave => N.Chave;
}

/// <summary>
/// Faturamento › Emissão de NF-e (SEFAZ): emite a NF-e modelo 55 (leiaute 4.00 com contingência SVC-AN/SVC-RS e IBS/CBS),
/// escritura automaticamente no Fiscal, cancela (110111) e exporta o nfeProc. Os parâmetros ficam em Configurações › Parâmetros de emissão.
/// </summary>
public partial class EmissaoNfeViewModel(IContexto contexto) : ModuloViewModel(contexto)
{
    private static readonly (string Codigo, string Rotulo)[] Formas =
    [
        ("01", "01 – Dinheiro"),
        ("17", "17 – PIX"),
        ("15", "15 – Boleto bancário"),
        ("03", "03 – Cartão de crédito"),
        ("04", "04 – Cartão de débito"),
        ("90", "90 – Sem pagamento"),
        ("99", "99 – Outros"),
    ];

    public ObservableCollection<ItemNfeLinha> Itens { get; } = [];
    public ObservableCollection<NfeLinha> Notas { get; } = [];
    public IReadOnlyList<string> FormasPagamento { get; } = [.. Formas.Select(f => f.Rotulo)];

    [ObservableProperty] private string _resumoConfiguracao = "Ambiente: Homologação (testes na SEFAZ)";
    [ObservableProperty] private ItemNfeLinha? _itemSelecionado;
    [ObservableProperty] private NfeLinha? _selecionada;

    // destinatário e operação
    [ObservableProperty] private string _destDocumento = "";
    [ObservableProperty] private string _destNome = "";
    [ObservableProperty] private string _destUf = "SP";
    [ObservableProperty] private string _destMunicipioIbge = "3550308";
    [ObservableProperty] private string _destMunicipioNome = "SAO PAULO";
    [ObservableProperty] private string _destIe = "";
    [ObservableProperty] private string _destEmail = "";
    [ObservableProperty] private string _naturezaOperacao = "VENDA DE MERCADORIA";
    [ObservableProperty] private int _formaPagamentoIdx;
    [ObservableProperty] private string _informacoesComplementares = "";

    // novo item
    [ObservableProperty] private string _itemCodigo = "1";
    [ObservableProperty] private string _itemDescricao = "";
    [ObservableProperty] private string _itemNcm = "00000000";
    [ObservableProperty] private string _itemCfop = "5102";
    [ObservableProperty] private string _itemUnidade = "UN";
    [ObservableProperty] private decimal? _itemQuantidade = 1;
    [ObservableProperty] private decimal? _itemValorUnitario;
    [ObservableProperty] private decimal? _itemAliquotaIcms = 0;
    [ObservableProperty] private decimal? _itemAliquotaPis = 0;
    [ObservableProperty] private decimal? _itemAliquotaCofins = 0;

    // cancelamento
    [ObservableProperty] private string _justificativa = "";

    public bool PodeEmitir => Contexto.Pode(Permissao.FiscalDocumentosImportar);
    public string TotalItensTexto => $"Total dos itens: R$ {Itens.Sum(i => i.Item.ValorBruto).ToString("N2", CultureInfo.CurrentCulture)}";

    public void AtualizarPermissoes() => OnPropertyChanged(nameof(PodeEmitir));

    [RelayCommand]
    private void AbrirParametros() => Contexto.AbrirTela(TelasComuns.EmissaoFiscal);

    public Task CarregarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var c = await app.Fiscal().Nfe.ConfiguracaoAsync(empresa, usuario);
        if (!c.Sucesso) { MostrarResultado(c, ""); return; }
        var x = c.Valor;
        var amb = x.Ambiente == 1 ? "Produção" : "Homologação (testes)";
        ResumoConfiguracao =
            $"Ambiente: {amb} · Série {x.Serie} · Próximo nº {x.ProximoNumero} · CRT {x.Crt} · SVC: {(x.ContingenciaSvcAutomatica ? "automático" : "desligado")} · IBS/CBS: {(x.IncluirIbsCbs ? "ativo" : "desligado")}";
        if (string.IsNullOrWhiteSpace(NaturezaOperacao) || NaturezaOperacao == "VENDA DE MERCADORIA")
            NaturezaOperacao = x.NaturezaOperacao;

        var l = await app.Fiscal().Nfe.ListarAsync(empresa, usuario);
        if (!l.Sucesso) { MostrarResultado(l, ""); return; }
        var sel = Selecionada?.N.Id;
        Notas.Clear();
        foreach (var n in l.Valor) Notas.Add(new NfeLinha(n));
        Selecionada = Notas.FirstOrDefault(n => n.N.Id == sel);
    });

    private static string? T(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [RelayCommand]
    private void IncluirItem()
    {
        Erros.Clear();
        if (string.IsNullOrWhiteSpace(ItemDescricao)) { Erros.Add("Informe a descrição do item."); return; }
        if (ItemQuantidade is not > 0) { Erros.Add("Informe a quantidade do item."); return; }
        if (ItemValorUnitario is not > 0) { Erros.Add("Informe o valor unitário do item."); return; }
        var item = new ItemNfe(
            string.IsNullOrWhiteSpace(ItemCodigo) ? (Itens.Count + 1).ToString(CultureInfo.InvariantCulture) : ItemCodigo.Trim(),
            ItemDescricao.Trim(), ItemNcm.Trim(), ItemCfop.Trim(),
            string.IsNullOrWhiteSpace(ItemUnidade) ? "UN" : ItemUnidade.Trim().ToUpperInvariant(),
            ItemQuantidade.Value, ItemValorUnitario.Value,
            ItemAliquotaIcms ?? 0m, ItemAliquotaPis ?? 0m, ItemAliquotaCofins ?? 0m);
        Itens.Add(new ItemNfeLinha(item));
        ItemCodigo = (Itens.Count + 1).ToString(CultureInfo.InvariantCulture);
        ItemDescricao = "";
        ItemValorUnitario = null;
        OnPropertyChanged(nameof(TotalItensTexto));
    }

    [RelayCommand]
    private void RemoverItem()
    {
        if (ItemSelecionado is null) return;
        Itens.Remove(ItemSelecionado);
        ItemSelecionado = null;
        OnPropertyChanged(nameof(TotalItensTexto));
    }

    [RelayCommand]
    private Task EmitirAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Itens.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(ItemDescricao) && ItemQuantidade > 0 && ItemValorUnitario > 0)
                IncluirItem();
            if (Itens.Count == 0) { Erros.Add("Inclua pelo menos um item antes de emitir a NF-e."); return; }
        }
        var dest = new ParteNfe(DestDocumento.Trim(), DestNome.Trim(), null, T(DestIe),
                                DestUf.Trim().ToUpperInvariant(), DestMunicipioIbge.Trim(), DestMunicipioNome.Trim(),
                                Email: T(DestEmail));
        var forma = Formas[Math.Clamp(FormaPagamentoIdx, 0, Formas.Length - 1)].Codigo;
        var pedido = new NovaNfe(dest, [.. Itens.Select(i => i.Item)], T(NaturezaOperacao), T(InformacoesComplementares), forma);

        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;

        var r = await app.Fiscal().Nfe.EmitirAsync(empresa, pedido, cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }

        Itens.Clear();
        ItemCodigo = "1";
        OnPropertyChanged(nameof(TotalItensTexto));
        await CarregarAsync();
        var nota = r.Valor.Nota;
        Selecionada = Notas.FirstOrDefault(n => n.N.Id == nota.Id);
        var svcTxt = r.Valor.UsouContingenciaSvc ? $" via SVC-{(nota.TipoEmissao == 6 ? "AN" : "RS")}" : "";
        var ibsTxt = nota.Ibs + nota.Cbs > 0 ? $" · IBS {nota.Ibs:N2} · CBS {nota.Cbs:N2}" : "";
        Mensagem = $"NF-e {nota.Serie}-{nota.Numero} autorizada pela SEFAZ{svcTxt} ({(nota.Ambiente == 1 ? "produção" : "homologação")}, protocolo {nota.Protocolo}){ibsTxt}." +
                   (r.Valor.Aviso is { } a ? $" Atenção: {a}" : " A nota já foi escriturada no Fiscal.");
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task CancelarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NF-e na lista."); return; }
        if (n.Cancelada) { Erros.Add("Esta NF-e já está cancelada."); return; }
        if (Justificativa.Trim().Length < 15) { Erros.Add("Informe a justificativa do cancelamento (mínimo de 15 caracteres)."); return; }
        if (!await Contexto.ConfirmarAsync("Cancelar NF-e",
                $"Cancelar a NF-e {n.Serie}-{n.Numero} na SEFAZ? O evento 110111 será transmitido.", "Cancelar a nota", "Voltar")) return;

        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;

        var r = await app.Fiscal().Nfe.CancelarAsync(empresa, n.Id, Justificativa.Trim(), cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        Justificativa = "";
        await CarregarAsync();
        Mensagem = $"NF-e {n.Serie}-{n.Numero} cancelada na SEFAZ.";
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task SalvarXmlAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NF-e na lista."); return; }
        var r = await app.Fiscal().Nfe.ObterXmlAsync(empresa, n.Id, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        var caminho = ArquivosGerados.Salvar(r.Valor.Nome, System.Text.Encoding.UTF8.GetBytes(r.Valor.Xml));
        Mensagem = $"XML autorizado (nfeProc) salvo em: {caminho}";
    });
}
