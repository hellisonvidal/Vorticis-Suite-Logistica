using Avalonia.Controls;
using Avalonia.Input;
using Vorticis.Desktop.Comum.Modulos;
using Vorticis.Desktop.Comum.ViewModels;

namespace Vorticis.Desktop.Comum.Views;

/// <summary>
/// Atalho global <b>F4</b> (sem modificadores, preservando Alt+F4): abre a busca rápida de telas/funções do módulo ativo
/// para navegar pelo teclado sem precisar percorrer os menus.
/// </summary>
public static class BuscaRapidaTelas
{
    private sealed record TelaItem(string Chave, string Caminho)
    {
        public override string ToString() => Caminho;
    }

    public static void TratarF4(KeyEventArgs e, Window dono, MainViewModelBase vm)
    {
        if (e.Handled || e.Key != Key.F4 || e.KeyModifiers != KeyModifiers.None || !vm.Logado) return;
        e.Handled = true;
        _ = AbrirAsync(dono, vm);
    }

    public static async Task AbrirAsync(Window dono, MainViewModelBase vm)
    {
        var itens = ColetarTelas(vm.Menus, "")
            .Where(t => t.Chave != TelasComuns.Sair && vm.PodeAbrir(t.Chave))
            .DistinctBy(t => t.Chave)
            .Cast<object>()
            .ToList();
        if (itens.Count == 0) return;

        if (await PesquisaCadastro.EscolherItemAsync(dono, $"Ir para tela / função — {vm.Modulo.NomeCurto} (F4)", itens) is TelaItem escolhido)
            vm.AbrirTela(escolhido.Chave);
    }

    private static IEnumerable<TelaItem> ColetarTelas(IEnumerable<ItemMenu> menus, string prefixo)
    {
        foreach (var item in menus)
        {
            if (item.EhSeparador || !item.Habilitado) continue;
            var nome = item.Titulo.Replace("_", "");
            var caminho = string.IsNullOrEmpty(prefixo) ? nome : $"{prefixo} › {nome}";
            if (item.Filhos is { Count: > 0 } filhos)
            {
                foreach (var f in ColetarTelas(filhos, caminho))
                    yield return f;
            }
            else if (!string.IsNullOrWhiteSpace(item.Chave))
            {
                yield return new TelaItem(item.Chave, caminho);
            }
        }
    }
}
