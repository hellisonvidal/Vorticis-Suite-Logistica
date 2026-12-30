using Npgsql;
using Vorticis.Application.Seguranca;
using Vorticis.Domain.Comum;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Postgres;

namespace Vorticis.Fiscal.Sistema;

public sealed record AgendamentoBackup(
    string PastaDestino = "",
    int IntervaloHoras = 24,
    int RetencaoArquivos = 14,
    int SincronizarDistDfeHoras = 4,
    bool Ativo = false,
    DateTimeOffset? UltimoBackupEm = null,
    DateTimeOffset? UltimaSincDistDfeEm = null);

public sealed record AlertaVencimento(
    string Categoria,
    string Descricao,
    DateOnly Vencimento,
    int DiasRestantes,
    string Urgencia);

/// <summary>
/// Agendamento de backup automático com retenção de arquivos, controle de sincronização periódica de DistDFe
/// e Central de Alertas de Vencimento (certificados digitais, CNH de motoristas e documentos de veículos/ANTT/seguros).
/// </summary>
public sealed class ServicoAutomacaoAlertas(NpgsqlDataSource ds, Autorizador autorizador)
{
    public async Task<Resultado<AgendamentoBackup>> AgendamentoAsync(long empresa, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<AgendamentoBackup>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } n) return n;
        await using var cmd = ds.CreateCommand("""
            SELECT pasta_destino, intervalo_horas, retencao_arquivos, sincronizar_distdfe_horas, ativo, ultimo_backup_em, ultima_sinc_distdfe_em
              FROM core.backup_agendamento WHERE id = 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? Resultado<AgendamentoBackup>.Ok(new AgendamentoBackup(
                r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetBoolean(4),
                r.IsDBNull(5) ? null : r.GetFieldValue<DateTimeOffset>(5),
                r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6)))
            : Resultado<AgendamentoBackup>.Ok(new AgendamentoBackup());
    }

    public async Task<Resultado> GravarAgendamentoAsync(long empresa, AgendamentoBackup a, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<bool>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } n) return Resultado.Falha(n.Erros);
        if (a.IntervaloHoras is < 1 or > 720) return Resultado.Falha("Intervalo do backup deve estar entre 1 e 720 horas.");
        if (a.RetencaoArquivos is < 1 or > 365) return Resultado.Falha("Retenção deve manter entre 1 e 365 arquivos.");
        if (a.SincronizarDistDfeHoras is < 0 or > 168) return Resultado.Falha("Intervalo de DistDFe deve estar entre 0 (desligado) e 168 horas.");

        await Sql.TraduzirErrosAsync(async () =>
        {
            await using var con = await ds.OpenConnectionAsync(ct);
            await using var tx = await con.BeginTransactionAsync(ct);
            await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO core.backup_agendamento (id, pasta_destino, intervalo_horas, retencao_arquivos, sincronizar_distdfe_horas, ativo)
                VALUES (1, @p, @i, @r, @d, @at)
                ON CONFLICT (id) DO UPDATE
                   SET pasta_destino = EXCLUDED.pasta_destino, intervalo_horas = EXCLUDED.intervalo_horas,
                       retencao_arquivos = EXCLUDED.retencao_arquivos, sincronizar_distdfe_horas = EXCLUDED.sincronizar_distdfe_horas,
                       ativo = EXCLUDED.ativo, atualizado_em = now()
                """, con, tx).Com("p", (a.PastaDestino ?? "").Trim()).Com("i", a.IntervaloHoras)
                .Com("r", a.RetencaoArquivos).Com("d", a.SincronizarDistDfeHoras).Com("at", a.Ativo);
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        });
        return Resultado.Ok();
    }

    /// <summary>Remove arquivos de backup mais antigos na pasta mantendo apenas os N mais recentes (política de retenção).</summary>
    public static int AplicarRetencaoBackups(string pasta, int manterUltimos, string padrao = "vorticis-*.dump")
    {
        if (string.IsNullOrWhiteSpace(pasta) || !Directory.Exists(pasta) || manterUltimos < 1) return 0;
        var arquivos = Directory.GetFiles(pasta, padrao)
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Skip(manterUltimos)
            .ToList();
        var removidos = 0;
        foreach (var arq in arquivos)
        {
            try { arq.Delete(); removidos++; } catch { /* ignora arquivo em uso */ }
        }
        return removidos;
    }

    /// <summary>Consolida alertas de vencimento (próximos N dias e já vencidos): certificados digitais, CNH de motoristas e documentos de veículos/ANTT/seguros.</summary>
    public async Task<Resultado<IReadOnlyList<AlertaVencimento>>> AlertasVencimentoAsync(
        long empresa, long usuario, int diasAntecedencia = 30, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<IReadOnlyList<AlertaVencimento>>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } n) return n;
        var limite = DateOnly.FromDateTime(DateTime.Today.AddDays(Math.Max(1, diasAntecedencia)));
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var alertas = new List<AlertaVencimento>();

        static AlertaVencimento Criar(string cat, string desc, DateOnly venc, DateOnly refHoje)
        {
            var dias = venc.DayNumber - refHoje.DayNumber;
            var urg = dias < 0 ? "VENCIDO" : dias <= 15 ? "CRÍTICO" : "ATENÇÃO";
            return new AlertaVencimento(cat, desc, venc, dias, urg);
        }

        // 1. Certificados digitais
        await using (var cmd = ds.CreateCommand("""
            SELECT descricao, valido_ate::date FROM core.certificado_digital
             WHERE (empresa_id = @e OR empresa_id IS NULL) AND valido_ate::date <= @lim
             ORDER BY valido_ate
            """).Com("e", empresa).Com("lim", limite))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                alertas.Add(Criar("Certificado digital", r.GetString(0), r.GetFieldValue<DateOnly>(1), hoje));

        // 2. CNH de motoristas ativos
        await using (var cmd = ds.CreateCommand("""
            SELECT nome, COALESCE(cnh, ''), cnh_validade FROM frota.motorista
             WHERE empresa_id = @e AND ativo AND cnh_validade IS NOT NULL AND cnh_validade <= @lim
             ORDER BY cnh_validade
            """).Com("e", empresa).Com("lim", limite))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                alertas.Add(Criar("CNH de motorista", $"{r.GetString(0)} (CNH {r.GetString(1)})", r.GetFieldValue<DateOnly>(2), hoje));

        // 3. Documentos da frota (Licenciamento, Seguro, ANTT/RNTRC, MOPP, Exame toxicológico, Tacógrafo...)
        await using (var cmd = ds.CreateCommand("""
            SELECT d.tipo, COALESCE(v.placa, m.nome, 'Geral'), COALESCE(d.numero, ''), d.vencimento
              FROM frota.documento d
              LEFT JOIN frota.veiculo v ON v.id = d.veiculo_id
              LEFT JOIN frota.motorista m ON m.id = d.motorista_id
             WHERE d.empresa_id = @e AND d.vencimento <= @lim
             ORDER BY d.vencimento
            """).Com("e", empresa).Com("lim", limite))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                alertas.Add(Criar(r.GetString(0), $"{r.GetString(1)} · nº {r.GetString(2)}", r.GetFieldValue<DateOnly>(3), hoje));

        return Resultado<IReadOnlyList<AlertaVencimento>>.Ok([.. alertas.OrderBy(a => a.Vencimento)]);
    }
}
