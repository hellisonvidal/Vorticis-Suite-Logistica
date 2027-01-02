using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Vorticis.Desktop.Comum.ViewModels;

namespace Vorticis.Desktop.Comum.Views;

/// <summary>Tipo de cadastro pesquisado ao pressionar <b>F5</b> em um campo de texto.</summary>
public enum TipoPesquisaCadastro
{
    Nenhum = 0,
    ContaContabil,
    Participante,
    CentroCusto,
}

/// <summary>
/// Atalho universal <b>F5</b> para pesquisa genérica de cadastros em toda a suíte:
/// <list type="bullet">
///   <item>Em qualquer <see cref="ComboBox"/> ou <see cref="AutoCompleteBox"/>: abre busca instantânea sobre os registros carregados (veículos, motoristas, frotas, centros de custo, clientes, fornecedores, produtos, contas bancárias, rotas etc.).</item>
///   <item>Em <see cref="TextBox"/> com <see cref="TipoProperty"/> (ou <see cref="SeletorContaContabil.PesquisaF5Property"/>): abre a consulta dedicada de Contas Contábeis, Participantes ou Centros de Custo.</item>
/// </list>
/// </summary>
public static class PesquisaCadastro
{
    private static int _registrado;

    public static readonly AttachedProperty<TipoPesquisaCadastro> TipoProperty =
        AvaloniaProperty.RegisterAttached<TextBox, TipoPesquisaCadastro>("Tipo", typeof(PesquisaCadastro));

    public static TipoPesquisaCadastro GetTipo(TextBox tb) => tb.GetValue(TipoProperty);
    public static void SetTipo(TextBox tb, TipoPesquisaCadastro value) => tb.SetValue(TipoProperty, value);

    static PesquisaCadastro()
    {
        TipoProperty.Changed.AddClassHandler<TextBox>(AoAlterarTipo);
    }

    /// <summary>Registra o manipulador global de F5 para todos os ComboBox e AutoCompleteBox da aplicação.</summary>
    public static void RegistrarGlobalmente()
    {
        if (Interlocked.Exchange(ref _registrado, 1) != 0) return;
        InputElement.KeyDownEvent.AddClassHandler<ComboBox>(AoTeclarComboBox, RoutingStrategies.Tunnel);
        InputElement.KeyDownEvent.AddClassHandler<AutoCompleteBox>(AoTeclarAutoComplete, RoutingStrategies.Tunnel);
    }

    private static void AoAlterarTipo(TextBox tb, AvaloniaPropertyChangedEventArgs e)
    {
        tb.KeyDown -= AoTeclarTextBox;
        if (e.NewValue is TipoPesquisaCadastro tipo && tipo != TipoPesquisaCadastro.Nenhum)
        {
            tb.KeyDown += AoTeclarTextBox;
            var tip = ToolTip.GetTip(tb) as string;
            var rotulo = tipo switch
            {
                TipoPesquisaCadastro.ContaContabil => "Pressione F5 para pesquisar no plano de contas",
                TipoPesquisaCadastro.Participante => "Pressione F5 para pesquisar clientes e fornecedores",
                TipoPesquisaCadastro.CentroCusto => "Pressione F5 para pesquisar centros de custo",
                _ => "Pressione F5 para pesquisar",
            };
            if (string.IsNullOrWhiteSpace(tip)) ToolTip.SetTip(tb, rotulo);
            else if (!tip.Contains("F5", StringComparison.OrdinalIgnoreCase)) ToolTip.SetTip(tb, $"{tip} (F5: pesquisar)");
        }
    }

    private static async void AoTeclarComboBox(ComboBox cb, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.F5 || e.KeyModifiers != KeyModifiers.None || !cb.IsEnabled) return;
        if (cb.ItemsSource is not IEnumerable origem) return;
        var itens = origem.Cast<object>().ToList();
        if (itens.Count == 0) return;
        if (TopLevel.GetTopLevel(cb) is not Window dono) return;

        e.Handled = true;
        cb.IsDropDownOpen = false;
        try
        {
            var escolhido = await EscolherItemAsync(dono, "Pesquisar cadastro (F5)", itens, cb.SelectedItem);
            if (escolhido is not null)
                cb.SelectedItem = escolhido;
        }
        catch { /* evita queda do processo em erro de UI/banco */ }
    }

    private static async void AoTeclarAutoComplete(AutoCompleteBox ac, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.F5 || e.KeyModifiers != KeyModifiers.None || !ac.IsEnabled) return;
        if (TopLevel.GetTopLevel(ac) is not Window dono) return;

        try
        {
            // Se for campo de conta contábil (ex.: Lançamentos), abre o seletor completo do plano de contas
            if (ac.Tag is string tag && tag.Contains("conta", StringComparison.OrdinalIgnoreCase))
            {
                var ctx = ObterContexto(ac, dono);
                if (ctx is not null)
                {
                    e.Handled = true;
                    ac.IsDropDownOpen = false;
                    if (await SeletorContaContabil.EscolherAsync(dono, ctx, ac.Text) is { } c)
                        ac.Text = c.Codigo;
                    return;
                }
            }

            if (ac.ItemsSource is not IEnumerable origem) return;
            var itens = origem.Cast<object>().ToList();
            if (itens.Count == 0) return;

            e.Handled = true;
            ac.IsDropDownOpen = false;
            var escolhido = await EscolherItemAsync(dono, "Pesquisar cadastro (F5)", itens, ac.SelectedItem);
            if (escolhido is not null)
            {
                ac.SelectedItem = escolhido;
                ac.Text = escolhido.ToString();
            }
        }
        catch { /* evita queda do processo em erro de UI/banco */ }
    }

    private static async void AoTeclarTextBox(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.F5 || e.KeyModifiers != KeyModifiers.None || sender is not TextBox tb || tb.IsReadOnly || !tb.IsEnabled) return;
        var tipo = GetTipo(tb);
        if (tipo == TipoPesquisaCadastro.Nenhum) return;
        var dono = TopLevel.GetTopLevel(tb) as Window;
        var contexto = ObterContexto(tb, dono);
        if (dono is null || contexto is null) return;

        e.Handled = true;
        try
        {
            switch (tipo)
            {
                case TipoPesquisaCadastro.ContaContabil:
                    if (await SeletorContaContabil.EscolherAsync(dono, contexto, tb.Text) is { } conta)
                    {
                        tb.Text = conta.Codigo;
                        tb.CaretIndex = conta.Codigo.Length;
                    }
                    break;

                case TipoPesquisaCadastro.Participante:
                    if (await EscolherParticipanteAsync(dono, contexto, tb.Text) is { } part)
                    {
                        tb.Text = part;
                        tb.CaretIndex = part.Length;
                    }
                    break;

                case TipoPesquisaCadastro.CentroCusto:
                    if (await EscolherCentroCustoAsync(dono, contexto, tb.Text) is { } cc)
                    {
                        tb.Text = cc;
                        tb.CaretIndex = cc.Length;
                    }
                    break;
            }
        }
        catch { /* evita queda do processo em erro de UI/banco */ }
    }

    private sealed record ItemPesquisa(object Valor, string Texto)
    {
        public override string ToString() => Texto;
    }

    private static async Task<string?> EscolherParticipanteAsync(Window dono, IContexto contexto, string? atual)
    {
        if (contexto.App is not { } app || contexto.EmpresaId is not { } empresa || contexto.Sessao is not { } sessao) return null;
        var lista = (await app.Participantes.ListarAsync(empresa, sessao.Id))
            .Where(p => p.Ativo)
            .Select(p => new ItemPesquisa(p.Codigo, $"{p.Codigo}  –  {p.Nome}" + (string.IsNullOrWhiteSpace(p.CpfCnpj) ? "" : $"  ({p.CpfCnpj})")))
            .Cast<object>()
            .ToList();
        var sel = lista.FirstOrDefault(x => ((ItemPesquisa)x).Valor.Equals(atual?.Trim()));
        return await EscolherItemAsync(dono, "Pesquisar clientes e fornecedores (F5)", lista, sel) is ItemPesquisa r ? (string)r.Valor : null;
    }

    private static async Task<string?> EscolherCentroCustoAsync(Window dono, IContexto contexto, string? atual)
    {
        if (contexto.App is not { } app || contexto.EmpresaId is not { } empresa || contexto.Sessao is not { } sessao) return null;
        var lista = (await app.PlanoContas.ListarCentrosAsync(empresa, sessao.Id))
            .Where(c => c.Ativo && c.Analitico)
            .OrderBy(c => c.Codigo, StringComparer.Ordinal)
            .Select(c => new ItemPesquisa(c.Codigo, $"{c.Codigo}  –  {c.Descricao}"))
            .Cast<object>()
            .ToList();
        var sel = lista.FirstOrDefault(x => ((ItemPesquisa)x).Valor.Equals(atual?.Trim()));
        return await EscolherItemAsync(dono, "Pesquisar centros de custo (F5)", lista, sel) is ItemPesquisa r ? (string)r.Valor : null;
    }

    /// <summary>Janela genérica de pesquisa com filtro instantâneo por qualquer parte do texto.</summary>
    public static async Task<object?> EscolherItemAsync(Window dono, string titulo, IReadOnlyList<object> itens, object? atual = null)
    {
        object? escolha = null;
        var filtro = new TextBox { Watermark = "Digite para filtrar os registros... (Enter seleciona, Esc fecha)", Text = "" };
        var lista = new ListBox { FontSize = 12.5, Height = 340 };

        void Atualizar()
        {
            var f = (filtro.Text ?? "").Trim();
            var filtrados = f.Length == 0
                ? itens
                : itens.Where(i => (i.ToString() ?? "").Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
            lista.ItemsSource = filtrados;
            if (filtrados.Count > 0)
                lista.SelectedItem = (atual is not null && filtrados.Contains(atual)) ? atual : filtrados[0];
        }

        filtro.TextChanged += (_, _) => Atualizar();
        Atualizar();

        var selecionar = new Button { Content = "Selecionar", MinWidth = 110 };
        selecionar.Classes.Add("accent");
        var cancelar = new Button { Content = "Cancelar", MinWidth = 90 };

        var janela = new Window
        {
            Title = titulo,
            Width = 620, SizeToContent = SizeToContent.Height, CanResize = true, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = dono.Icon,
            Content = new Border
            {
                Padding = new Thickness(14), Background = Brushes.White,
                Child = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        filtro,
                        lista,
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { selecionar, cancelar } },
                    },
                },
            },
        };

        void Confirmar()
        {
            if (lista.SelectedItem is null) return;
            escolha = lista.SelectedItem;
            janela.Close();
        }

        selecionar.Click += (_, _) => Confirmar();
        lista.DoubleTapped += (_, _) => Confirmar();
        cancelar.Click += (_, _) => janela.Close();
        janela.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { janela.Close(); e.Handled = true; }
            else if (e.Key == Key.Enter) { Confirmar(); e.Handled = true; }
            else if (e.Key == Key.Down && filtro.IsFocused && lista.ItemCount > 0)
            {
                lista.Focus();
                e.Handled = true;
            }
        };
        janela.Opened += (_, _) => filtro.Focus();
        await janela.ShowDialog(dono);
        return escolha;
    }

    private static IContexto? ObterContexto(Control origem, Window? dono)
    {
        for (Visual? v = origem; v is not null; v = v.GetVisualParent())
        {
            if (v is StyledElement se)
            {
                if (se.DataContext is IContexto ctx) return ctx;
                if (se.DataContext is ModuloViewModel mvm) return mvm.ContextoInterno;
            }
        }
        if (dono?.DataContext is IContexto dctx) return dctx;
        if (dono?.Owner is Window pai && pai.DataContext is IContexto pctx) return pctx;
        return null;
    }
}
