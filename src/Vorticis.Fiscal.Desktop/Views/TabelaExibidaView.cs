using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Vorticis.Application.Relatorios;
using Vorticis.Fiscal.Desktop.ViewModels;

namespace Vorticis.Fiscal.Desktop.Views;

/// <summary>Grade montada em código para uma <see cref="TabelaExibida"/> (as colunas dependem do relatório): título, linhas e rodapé.</summary>
public sealed class TabelaExibidaView : UserControl
{
    public TabelaExibidaView() => DataContextChanged += (_, _) => Montar();

    private void Montar()
    {
        if (DataContext is not TabelaExibida t) { Content = null; return; }

        // Separa a linha final de totalizador (Destaque = true na última linha) para mantê-la sempre fixa no rodapé.
        var temTotalFixo = t.Linhas.Count > 1 && t.Destaques.Count == t.Linhas.Count && t.Destaques[^1];
        var linhasDados = temTotalFixo ? t.Linhas.Take(t.Linhas.Count - 1).ToList() : t.Linhas;
        var linhaTotal = temTotalFixo ? new[] { t.Linhas[^1] } : null;

        var grade = new DataGrid
        {
            ItemsSource = linhasDados, AutoGenerateColumns = false, IsReadOnly = true, CanUserSortColumns = false,
            Height = Math.Min(420, 36 + 26 * Math.Max(1, linhasDados.Count)),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        DataGrid? gradeTotal = null;
        if (linhaTotal is not null)
        {
            gradeTotal = new DataGrid
            {
                ItemsSource = linhaTotal, AutoGenerateColumns = false, IsReadOnly = true, CanUserSortColumns = false,
                HeadersVisibility = DataGridHeadersVisibility.None,
                Height = 32,
                Background = new SolidColorBrush(Color.Parse("#EEF2F7")),
                BorderBrush = new SolidColorBrush(Color.Parse("#CBD5E1")),
                BorderThickness = new Avalonia.Thickness(1, 1, 1, 1),
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            };
            gradeTotal.LoadingRow += (_, e) => e.Row.FontWeight = FontWeight.Bold;
        }

        for (var i = 0; i < t.Colunas.Count; i++)
        {
            var c = t.Colunas[i];
            var numerico = c.Tipo is TipoColuna.Valor or TipoColuna.Inteiro;
            var largura = c.LarguraCm > 0
                ? new DataGridLength(Math.Max(60, c.LarguraCm * 38))
                : numerico ? new DataGridLength(110)
                : c.Tipo == TipoColuna.Data ? new DataGridLength(95)
                : new DataGridLength(1, DataGridLengthUnitType.Star);

            var coluna = new DataGridTextColumn
            {
                Header = c.Titulo, Binding = new Binding($"[{i}]"), IsReadOnly = true,
                Width = largura, MinWidth = 50,
            };
            GradesFiscais.AjustarColuna(coluna, numerico, grade.FontSize);
            grade.Columns.Add(coluna);

            if (gradeTotal is not null)
            {
                var colTotal = new DataGridTextColumn
                {
                    Header = c.Titulo, Binding = new Binding($"[{i}]"), IsReadOnly = true,
                    Width = coluna.Width, MinWidth = coluna.MinWidth,
                };
                if (numerico && !colTotal.CellStyleClasses.Contains("num")) colTotal.CellStyleClasses.Add("num");
                gradeTotal.Columns.Add(colTotal);
            }
        }

        // Mantém subtotais intermediários em negrito.
        grade.LoadingRow += (_, e) =>
        {
            var i = e.Row.Index;
            e.Row.FontWeight = i >= 0 && i < t.Destaques.Count && t.Destaques[i] ? FontWeight.Bold : FontWeight.Normal;
        };

        // Sincroniza redimensionamento/reordenação de colunas com o rodapé fixo de totalizadores (sem loop de layout).
        if (gradeTotal is not null)
        {
            var ultimasLarguras = new double[t.Colunas.Count];
            grade.LayoutUpdated += (_, _) =>
            {
                if (grade.Columns.Count != gradeTotal.Columns.Count) return;
                for (var i = 0; i < grade.Columns.Count; i++)
                {
                    var w = Math.Round(grade.Columns[i].ActualWidth);
                    if (w > 0 && Math.Abs(ultimasLarguras[i] - w) > 1.0)
                    {
                        ultimasLarguras[i] = w;
                        gradeTotal.Columns[i].Width = new DataGridLength(w);
                    }
                    if (gradeTotal.Columns[i].DisplayIndex != grade.Columns[i].DisplayIndex)
                        gradeTotal.Columns[i].DisplayIndex = grade.Columns[i].DisplayIndex;
                }
            };
        }

        var painel = new StackPanel { Spacing = 3, Margin = new Avalonia.Thickness(0, 0, 0, 10) };
        painel.Children.Add(new TextBlock { Text = t.Titulo, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#1F3A5F")) });
        painel.Children.Add(grade);
        if (gradeTotal is not null) painel.Children.Add(gradeTotal);
        if (!string.IsNullOrWhiteSpace(t.Rodape))
            painel.Children.Add(new TextBlock { Text = t.Rodape, FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Left });
        Content = painel;
    }
}
