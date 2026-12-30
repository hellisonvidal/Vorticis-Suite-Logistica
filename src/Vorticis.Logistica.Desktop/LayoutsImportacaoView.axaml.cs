using Avalonia.Controls;
using Avalonia.Interactivity;
using Vorticis.Desktop.Comum.Views;

namespace Vorticis.Logistica.Desktop;

public partial class LayoutsImportacaoView : UserControl
{
    public LayoutsImportacaoView() => InitializeComponent();

    private async void EscolherPlanilha(object? sender, RoutedEventArgs e)
    {
        if (DataContext is LayoutsImportacaoViewModel vm
            && await EscolhaArquivo.AbrirAsync(this, "Planilha preenchida (.xlsx ou .csv)", EscolhaArquivo.Planilha) is { } caminho)
        {
            vm.CarregarPlanilha(caminho);
        }
    }
}
