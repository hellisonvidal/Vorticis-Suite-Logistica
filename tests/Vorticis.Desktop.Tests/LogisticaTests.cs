using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Vorticis.Application.Cadastros;
using Vorticis.Desktop.Comum.Ajuda;
using Vorticis.Desktop.Comum.Modulos;
using Vorticis.Domain.Seguranca;
using Vorticis.Logistica.Desktop;
using FT = Vorticis.Frota.Desktop.ViewModels.FrotaTelas;

namespace Vorticis.Desktop.Tests;

/// <summary>Vorticis Suite Logística: sete módulos na mesma janela (Frotas, Transporte, Faturamento, Compras, Financeiro, Gestão e Contabilidade), sem a Folha.</summary>
public class LogisticaTests(SessaoHeadless headless, Vorticis.Infra.Tests.BancoDeTeste db) : IClassFixture<Vorticis.Infra.Tests.BancoDeTeste>
{
    private static readonly IReadOnlyList<string> TabelasTmsTitulos = Vorticis.Frota.TabelasTms.Titulos;
    private static IEnumerable<ItemMenu> Folhas(IEnumerable<ItemMenu> itens) => itens.SelectMany(i => i.Filhos is null ? [i] : Folhas(i.Filhos));

    private static async Task<T> ForaDaSessao<T>(Task<T> tarefa)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = tarefa.ContinueWith(t => { if (t.IsFaulted) tcs.SetException(t.Exception!.InnerExceptions); else tcs.SetResult(t.Result); }, TaskScheduler.Default);
        return await tcs.Task;
    }

    private static MainViewModel Modulo<T>() where T : ModuloLogistica, new() => new(new T());
    private static string Sem(ItemMenu m) => m.Titulo.Replace("_", "");
    private static IReadOnlyList<string> Chaves(MainViewModelBase vm) => [.. Folhas(vm.Menus).Where(i => i.Chave is not null).Select(i => i.Chave!)];

    [Fact]
    public void Sete_modulos_com_as_funcoes_reorganizadas()
    {
        var todos = ModuloLogistica.Todos().Select(m => new MainViewModel(m)).ToList();
        Assert.Equal(["Frotas", "Transporte", "Faturamento", "Compras", "Financeiro", "Gestão", "Contabilidade", "Configurações"], todos.Select(m => m.Modulo.NomeCurto));
        foreach (var vm in todos)
        {
            // menus do casco em volta dos do módulo (sem menu Configurações repetido na barra); toda função habilitada abre uma tela conhecida; Folha fora
            if (vm.Modulo.MenuCadastrosNaBarra)
                Assert.Equal("_Cadastros", vm.Menus[0].Titulo);
            else
                Assert.DoesNotContain(vm.Menus, m => m.Titulo == "_Cadastros");
            Assert.Equal("_Ajuda", vm.Menus[^1].Titulo);
            Assert.DoesNotContain(vm.Menus, m => m.Titulo == "Con_figurações");
            Assert.Equal("_Relatórios", vm.Menus[^2].Titulo);
            Assert.Contains(vm.Menus[^1].Filhos!, i => i.Chave == TelasComuns.Atualizacao);
            Assert.Contains(vm.Menus[^1].Filhos!, i => i.Chave == TelasComuns.Sair);
            var itens = Folhas(vm.Menus).Where(i => !i.EhSeparador).ToList();
            Assert.All(itens.Where(i => i.Habilitado && i.Chave is not null && i.Chave != TelasComuns.Sair), i => Assert.True(vm.ConheceTela(i.Chave!), $"{vm.Modulo.NomeCurto}: {i.Titulo}"));
            Assert.DoesNotContain(vm.ChavesDeTelas, c => c.StartsWith("folha.") || c.StartsWith("VorticisFolha:"));
            Assert.False(vm.Modulo.UsaCalendarioObrigacoes);
            if (vm.Modulo.MenuCadastrosNaBarra)
                Assert.DoesNotContain(vm.Menus[0].Filhos!, i => i.Chave == TelasComuns.Contabilidade);   // contadores só no cadastro da transportadora
            Assert.Equal(vm.Atalhos.Count, vm.Atalhos.Select(a => a.Gesto).Distinct().Count());
            Assert.All(vm.Atalhos.Where(a => a.Chave is not null), a => Assert.Contains(a.Chave!, Chaves(vm).Append(TelasComuns.ManualContextual)));
        }
        static string[] Menus(MainViewModel vm) => [.. vm.Menus.Skip(vm.Modulo.MenuCadastrosNaBarra ? 1 : 0).SkipLast(1).Select(Sem)];
        Assert.Equal(["Operação", "Manutenção", "Monitores", "Integrações", "Relatórios"], Menus(todos[0]));
        Assert.Equal(["Operação", "Coletas", "Integrações", "Relatórios"], Menus(todos[1]));
        Assert.Equal(["Agenda de coletas", "Ordens de coleta"], todos[1].Menus.Single(m => Sem(m) == "Coletas").Filhos!.Select(i => i.Titulo));
        Assert.Equal((new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 3)),
                     Vorticis.Frota.Desktop.ViewModels.AgendaColetasViewModel.CalcularIntervalo(new DateOnly(2026, 12, 30), semana: true));
        Assert.Equal((new DateOnly(2026, 12, 30), new DateOnly(2026, 12, 30)),
                     Vorticis.Frota.Desktop.ViewModels.AgendaColetasViewModel.CalcularIntervalo(new DateOnly(2026, 12, 30), semana: false));
        Assert.Equal(["Faturamento", "Integrações", "Relatórios"], Menus(todos[2]));
        Assert.Equal(["Compras", "Utilitários", "Financeiro", "Integrações", "Relatórios"], Menus(todos[3]));
        Assert.Equal(["Contas", "Imobilizado", "Monitores", "Integrações", "Relatórios"], Menus(todos[4]));
        Assert.Equal(["Painel", "Integrações", "Relatórios"], Menus(todos[5]));
        Assert.Contains("Lançamentos", Menus(todos[6]));
        Assert.Contains("Integrações", Menus(todos[6]));
        Assert.All(todos.Take(7), vm =>
        {
            var integ = vm.Menus.Single(m => Sem(m) == "Integrações");
            Assert.Contains(integ.Filhos!, i => i.Chave == LayoutsImportacaoViewModel.ChaveTela);
            var layoutVm = Assert.IsType<LayoutsImportacaoViewModel>(vm.ViewModelDaTela(LayoutsImportacaoViewModel.ChaveTela));
            Assert.Equal(vm.Modulo.NomeCurto, layoutVm.ModuloSelecionado);
            Assert.NotEmpty(layoutVm.DestinosDoModulo);
            Assert.NotEmpty(layoutVm.Colunas);
        });
        Assert.Equal(["Frotas", "Transporte", "Faturamento", "Compras", "Financeiro", "Gestão", "Contabilidade", "Sistema", "Relatórios"], Menus(todos[7]));
        Assert.DoesNotContain(todos[7].Menus, m => Sem(m) == "Integrações");
        Assert.Contains(todos[7].Menus.Single(m => Sem(m) == "Contabilidade").Filhos!, i => i.Chave == AmarracaoContabilViewModel.ChaveTela);
        Assert.IsType<AmarracaoContabilViewModel>(todos[7].ViewModelDaTela(AmarracaoContabilViewModel.ChaveTela));
        Assert.Contains(todos[7].Menus.Single(m => Sem(m) == "Relatórios").Filhos!, i => i.Chave == RelatoriosCustomizadosViewModel.ChaveTela);
        Assert.Empty(todos[7].Modulo.ItensCadastros);   // cadastros ficam dentro dos módulos operacionais
        // motor hierárquico de amarração contábil (exceção > regra específica > padrão + cadastro > pendência)
        var regrasAmarr = new[]
        {
            new Vorticis.Application.Contabil.RegraAmarracaoContabil(1, "Compras", "compra_nota", null, "1.1.04.001", "2.1.01.001", "NF {DOCUMENTO} - {PARTICIPANTE}", false, "LOTE", 100, true),
            new Vorticis.Application.Contabil.RegraAmarracaoContabil(2, "Compras", "compra_nota", "1556", "3.2.01.010", "2.1.01.001", "Uso/Consumo {DOCUMENTO}", false, "ONLINE", 50, true),
        };
        var rEsp = Vorticis.Application.Contabil.MotorAmarracaoContabil.Resolver(regrasAmarr, "Compras", "compra_nota", filtro: "1556", documento: "900");
        Assert.True(rEsp.Sucesso);
        Assert.Equal(("3.2.01.010", "2.1.01.001", "ONLINE", "Uso/Consumo 900"), (rEsp.Valor.ContaDebito, rEsp.Valor.ContaCredito, rEsp.Valor.ModoIntegracao, rEsp.Valor.Historico));
        var rPad = Vorticis.Application.Contabil.MotorAmarracaoContabil.Resolver(regrasAmarr, "Compras", "compra_nota", filtro: "1102", contaCadastroVinculado: "2.1.01.099", substituirCreditoPeloCadastro: true, documento: "901", participante: "Alpha");
        Assert.True(rPad.Sucesso);
        Assert.Equal(("1.1.04.001", "2.1.01.099", "NF 901 - Alpha"), (rPad.Valor.ContaDebito, rPad.Valor.ContaCredito, rPad.Valor.Historico));
        var rExc = Vorticis.Application.Contabil.MotorAmarracaoContabil.Resolver(regrasAmarr, "Compras", "compra_nota", contaDebitoDocumento: "1.2.03.001", contaCreditoDocumento: "2.1.01.002");
        Assert.True(rExc.Sucesso);
        Assert.Equal(("1.2.03.001", "2.1.01.002"), (rExc.Valor.ContaDebito, rExc.Valor.ContaCredito));
        var rPend = Vorticis.Application.Contabil.MotorAmarracaoContabil.Resolver(regrasAmarr, "Frotas", "frota_abastecimento");
        Assert.False(rPend.Sucesso);
        Assert.Contains("Pendente de amarração contábil", rPend.Erros[0]);
        // exportação do layout customizado (.xlsx e .csv) e releitura com mapeamento pelas colunas renomeadas
        var vmFrotas = Assert.IsType<LayoutsImportacaoViewModel>(todos[0].ViewModelDaTela(LayoutsImportacaoViewModel.ChaveTela));
        vmFrotas.Colunas[0].NomeColunaPlanilha = "PLACA_CUSTOM";
        var titulos = vmFrotas.Colunas.Where(c => c.Incluir).Select(c => c.NomeColunaPlanilha).ToList();
        var exemplos = vmFrotas.Colunas.Where(c => c.Incluir).Select(c => c.ValorExemplo).ToList();
        var xlsx = LayoutsImportacaoViewModel.GerarExcel(titulos, exemplos, incluirExemplo: true);
        var lidaXlsx = Vorticis.Infra.Importacao.LeitorPlanilha.Ler(xlsx, ".xlsx");
        Assert.True(lidaXlsx.Sucesso);
        var mapa = vmFrotas.ConstruirMapaParaTabela(lidaXlsx.Valor!);
        Assert.Equal("PLACA_CUSTOM", mapa[vmFrotas.Colunas[0].Chave]);
        var csv = LayoutsImportacaoViewModel.GerarCsv(titulos, exemplos, ";", incluirExemplo: true);
        Assert.True(Vorticis.Infra.Importacao.LeitorPlanilha.Ler(csv, ".csv").Sucesso);
        // a Manutenção virou menu do Frotas, com as ordens, a autorização e os cadastros de planos e de peças
        Assert.Equal(["Ordens de serviço", "Autorização de serviços", "-", "Planos de manutenção", "Peças e serviços"],
                     todos[0].Menus.Single(m => Sem(m) == "Manutenção").Filhos!.Select(i => i.Titulo));
        Assert.Equal(["Monitor de multas de trânsito"], todos[0].Menus.Single(m => Sem(m) == "Monitores").Filhos!.Select(f => f.Titulo));
        Assert.NotNull(todos[0].ImportacaoDaTela(FT.Multas));                // as multas também vêm de planilha
        // o módulo Faturamento tem todo o faturamento (CT-e, MDF-e, faturas, pedidos, NF-e e NFS-e, sem itens em breve)
        Assert.Equal(["Conhecimentos de transporte (CT-e)", "Manifestos de carga (MDF-e)", "-", "Faturas de frete", "-",
                      "Pedidos de venda", "Notas fiscais de saída", "Emissão de NF-e (SEFAZ)",
                      "NFS-e – Notas fiscais de serviço", "Emissão de NFS-e (Emissor Nacional)"],
                     todos[2].Menus.Single(m => Sem(m) == "Faturamento").Filhos!.Select(i => i.Titulo));
        // os parâmetros de emissão e a atualização ficam centralizados no módulo Configurações (por módulo + Sistema)
        Assert.Contains(todos[7].Menus.Single(m => Sem(m) == "Faturamento").Filhos!, i => i.Chave == TelasComuns.EmissaoFiscal);
        Assert.Contains(todos[7].Menus.Single(m => Sem(m) == "Transporte").Filhos!, i => i.Chave == TelasComuns.EmissaoFiscal);
        Assert.Contains(todos[7].Menus.Single(m => Sem(m) == "Sistema").Filhos!, i => i.Chave == TelasComuns.Atualizacao);
        Assert.All(todos, vm => Assert.IsType<ParametrosEmissaoLogisticaViewModel>(vm.ViewModelDaTela(TelasComuns.EmissaoFiscal)));
        // Compras: compras, estoque, utilitários (manutenção + conferência contábil), contas a pagar (sem baixas) e relatórios de compras/tributos
        Assert.Equal(["Pedidos de compra", "Notas fiscais de entrada", "Importação de XML", "-", "_Estoque"],
                     todos[3].Menus.Single(m => Sem(m) == "Compras").Filhos!.Select(i => i.Titulo));
        Assert.Equal(["Manutenção de documentos", "Conferência e contabilização de documentos"],
                     todos[3].Menus.Single(m => Sem(m) == "Utilitários").Filhos!.Select(i => i.Titulo));
        Assert.Equal(["Contas a pagar"], todos[3].Menus.Single(m => Sem(m) == "Financeiro").Filhos!.Select(i => i.Titulo));
        var cpCompras = Assert.IsType<Fiscal.Desktop.ViewModels.ContasPagarViewModel>(todos[3].ViewModelDaTela(Fiscal.Desktop.ViewModels.Telas.ContasPagar));
        Assert.False(cpCompras.PermiteNovaDuplicata);
        Assert.False(cpCompras.PermiteBaixa);
        var relCompras = Folhas(todos[3].Menus.Single(m => Sem(m) == "Relatórios").Filhos!).Select(i => i.Titulo).ToList();
        Assert.DoesNotContain("Relatório de pagamentos", relCompras);
        Assert.Contains("Livro de Registro de Entradas", relCompras);
        Assert.Contains("Livro de Apuração do ICMS", relCompras);
        Assert.Contains("Resumo por CFOP", relCompras);
        Assert.Equal(["Contas a receber", "-", "Consórcios", "Financiamentos", "-", "Conciliação bancária"],
                     todos[4].Menus.Single(m => m.Titulo == "_Contas").Filhos!.Select(f => f.Titulo));
        Assert.Equal(["Bens financiados e consorciados", "-", "Cadastro de bens", "Cálculo e lançamento da depreciação"],
                     todos[4].Menus.Single(m => m.Titulo == "_Imobilizado").Filhos!.Select(f => f.Titulo));
        // nenhum módulo operacional traz menu Contabilidade na barra: as funções contábeis ficam na aba Contabilidade de Cadastros › Parâmetros
        Assert.All(todos.Take(7), vm => Assert.DoesNotContain(vm.Menus, m => Sem(m) == "Contabilidade"));
        Assert.All(todos.Take(5), vm =>
        {
            var par = Assert.IsType<ParametrosAbasViewModel>(vm.ViewModelDaTela(TelasComuns.Parametros));
            var abaContab = Assert.Single(par.Abas, a => a.Titulo == "Contabilidade");
            var contabVm = Assert.IsType<ParametrosContabilidadeModuloViewModel>(abaContab.Conteudo);
            Assert.Contains(contabVm.FuncoesContabeis, f => f.ChaveTela == ViewModels.Telas.PlanoContas);
            Assert.Contains(contabVm.FuncoesContabeis, f => f.ChaveTela == TelasComuns.ContabilizacaoLote);
        });
        var contabFat = Assert.IsType<ParametrosContabilidadeModuloViewModel>(
            Assert.IsType<ParametrosAbasViewModel>(todos[2].ViewModelDaTela(TelasComuns.Parametros)).Abas.Single(a => a.Titulo == "Contabilidade").Conteudo);
        Assert.Contains(contabFat.FuncoesContabeis, f => f.ChaveTela == Fiscal.Desktop.ViewModels.Telas.RegrasContabilizacao);
        Assert.Contains(contabFat.FuncoesContabeis, f => f.ChaveTela == Fiscal.Desktop.ViewModels.Telas.ContabilizarNotas);
        // BI no Financeiro; na Gestão, Painel traz Dashboards com gráficos e Relatórios organiza por tipo em submenus
        var biFinanceiro = todos[4].Menus[^2].Filhos!.Single(m => Sem(m) == "BI – indicadores").Filhos!;
        Assert.Equal(Fiscal.Desktop.GraficosFiscais.Bi.Select(g => g.Titulo), biFinanceiro.Select(i => i.Titulo));
        var painelGestao = todos[5].Menus.Single(m => Sem(m) == "Painel").Filhos!;
        Assert.Contains(painelGestao, i => Sem(i) == "Dashboard de rentabilidade (BI)");
        Assert.Contains(painelGestao, i => Sem(i) == "Dashboards de BI (gráficos)");
        Assert.Contains(painelGestao, i => Sem(i) == "Dashboards gráficos por área");
        var relGestao = todos[5].Menus[^2].Filhos!;
        Assert.Equal(["Relatórios por módulo", "Gráficos", "BI – indicadores"], relGestao.Select(Sem));
        Assert.Equal(["Frotas", "Manutenção", "Transporte", "Faturamento", "Compras", "Financeiro", "Contabilidade"],
                     relGestao.Single(m => Sem(m) == "Relatórios por módulo").Filhos!.Select(Sem));
        Assert.Contains(relGestao.Single(m => Sem(m) == "Gráficos").Filhos!, i => i.Titulo == "Gráficos – Frota");
        Assert.Contains(Folhas(todos[5].Menus), i => i.Chave == ViewModels.Telas.Dre);

        // cada função de trabalho num módulo só (a Gestão repete os relatórios; o menu Contabilidade e os cadastros fiscais se repetem de propósito)
        void Em(int modulo, params string[] chaves) => Assert.All(chaves, c => Assert.Contains(c, Chaves(todos[modulo])));
        Em(0, FT.Abastecimentos, FT.Viagens, FT.Diarias, FT.Pedagio, FT.Veiculos, FT.Motoristas, FT.Painel, FT.Planos, FT.Itens, FT.Ordens, FT.Autorizacao,
           FT.RelHistoricoManutencao, FT.Multas);
        Em(1, FT.Cotacoes, FT.AgendaColetas, FT.Coletas, FT.Entregas, FT.TabelasFrete, FT.Rotas, FT.Ciot, FT.Roteirizador);
        Em(2, FT.Ctes, FT.Manifestos, FT.Faturas, Erp.Desktop.ViewModels.ErpTelas.PedidosVenda, Fiscal.Desktop.ViewModels.Telas.NotaSaida,
           Fiscal.Desktop.ViewModels.Telas.EmissaoNfe, Fiscal.Desktop.ViewModels.Telas.Nfse, Fiscal.Desktop.ViewModels.Telas.EmissaoNfse);
        Em(3, Erp.Desktop.ViewModels.ErpTelas.PedidosCompra, Fiscal.Desktop.ViewModels.Telas.NotaEntrada, Erp.Desktop.ViewModels.ErpTelas.Estoque,
           Fiscal.Desktop.ViewModels.Telas.ContasPagar, Fiscal.Desktop.ViewModels.Telas.Produtos, Fiscal.Desktop.ViewModels.Telas.RegrasFiscais,
           ConferenciaContabilComprasViewModel.ChaveTela);
        Em(4, Fiscal.Desktop.ViewModels.Telas.ContasReceber, Fiscal.Desktop.ViewModels.Telas.ConciliacaoDuplicatas,
           TelasComuns.ContasBancarias, FT.Financiamentos, FT.Consorcios, FT.BensContratos, ViewModels.Telas.Bens);
        Em(5, Erp.Desktop.ViewModels.ErpTelas.Painel, FT.Painel, CentralOperacionalViewModel.ChaveTela);
        Em(6, ViewModels.Telas.Lancamento, ViewModels.Telas.Balancete, ViewModels.Telas.Filiais, ViewModels.Telas.RelatorioGrupo);
        Assert.DoesNotContain(FT.Rotas, Chaves(todos[0]));
        Assert.DoesNotContain(Erp.Desktop.ViewModels.ErpTelas.Estoque, Chaves(todos[5]));
        Assert.DoesNotContain(Erp.Desktop.ViewModels.ErpTelas.PedidosCompra, Chaves(todos[5]));
        static IEnumerable<ItemMenu> Trabalho(MainViewModel vm) => Folhas([.. vm.Modulo.ItensCadastros, .. vm.Modulo.Menus.Where(m => Sem(m) is not ("Contabilidade" or "Relatórios"))]);
        var doModulo = todos.Where(vm => vm.Modulo.NomeCurto is not ("Gestão" or "Contabilidade" or "Configurações"))
                            .SelectMany(vm => Trabalho(vm).Where(x => x.Chave is { } c && c is not (TelasComuns.FormasPagamento or Fiscal.Desktop.ViewModels.Telas.Produtos
                                                                                                    or Fiscal.Desktop.ViewModels.Telas.RegrasFiscais or LayoutsImportacaoViewModel.ChaveTela))
                                                          .Select(x => (Modulo: vm.Modulo.NomeCurto, Chave: x.Chave!)).Distinct()).ToList();
        Assert.Empty(doModulo.GroupBy(x => x.Chave).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => x.Modulo))}"));
        // a NFS-e e a NF-e têm tanto a digitação/consulta quanto a emissão direta
        var nfse = new Fiscal.Desktop.ViewModels.NfseViewModel(todos[2]);
        Assert.Equal((Vorticis.Fiscal.Documentos.ModeloDocumento.NFSe, false, "NFS-e – Notas fiscais de serviço"), (nfse.ModeloFixo, nfse.EscolheModelo, nfse.Titulo));
        // importação de planilha dentro de cada cadastro (botão na janela do cadastro); não há mais o submenu em Cadastros
        Assert.All(todos.Where(v => v.Modulo.MenuCadastrosNaBarra), vm => Assert.DoesNotContain(vm.Menus[0].Filhos!, i => i.Titulo.Contains("planilha")));
        string[] Importaveis(MainViewModel vm) => vm.Modulo.MenuCadastrosNaBarra
            ? [.. Folhas(vm.Menus[0].Filhos!).Where(i => vm.ImportacaoDaTela(i.Chave) is not null).Select(i => i.Titulo)]
            : [];
        Assert.Equal(["Clientes", "Fornecedores", "Veículos", "Motoristas", "Frotas"], Importaveis(todos[0]));
        Assert.Equal(["Clientes", "Fornecedores", "Tabelas de frete", "Rotas"], Importaveis(todos[1]));
        Assert.Equal(["Clientes", "Fornecedores", "Produtos e serviços", "Regras fiscais"], Importaveis(todos[3]));
        Assert.Contains("Centros de custo", Importaveis(todos[6]));
        Assert.All(todos.SelectMany(vm => Importaveis(vm).Select(t => (vm, t))), x => Assert.True(x.vm.ConheceTela(x.vm.ImportacaoDaTela(
            Folhas(x.vm.Menus[0].Filhos!).First(i => i.Titulo == x.t).Chave)!.Tela)));
    }

    [Fact]
    public void Estrutura_dos_menus_sem_separadores_sobrando_submenus_vazios_ou_itens_repetidos()
    {
        foreach (var vm in ModuloLogistica.Todos().Select(m => new MainViewModel(m)))
        {
            void Conferir(IReadOnlyList<ItemMenu> itens, string onde)
            {
                Assert.True(itens.Count > 0, $"{vm.Modulo.NomeCurto}: submenu vazio em {onde}");
                Assert.False(itens[0].EhSeparador, $"{vm.Modulo.NomeCurto}: separador no começo de {onde}");
                Assert.False(itens[^1].EhSeparador, $"{vm.Modulo.NomeCurto}: separador no fim de {onde}");
                for (var i = 1; i < itens.Count; i++)
                    Assert.False(itens[i].EhSeparador && itens[i - 1].EhSeparador, $"{vm.Modulo.NomeCurto}: dois separadores seguidos em {onde}");
                var chaves = itens.Where(i => i.Chave is not null).Select(i => i.Chave!).ToList();
                Assert.True(chaves.Count == chaves.Distinct().Count(), $"{vm.Modulo.NomeCurto}: item repetido em {onde}");
                Assert.True(itens.Where(i => !i.EhSeparador).Select(i => Sem(i)).Distinct().Count() == itens.Count(i => !i.EhSeparador), $"{vm.Modulo.NomeCurto}: título repetido em {onde}");
                foreach (var f in itens.Where(i => i.Filhos is not null)) Conferir(f.Filhos!, onde + " › " + Sem(f));
            }
            Conferir(vm.Menus, "menu");
        }
    }

    [Fact]
    public void Transportadora_e_cadastrada_em_todos_os_modulos_reunidos_e_o_manual_mostra_as_areas_deles()
    {
        foreach (IModuloDesktop m in ModuloLogistica.Todos())
        {
            Assert.Equal(ModulosEmpresa.Frota, m.ModuloEmpresa);
            Assert.Equal(ModulosEmpresa.Frota | ModulosEmpresa.Contabil | ModulosEmpresa.Fiscal | ModulosEmpresa.Erp, m.ModulosAoCadastrar);
            Assert.Equal("Transportadora", m.RotuloEmpresaAtiva);
            Assert.NotNull(m.Icone);
            Assert.StartsWith("VorticisLogistica.", m.NomeExecutavel);
        }
        var areas = ((IModuloDesktop)new ModuloContabilidade()).AreasDoManual;
        Assert.Contains("Contábil", areas);
        Assert.DoesNotContain("Folha", areas);
        Assert.Contains(ManualUsuario.Visiveis(areas, false), a => a.Nome == "03-contabil.md");
        Assert.NotNull(ManualUsuario.TopicoDaTela("VorticisContabil:" + TelasComuns.Parametros));   // F1 nos parâmetros de cada área
    }

    [Fact]
    public async Task Telas_de_todas_as_areas_abrem_no_programa_unico()
    {
        var ok = await ForaDaSessao(headless.Sessao.Dispatch(() =>
        {
            HospedeiroSuite.IncluirTelas(Avalonia.Application.Current!, ModuloLogistica.Apps());
            var vm = Modulo<ModuloFrotaLogistica>();
            var janela = new Window { Width = 1400, Height = 860 };
            object[] telas =
            [
                new Frota.Desktop.ViewModels.OrdensViewModel(vm), new Frota.Desktop.ViewModels.VeiculosViewModel(vm),
                new Fiscal.Desktop.ViewModels.ContasPagarViewModel(vm), new ViewModels.BalanceteViewModel(vm),
                vm.ImportacaoCadastros,
                new ViewModels.FiliaisViewModel(vm), new ViewModels.RelatorioGrupoViewModel(vm),
            ];
            foreach (var t in telas)
            {
                var view = Avalonia.Application.Current!.DataTemplates.First(d => d.Match(t)).Build(t)!;
                view.DataContext = t;
                janela.Content = view;
                if (!janela.IsVisible) janela.Show();
                Dispatcher.UIThread.RunJobs();
                Assert.NotNull(janela.CaptureRenderedFrame());
            }
            return Task.FromResult(true);
        }, TestContext.Current.CancellationToken));
        Assert.True(ok);
    }

    [Fact]
    public async Task Com_a_transportadora_escolhida_todas_as_telas_do_menu_abrem()
    {
        Vorticis.Infra.Tests.BancoDeTeste.ExigirBanco();
        var adm = await db.AdminAsync();
        await db.App.Perfis.ConcluirConfiguracaoInicialAsync(new SessaoUsuario(adm, "admin_teste", "Admin", true, false), TestContext.Current.CancellationToken);
        var empresa = await db.CriarEmpresaAsync("27183946000359");
        await db.EscalarAsync<int>("UPDATE core.empresa SET modulo_frota = TRUE, configuracao_inicial_concluida = TRUE WHERE id = @e RETURNING 1", ("e", empresa));
        var ct = TestContext.Current.CancellationToken;
        var ok = await ForaDaSessao(headless.Sessao.Dispatch(async () =>
        {
            HospedeiroSuite.IncluirTelas(Avalonia.Application.Current!, ModuloLogistica.Apps());
            var total = 0;
            foreach (var modulo in ModuloLogistica.Todos())
            {
            var vm = new MainViewModel(modulo);
            await vm.InicializarAsync(db.ConnectionString);
            var login = Assert.IsType<LoginViewModel>(vm.Conteudo);
            (login.Usuario, login.Senha) = ("admin_teste", "Senha1234");
            await login.EntrarCommand.ExecuteAsync(null);
            for (var i = 0; i < 200 && !vm.Logado; i++) { await Task.Delay(20, ct); Dispatcher.UIThread.RunJobs(); }
            Assert.True(vm.Logado);
            vm.EmpresaSelecionada = vm.EmpresasPermitidas.Single(e => e.Id == empresa);
            for (var i = 0; i < 50; i++) { await Task.Delay(20, ct); Dispatcher.UIThread.RunJobs(); }
            var chaves = Folhas(vm.Menus).Where(i => i.Habilitado && i.Chave is not null && i.Chave != TelasComuns.Sair).Select(i => i.Chave!).Distinct().ToList();
            total += chaves.Count;
            foreach (var chave in chaves)
            {
                Assert.True(vm.AbrirCommand.CanExecute(chave), $"{modulo.NomeCurto}: {chave}");
                vm.AbrirCommand.Execute(chave);
                for (var i = 0; i < 5; i++) { await Task.Delay(10, ct); Dispatcher.UIThread.RunJobs(); }
                Assert.NotNull(vm.Conteudo);
                Assert.True(vm.Confirmacao is null, $"{modulo.NomeCurto} › {chave}: {vm.Status}");     // nenhum erro inesperado ao abrir
            }
            await vm.DisposeAsync();
            }
            Assert.True(total > 100, $"{total} telas");
            return true;
        }, ct));
        Assert.True(ok);
    }

    [Fact]
    public void Instalador_proprio_com_um_programa_so()
    {
        var raiz = new DirectoryInfo(AppContext.BaseDirectory);
        while (raiz is not null && !File.Exists(Path.Combine(raiz.FullName, "instalador", "VorticisLogistica.iss"))) raiz = raiz.Parent;
        var iss = File.ReadAllText(Path.Combine(raiz!.FullName, "instalador", "VorticisLogistica.iss"));
        Assert.Contains("AppName=Vorticis Suite Logística", iss);
        Assert.Contains("OutputBaseFilename=Setup-VorticisSuiteLogistica-{#Versao}", iss);
        Assert.Contains(@"Source: ""..\publish\VorticisLogistica.exe""; DestDir: ""{app}""; Flags: ignoreversion", iss);
        Assert.Contains(@"Filename: ""{app}\VorticisLogistica.exe""; Description: ""{cm:LaunchProgram,Vorticis Suite Logística}""", iss);
        Assert.DoesNotContain("[Components]", iss);                         // nada para escolher: é um programa só
        Assert.DoesNotContain("VorticisFrota.exe", iss);
        Assert.Contains(@"Name: ""{autoprograms}\Vorticis Logística.lnk""", iss);   // atalho antigo removido ao atualizar
        Assert.Contains("AppId={{8C1F4A6D", iss);                           // produto próprio, não substitui o Vorticis
        foreach (var ico in new[] { "VorticisLogistica.ico", "VorticisLogisticaInstalador.ico" })
            Assert.True(File.Exists(Path.Combine(raiz.FullName, "instalador", "icone", ico)), ico);
        var ci = File.ReadAllText(Path.Combine(raiz.FullName, ".github", "workflows", "ci.yml"));
        Assert.Contains("dotnet publish src/Vorticis.Logistica.Desktop", ci);
        Assert.Contains("instalador/VorticisLogistica.iss", ci);
        Assert.Contains("-Programa VorticisLogistica.exe", ci);
        Assert.Contains("VorticisSuiteLogistica-portatil", ci);
    }

    [Fact]
    public async Task Parametros_de_emissao_em_Configuracoes_gravam_nfe_nfse_e_cte()
    {
        Vorticis.Infra.Tests.BancoDeTeste.ExigirBanco();
        var ct = TestContext.Current.CancellationToken;
        var adm = await db.AdminAsync();
        await db.App.Perfis.ConcluirConfiguracaoInicialAsync(new SessaoUsuario(adm, "admin_teste", "Admin", true, false), ct);
        var empresa = await db.CriarEmpresaAsync("55443322000105");
        await db.EscalarAsync<int>("UPDATE core.empresa SET modulo_frota = TRUE, modulo_fiscal = TRUE WHERE id = @e RETURNING 1", ("e", empresa));

        var ok = await ForaDaSessao(headless.Sessao.Dispatch(async () =>
        {
            var vm = new MainViewModel(new ModuloFaturamento());
            await vm.InicializarAsync(db.ConnectionString);
            var login = Assert.IsType<LoginViewModel>(vm.Conteudo);
            (login.Usuario, login.Senha) = ("admin_teste", "Senha1234");
            await login.EntrarCommand.ExecuteAsync(null);
            for (var i = 0; i < 200 && !vm.Logado; i++) { await Task.Delay(20, ct); Dispatcher.UIThread.RunJobs(); }
            Assert.True(vm.Logado);
            vm.EmpresaSelecionada = vm.EmpresasPermitidas.Single(e => e.Id == empresa);

            vm.AbrirCommand.Execute(TelasComuns.EmissaoFiscal);
            for (var i = 0; i < 20; i++) { await Task.Delay(10, ct); Dispatcher.UIThread.RunJobs(); }
            var tela = Assert.IsType<ParametrosEmissaoLogisticaViewModel>(vm.ViewModelDaTela(TelasComuns.EmissaoFiscal));
            await tela.CarregarAsync();

            Assert.Equal(["NF-e (SEFAZ – modelo 55)", "NFS-e (Emissor Nacional)", "CT-e e MDF-e (SEFAZ)"], tela.Grupos.Select(g => g.Titulo));
            var campos = tela.Grupos.SelectMany(g => g.Campos).ToDictionary(c => c.Chave);
            campos["nfe_serie"].Texto = "3";
            campos["nfe_proximo"].Texto = "25";
            campos["nfse_serie"].Texto = "4";
            campos["nfse_ctrib"].Texto = "160101";
            campos["cte_rntrc"].Texto = "87654321";

            await tela.SalvarCommand.ExecuteAsync(null);
            Assert.Empty(tela.Erros);
            await vm.DisposeAsync();
            return true;
        }, ct));
        Assert.True(ok);

        var fiscal = Vorticis.Fiscal.ServicosFiscais.De(db.App);
        var frota = Vorticis.Frota.ServicosFrota.De(db.App);
        var cfgNfe = (await fiscal.Nfe.ConfiguracaoAsync(empresa, adm, ct)).Valor;
        var cfgNfse = (await fiscal.Nfse.ConfiguracaoAsync(empresa, adm, ct)).Valor;
        Assert.Equal((3, 25L), (cfgNfe.Serie, cfgNfe.ProximoNumero));
        Assert.Equal((4, "160101"), (cfgNfse.Serie, cfgNfse.CodigoTribNacional));
        Assert.Equal("87654321", (await frota.ConfiguracaoSefazAsync(empresa, ct)).Rntrc);
    }

    [Fact]
    public async Task Agenda_de_coletas_renderiza_com_dados_de_exemplo()
    {
        var pasta = Environment.GetEnvironmentVariable("VORTICIS_SCREENSHOTS");
        var ok = await ForaDaSessao(headless.Sessao.Dispatch(() =>
        {
            HospedeiroSuite.IncluirTelas(Avalonia.Application.Current!, ModuloLogistica.Apps());
            var main = Modulo<ModuloTransporte>();
            var vm = new Vorticis.Frota.Desktop.ViewModels.AgendaColetasViewModel(main)
            {
                DataSelecionada = new DateTime(2026, 12, 30),
                PeriodoTexto = "Semana de 28/12/2026 a 03/01/2027",
                TotalColetas = 5,
                TotalAgendadas = 2,
                TotalEmColeta = 1,
                TotalColetadas = 2,
                TotalCanceladas = 0,
                PesoTotalTexto = "18.450,0 kg",
            };
            vm.FiltroMotoristas.Add(new Vorticis.Frota.Desktop.ViewModels.Opcao(null, "(todos)"));
            vm.FiltroMotorista = vm.FiltroMotoristas[0];
            vm.FiltroVeiculos.Add(new Vorticis.Frota.Desktop.ViewModels.Opcao(null, "(todos)"));
            vm.FiltroVeiculo = vm.FiltroVeiculos[0];
            foreach (var c in new[]
            {
                new Vorticis.Frota.Coleta(1, 1041, new DateTime(2026, 12, 30, 8, 0, 0), 1, 2, "Av. Industrial, 1250 – Guarulhos/SP", "Autopeças", 18, 3200m, 48500m, 1, 1, 1, "COLETADA", null, "Indústria Alfa Ltda", "Distribuidora Sul S/A", "ABC1D23", "Carlos Silva", "SP → PR", "NF-e 45812"),
                new Vorticis.Frota.Coleta(2, 1042, new DateTime(2026, 12, 30, 10, 30, 0), 3, 4, "Rod. Anhanguera, Km 98 – Campinas/SP", "Eletrônicos", 42, 4150m, 112000m, 2, 2, 2, "EM_COLETA", null, "TechBrasil Ind.", "Atacado Centro-Oeste", "DEF4G56", "Marcos Souza", "Campinas → GO", "NF-e 89204"),
                new Vorticis.Frota.Coleta(3, 1043, new DateTime(2026, 12, 30, 14, 0, 0), 5, 6, "Rua das Flores, 410 – Jundiaí/SP", "Alimentos secos", 65, 5800m, 34200m, 3, 3, 1, "AGENDADA", null, "Alimentos Serra", "Supermercados Litoral", "GHI7J89", "Roberto Lima", "SP → SC", "NF-e 12035"),
                new Vorticis.Frota.Coleta(4, 1044, new DateTime(2026, 12, 31, 9, 0, 0), 7, 8, "Av. dos Estados, 3200 – Santo André/SP", "Químicos embalados", 12, 2900m, 29800m, 1, 1, 3, "AGENDADA", null, "Química Paulista", "Minas Log Ltda", "ABC1D23", "Carlos Silva", "SP → MG", "NF-e 77419"),
                new Vorticis.Frota.Coleta(5, 1045, new DateTime(2026, 12, 29, 16, 15, 0), 9, 10, "Distrito Industrial, Lote 14 – Sorocaba/SP", "Têxtil", 30, 2400m, 19600m, 2, 2, 2, "COLETADA", null, "Fiação Vale Verde", "Moda Sul Comércio", "DEF4G56", "Marcos Souza", "Sorocaba → RS", "NF-e 33108"),
            })
                vm.Itens.Add(new Vorticis.Frota.Desktop.ViewModels.AgendaColetaItem(c));
            vm.Selecionada = vm.Itens[2];
            Assert.Equal("NF-e 12035", vm.NotaFiscal);

            var view = Avalonia.Application.Current!.DataTemplates.First(d => d.Match(vm)).Build(vm)!;
            view.DataContext = vm;
            var janela = new Window { Width = 1360, Height = 800, Content = view, Background = Avalonia.Media.Brushes.White };
            janela.Show();
            Dispatcher.UIThread.RunJobs();
            janela.UpdateLayout();
            var grade = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(janela).OfType<DataGrid>().Single();
            Assert.True(grade.CanUserReorderColumns);
            Assert.True(grade.CanUserResizeColumns);
            var quadro = janela.CaptureRenderedFrame();
            Assert.NotNull(quadro);
            if (!string.IsNullOrWhiteSpace(pasta))
            {
                Directory.CreateDirectory(pasta);
                quadro.Save(Path.Combine(pasta, "agenda_coletas.png"));
            }
            janela.Close();
            return Task.FromResult(true);
        }, TestContext.Current.CancellationToken));
        Assert.True(ok);
    }

    [Fact]
    public async Task Contas_a_pagar_em_Compras_oculta_nova_duplicata_e_altera_vencimento_individual_e_lote()
    {
        Vorticis.Infra.Tests.BancoDeTeste.ExigirBanco();
        var ct = TestContext.Current.CancellationToken;
        var adm = await db.AdminAsync();
        var empresa = await db.CriarEmpresaAsync("19131243000197");
        var partId = await db.EscalarAsync<long>(
            "INSERT INTO core.participante (empresa_id, codigo, nome, cpf_cnpj, uf) VALUES (@e, 'FOR1', 'Fornecedor Teste', '11222333000181', 'SP') RETURNING id",
            ("e", empresa));

        var vmCompras = new Fiscal.Desktop.ViewModels.ContasPagarViewModel(new MainViewModel(new ModuloCompras()));
        var vmFinanceiro = new Fiscal.Desktop.ViewModels.ContasReceberViewModel(new MainViewModel(new ModuloFinanceiro()));
        Assert.False(vmCompras.PermiteNovaDuplicata);
        Assert.True(vmFinanceiro.PermiteNovaDuplicata);

        var fiscal = Vorticis.Fiscal.ServicosFiscais.De(db.App);
        var emissao = new DateOnly(2026, 12, 10);
        var r1 = await fiscal.Duplicatas.GravarAsync(empresa, new Vorticis.Fiscal.Duplicatas.DadosDuplicata(0, Vorticis.Fiscal.Duplicatas.TipoDuplicata.Pagar, partId, "NF100", "001", emissao, new DateOnly(2026, 12, 20), 500m, null), adm, ct);
        var r2 = await fiscal.Duplicatas.GravarAsync(empresa, new Vorticis.Fiscal.Duplicatas.DadosDuplicata(0, Vorticis.Fiscal.Duplicatas.TipoDuplicata.Pagar, partId, "NF101", "001", emissao, new DateOnly(2026, 12, 25), 800m, null), adm, ct);
        Assert.True(r1.Sucesso && r2.Sucesso);

        // Alteração individual
        var ind = await fiscal.ManutencaoLote.AlterarVencimentoDuplicatasAsync(empresa, [r1.Valor], new DateOnly(2027, 1, 15), adm, ct);
        Assert.True(ind.Sucesso);
        Assert.Equal(1, ind.Valor);

        // Alteração em lote
        var lote = await fiscal.ManutencaoLote.AlterarVencimentoDuplicatasAsync(empresa, [r1.Valor, r2.Valor], new DateOnly(2027, 1, 28), adm, ct);
        Assert.True(lote.Sucesso);
        Assert.Equal(2, lote.Valor);

        // Rejeita vencimento anterior à emissão
        var invalido = await fiscal.ManutencaoLote.AlterarVencimentoDuplicatasAsync(empresa, [r1.Valor], new DateOnly(2026, 12, 1), adm, ct);
        Assert.False(invalido.Sucesso);

        var lista = await fiscal.Duplicatas.ConsultarAsync(empresa, new Vorticis.Fiscal.Duplicatas.FiltroDuplicatas(Vorticis.Fiscal.Duplicatas.TipoDuplicata.Pagar), adm, ct);
        Assert.All(lista.Valor, d => Assert.Equal(new DateOnly(2027, 1, 28), d.Vencimento));
    }
}
