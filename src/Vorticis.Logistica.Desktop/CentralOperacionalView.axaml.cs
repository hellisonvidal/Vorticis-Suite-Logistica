using Avalonia.Controls;

namespace Vorticis.Logistica.Desktop;

public partial class CentralOperacionalView : UserControl
{
    public CentralOperacionalView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) =>
        {
            if (DataContext is CentralOperacionalViewModel vm) _ = vm.CarregarAsync();
        };
    }
}
