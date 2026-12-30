using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vorticis.Application.Sistema;

namespace Vorticis.Desktop.Comum.ViewModels;

/// <summary>Tela de atualização do sistema: verifica novas versões, baixa o instalador com progresso e inicia a atualização por dentro do programa.</summary>
public partial class AtualizacaoViewModel(MainViewModelBase main) : ModuloViewModel(main)
{
    public string VersaoAtual => SobreViewModel.Versao;

    [ObservableProperty] private string _situacao = "Clique em \"Verificar atualizações\" para consultar a versão mais recente.";
    [ObservableProperty] private string _notasVersao = "";
    [ObservableProperty] private bool _haNovaVersao;
    [ObservableProperty] private bool _temInstalador;
    [ObservableProperty] private bool _baixando;
    [ObservableProperty] private double _percentualDownload;
    [ObservableProperty] private string _andamentoDownload = "";
    private InfoAtualizacao? _ultimaInfo;

    public bool PodeAtualizar => HaNovaVersao && !Baixando;

    partial void OnHaNovaVersaoChanged(bool value) => OnPropertyChanged(nameof(PodeAtualizar));
    partial void OnBaixandoChanged(bool value) => OnPropertyChanged(nameof(PodeAtualizar));

    [RelayCommand]
    public async Task VerificarAsync()
    {
        Erros.Clear(); Mensagem = "";
        Situacao = "Consultando servidor de atualizações...";
        var r = await ServicoAtualizacao.VerificarAsync(VersaoAtual);
        if (!r.Sucesso)
        {
            Situacao = "Não foi possível consultar atualizações agora.";
            MostrarResultado(r, "");
            return;
        }
        var info = _ultimaInfo = r.Valor;
        HaNovaVersao = info.HaNovaVersao;
        TemInstalador = !string.IsNullOrWhiteSpace(info.UrlInstalador);
        NotasVersao = string.IsNullOrWhiteSpace(info.Notas) ? "Sem notas de versão registradas." : info.Notas;
        Situacao = info.HaNovaVersao
            ? (TemInstalador
                ? $"Nova versão disponível: {info.VersaoDisponivel} (você está na {info.VersaoAtual}). Clique em \"Atualizar agora\" para instalar."
                : $"Nova versão {info.VersaoDisponivel} publicada (instalador ainda sendo compilado no servidor; aguarde alguns minutos).")
            : $"Seu sistema já está atualizado (versão {info.VersaoAtual}; última publicada: {info.VersaoDisponivel}).";
        Mensagem = Situacao;
    }

    [RelayCommand]
    private async Task BaixarEInstalarAsync()
    {
        Erros.Clear(); Mensagem = "";
        if (_ultimaInfo is null) { Erros.Add("Clique primeiro em \"Verificar atualizações\"."); return; }
        if (string.IsNullOrWhiteSpace(_ultimaInfo.UrlInstalador))
        {
            Erros.Add($"O instalador da versão {_ultimaInfo.VersaoDisponivel} ainda está sendo preparado no servidor. Aguarde alguns minutos e verifique novamente.");
            return;
        }
        if (!await Contexto.ConfirmarAsync("Atualizar sistema",
                $"Baixar e instalar a versão {_ultimaInfo.VersaoDisponivel} diretamente por dentro do programa?",
                "Atualizar agora", "Cancelar")) return;

        Baixando = true;
        PercentualDownload = 0;
        AndamentoDownload = "Iniciando download do instalador...";
        Situacao = "Baixando atualização...";
        try
        {
            var progresso = new Progress<ProgressoDownload>(p =>
            {
                PercentualDownload = p.Percentual;
                var mb = p.BytesRecebidos / (1024.0 * 1024.0);
                AndamentoDownload = p.TotalBytes is > 0
                    ? $"{p.Percentual:0}% · {mb:0.0} MB de {p.TotalBytes.Value / (1024.0 * 1024.0):0.0} MB"
                    : $"{mb:0.0} MB baixados...";
            });
            var dl = await ServicoAtualizacao.BaixarInstaladorAsync(_ultimaInfo, progresso: progresso);
            if (!dl.Sucesso) { MostrarResultado(dl, ""); Situacao = "Falha ao baixar a atualização."; return; }
            PercentualDownload = 100;
            AndamentoDownload = "Download concluído. Iniciando instalador...";
            Process.Start(new ProcessStartInfo(dl.Valor) { UseShellExecute = true });
            Situacao = $"Instalador da versão {_ultimaInfo.VersaoDisponivel} iniciado. Conclua a atualização pelo assistente.";
            Mensagem = Situacao;
        }
        catch (Exception ex)
        {
            Erros.Add($"Não foi possível iniciar o instalador automaticamente: {ex.Message}");
        }
        finally
        {
            Baixando = false;
        }
    }
}
