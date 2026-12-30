using Vorticis.Infra.Tests;
using Vorticis.Frota;

namespace Vorticis.Modulos.Tests;

public class FrotaExpansaoTests(BancoDeTeste db) : IClassFixture<BancoDeTeste>
{
    [Fact]
    public async Task Pneus_consumo_rentabilidade_e_acertos_de_motorista()
    {
        BancoDeTeste.ExigirBanco();
        var ct = TestContext.Current.CancellationToken;
        var adm = await db.AdminAsync();
        var empresa = await db.CriarEmpresaAsync("55443322000105");
        await db.EscalarAsync<int>("UPDATE core.empresa SET modulo_frota = TRUE WHERE id = @e RETURNING 1", ("e", empresa));
        var svc = ServicosFrota.De(db.App);

        var veicId = await db.EscalarAsync<long>("""
            INSERT INTO frota.veiculo (empresa_id, codigo, placa, tipo, marca, modelo, ano_modelo, km_atual)
            VALUES (@e, 1, 'ABC1D23', 'CAVALO', 'Volvo', 'FH 540', 2024, 100000) RETURNING id
            """, ("e", empresa));
        var motId = await db.EscalarAsync<long>("""
            INSERT INTO frota.motorista (empresa_id, codigo, nome, cpf, cnh, cnh_categoria, cnh_validade)
            VALUES (@e, 1, 'Carlos Estrada', '12345678909', '12345678901', 'E', CURRENT_DATE + 10) RETURNING id
            """, ("e", empresa));

        // 1. Pneus: cadastro, instalação, rodízio acumulando km, recapagem e custo/km
        var pneuRes = await svc.CadastrarPneuAsync(empresa, "FG-100", "Michelin", "295/80R22.5", "2025", 3000m, 16m, adm, ct);
        Assert.True(pneuRes.Sucesso, string.Join("; ", pneuRes.Erros));
        Assert.True((await svc.MovimentarPneuAsync(empresa, pneuRes.Valor, "INSTALACAO", veicId, "DD", 100000, 16m, 0m, "Novo", adm, ct)).Sucesso);
        Assert.True((await svc.MovimentarPneuAsync(empresa, pneuRes.Valor, "RODIZIO", veicId, "T1D", 140000, 6m, 0m, "Rodizio 40 mil km", adm, ct)).Sucesso);
        Assert.True((await svc.MovimentarPneuAsync(empresa, pneuRes.Valor, "RECAPAGEM", null, null, 150000, 15m, 1000m, "1a recapagem", adm, ct)).Sucesso);

        var pneu = Assert.Single(await svc.PneusAsync(empresa, adm, ct: ct));
        Assert.Equal(50000, pneu.KmAcumulado);
        Assert.Equal(1, pneu.VidaRecapagem);
        Assert.Equal(4000m, pneu.CustoTotal);
        Assert.Equal(0.08m, pneu.CustoPorKm);

        // 2. Abastecimentos e média km/L
        await db.EscalarAsync<int>("""
            INSERT INTO frota.abastecimento (empresa_id, veiculo_id, motorista_id, data, km, litros, valor_total, combustivel)
            VALUES (@e, @v, @m, DATE '2026-06-01', 100000, 200, 1200.00, 'DIESEL_S10'),
                   (@e, @v, @m, DATE '2026-06-10', 101000, 200, 1200.00, 'DIESEL_S10') RETURNING 1
            """, ("e", empresa), ("v", veicId), ("m", motId));

        var cons = Assert.Single(await svc.MediaConsumoFrotaAsync(empresa, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), adm, ct));
        Assert.Equal(1000m, cons.KmRodados);
        Assert.Equal(400m, cons.Litros);
        Assert.Equal(2.50m, cons.MediaKmPorLitro);

        // 3. Viagem + Rentabilidade BI
        await db.EscalarAsync<int>("""
            INSERT INTO frota.viagem (empresa_id, numero, veiculo_id, motorista_id, cliente, origem, destino, saida, chegada, km_saida, km_chegada, valor_frete, pedagio, diarias, outras_despesas)
            VALUES (@e, 1, @v, @m, 'Cliente Ind', 'SP', 'RJ', DATE '2026-06-02', DATE '2026-06-04', 100000, 101000, 8000.00, 400.00, 300.00, 100.00) RETURNING 1
            """, ("e", empresa), ("v", veicId), ("m", motId));

        var rent = await svc.RentabilidadeAsync(empresa, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), adm, ct);
        Assert.Equal(8000m, rent.TotalReceitas);
        Assert.Equal(2400m, rent.TotalCombustivel);
        Assert.Equal(800m, rent.TotalPedagioDiarias);
        Assert.Equal(4800m, rent.MargemLiquida);

        // 4. Acerto de motorista (10% comissão sobre 8000 = 800 + 300 diárias + 150 despesa - 500 adiantamento = 750)
        var acerto = await svc.CriarAcertoMotoristaAsync(empresa, motId, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), 10m,
            [new AcertoItem("DESPESA", new DateOnly(2026, 6, 3), "Borracharia", 150m),
             new AcertoItem("ADIANTAMENTO", new DateOnly(2026, 6, 2), "Vale viagem", 500m)],
            "Acerto quinzenal", adm, ct);
        Assert.True(acerto.Sucesso, string.Join("; ", acerto.Erros));
        Assert.Equal(800m, acerto.Valor.ValorComissao);
        Assert.Equal(300m, acerto.Valor.ValorDiarias);
        Assert.Equal(750m, acerto.Valor.ValorLiquido);
        Assert.True((await svc.FecharAcertoMotoristaAsync(empresa, acerto.Valor.Id, adm, ct)).Sucesso);
        Assert.Equal("FECHADO", Assert.Single(await svc.AcertosMotoristaAsync(empresa, adm, ct)).Situacao);
    }
}
