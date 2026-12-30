using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vorticis.Desktop.Comum;
using Vorticis.Desktop.Comum.ViewModels;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal;
using Vorticis.Fiscal.Bancario;
using Vorticis.Fiscal.Comunicacao;
using Vorticis.Fiscal.Sistema;
using Vorticis.Frota;

namespace Vorticis.Logistica.Desktop;

/// <summary>
/// Central Operacional da Suíte Logística: reúne em abas o Controle de Pneus, Consumo de Combustível (km/L),
/// Rentabilidade BI (veículos e clientes), Acertos de Motorista, Integração Bancária (CNAB/Pix/OFX) e
/// Alertas de Vencimento / E-mail SMTP / Backup automático.
/// </summary>
public partial class CentralOperacionalViewModel(IContexto contexto) : ModuloViewModel(contexto)
{
    public const string ChaveTela = "centraloperacional";

    public ObservableCollection<Pneu> Pneus { get; } = [];
    public ObservableCollection<MediaConsumoVeiculo> Consumos { get; } = [];
    public ObservableCollection<RentabilidadeVeiculo> RentabilidadeVeiculos { get; } = [];
    public ObservableCollection<RentabilidadeCliente> RentabilidadeClientes { get; } = [];
    public ObservableCollection<AcertoMotorista> Acertos { get; } = [];
    public ObservableCollection<MovimentoExtrato> Extrato { get; } = [];
    public ObservableCollection<AlertaVencimento> Alertas { get; } = [];

    [ObservableProperty] private DateTimeOffset _periodoInicio = new(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1));
    [ObservableProperty] private DateTimeOffset _periodoFim = new(DateTime.Today);
    [ObservableProperty] private string _resumoRentabilidade = "Clique em Atualizar para calcular a rentabilidade do período.";

    // Pneus
    [ObservableProperty] private string _pneuFogo = "";
    [ObservableProperty] private string _pneuMarca = "";
    [ObservableProperty] private string _pneuMedida = "295/80R22.5";
    [ObservableProperty] private decimal? _pneuValor = 2500m;
    [ObservableProperty] private decimal? _pneuSulco = 16m;

    // Bancário (CNAB / Pix / OFX)
    [ObservableProperty] private string _bancoCodigo = "001";
    [ObservableProperty] private string _bancoAgencia = "0001";
    [ObservableProperty] private string _bancoConta = "00001";
    [ObservableProperty] private string _chavePix = "";
    [ObservableProperty] private decimal? _valorPix = 100m;
    [ObservableProperty] private string _payloadPix = "";
    [ObservableProperty] private string _conteudoExtrato = "";

    // SMTP e Backup automático
    [ObservableProperty] private string _smtpServidor = "";
    [ObservableProperty] private int? _smtpPorta = 587;
    [ObservableProperty] private string _smtpUsuario = "";
    [ObservableProperty] private string _smtpSenha = "";
    [ObservableProperty] private string _smtpRemetente = "";
    [ObservableProperty] private string _backupPasta = "";
    [ObservableProperty] private int? _backupIntervaloHoras = 24;
    [ObservableProperty] private int? _backupRetencao = 14;
    [ObservableProperty] private int? _distDfeHoras = 4;
    [ObservableProperty] private bool _backupAtivo;

    [RelayCommand]
    public Task CarregarAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var ini = DateOnly.FromDateTime(PeriodoInicio.Date);
        var fim = DateOnly.FromDateTime(PeriodoFim.Date);
        var frota = ServicosFrota.De(app);
        var fiscal = ServicosFiscais.De(app);

        Pneus.Clear();
        foreach (var p in await frota.PneusAsync(empresa, usuario)) Pneus.Add(p);

        Consumos.Clear();
        foreach (var c in await frota.MediaConsumoFrotaAsync(empresa, ini, fim, usuario)) Consumos.Add(c);

        var rent = await frota.RentabilidadeAsync(empresa, ini, fim, usuario);
        RentabilidadeVeiculos.Clear();
        foreach (var v in rent.PorVeiculo) RentabilidadeVeiculos.Add(v);
        RentabilidadeClientes.Clear();
        foreach (var c in rent.PorCliente) RentabilidadeClientes.Add(c);
        ResumoRentabilidade =
            $"Receitas: R$ {rent.TotalReceitas:N2} · Combustível: R$ {rent.TotalCombustivel:N2} · Manutenção: R$ {rent.TotalManutencao:N2} · Pedágio/Diárias: R$ {rent.TotalPedagioDiarias:N2} · CIOT: R$ {rent.TotalCiot:N2} · Margem líquida: R$ {rent.MargemLiquida:N2}";

        Acertos.Clear();
        foreach (var a in await frota.AcertosMotoristaAsync(empresa, usuario)) Acertos.Add(a);

        var bCfg = await fiscal.Bancario.ConfiguracaoAsync(empresa, usuario);
        if (bCfg.Sucesso)
        {
            BancoCodigo = bCfg.Valor.CodigoBanco;
            BancoAgencia = bCfg.Valor.Agencia;
            BancoConta = bCfg.Valor.Conta;
            ChavePix = bCfg.Valor.ChavePix ?? "";
        }
        var ext = await fiscal.Bancario.ListarExtratoAsync(empresa, usuario);
        if (ext.Sucesso)
        {
            Extrato.Clear();
            foreach (var m in ext.Valor) Extrato.Add(m);
        }

        var al = await fiscal.Automacao.AlertasVencimentoAsync(empresa, usuario, 45);
        if (al.Sucesso)
        {
            Alertas.Clear();
            foreach (var x in al.Valor) Alertas.Add(x);
        }

        var eCfg = await fiscal.Email.ConfiguracaoAsync(empresa, usuario);
        if (eCfg.Sucesso)
        {
            SmtpServidor = eCfg.Valor.ServidorSmtp;
            SmtpPorta = eCfg.Valor.Porta;
            SmtpUsuario = eCfg.Valor.UsuarioSmtp ?? "";
            SmtpRemetente = eCfg.Valor.RemetenteEmail;
        }
        var ag = await fiscal.Automacao.AgendamentoAsync(empresa, usuario);
        if (ag.Sucesso)
        {
            BackupPasta = ag.Valor.PastaDestino;
            BackupIntervaloHoras = ag.Valor.IntervaloHoras;
            BackupRetencao = ag.Valor.RetencaoArquivos;
            DistDfeHoras = ag.Valor.SincronizarDistDfeHoras;
            BackupAtivo = ag.Valor.Ativo;
        }
    });

    [RelayCommand]
    private Task CadastrarPneuAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var r = await ServicosFrota.De(app).CadastrarPneuAsync(empresa, PneuFogo, PneuMarca, PneuMedida, null, PneuValor ?? 0m, PneuSulco ?? 16m, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        PneuFogo = "";
        await CarregarAsync();
        Mensagem = "Pneu cadastrado no estoque da frota.";
    }, Permissao.FrotaManutencao);

    [RelayCommand]
    private Task SalvarBancarioAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var r = await ServicosFiscais.De(app).Bancario.GravarConfiguracaoAsync(
            empresa, new ConfiguracaoBancaria(BancoCodigo, BancoAgencia, BancoConta, "17", null, ChavePix), usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        Mensagem = "Configuração bancária e chave Pix gravadas.";
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task GerarPixAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var r = await ServicosFiscais.De(app).Bancario.GerarPixAsync(empresa, ValorPix ?? 0m, "VORTICIS", "Cobranca", usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        PayloadPix = r.Valor;
        Mensagem = "Payload Pix Copia e Cola (EMV BR Code) gerado.";
    }, Permissao.FiscalDocumentosConsultar);

    [RelayCommand]
    private Task GerarCnab240Async() => GerarCnabAsync(240);

    [RelayCommand]
    private Task GerarCnab400Async() => GerarCnabAsync(400);

    private Task GerarCnabAsync(int layout) => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var r = await ServicosFiscais.De(app).Bancario.GerarRemessaCnabAsync(empresa, layout, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        var caminho = ArquivosGerados.Salvar(r.Valor.NomeArquivo, System.Text.Encoding.Latin1.GetBytes(r.Valor.Conteudo));
        Mensagem = $"Remessa CNAB {layout} gerada com {r.Valor.Quantidade} título(s) em: {caminho}";
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task ImportarExtratoOfxAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        if (string.IsNullOrWhiteSpace(ConteudoExtrato)) { Erros.Add("Cole o conteúdo do extrato OFX ou CSV antes de importar."); return; }
        var origem = ConteudoExtrato.Contains("<OFX", StringComparison.OrdinalIgnoreCase) || ConteudoExtrato.Contains("<STMTTRN>", StringComparison.OrdinalIgnoreCase) ? "OFX" : "CSV";
        var r = await ServicosFiscais.De(app).Bancario.ImportarExtratoAsync(empresa, origem, ConteudoExtrato, usuario);
        if (!r.Sucesso) { MostrarResultado(r, ""); return; }
        ConteudoExtrato = "";
        await CarregarAsync();
        Mensagem = $"Extrato {origem}: {r.Valor.Importados} lançamento(s) importado(s), {r.Valor.Conciliados} conciliado(s) automaticamente.";
    }, Permissao.FiscalDocumentosImportar);

    [RelayCommand]
    private Task SalvarSmtpBackupAsync() => ExecutarAsync(async (app, empresa, usuario) =>
    {
        var fiscal = ServicosFiscais.De(app);
        if (!string.IsNullOrWhiteSpace(SmtpServidor))
        {
            var r1 = await fiscal.Email.GravarConfiguracaoAsync(
                empresa, new ConfiguracaoEmailSmtp(SmtpServidor, SmtpPorta ?? 587, true, SmtpUsuario, SmtpSenha, SmtpRemetente, Contexto.DescricaoEmpresa), usuario);
            if (!r1.Sucesso) { MostrarResultado(r1, ""); return; }
        }
        var r2 = await fiscal.Automacao.GravarAgendamentoAsync(
            empresa, new AgendamentoBackup(BackupPasta, BackupIntervaloHoras ?? 24, BackupRetencao ?? 14, DistDfeHoras ?? 4, BackupAtivo), usuario);
        if (!r2.Sucesso) { MostrarResultado(r2, ""); return; }
        Mensagem = "Configurações de e-mail SMTP e backup/DistDFe gravadas.";
    }, Permissao.FiscalDocumentosImportar);
}
