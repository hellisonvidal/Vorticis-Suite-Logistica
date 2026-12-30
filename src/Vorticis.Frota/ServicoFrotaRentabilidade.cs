namespace Vorticis.Frota;

public sealed record RentabilidadeVeiculo(
    long VeiculoId,
    string Placa,
    string Modelo,
    decimal ReceitaFretes,
    decimal Combustivel,
    decimal Manutencao,
    decimal PedagioDiarias,
    decimal MargemLiquida,
    decimal MargemPct);

public sealed record RentabilidadeCliente(
    long ClienteId,
    string ClienteNome,
    int QuantidadeCtes,
    decimal ReceitaFretes,
    decimal IcmsFretes,
    decimal ReceitaLiquida);

public sealed record ResumoRentabilidadeFrota(
    decimal TotalReceitas,
    decimal TotalCombustivel,
    decimal TotalManutencao,
    decimal TotalPedagioDiarias,
    decimal TotalCiot,
    decimal MargemLiquida,
    IReadOnlyList<RentabilidadeVeiculo> PorVeiculo,
    IReadOnlyList<RentabilidadeCliente> PorCliente);

public sealed partial class ServicoFrota
{
    /// <summary>
    /// Painel de rentabilidade logística no período: cruza receitas de fretes (CT-e ativos + viagens)
    /// contra custos diretos (combustível, manutenção/OS, pedágio/diárias e subcontratação CIOT) por veículo e por cliente.
    /// </summary>
    public async Task<ResumoRentabilidadeFrota> RentabilidadeAsync(
        long empresa, DateOnly inicio, DateOnly fim, long usuario, CancellationToken ct = default)
    {
        if (!await PodeVerAsync(usuario, empresa, ct))
            return new ResumoRentabilidadeFrota(0, 0, 0, 0, 0, 0, [], []);

        var porVeiculo = await _db.ListarAsync("""
            SELECT v.id, v.placa, COALESCE(v.modelo, v.marca, ''),
                   COALESCE((SELECT SUM(c.valor_total) FROM tms.cte c WHERE c.empresa_id = @e AND c.veiculo_id = v.id AND c.emissao BETWEEN @i AND @f AND c.situacao NOT IN ('DIGITADO','CANCELADO')), 0)
                   + COALESCE((SELECT SUM(vi.valor_frete) FROM frota.viagem vi WHERE vi.empresa_id = @e AND vi.veiculo_id = v.id AND vi.saida BETWEEN @i AND @f AND NOT EXISTS (SELECT 1 FROM tms.cte c2 WHERE c2.viagem_id = vi.id)), 0) AS receita,
                   COALESCE((SELECT SUM(a.valor_total) FROM frota.abastecimento a WHERE a.empresa_id = @e AND a.veiculo_id = v.id AND a.data BETWEEN @i AND @f), 0) AS combustivel,
                   COALESCE((SELECT SUM(o.valor_pecas + o.valor_mao_obra) FROM frota.ordem_servico o WHERE o.empresa_id = @e AND o.veiculo_id = v.id AND o.data BETWEEN @i AND @f), 0) AS manutencao,
                   COALESCE((SELECT SUM(vi.pedagio + vi.diarias + vi.outras_despesas) FROM frota.viagem vi WHERE vi.empresa_id = @e AND vi.veiculo_id = v.id AND vi.saida BETWEEN @i AND @f), 0) AS despesas_viagem
              FROM frota.veiculo v
             WHERE v.empresa_id = @e
             ORDER BY v.placa
            """, r =>
            {
                decimal rec = r.GetDecimal(3), comb = r.GetDecimal(4), man = r.GetDecimal(5), desp = r.GetDecimal(6);
                var margem = rec - comb - man - desp;
                var pct = rec > 0 ? Math.Round(margem * 100m / rec, 2) : 0m;
                return new RentabilidadeVeiculo(r.GetInt64(0), r.GetString(1), r.GetString(2), rec, comb, man, desp, margem, pct);
            }, ct, ("e", empresa), ("i", inicio), ("f", fim));

        var porCliente = await _db.ListarAsync("""
            SELECT p.id, p.nome, COUNT(c.id)::int, SUM(c.valor_total), SUM(c.icms)
              FROM tms.cte c
              JOIN core.participante p ON p.id = c.tomador_id
             WHERE c.empresa_id = @e AND c.emissao BETWEEN @i AND @f AND c.situacao NOT IN ('DIGITADO','CANCELADO')
             GROUP BY p.id, p.nome
             ORDER BY SUM(c.valor_total) DESC
            """, r => new RentabilidadeCliente(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(3) - r.GetDecimal(4)),
            ct, ("e", empresa), ("i", inicio), ("f", fim));

        var totalCiot = await _db.EscalarAsync<decimal>("""
            SELECT COALESCE(SUM(valor_frete + vale_pedagio), 0) FROM tms.ciot
             WHERE empresa_id = @e AND inicio BETWEEN @i AND @f AND situacao <> 'CANCELADO'
            """, ct, ("e", empresa), ("i", inicio), ("f", fim));

        var totRec = porVeiculo.Sum(v => v.ReceitaFretes);
        var totComb = porVeiculo.Sum(v => v.Combustivel);
        var totMan = porVeiculo.Sum(v => v.Manutencao);
        var totDesp = porVeiculo.Sum(v => v.PedagioDiarias);
        return new ResumoRentabilidadeFrota(totRec, totComb, totMan, totDesp, totalCiot,
                                            totRec - totComb - totMan - totDesp - totalCiot, porVeiculo, porCliente);
    }
}
