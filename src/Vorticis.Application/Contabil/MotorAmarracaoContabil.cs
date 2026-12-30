using Vorticis.Domain.Comum;

namespace Vorticis.Application.Contabil;

/// <summary>Evento de negócio de um módulo operacional que gera reflexo na Contabilidade.</summary>
public sealed record EventoContabilDefinicao(
    string Modulo,
    string Codigo,
    string Nome,
    string Descricao,
    string HistoricoSugerido,
    string DicaDebito,
    string DicaCredito,
    bool UsaCentroCustoVeiculoPadrao = false)
{
    public override string ToString() => $"{Nome} ({Codigo})";
}

/// <summary>Regra cadastrada na Central de Amarração Contábil (Configurações › Contabilidade).</summary>
public sealed record RegraAmarracaoContabil(
    long Id,
    string Modulo,
    string Evento,
    string? Filtro,
    string ContaDebito,
    string ContaCredito,
    string HistoricoPadrao,
    bool UsarCentroCustoVeiculo,
    string ModoIntegracao,
    int Prioridade,
    bool Ativa);

/// <summary>Resultado da resolução de contas pelo motor de amarração contábil.</summary>
public sealed record ResolucaoAmarracao(
    string ContaDebito,
    string ContaCredito,
    string Historico,
    bool UsarCentroCustoVeiculo,
    string ModoIntegracao,
    string OrigemResolucao,
    long? RegraId);

/// <summary>
/// Catálogo oficial de eventos contábeis por módulo e motor de resolução hierárquica de contas:
/// 1) Exceção explícita no documento;
/// 2) Regra específica (Módulo + Evento + Filtro, ex.: CFOP ou categoria);
/// 3) Regra padrão do evento (Módulo + Evento sem filtro) combinada com conta do participante/banco;
/// 4) Pendência de amarração quando nenhuma regra ativa for encontrada.
/// </summary>
public static class MotorAmarracaoContabil
{
    public const string ModoOnline = "ONLINE";
    public const string ModoLote = "LOTE";

    public static IReadOnlyList<string> Modulos { get; } =
        ["Compras", "Faturamento", "Transporte", "Financeiro", "Frotas", "Imobilizado"];

    public static IReadOnlyList<EventoContabilDefinicao> Eventos { get; } =
    [
        // Compras
        new("Compras", "compra_nota", "Nota fiscal de entrada (compra)", "Aquisição de mercadorias, insumos ou serviços (pode filtrar por CFOP).",
            "Compra NF {DOCUMENTO} - {PARTICIPANTE}", "Estoque / Despesa / Ativo", "Fornecedores a pagar"),
        new("Compras", "compra_frete_despesas", "Frete e despesas acessórias na compra", "Frete, seguro e outras despesas destacadas na NF de entrada.",
            "Frete/Despesas NF {DOCUMENTO} - {PARTICIPANTE}", "Custo de frete / Despesas sobre compras", "Fornecedores a pagar"),
        new("Compras", "compra_desconto", "Desconto obtido na compra", "Descontos incondicionais ou comerciais obtidos na NF de entrada.",
            "Desconto obtido NF {DOCUMENTO} - {PARTICIPANTE}", "Fornecedores a pagar", "Descontos obtidos"),
        new("Compras", "compra_impostos_recuperar", "Impostos recuperáveis (ICMS/PIS/COFINS/IPI)", "Créditos fiscais aproveitados na escrituração das entradas.",
            "Crédito fiscal NF {DOCUMENTO} - {PARTICIPANTE}", "Tributos a recuperar", "Estoque / Compras"),

        // Faturamento
        new("Faturamento", "faturamento_venda", "Nota fiscal de saída (venda/serviço)", "Faturamento de produtos ou serviços emitidos (NF-e / NFS-e).",
            "Faturamento NF {DOCUMENTO} - {PARTICIPANTE}", "Clientes a receber", "Receita de vendas / serviços"),
        new("Faturamento", "faturamento_impostos", "Impostos sobre faturamento (ICMS/PIS/COFINS/ISS)", "Provisão de tributos incidentes sobre vendas e serviços.",
            "Tributos s/ NF {DOCUMENTO} - {PARTICIPANTE}", "Deduções da receita (tributos)", "Tributos a recolher"),
        new("Faturamento", "faturamento_devolucao", "Devolução / cancelamento de faturamento", "Estorno de receita e clientes em devoluções ou cancelamentos.",
            "Devolução NF {DOCUMENTO} - {PARTICIPANTE}", "Devoluções de vendas", "Clientes a receber"),

        // Transporte (TMS)
        new("Transporte", "transporte_cte", "Conhecimento de transporte (CT-e)", "Receita de frete na emissão de CT-e.",
            "Frete CT-e {DOCUMENTO} - {PARTICIPANTE}", "Clientes a receber (fretes)", "Receita de fretes", UsaCentroCustoVeiculoPadrao: true),
        new("Transporte", "transporte_fatura", "Fatura de frete", "Agrupamento de conhecimentos em fatura para cobrança do tomador.",
            "Fatura de frete {DOCUMENTO} - {PARTICIPANTE}", "Duplicatas a receber", "Clientes a receber (fretes)"),
        new("Transporte", "transporte_ciot_frete_terceiro", "Frete de terceiros / CIOT", "Contratação de motorista autônomo ou agregado (CIOT).",
            "Frete terceiro CIOT {DOCUMENTO} - {PARTICIPANTE}", "Custo com fretes de terceiros", "Fretes a pagar / Fornecedores"),

        // Financeiro
        new("Financeiro", "financeiro_baixa_pagar", "Baixa de Contas a Pagar", "Pagamento de duplicatas a fornecedores.",
            "Pgto dup. {DOCUMENTO} - {PARTICIPANTE}", "Fornecedores a pagar", "Bancos conta movimento / Caixa"),
        new("Financeiro", "financeiro_baixa_receber", "Baixa de Contas a Receber", "Recebimento de duplicatas de clientes.",
            "Recto dup. {DOCUMENTO} - {PARTICIPANTE}", "Bancos conta movimento / Caixa", "Clientes a receber"),
        new("Financeiro", "financeiro_juros_pagos", "Juros e multas pagos", "Encargos financeiros pagos na liquidação de títulos.",
            "Juros/Multa dup. {DOCUMENTO} - {PARTICIPANTE}", "Juros e multas passivos", "Bancos conta movimento"),
        new("Financeiro", "financeiro_juros_recebidos", "Juros e multas recebidos", "Encargos financeiros recebidos de clientes em atraso.",
            "Juros/Multa recebidos dup. {DOCUMENTO} - {PARTICIPANTE}", "Bancos conta movimento", "Juros e multas ativos"),
        new("Financeiro", "financeiro_desconto_concedido", "Desconto financeiro concedido", "Abatimento concedido na baixa de contas a receber.",
            "Desconto concedido dup. {DOCUMENTO} - {PARTICIPANTE}", "Descontos concedidos", "Clientes a receber"),
        new("Financeiro", "financeiro_tarifa_bancaria", "Tarifas e despesas bancárias", "Tarifas de boletos, Pix, TED e manutenção de conta.",
            "Tarifa bancária {DOCUMENTO}", "Despesas bancárias", "Bancos conta movimento"),

        // Frotas
        new("Frotas", "frota_abastecimento", "Abastecimento de veículo", "Consumo de combustível (pode filtrar por tipo: DIESEL, ARLA, etc.).",
            "Abastecimento {VEICULO} - {DOCUMENTO}", "Combustíveis e lubrificantes", "Fornecedores / Cartão combustível", UsaCentroCustoVeiculoPadrao: true),
        new("Frotas", "frota_manutencao_os", "Ordem de serviço (Manutenção)", "Peças e serviços aplicados na manutenção da frota.",
            "Manutenção OS {DOCUMENTO} - {VEICULO}", "Manutenção e reparos de veículos", "Fornecedores / Estoque de peças", UsaCentroCustoVeiculoPadrao: true),
        new("Frotas", "frota_pedagio", "Pedágio (passagens e vales)", "Passagens de pedágio importadas ou lançadas por veículo.",
            "Pedágio {VEICULO} - {DOCUMENTO}", "Despesas com pedágio", "Operadora de pedágio / Banco", UsaCentroCustoVeiculoPadrao: true),
        new("Frotas", "frota_diaria", "Diárias e acertos de motoristas", "Pagamento e acerto de diárias de viagem.",
            "Diária motorista {PARTICIPANTE} - {DOCUMENTO}", "Diárias de motoristas", "Caixa / Banco / Adiantamentos", UsaCentroCustoVeiculoPadrao: true),
        new("Frotas", "frota_multa", "Multas de trânsito", "Infrações registradas no monitor de multas.",
            "Multa {VEICULO} - {DOCUMENTO}", "Multas de trânsito (indedu.)", "Obrigações a pagar / Motoristas", UsaCentroCustoVeiculoPadrao: true),
        new("Frotas", "frota_financiamento", "Parcela de financiamento / consórcio", "Amortização e juros de contratos de veículos.",
            "Parcela contrato {DOCUMENTO} - {VEICULO}", "Financiamentos / Consórcios a pagar", "Bancos conta movimento", UsaCentroCustoVeiculoPadrao: true),

        // Imobilizado
        new("Imobilizado", "imobilizado_aquisicao", "Aquisição de bem imobilizado", "Incorporação de veículos, equipamentos ou máquinas.",
            "Aquisição bem {DOCUMENTO} - {PARTICIPANTE}", "Ativo Imobilizado (Veículos/Equip.)", "Fornecedores / Financiamentos"),
        new("Imobilizado", "imobilizado_depreciacao", "Depreciação mensal", "Quota mensal de depreciação dos bens ativos.",
            "Depreciação mensal {DATA}", "Despesa de depreciação", "Depreciação acumulada"),
    ];

    public static EventoContabilDefinicao? BuscarEvento(string modulo, string codigo) =>
        Eventos.FirstOrDefault(e => e.Modulo.Equals(modulo, StringComparison.OrdinalIgnoreCase)
                                 && e.Codigo.Equals(codigo, StringComparison.OrdinalIgnoreCase));

    /// <summary>Resolve as contas contábeis seguindo a hierarquia de 4 níveis.</summary>
    public static Resultado<ResolucaoAmarracao> Resolver(
        IEnumerable<RegraAmarracaoContabil> regras,
        string modulo,
        string evento,
        string? filtro = null,
        string? contaDebitoDocumento = null,
        string? contaCreditoDocumento = null,
        string? contaCadastroVinculado = null,
        bool substituirCreditoPeloCadastro = false,
        string? documento = null,
        string? participante = null,
        string? veiculo = null,
        DateOnly? data = null)
    {
        var defEvento = BuscarEvento(modulo, evento);
        var histBase = defEvento?.HistoricoSugerido ?? $"{modulo} - {evento} {{DOCUMENTO}}";

        // Nível 1: Exceção explícita no documento (ambas as contas informadas no lançamento)
        if (!string.IsNullOrWhiteSpace(contaDebitoDocumento) && !string.IsNullOrWhiteSpace(contaCreditoDocumento))
        {
            return Resultado<ResolucaoAmarracao>.Ok(new ResolucaoAmarracao(
                contaDebitoDocumento.Trim(),
                contaCreditoDocumento.Trim(),
                FormatarHistorico(histBase, modulo, evento, documento, participante, veiculo, data),
                defEvento?.UsaCentroCustoVeiculoPadrao ?? false,
                ModoLote,
                "Exceção explícita no documento",
                null));
        }

        var candidatas = regras
            .Where(r => r.Ativa
                     && r.Modulo.Equals(modulo, StringComparison.OrdinalIgnoreCase)
                     && r.Evento.Equals(evento, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.Prioridade)
            .ThenBy(r => r.Id)
            .ToList();

        var filtroLimpo = string.IsNullOrWhiteSpace(filtro) ? null : filtro.Trim();

        // Nível 2: Regra específica (Módulo + Evento + Filtro exato)
        var especifica = filtroLimpo is null
            ? null
            : candidatas.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Filtro)
                                          && r.Filtro.Trim().Equals(filtroLimpo, StringComparison.OrdinalIgnoreCase));

        // Nível 3: Regra padrão do evento (Módulo + Evento sem filtro)
        var padrao = candidatas.FirstOrDefault(r => string.IsNullOrWhiteSpace(r.Filtro));
        var escolhida = especifica ?? padrao;

        if (escolhida is null)
        {
            var nomeEv = defEvento?.Nome ?? evento;
            return Resultado<ResolucaoAmarracao>.Falha(
                $"Pendente de amarração contábil: cadastre uma regra para {modulo} › {nomeEv}"
                + (filtroLimpo is not null ? $" (filtro {filtroLimpo})" : "")
                + " em Configurações › Contabilidade › Central de amarração contábil.");
        }

        var debito = !string.IsNullOrWhiteSpace(contaDebitoDocumento) ? contaDebitoDocumento.Trim() : escolhida.ContaDebito.Trim();
        var credito = !string.IsNullOrWhiteSpace(contaCreditoDocumento) ? contaCreditoDocumento.Trim() : escolhida.ContaCredito.Trim();
        var origem = especifica is not null
            ? $"Regra específica ({escolhida.Filtro})"
            : "Regra padrão do evento";

        // Combinação opcional com a conta do cadastro vinculado (participante/banco) quando não veio exceção no documento
        if (!string.IsNullOrWhiteSpace(contaCadastroVinculado))
        {
            if (substituirCreditoPeloCadastro && string.IsNullOrWhiteSpace(contaCreditoDocumento))
            {
                credito = contaCadastroVinculado.Trim();
                origem += " + conta do cadastro (C)";
            }
            else if (!substituirCreditoPeloCadastro && string.IsNullOrWhiteSpace(contaDebitoDocumento))
            {
                debito = contaCadastroVinculado.Trim();
                origem += " + conta do cadastro (D)";
            }
        }

        var historico = FormatarHistorico(escolhida.HistoricoPadrao, modulo, evento, documento, participante, veiculo, data);
        return Resultado<ResolucaoAmarracao>.Ok(new ResolucaoAmarracao(
            debito, credito, historico, escolhida.UsarCentroCustoVeiculo, escolhida.ModoIntegracao, origem, escolhida.Id));
    }

    public static string FormatarHistorico(
        string template, string modulo, string evento,
        string? documento = null, string? participante = null, string? veiculo = null, DateOnly? data = null)
    {
        var texto = (template ?? "").Trim();
        if (texto.Length == 0) texto = $"{modulo} - {evento}";
        return texto
            .Replace("{DOCUMENTO}", documento ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{PARTICIPANTE}", participante ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{VEICULO}", veiculo ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{MODULO}", modulo, StringComparison.OrdinalIgnoreCase)
            .Replace("{EVENTO}", evento, StringComparison.OrdinalIgnoreCase)
            .Replace("{DATA}", (data ?? DateOnly.FromDateTime(DateTime.Today)).ToString("dd/MM/yyyy"), StringComparison.OrdinalIgnoreCase)
            .Trim();
    }
}
