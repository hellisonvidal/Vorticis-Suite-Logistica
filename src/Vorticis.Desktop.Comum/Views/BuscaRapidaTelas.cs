using Avalonia.Controls;
using Avalonia.Input;
using Vorticis.Desktop.Comum.Modulos;
using Vorticis.Desktop.Comum.ViewModels;

namespace Vorticis.Desktop.Comum.Views;

/// <summary>
/// Busca rápida de telas/funções da suíte (acionada pela barra de pesquisa com lupa no topo ou pelo atalho <b>F4</b>).
/// Permite navegar pelo teclado ou mouse sem percorrer os menus, inclusive alternando de módulo quando em modo Suíte.
/// </summary>
public static class BuscaRapidaTelas
{
    public sealed record TelaItem(string Chave, string Caminho, ModuloSuite? ModuloSuite = null)
    {
        public override string ToString() => Caminho;
    }

    public static void TratarF4(KeyEventArgs e, Window dono, MainViewModelBase vm, SuiteViewModel? suite = null)
    {
        if (e.Handled || e.Key != Key.F4 || e.KeyModifiers != KeyModifiers.None || !vm.Logado) return;
        e.Handled = true;
        _ = AbrirAsync(dono, vm, suite);
    }

    public static IReadOnlyList<TelaItem> ListarTelas(MainViewModelBase vm, SuiteViewModel? suite = null)
    {
        if (suite is not null && suite.Modulos.Count > 1)
        {
            var todos = new List<TelaItem>();
            foreach (var mod in suite.Modulos)
            {
                if (!mod.Vm.Logado) continue;
                var pref = mod.Nome;
                foreach (var t in ColetarTelas(mod.Vm.MenusVisiveis, pref, mod))
                {
                    if (t.Chave != TelasComuns.Sair && mod.Vm.PodeAbrir(t.Chave))
                        todos.Add(t);
                }
            }
            return todos.DistinctBy(t => (t.ModuloSuite?.Nome, t.Chave)).ToList();
        }

        return ColetarTelas(vm.MenusVisiveis, "", null)
            .Where(t => t.Chave != TelasComuns.Sair && vm.PodeAbrir(t.Chave))
            .DistinctBy(t => t.Chave)
            .ToList();
    }

    public static void AbrirItem(TelaItem item, MainViewModelBase vm, SuiteViewModel? suite = null)
    {
        if (suite is not null && item.ModuloSuite is { } mod)
        {
            suite.AbrirFuncaoCommand.Execute(new NoSuite(item.Caminho, mod, item.Chave, [], item.Caminho));
            return;
        }
        vm.AbrirTela(item.Chave);
    }

    public static async Task AbrirAsync(Window dono, MainViewModelBase vm, SuiteViewModel? suite = null)
    {
        var itens = ListarTelas(vm, suite).Cast<object>().ToList();
        if (itens.Count == 0) return;

        var titulo = suite is not null ? "Pesquisar funções da suíte (F4)" : $"Ir para tela / função — {vm.Modulo.NomeCurto} (F4)";
        if (await PesquisaCadastro.EscolherItemAsync(dono, titulo, itens) is TelaItem escolhido)
            AbrirItem(escolhido, vm, suite);
    }

    private static IEnumerable<TelaItem> ColetarTelas(IEnumerable<ItemMenu> menus, string prefixo, ModuloSuite? mod)
    {
        foreach (var item in menus)
        {
            if (item.EhSeparador || !item.Habilitado) continue;
            var nome = item.Titulo.Replace("_", "");
            var caminho = string.IsNullOrEmpty(prefixo) ? nome : $"{prefixo} › {nome}";
            if (item.Filhos is { Count: > 0 } filhos)
            {
                foreach (var f in ColetarTelas(filhos, caminho, mod))
                    yield return f;
            }
            else if (!string.IsNullOrWhiteSpace(item.Chave))
            {
                yield return new TelaItem(item.Chave, caminho, mod);
            }
        }
    }
}
