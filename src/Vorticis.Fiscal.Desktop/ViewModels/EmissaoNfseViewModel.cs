using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vorticis.Desktop.Comum;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Nfse;

namespace Vorticis.Fiscal.Desktop.ViewModels;

public sealed record NfseLinha(NfseEmitida N)
{
    public string Numero => $"{N.Serie}-{N.NumeroDps}";
    public string Emissao => N.Emissao.LocalDateTime.ToString("dd/MM/yyyy HH:mm");
    public string Tomador => $"{N.TomadorNome} ({N.TomadorDocumento})";
    public string Valor => N.Valor.ToString("N2", CultureInfo.CurrentCulture);
    public string Ambiente => N.Ambiente == 1 ? "Produção" : "Homologação";
    public string Situacao => N.Cancelada ? "Cancelada" : "Autorizada";
    public string Chave => N.Chave;
}

/// <summary>
/// Faturamento › Emissão de NFS-e (Emissor Nacional): configura o prestador, emite a NFS-e pelo padrão nacional (DPS assinada com o certificado
/// digital), cancela e salva o XML. Começa em homologação (produção restrita); a produção é uma escolha explícita na configuração.
/// </summary>
public partial class EmissaoNfseViewModel(IContexto contexto) : ModuloViewModel(contexto)
{
    public ObservableCollection<NfseLinha> Notas { get; } = [];
    public IReadOnlyList<string> Ambientes { get; } = ["Homologação (produção restrita)", "Produção"];
    public IReadOnlyList<string> OpcoesSimples { get; } = ["Não optante", "Optante – MEI", "Optante – ME/EPP"];
    public IReadOnlyList<string> Motivos { get; } = ["Erro na emissão", "Serviço não prestado", "Outros"];
    public IReadOnlyList<string> Retencoes { get; } = ["ISS não retido", "ISS retido pelo tomador"];

    [ObservableProperty] private NfseLinha? _selecionada;
    // configuração
    [ObservableProperty] private int _ambienteIdx;
    [ObservableProperty] private decimal? _serie = 1;
    [ObservableProperty] private decimal? _proximoNumero = 1;
    [ObservableProperty] private string _municipioEmissor = "";
    [ObservableProperty] private string _inscricaoMunicipal = "";
    [ObservableProperty] private int _simplesIdx = 2;
    [ObservableProperty] private string _codigoTribNacional = "";
    [ObservableProperty] private decimal? _aliquotaIss = 0;
    // emissão
    [ObservableProperty] private string _tomadorDocumento = "";
    [ObservableProperty] private string _tomadorNome = "";
    [ObservableProperty] private string _tomadorMunicipio = "";
    [ObservableProperty] private string _tomadorEmail = "";
    [ObservableProperty] private string _descricao = "";
    [ObservableProperty] private decimal? _valor;
    [ObservableProperty] private DateTimeOffset? _competencia = DateTimeOffset.Now;
    [ObservableProperty] private int _retencaoIdx;
    // cancelamento
    [ObservableProperty] private int _motivoIdx;
    [ObservableProperty] private string _justificativa = "";

    public bool PodeEmitir => Contexto.Pode(Permissao.FiscalDocumentosImportar);
    public void AtualizarPermissoes() => OnPropertyChanged(nameof(PodeEmitir));

    public Task CarregarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var c = await app.Fiscal().Nfse.ConfiguracaoAsync(empresa, usuario);
        if (!c.Sucesso) { MostrarResultado(c, ""); return; }
        var x = c.Valor;
        AmbienteIdx = x.Ambiente == 1 ? 1 : 0;
        Serie = x.Serie; ProximoNumero = x.ProximoNumero;
        MunicipioEmissor = x.CodigoMunicipioEmissor ?? ""; InscricaoMunicipal = x.InscricaoMunicipal ?? "";
        SimplesIdx = Math.Clamp(x.OptanteSimples - 1, 0, 2);
        CodigoTribNacional = x.CodigoTribNacional ?? ""; AliquotaIss = x.AliquotaIss;
        var l = await app.Fiscal().Nfse.ListarAsync(empresa, usuario);
        if (!l.Sucesso) { MostrarResultado(l, ""); return; }
        var sel = Selecionada?.N.Id;
        Notas.Clear();
        foreach (var n in l.Valor) Notas.Add(new NfseLinha(n));
        Selecionada = Notas.FirstOrDefault(n => n.N.Id == sel);
    });

    private static string? T(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [RelayCommand]
    private Task GravarConfiguracaoAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var cfg = new ConfiguracaoNfse(AmbienteIdx == 1 ? 1 : 2, (int)(Serie ?? 1), (long)(ProximoNumero ?? 1), T(MunicipioEmissor), T(InscricaoMunicipal),
            SimplesIdx + 1, 0, T(CodigoTribNacional), AliquotaIss ?? 0);
        if (cfg.Ambiente == 1 && !await Contexto.ConfirmarAsync("Emitir em produção",
                "Em produção as notas têm validade fiscal real e geram obrigação de imposto. Confirma passar para produção?", "Usar produção", "Cancelar")) return;
        var r = await app.Fiscal().Nfse.GravarConfiguracaoAsync(empresa, cfg, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        Mensagem = "Configuração da NFS-e gravada.";
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task EmitirAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Valor is not > 0) { Erros.Add("Informe o valor do serviço."); return; }
        var comp = DateOnly.FromDateTime((Competencia ?? DateTimeOffset.Now).Date);
        var pedido = new NovaNfse(new TomadorDps(TomadorDocumento.Trim(), TomadorNome.Trim(), T(TomadorMunicipio), Email: T(TomadorEmail)),
            Descricao.Trim(), Valor.Value, comp, RetencaoIss: RetencaoIdx == 1 ? 2 : 1);
        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;
        var r = await app.Fiscal().Nfse.EmitirAsync(empresa, pedido, cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        await CarregarAsync();
        Selecionada = Notas.FirstOrDefault(n => n.N.Id == r.Valor.Nota.Id);
        Mensagem = $"NFS-e {r.Valor.Nota.Serie}-{r.Valor.Nota.NumeroDps} autorizada ({(r.Valor.Nota.Ambiente == 1 ? "produção" : "homologação")}). Chave: {r.Valor.Nota.Chave}." +
                   (r.Valor.Aviso is { } a ? $" Atenção: {a}" : " A nota já foi escriturada no Fiscal.");
        Descricao = ""; Valor = null;
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task CancelarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NFS-e na lista."); return; }
        if (n.Cancelada) { Erros.Add("Esta NFS-e já está cancelada."); return; }
        if (Justificativa.Trim().Length < 15) { Erros.Add("Informe a justificativa do cancelamento (mínimo de 15 caracteres)."); return; }
        if (!await Contexto.ConfirmarAsync("Cancelar NFS-e", $"Cancelar a NFS-e {n.Serie}-{n.NumeroDps}? O cancelamento é enviado ao Emissor Nacional.", "Cancelar a nota", "Voltar")) return;
        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;
        var motivo = MotivoIdx switch { 0 => 1, 1 => 2, _ => 9 };
        var r = await app.Fiscal().Nfse.CancelarAsync(empresa, n.Id, motivo, Justificativa.Trim(), cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        Justificativa = "";
        await CarregarAsync();
        Mensagem = $"NFS-e {n.Serie}-{n.NumeroDps} cancelada.";
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task SalvarXmlAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NFS-e na lista."); return; }
        var r = await app.Fiscal().Nfse.ObterXmlAsync(empresa, n.Id, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        var caminho = ArquivosGerados.Salvar(r.Valor.Nome, System.Text.Encoding.UTF8.GetBytes(r.Valor.Xml));
        Mensagem = $"XML salvo em: {caminho}";
    });
}
