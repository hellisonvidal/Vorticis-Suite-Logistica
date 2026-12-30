using Vorticis.Domain.Comum;
using Vorticis.Infra.Postgres;
using P = Vorticis.Domain.Seguranca.Permissao;

namespace Vorticis.Frota;

public sealed record AcertoItem(string Tipo, DateOnly Data, string Descricao, decimal Valor);

public sealed record AcertoMotorista(
    long Id,
    long MotoristaId,
    string MotoristaNome,
    DateOnly PeriodoInicio,
    DateOnly PeriodoFim,
    decimal PercentualComissao,
    decimal TotalFretes,
    decimal ValorComissao,
    decimal ValorDiarias,
    decimal ValorDespesas,
    decimal ValorAdiantamentos,
    decimal ValorLiquido,
    string Situacao,
    DateTimeOffset? FechadoEm,
    string? Observacao);

public sealed partial class ServicoFrota
{
    /// <summary>Lista os acertos de motoristas da empresa.</summary>
    public async Task<List<AcertoMotorista>> AcertosMotoristaAsync(long empresa, long usuario, CancellationToken ct = default)
        => !await PodeVerAsync(usuario, empresa, ct)
            ? []
            : await _db.ListarAsync("""
                SELECT a.id, a.motorista_id, m.nome, a.periodo_inicio, a.periodo_fim, a.percentual_comissao,
                       a.total_fretes, a.valor_comissao, a.valor_diarias, a.valor_despesas, a.valor_adiantamentos,
                       a.valor_liquido, a.situacao, a.fechado_em, a.observacao
                  FROM frota.acerto_motorista a
                  JOIN frota.motorista m ON m.id = a.motorista_id
                 WHERE a.empresa_id = @e
                 ORDER BY a.periodo_fim DESC, a.id DESC LIMIT 200
                """, r => new AcertoMotorista(
                    r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetFieldValue<DateOnly>(3), r.GetFieldValue<DateOnly>(4),
                    r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7), r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10),
                    r.GetDecimal(11), r.GetString(12), r.IsDBNull(13) ? null : r.GetFieldValue<DateTimeOffset>(13), r.Texto(14)),
                ct, ("e", empresa));

    /// <summary>
    /// Calcula e cria o acerto de motorista no período: soma fretes dos CT-e/viagens do motorista para comissão,
    /// soma diárias do período e incorpora itens manuais (adiantamentos, despesas reembolsáveis, bônus e descontos).
    /// </summary>
    public async Task<Resultado<AcertoMotorista>> CriarAcertoMotoristaAsync(
        long empresa, long motoristaId, DateOnly inicio, DateOnly fim, decimal percentualComissao,
        IReadOnlyList<AcertoItem>? itens, string? observacao, long usuario, CancellationToken ct = default)
    {
        if (await Negar(usuario, empresa, P.FrotaOperacao, ct) is { } n) return Resultado<AcertoMotorista>.Falha(n);
        if (fim < inicio) return Resultado<AcertoMotorista>.Falha("A data final do acerto não pode ser anterior à inicial.");
        if (percentualComissao is < 0 or > 100) return Resultado<AcertoMotorista>.Falha("Percentual de comissão deve estar entre 0% e 100%.");

        var motNome = await _db.EscalarAsync<string?>("SELECT nome FROM frota.motorista WHERE id = @m AND empresa_id = @e",
                                                      ct, ("m", motoristaId), ("e", empresa));
        if (motNome is null) return Resultado<AcertoMotorista>.Falha("Motorista não encontrado.");

        var fretes = await _db.EscalarAsync<decimal>("""
            SELECT COALESCE((SELECT SUM(c.valor_total) FROM tms.cte c WHERE c.empresa_id = @e AND c.motorista_id = @m AND c.emissao BETWEEN @i AND @f AND c.situacao NOT IN ('DIGITADO','CANCELADO')), 0)
                 + COALESCE((SELECT SUM(v.valor_frete) FROM frota.viagem v WHERE v.empresa_id = @e AND v.motorista_id = @m AND v.saida BETWEEN @i AND @f AND NOT EXISTS (SELECT 1 FROM tms.cte c2 WHERE c2.viagem_id = v.id)), 0)
            """, ct, ("e", empresa), ("m", motoristaId), ("i", inicio), ("f", fim));

        var diarias = await _db.EscalarAsync<decimal>("""
            SELECT COALESCE((SELECT SUM(v.diarias) FROM frota.viagem v WHERE v.empresa_id = @e AND v.motorista_id = @m AND v.saida BETWEEN @i AND @f), 0)
            """, ct, ("e", empresa), ("m", motoristaId), ("i", inicio), ("f", fim));

        var lista = itens ?? [];
        var comissao = Math.Round(fretes * percentualComissao / 100m, 2, MidpointRounding.AwayFromZero);
        var despesas = lista.Where(x => x.Tipo is "DESPESA" or "BONUS").Sum(x => x.Valor);
        var adiant = lista.Where(x => x.Tipo is "ADIANTAMENTO" or "DESCONTO").Sum(x => x.Valor);
        var liquido = comissao + diarias + despesas - adiant;

        return await Tentar(() => EmTransacaoAsync(async (con, tx) =>
        {
            var id = await Escalar<long>(con, tx, """
                INSERT INTO frota.acerto_motorista
                    (empresa_id, motorista_id, periodo_inicio, periodo_fim, percentual_comissao, total_fretes,
                     valor_comissao, valor_diarias, valor_despesas, valor_adiantamentos, valor_liquido, observacao, criado_por)
                VALUES (@e, @m, @i, @f, @pc, @fr, @cm, @di, @de, @ad, @lq, @obs, @u)
                RETURNING id
                """, ct, ("e", empresa), ("m", motoristaId), ("i", inicio), ("f", fim), ("pc", percentualComissao),
                ("fr", fretes), ("cm", comissao), ("di", diarias), ("de", despesas), ("ad", adiant), ("lq", liquido),
                ("obs", N(observacao)), ("u", usuario));

            foreach (var it in lista)
                await Exec(con, tx, """
                    INSERT INTO frota.acerto_item (acerto_id, tipo, data_item, descricao, valor)
                    VALUES (@a, @t, @d, @ds, @v)
                    """, ct, ("a", id), ("t", it.Tipo), ("d", it.Data), ("ds", it.Descricao.Trim()), ("v", it.Valor));

            return new AcertoMotorista(id, motoristaId, motNome, inicio, fim, percentualComissao, fretes, comissao, diarias,
                                       despesas, adiant, liquido, "ABERTO", null, N(observacao));
        }, ct));
    }

    public async Task<Resultado> FecharAcertoMotoristaAsync(long empresa, long acertoId, long usuario, CancellationToken ct = default)
    {
        if (await Negar(usuario, empresa, P.FrotaOperacao, ct) is { } n) return Resultado.Falha(n);
        return await Tentar(async () =>
        {
            var linhas = await _db.ExecutarAsync("""
                UPDATE frota.acerto_motorista SET situacao = 'FECHADO', fechado_em = now()
                 WHERE id = @id AND empresa_id = @e AND situacao = 'ABERTO'
                """, ct, ("id", acertoId), ("e", empresa));
            if (linhas == 0) throw new ViolacaoRegraException("Só acertos em aberto podem ser fechados.");
            return true;
        });
    }
}
