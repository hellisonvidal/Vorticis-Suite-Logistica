using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vorticis.Desktop.Comum;
using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Nfse;

namespace Vorticis.Fiscal.Desktop.ViewModels;

public sealed record NfseLinha(NfseEmitida N)
{
    public string Numero => $"{N.Serie}-{N.NumeroDps}";
    public string Emissao => N.Emissao.LocalDateTime.ToString("dd/MM/yyyy HH:mm");
    public string Tomador => $"{N.TomadorNome} ({N.TomadorDocumento})";
    public string Valor => N.Valor.ToString("N2", CultureInfo.CurrentCulture);
    public string IbsCbs => N.Ibs + N.Cbs > 0
        ? $"IBS {N.Ibs.ToString("N2", CultureInfo.CurrentCulture)} · CBS {N.Cbs.ToString("N2", CultureInfo.CurrentCulture)}"
        : "—";
    public string Ambiente => N.Ambiente == 1 ? "Produção" : "Homologação";
    public string Situacao => N.Cancelada ? "Cancelada" : "Autorizada";
    public string Chave => N.Chave;
}

/// <summary>
/// Faturamento › Emissão de NFS-e (Emissor Nacional): emite a NFS-e pelo padrão nacional (DPS assinada com o certificado digital e grupo IBS/CBS),
/// cancela (101101) e salva o XML. Os parâmetros do prestador e do ambiente ficam em Configurações › Parâmetros de emissão.
/// </summary>
public partial class EmissaoNfseViewModel(IContexto contexto) : ModuloViewModel(contexto)
{
    public ObservableCollection<NfseLinha> Notas { get; } = [];
    public IReadOnlyList<string> Motivos { get; } = ["Erro na emissão", "Serviço não prestado", "Outros"];
    public IReadOnlyList<string> Retencoes { get; } = ["ISS não retido", "ISS retido pelo tomador"];

    [ObservableProperty] private NfseLinha? _selecionada;
    [ObservableProperty] private string _resumoConfiguracao = "Ambiente: Homologação (produção restrita)";
    // emissão
    [ObservableProperty] private string _tomadorDocumento = "";
    [ObservableProperty] private string _tomadorNome = "";
    [ObservableProperty] private string _tomadorMunicipio = "";
    [ObservableProperty] private string _tomadorEmail = "";
    [ObservableProperty] private string _codigoTribServico = "";
    [ObservableProperty] private string _descricao = "";
    [ObservableProperty] private decimal? _valor;
    [ObservableProperty] private DateTimeOffset? _competencia = DateTimeOffset.Now;
    [ObservableProperty] private int _retencaoIdx;
    // cancelamento
    [ObservableProperty] private int _motivoIdx;
    [ObservableProperty] private string _justificativa = "";

    public bool PodeEmitir => Contexto.Pode(Permissao.FiscalDocumentosImportar);
    public void AtualizarPermissoes() => OnPropertyChanged(nameof(PodeEmitir));

    [RelayCommand]
    private void AbrirParametros() => Contexto.AbrirTela(TelasComuns.EmissaoFiscal);

    public Task CarregarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var c = await app.Fiscal().Nfse.ConfiguracaoAsync(empresa, usuario);
        if (!c.Sucesso) { MostrarResultado(c, ""); return; }
        var x = c.Valor;
        var amb = x.Ambiente == 1 ? "Produção" : "Homologação (produção restrita)";
        var mun = string.IsNullOrWhiteSpace(x.CodigoMunicipioEmissor) ? "município pendente" : $"IBGE {x.CodigoMunicipioEmissor}";
        var ctrib = string.IsNullOrWhiteSpace(x.CodigoTribNacional) ? "informar na nota ou nos parâmetros" : x.CodigoTribNacional;
        ResumoConfiguracao =
            $"Ambiente: {amb} · Série {x.Serie} · Próximo nº {x.ProximoNumero} · {mun} · cTribNac: {ctrib} · ISS: {x.AliquotaIss:0.00}% · IBS/CBS: {(x.IncluirIbsCbs ? "ativo" : "desligado")}";
        if (string.IsNullOrWhiteSpace(CodigoTribServico) && !string.IsNullOrWhiteSpace(x.CodigoTribNacional))
            CodigoTribServico = x.CodigoTribNacional;

        var l = await app.Fiscal().Nfse.ListarAsync(empresa, usuario);
        if (!l.Sucesso) { MostrarResultado(l, ""); return; }
        var sel = Selecionada?.N.Id;
        Notas.Clear();
        foreach (var n in l.Valor) Notas.Add(new NfseLinha(n));
        Selecionada = Notas.FirstOrDefault(n => n.N.Id == sel);
    });

    private static string? T(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [RelayCommand]
    private Task EmitirAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Valor is not > 0) { Erros.Add("Informe o valor do serviço."); return; }
        var comp = DateOnly.FromDateTime((Competencia ?? DateTimeOffset.Now).Date);
        var pedido = new NovaNfse(
            new TomadorDps(TomadorDocumento.Trim(), TomadorNome.Trim(), T(TomadorMunicipio), Email: T(TomadorEmail)),
            Descricao.Trim(), Valor.Value, comp, CodigoTribNacional: T(CodigoTribServico), RetencaoIss: RetencaoIdx == 1 ? 2 : 1);
        var rc = await CertificadosPadrao.AbrirParaTransmissaoAsync(Contexto);
        if (!rc.Sucesso) { MostrarResultado(rc, ""); return; }
        using var cert = rc.Valor;
        var r = await app.Fiscal().Nfse.EmitirAsync(empresa, pedido, cert, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        await CarregarAsync();
        Selecionada = Notas.FirstOrDefault(n => n.N.Id == r.Valor.Nota.Id);
        var n = r.Valor.Nota;
        var ibsTxt = n.Ibs + n.Cbs > 0 ? $" · IBS {n.Ibs:N2} · CBS {n.Cbs:N2}" : "";
        Mensagem = $"NFS-e {n.Serie}-{n.NumeroDps} autorizada ({(n.Ambiente == 1 ? "produção" : "homologação")}){ibsTxt}. Chave: {n.Chave}." +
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

    [RelayCommand]
    private Task ImprimirDanfseAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (Selecionada?.N is not { } n) { Erros.Add("Selecione a NFS-e na lista."); return; }
        var r = await app.Fiscal().Nfse.DanfsePdfAsync(empresa, n.Id, Contexto.DescricaoEmpresa, Contexto.Sessao?.Nome ?? "", usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        var caminho = ArquivosGerados.Salvar(r.Valor.Nome, r.Valor.Pdf);
        Mensagem = $"DANFSE (PDF) salvo em: {caminho}";
    });
}
