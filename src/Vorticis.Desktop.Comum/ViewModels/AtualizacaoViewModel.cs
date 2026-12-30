using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vorticis.Application.Sistema;

namespace Vorticis.Desktop.Comum.ViewModels;

/// <summary>Tela de atualização do sistema: verifica novas versões no GitHub Releases, exibe notas e baixa/executa o instalador.</summary>
public partial class AtualizacaoViewModel(MainViewModelBase main) : ModuloViewModel(main)
{
    public string VersaoAtual => SobreViewModel.Versao;

    [ObservableProperty] private string _situacao = "Clique em \"Verificar atualizações\" para consultar a versão mais recente.";
    [ObservableProperty] private string _notasVersao = "";
    [ObservableProperty] private bool _haNovaVersao;
    [ObservableProperty] private bool _temInstalador;
    [ObservableProperty] private string? _urlPagina;
    private InfoAtualizacao? _ultimaInfo;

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
        UrlPagina = info.UrlPagina;
        NotasVersao = string.IsNullOrWhiteSpace(info.Notas) ? "Sem notas de versão registradas." : info.Notas;
        Situacao = info.HaNovaVersao
            ? $"Nova versão disponível: {info.VersaoDisponivel} (você está na {info.VersaoAtual})."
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
            AbrirPagina();
            return;
        }
        if (!await Contexto.ConfirmarAsync("Atualizar sistema",
                $"Baixar e iniciar o instalador da versão {_ultimaInfo.VersaoDisponivel}? Recomendamos fechar o sistema após o instalador abrir.",
                "Baixar e instalar", "Cancelar")) return;

        Situacao = "Baixando instalador...";
        var dl = await ServicoAtualizacao.BaixarInstaladorAsync(_ultimaInfo);
        if (!dl.Sucesso) { MostrarResultado(dl, ""); return; }
        try
        {
            Process.Start(new ProcessStartInfo(dl.Valor) { UseShellExecute = true });
            Situacao = $"Instalador iniciado ({dl.Valor}). Conclua a atualização pelo assistente.";
            Mensagem = Situacao;
        }
        catch (Exception ex)
        {
            Erros.Add($"Instalador salvo em {dl.Valor}, mas não foi possível abrir automaticamente: {ex.Message}");
        }
    }

    [RelayCommand]
    private void AbrirPagina()
    {
        var url = UrlPagina ?? "https://github.com/hellisonvidal/Vorticis-Suite-Logistica/releases";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Erros.Add($"Abra manualmente no navegador: {url} ({ex.Message})"); }
    }
}
