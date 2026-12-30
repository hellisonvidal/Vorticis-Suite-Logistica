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

    private static readonly (int Codigo, string Rotulo)[] ModalidadesFreteLista =
    [
        (9, "9 – Sem ocorrência de transporte"),
        (0, "0 – Por conta do remetente (CIF)"),
        (1, "1 – Por conta do destinatário (FOB)"),
        (2, "2 – Por conta de terceiros"),
        (3, "3 – Próprio por conta do remetente"),
        (4, "4 – Próprio por conta do destinatário"),
    ];

    public ObservableCollection<ItemNfeLinha> Itens { get; } = [];
    public ObservableCollection<NfeLinha> Notas { get; } = [];
    public IReadOnlyList<string> FormasPagamento { get; } = [.. Formas.Select(f => f.Rotulo)];
    public IReadOnlyList<string> ModalidadesFrete { get; } = [.. ModalidadesFreteLista.Select(f => f.Rotulo)];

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
    [ObservableProperty] private int _modalidadeFreteIdx;
    [ObservableProperty] private decimal? _valorFrete = 0;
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
    [ObservableProperty] private decimal? _itemAliquotaIpi = 0;
    [ObservableProperty] private decimal? _itemAliquotaIcmsSt = 0;
    [ObservableProperty] private decimal? _itemMvaSt = 0;

    // cancelamento, CC-e e inutilização
    [ObservableProperty] private string _justificativa = "";
    [ObservableProperty] private string _textoCartaCorrecao = "";
    [ObservableProperty] private int? _inutSerie = 1;
    [ObservableProperty] private long? _inutNumeroInicial;
    [ObservableProperty] private long? _inutNumeroFinal;
    [ObservableProperty] private string _inutJustificativa = "";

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
        InutSerie = x.Serie;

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
            ItemAliquotaIcms ?? 0m, ItemAliquotaPis ?? 0m, ItemAliquotaCofins ?? 0m,
            null, ItemAliquotaIpi ?? 0m, ItemAliquotaIcmsSt ?? 0m, ItemMvaSt ?? 0m);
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
        var modFrete = ModalidadesFreteLista[Math.Clamp(ModalidadeFreteIdx, 0, ModalidadesFreteLista.Length - 1)].Codigo;
        var pedido = new NovaNfe(dest, [.. Itens.Select(i => i.Item)], T(NaturezaOperacao), T(InformacoesComplementares),
                                 forma, ValorFrete ?? 0m, modFrete);

        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;

        var r = await app.Fiscal().Nfe.EmitirAsync(empresa, pedido, cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }

        Itens.Clear();
        ItemCodigo = "1";
        ValorFrete = 0;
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
    private Task CartaCorrecaoAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NF-e na lista."); return; }
        if (n.Cancelada) { Erros.Add("NF-e cancelada não pode receber carta de correção."); return; }
        if (TextoCartaCorrecao.Trim().Length < 15) { Erros.Add("O texto da correção deve ter pelo menos 15 caracteres."); return; }

        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;

        var r = await app.Fiscal().Nfe.CartaCorrecaoAsync(empresa, n.Id, TextoCartaCorrecao.Trim(), cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        TextoCartaCorrecao = "";
        Mensagem = $"Carta de correção nº {r.Valor} registrada na SEFAZ para a NF-e {n.Serie}-{n.Numero}.";
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task ConsultarSituacaoAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NF-e na lista."); return; }
        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;

        var r = await app.Fiscal().Nfe.ConsultarSituacaoAsync(empresa, n.Id, cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        await CarregarAsync();
        var s = r.Valor;
        Mensagem = $"SEFAZ ({s.CStat}): {s.Motivo}" + (string.IsNullOrEmpty(s.Protocolo) ? "" : $" · Protocolo {s.Protocolo}");
    }, Permissao.FiscalDocumentosConsultar);

    [RelayCommand]
    private Task InutilizarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (InutSerie is null || InutNumeroInicial is not > 0 || InutNumeroFinal is not > 0)
        { Erros.Add("Informe série, número inicial e número final para inutilizar."); return; }
        if (InutJustificativa.Trim().Length < 15) { Erros.Add("Informe a justificativa da inutilização (mínimo de 15 caracteres)."); return; }
        if (!await Contexto.ConfirmarAsync("Inutilizar numeração",
                $"Inutilizar na SEFAZ os números {InutNumeroInicial} a {InutNumeroFinal} da série {InutSerie}? Essa faixa não poderá mais ser usada.",
                "Inutilizar", "Voltar")) return;

        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;

        var r = await app.Fiscal().Nfe.InutilizarAsync(empresa, InutSerie.Value, InutNumeroInicial.Value, InutNumeroFinal.Value,
                                                       InutJustificativa.Trim(), cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        InutJustificativa = "";
        Mensagem = $"Numeração {InutNumeroInicial} a {InutNumeroFinal} (série {InutSerie}) inutilizada na SEFAZ · Protocolo {r.Valor}.";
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

    [RelayCommand]
    private Task ImprimirDanfeAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NF-e na lista."); return; }
        var r = await app.Fiscal().Nfe.DanfePdfAsync(empresa, n.Id, Contexto.DescricaoEmpresa, Contexto.Sessao?.Nome ?? "", usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        var caminho = ArquivosGerados.Salvar(r.Valor.Nome, r.Valor.Pdf);
        Mensagem = $"DANFE (PDF) salvo em: {caminho}";
    });

    [RelayCommand]
    private Task TestarSefazAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var cfg = await app.Fiscal().Nfe.ConfiguracaoAsync(empresa, usuario);
        if (!cfg.Sucesso) { MostrarResultado(cfg, ""); return; }
        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;
        try
        {
            var resp = await Vorticis.Fiscal.Sefaz.StatusSefazValidador.ConsultarStatusNfeAsync(DestUf.Trim().Length == 2 ? DestUf.Trim() : "SP", cfg.Valor.Ambiente, cert);
            Mensagem = $"SEFAZ {resp.Uf} ({(resp.Ambiente == 1 ? "Produção" : "Homologação")}): cStat {resp.CStat} — {resp.Motivo}" +
                       (resp.TempoMedioSeg is { } t ? $" (tempo médio {t}s)" : "");
        }
        catch (Exception ex) { Erros.Add(ex.Message); }
    }, Permissao.FiscalDocumentosConsultar);

    [RelayCommand]
    private Task EnviarEmailAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NF-e na lista."); return; }
        if (string.IsNullOrWhiteSpace(DestEmail) || !DestEmail.Contains('@'))
        { Erros.Add("Informe o e-mail do destinatário no campo E-mail acima para enviar o DANFE e o XML."); return; }
        var pdf = await app.Fiscal().Nfe.DanfePdfAsync(empresa, n.Id, Contexto.DescricaoEmpresa, Contexto.Sessao?.Nome ?? "", usuario);
        if (!pdf.Sucesso) { MostrarResultado(pdf, ""); return; }
        var xml = await app.Fiscal().Nfe.ObterXmlAsync(empresa, n.Id, usuario);
        if (!xml.Sucesso) { MostrarResultado(xml, ""); return; }
        var anexos = new Vorticis.Fiscal.Comunicacao.AnexoEmail[]
        {
            new(pdf.Valor.Nome, pdf.Valor.Pdf, "application/pdf"),
            new(xml.Valor.Nome, System.Text.Encoding.UTF8.GetBytes(xml.Valor.Xml), "application/xml"),
        };
        var env = await app.Fiscal().Email.EnviarDocumentoAsync(
            empresa, DestEmail.Trim(), $"NF-e {n.Serie}-{n.Numero} — {Contexto.DescricaoEmpresa}",
            $"Segue em anexo o DANFE (PDF) e o XML autorizado da NF-e {n.Serie}-{n.Numero} (chave {n.Chave}).",
            "NFE", n.Chave, anexos, usuario);
        if (!env.Sucesso) { MostrarResultado(env, ""); return; }
        Mensagem = $"DANFE e XML enviados por e-mail para {DestEmail.Trim()}.";
    }, Permissao.FiscalDocumentosImportar);
}
