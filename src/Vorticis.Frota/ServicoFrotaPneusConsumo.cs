using Vorticis.Domain.Comum;
using Vorticis.Infra.Postgres;
using P = Vorticis.Domain.Seguranca.Permissao;

namespace Vorticis.Frota;

public sealed record Pneu(
    long Id,
    string NumeroFogo,
    string Marca,
    string Medida,
    string? Dot,
    decimal ValorAquisicao,
    decimal CustoRecapagens,
    int KmAcumulado,
    decimal SulcoMm,
    int VidaRecapagem,
    string Situacao,
    long? VeiculoId,
    string? Placa,
    string? Posicao,
    int? KmInstalacao)
{
    public decimal CustoTotal => ValorAquisicao + CustoRecapagens;
    public decimal CustoPorKm => KmAcumulado > 0 ? Math.Round(CustoTotal / KmAcumulado, 4) : 0m;
    public bool AlertaSulco => SulcoMm <= 3.0m && Situacao != "SUCATA";
}

public sealed record MediaConsumoVeiculo(
    long VeiculoId,
    string Placa,
    string Modelo,
    decimal KmRodados,
    decimal Litros,
    decimal ValorTotal,
    decimal MediaKmPorLitro,
    decimal CustoPorKm,
    bool AlertaDesvio);

public sealed partial class ServicoFrota
{
    // ------------------------------------------------------------------ controle de pneus (vida útil, eixos, rodízio, recapagem, custo/km)

    public async Task<List<Pneu>> PneusAsync(long empresa, long usuario, string? situacao = null, CancellationToken ct = default)
        => !await PodeVerAsync(usuario, empresa, ct)
            ? []
            : await _db.ListarAsync("""
                SELECT p.id, p.numero_fogo, p.marca, p.medida, p.dot, p.valor_aquisicao, p.custo_recapagens,
                       p.km_acumulado, p.sulco_mm, p.vida_recapagem, p.situacao, p.veiculo_id, v.placa, p.posicao, p.km_instalacao
                  FROM frota.pneu p
                  LEFT JOIN frota.veiculo v ON v.id = p.veiculo_id
                 WHERE p.empresa_id = @e AND (@s::text IS NULL OR p.situacao = @s)
                 ORDER BY p.numero_fogo
                """, r => new Pneu(
                    r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.Texto(4),
                    r.GetDecimal(5), r.GetDecimal(6), r.GetInt32(7), r.GetDecimal(8), r.GetInt16(9),
                    r.GetString(10), r.IsDBNull(11) ? null : r.GetInt64(11), r.Texto(12), r.Texto(13),
                    r.IsDBNull(14) ? null : r.GetInt32(14)),
                ct, ("e", empresa), ("s", N(situacao)));

    public async Task<Resultado<long>> CadastrarPneuAsync(
        long empresa, string numeroFogo, string marca, string medida, string? dot, decimal valorAquisicao, decimal sulcoInicialMm,
        long usuario, CancellationToken ct = default)
    {
        if (await Negar(usuario, empresa, P.FrotaManutencao, ct) is { } n) return Resultado<long>.Falha(n);
        if (string.IsNullOrWhiteSpace(numeroFogo) || string.IsNullOrWhiteSpace(marca) || string.IsNullOrWhiteSpace(medida))
            return Resultado<long>.Falha("Informe o número de fogo, a marca e a medida do pneu.");
        if (valorAquisicao < 0) return Resultado<long>.Falha("Valor de aquisição não pode ser negativo.");
        if (sulcoInicialMm is < 0 or > 40) return Resultado<long>.Falha("Sulco deve estar entre 0 e 40 mm.");

        return await Tentar(() => _db.EscalarAsync<long>("""
            INSERT INTO frota.pneu (empresa_id, numero_fogo, marca, medida, dot, valor_aquisicao, sulco_mm)
            VALUES (@e, @f, @ma, @me, @d, @v, @s) RETURNING id
            """, ct, ("e", empresa), ("f", numeroFogo.Trim().ToUpperInvariant()), ("ma", marca.Trim()),
            ("me", medida.Trim()), ("d", N(dot)), ("v", valorAquisicao), ("s", sulcoInicialMm)));
    }

    /// <summary>Instala ou faz rodízio do pneu em um veículo/posição, acumulando a quilometragem rodada desde a instalação anterior.</summary>
    public async Task<Resultado> MovimentarPneuAsync(
        long empresa, long pneuId, string tipo, long? veiculoId, string? posicao, int? kmVeiculo, decimal? sulcoMm,
        decimal custo, string? observacao, long usuario, CancellationToken ct = default)
    {
        if (await Negar(usuario, empresa, P.FrotaManutencao, ct) is { } n) return Resultado.Falha(n);
        var tp = (tipo ?? "").Trim().ToUpperInvariant();
        if (tp is not ("INSTALACAO" or "RODIZIO" or "RECAPAGEM" or "MEDICAO" or "RETIRADA" or "BAIXA"))
            return Resultado.Falha("Tipo de evento de pneu inválido.");
        if (tp is "INSTALACAO" or "RODIZIO" && (veiculoId is null || string.IsNullOrWhiteSpace(posicao)))
            return Resultado.Falha("Informe o veículo e a posição do eixo (ex.: DD, DE, T1D, T1E, ESTEPE).");
        if (custo < 0) return Resultado.Falha("Custo não pode ser negativo.");

        return await Tentar(() => EmTransacaoAsync(async (con, tx) =>
        {
            var atual = (await _db.ListarAsync<(string Sit, int KmAcum, int? KmInst, decimal Sulco, int Vida)>(
                "SELECT situacao, km_acumulado, km_instalacao, sulco_mm, vida_recapagem FROM frota.pneu WHERE id = @id AND empresa_id = @e",
                r => (r.GetString(0), r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2), r.GetDecimal(3), r.GetInt16(4)),
                ct, ("id", pneuId), ("e", empresa))).FirstOrDefault();
            if (string.IsNullOrEmpty(atual.Sit)) throw new ViolacaoRegraException("Pneu não encontrado.");
            if (atual.Sit == "SUCATA") throw new ViolacaoRegraException("Pneu já baixado como sucata.");

            var deltaKm = kmVeiculo is not null && atual.KmInst is not null && kmVeiculo > atual.KmInst
                ? kmVeiculo.Value - atual.KmInst.Value : 0;
            var novoKmAcum = atual.KmAcum + deltaKm;
            var novoSulco = sulcoMm ?? atual.Sulco;
            var novaVida = tp == "RECAPAGEM" ? Math.Min(5, atual.Vida + 1) : atual.Vida;
            var novaSit = tp switch
            {
                "INSTALACAO" or "RODIZIO" => "EM_USO",
                "RECAPAGEM" => "ESTOQUE",
                "RETIRADA" => "ESTOQUE",
                "BAIXA" => "SUCATA",
                _ => atual.Sit,
            };
            var novoVeic = novaSit == "EM_USO" ? veiculoId : null;
            var novaPos = novaSit == "EM_USO" ? posicao!.Trim().ToUpperInvariant() : null;
            var novoKmInst = novaSit == "EM_USO" ? (kmVeiculo ?? atual.KmInst ?? 0) : (int?)null;

            await Exec(con, tx, """
                UPDATE frota.pneu
                   SET situacao = @sit, veiculo_id = @v, posicao = @pos, km_instalacao = @ki,
                       km_acumulado = @ka, sulco_mm = @su, vida_recapagem = @vd,
                       custo_recapagens = custo_recapagens + @custo
                 WHERE id = @id AND empresa_id = @e
                """, ct, ("sit", novaSit), ("v", novoVeic), ("pos", novaPos), ("ki", novoKmInst),
                ("ka", novoKmAcum), ("su", novoSulco), ("vd", (short)novaVida),
                ("custo", tp == "RECAPAGEM" ? custo : 0m), ("id", pneuId), ("e", empresa));

            await Exec(con, tx, """
                INSERT INTO frota.pneu_evento (empresa_id, pneu_id, tipo, veiculo_id, posicao, km_veiculo, sulco_mm, custo, observacao, registrado_por)
                VALUES (@e, @p, @tp, @v, @pos, @km, @su, @cu, @obs, @u)
                """, ct, ("e", empresa), ("p", pneuId), ("tp", tp), ("v", veiculoId), ("pos", N(posicao?.ToUpperInvariant())),
                ("km", kmVeiculo), ("su", sulcoMm), ("cu", custo), ("obs", N(observacao)), ("u", usuario));
            return true;
        }, ct));
    }

    // ------------------------------------------------------------------ telemetria de consumo (média km/L por veículo e alertas de desvio)

    /// <summary>Calcula km rodados, litros, média km/L e custo/km por veículo no período; sinaliza veículos com média abaixo de 80% da média da frota.</summary>
    public async Task<List<MediaConsumoVeiculo>> MediaConsumoFrotaAsync(
        long empresa, DateOnly inicio, DateOnly fim, long usuario, CancellationToken ct = default)
    {
        if (!await PodeVerAsync(usuario, empresa, ct)) return [];
        var brutos = await _db.ListarAsync("""
            SELECT v.id, v.placa, COALESCE(v.modelo, v.marca, ''),
                   GREATEST(0, MAX(a.km) - MIN(a.km))::numeric(15,2) AS km_rodados,
                   SUM(a.litros)::numeric(15,3) AS litros,
                   SUM(a.valor_total)::numeric(15,2) AS valor_total
              FROM frota.abastecimento a
              JOIN frota.veiculo v ON v.id = a.veiculo_id
             WHERE a.empresa_id = @e AND a.data BETWEEN @i AND @f AND a.combustivel <> 'ARLA32'
             GROUP BY v.id, v.placa, v.modelo, v.marca
             ORDER BY v.placa
            """, r => (Id: r.GetInt64(0), Placa: r.GetString(1), Modelo: r.GetString(2),
                       Km: r.GetDecimal(3), Litros: r.GetDecimal(4), Valor: r.GetDecimal(5)),
            ct, ("e", empresa), ("i", inicio), ("f", fim));

        var medias = brutos.Select(b => (b, Media: b.Litros > 0 ? Math.Round(b.Km / b.Litros, 2) : 0m)).ToList();
        var positivas = medias.Where(x => x.Media > 0).Select(x => x.Media).ToList();
        var mediaFrota = positivas.Count > 0 ? positivas.Average() : 0m;

        return [.. medias.Select(x => new MediaConsumoVeiculo(
            x.b.Id, x.b.Placa, x.b.Modelo, x.b.Km, x.b.Litros, x.b.Valor, x.Media,
            x.b.Km > 0 ? Math.Round(x.b.Valor / x.b.Km, 2) : 0m,
            mediaFrota > 0 && x.Media > 0 && x.Media < mediaFrota * 0.80m))];
    }
}
