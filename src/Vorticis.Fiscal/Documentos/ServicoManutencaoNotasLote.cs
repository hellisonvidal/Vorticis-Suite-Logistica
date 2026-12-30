using Npgsql;
using Vorticis.Application.Seguranca;
using Vorticis.Domain.Comum;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Duplicatas;

namespace Vorticis.Fiscal.Documentos;

/// <summary>Opções para manutenção em lote de notas fiscais (zerar bases/impostos, ajustar CFOP/CST e recalcular valor contábil).</summary>
public sealed record OpcoesManutencaoNotas(
    bool ZerarIcms = false,
    bool ZerarIcmsSt = false,
    bool ZerarIpi = false,
    bool ZerarPis = false,
    bool ZerarCofins = false,
    bool ZerarIss = false,
    bool ZerarRetencoes = false,
    bool RecalcularValorContabil = false,
    string? NovoCfop = null,
    string? NovoCstIcms = null,
    string? NovoCstPis = null,
    string? NovoCstCofins = null)
{
    public bool TemAlgumaAcao =>
        ZerarIcms || ZerarIcmsSt || ZerarIpi || ZerarPis || ZerarCofins || ZerarIss || ZerarRetencoes || RecalcularValorContabil
        || !string.IsNullOrWhiteSpace(NovoCfop) || !string.IsNullOrWhiteSpace(NovoCstIcms)
        || !string.IsNullOrWhiteSpace(NovoCstPis) || !string.IsNullOrWhiteSpace(NovoCstCofins);
}

public sealed record ResultadoManutencaoNotas(int NotasAtualizadas, int ItensAtualizados, string Resumo);

public sealed record NotaPendenteDuplicata(
    long Id,
    DateOnly DataEmissao,
    string Modelo,
    string Numero,
    string Serie,
    string Participante,
    decimal ValorTotal,
    bool JaTemDuplicata);

public sealed record ResultadoGeracaoDuplicatasLote(int Geradas, int Ignoradas, string Resumo);

/// <summary>
/// Manutenção em lote de documentos fiscais (zerar bases de cálculo e tributos, ajustar CFOP/CST)
/// e geração em lote de duplicatas a pagar/receber a partir das notas selecionadas.
/// </summary>
public sealed class ServicoManutencaoNotasLote(NpgsqlDataSource ds, Autorizador autorizador)
{
    public async Task<Resultado<ResultadoManutencaoNotas>> AplicarAsync(
        long empresaId, IReadOnlyCollection<long> documentoIds, OpcoesManutencaoNotas op, long usuarioId, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<ResultadoManutencaoNotas>(usuarioId, empresaId, Permissao.FiscalDocumentosImportar, ct) is { } negado)
            return negado;
        var ids = documentoIds.Distinct().ToArray();
        if (ids.Length == 0)
            return Resultado<ResultadoManutencaoNotas>.Falha("Selecione ao menos uma nota fiscal.");
        if (!op.TemAlgumaAcao)
            return Resultado<ResultadoManutencaoNotas>.Falha("Marque ao menos uma ação de manutenção (ex.: zerar ICMS, PIS, COFINS ou informar CFOP/CST).");

        var cfop = string.IsNullOrWhiteSpace(op.NovoCfop) ? null : new string(op.NovoCfop.Where(char.IsDigit).ToArray());
        if (cfop is not null && cfop.Length != 4)
            return Resultado<ResultadoManutencaoNotas>.Falha("O CFOP deve ter exatamente 4 dígitos.");
        var cstIcms = string.IsNullOrWhiteSpace(op.NovoCstIcms) ? null : op.NovoCstIcms.Trim();
        var cstPis = string.IsNullOrWhiteSpace(op.NovoCstPis) ? null : op.NovoCstPis.Trim();
        var cstCofins = string.IsNullOrWhiteSpace(op.NovoCstCofins) ? null : op.NovoCstCofins.Trim();

        var setsItem = new List<string>();
        var setsDoc = new List<string>();
        var acoes = new List<string>();

        if (op.ZerarIcms)
        {
            setsItem.Add("vl_bc_icms = 0, aliq_icms = 0, vl_icms = 0");
            setsDoc.Add("vl_bc_icms = 0, vl_icms = 0");
            acoes.Add("ICMS zerado");
        }
        if (op.ZerarIcmsSt)
        {
            setsItem.Add("vl_bc_icms_st = 0, vl_icms_st = 0");
            setsDoc.Add("vl_bc_icms_st = 0, vl_icms_st = 0");
            acoes.Add("ICMS-ST zerado");
        }
        if (op.ZerarIpi)
        {
            setsItem.Add("vl_bc_ipi = 0, aliq_ipi = 0, vl_ipi = 0");
            setsDoc.Add("vl_ipi = 0");
            acoes.Add("IPI zerado");
        }
        if (op.ZerarPis)
        {
            setsItem.Add("vl_bc_pis = 0, aliq_pis = 0, vl_pis = 0");
            setsDoc.Add("vl_pis = 0");
            acoes.Add("PIS zerado");
        }
        if (op.ZerarCofins)
        {
            setsItem.Add("vl_bc_cofins = 0, aliq_cofins = 0, vl_cofins = 0");
            setsDoc.Add("vl_cofins = 0");
            acoes.Add("COFINS zerado");
        }
        if (op.ZerarIss)
        {
            setsItem.Add("vl_bc_iss = 0, aliq_iss = 0, vl_iss = 0");
            setsDoc.Add("vl_iss = 0");
            acoes.Add("ISS zerado");
        }
        if (op.ZerarRetencoes)
        {
            setsDoc.Add("vl_ret_pis = 0, vl_ret_cofins = 0, vl_ret_csll = 0, vl_irrf = 0, vl_ret_prev = 0");
            acoes.Add("Retenções zeradas");
        }
        if (cfop is not null)
        {
            setsItem.Add("cfop = @cfop");
            acoes.Add($"CFOP → {cfop}");
        }
        if (cstIcms is not null)
        {
            setsItem.Add("cst_icms = @cstIcms");
            acoes.Add($"CST ICMS → {cstIcms}");
        }
        if (cstPis is not null)
        {
            setsItem.Add("cst_pis = @cstPis");
            acoes.Add($"CST PIS → {cstPis}");
        }
        if (cstCofins is not null)
        {
            setsItem.Add("cst_cofins = @cstCofins");
            acoes.Add($"CST COFINS → {cstCofins}");
        }

        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var itensAtualizados = 0;
        if (setsItem.Count > 0)
        {
            await using var cmdItem = new NpgsqlCommand($"""
                UPDATE fiscal.documento_item i
                   SET {string.Join(", ", setsItem)}
                  FROM fiscal.documento d
                 WHERE i.documento_id = d.id AND d.empresa_id = @e AND d.id = ANY(@ids)
                """, conn, tx);
            cmdItem.Parameters.AddWithValue("e", empresaId);
            cmdItem.Parameters.AddWithValue("ids", ids);
            if (cfop is not null) cmdItem.Parameters.AddWithValue("cfop", cfop);
            if (cstIcms is not null) cmdItem.Parameters.AddWithValue("cstIcms", cstIcms);
            if (cstPis is not null) cmdItem.Parameters.AddWithValue("cstPis", cstPis);
            if (cstCofins is not null) cmdItem.Parameters.AddWithValue("cstCofins", cstCofins);
            itensAtualizados = await cmdItem.ExecuteNonQueryAsync(ct);
        }

        if (op.RecalcularValorContabil)
        {
            await using var cmdRecalc = new NpgsqlCommand("""
                UPDATE fiscal.documento_item i
                   SET valor_contabil = GREATEST(0, valor_produto - valor_desconto + valor_frete + valor_seguro + valor_outras + vl_ipi + vl_icms_st)
                  FROM fiscal.documento d
                 WHERE i.documento_id = d.id AND d.empresa_id = @e AND d.id = ANY(@ids)
                """, conn, tx);
            cmdRecalc.Parameters.AddWithValue("e", empresaId);
            cmdRecalc.Parameters.AddWithValue("ids", ids);
            var nRec = await cmdRecalc.ExecuteNonQueryAsync(ct);
            if (itensAtualizados == 0) itensAtualizados = nRec;
            acoes.Add("Valor contábil recalculado");
        }

        var notasAtualizadas = 0;
        if (setsDoc.Count > 0)
        {
            await using var cmdDoc = new NpgsqlCommand($"""
                UPDATE fiscal.documento
                   SET {string.Join(", ", setsDoc)}
                 WHERE empresa_id = @e AND id = ANY(@ids)
                """, conn, tx);
            cmdDoc.Parameters.AddWithValue("e", empresaId);
            cmdDoc.Parameters.AddWithValue("ids", ids);
            notasAtualizadas = await cmdDoc.ExecuteNonQueryAsync(ct);
        }
        else
        {
            notasAtualizadas = ids.Length;
        }

        await tx.CommitAsync(ct);
        var resumo = $"Manutenção concluída em {notasAtualizadas} nota(s) ({itensAtualizados} item(ns)): {string.Join(", ", acoes)}.";
        return Resultado<ResultadoManutencaoNotas>.Ok(new ResultadoManutencaoNotas(notasAtualizadas, itensAtualizados, resumo));
    }

    /// <summary>Lista notas autorizadas do período indicando quais ainda não possuem duplicata gerada.</summary>
    public async Task<Resultado<IReadOnlyList<NotaPendenteDuplicata>>> ListarNotasParaDuplicataAsync(
        long empresaId, TipoOperacao operacao, DateOnly inicio, DateOnly fim, bool somenteSemDuplicata, long usuarioId, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<IReadOnlyList<NotaPendenteDuplicata>>(usuarioId, empresaId, Permissao.FiscalDocumentosConsultar, ct) is { } negado)
            return negado;

        var opChar = operacao == TipoOperacao.Entrada ? "E" : "S";
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT d.id, d.data_emissao, d.modelo, d.numero, d.serie,
                   COALESCE(p.nome, CASE WHEN d.tipo_operacao = 'E' THEN d.emitente_nome ELSE d.destinatario_nome END, '') AS participante,
                   d.valor_total,
                   EXISTS(SELECT 1 FROM fiscal.duplicata dp WHERE dp.documento_id = d.id) AS tem_dup
              FROM fiscal.documento d
              LEFT JOIN core.participante p ON p.id = d.participante_id
             WHERE d.empresa_id = @e
               AND d.tipo_operacao = @op
               AND d.situacao = 'AUTORIZADA'
               AND d.valor_total > 0
               AND d.data_emissao BETWEEN @ini AND @fim
               AND (@soSem = FALSE OR NOT EXISTS(SELECT 1 FROM fiscal.duplicata dp WHERE dp.documento_id = d.id))
             ORDER BY d.data_emissao, d.numero
            """, conn);
        cmd.Parameters.AddWithValue("e", empresaId);
        cmd.Parameters.AddWithValue("op", opChar);
        cmd.Parameters.AddWithValue("ini", inicio);
        cmd.Parameters.AddWithValue("fim", fim);
        cmd.Parameters.AddWithValue("soSem", somenteSemDuplicata);

        var lista = new List<NotaPendenteDuplicata>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            lista.Add(new NotaPendenteDuplicata(
                r.GetInt64(0),
                r.GetFieldValue<DateOnly>(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetDecimal(6),
                r.GetBoolean(7)));
        }
        return Resultado<IReadOnlyList<NotaPendenteDuplicata>>.Ok(lista);
    }

    /// <summary>Gera duplicatas a pagar ou a receber em lote para as notas selecionadas que ainda não possuem duplicata.</summary>
    public async Task<Resultado<ResultadoGeracaoDuplicatasLote>> GerarDuplicatasLoteAsync(
        long empresaId, IReadOnlyCollection<long> documentoIds, TipoDuplicata tipo, int prazoDias, DateOnly? vencimentoFixo, long usuarioId, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<ResultadoGeracaoDuplicatasLote>(usuarioId, empresaId, Permissao.FiscalDuplicatasManter, ct) is { } negado)
            return negado;
        var ids = documentoIds.Distinct().ToArray();
        if (ids.Length == 0)
            return Resultado<ResultadoGeracaoDuplicatasLote>.Falha("Selecione ao menos uma nota fiscal.");
        if (prazoDias < 0) prazoDias = 0;

        var tipoStr = tipo == TipoDuplicata.Pagar ? "PAGAR" : "RECEBER";
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var docs = new List<(long Id, long? ParticipanteId, string Numero, DateOnly Emissao, decimal Valor)>();
        await using (var cmdSel = new NpgsqlCommand("""
            SELECT d.id, d.participante_id, d.numero, d.data_emissao, d.valor_total
              FROM fiscal.documento d
             WHERE d.empresa_id = @e AND d.id = ANY(@ids) AND d.valor_total > 0
               AND NOT EXISTS(SELECT 1 FROM fiscal.duplicata dp WHERE dp.documento_id = d.id)
            """, conn, tx))
        {
            cmdSel.Parameters.AddWithValue("e", empresaId);
            cmdSel.Parameters.AddWithValue("ids", ids);
            await using var r = await cmdSel.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                docs.Add((r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.GetString(2), r.GetFieldValue<DateOnly>(3), r.GetDecimal(4)));
        }

        var geradas = 0;
        foreach (var d in docs)
        {
            var venc = vencimentoFixo ?? d.Emissao.AddDays(prazoDias);
            if (venc < d.Emissao) venc = d.Emissao;
            await using var cmdIns = new NpgsqlCommand("""
                INSERT INTO fiscal.duplicata
                    (empresa_id, documento_id, participante_id, tipo, parcela, numero_documento, emissao, vencimento, valor, saldo, situacao, origem, criado_por)
                VALUES (@e, @doc, @part, @tipo, '001', @num, @em, @venc, @val, @val, 'ABERTA', 'NOTA', @u)
                ON CONFLICT DO NOTHING
                """, conn, tx);
            cmdIns.Parameters.AddWithValue("e", empresaId);
            cmdIns.Parameters.AddWithValue("doc", d.Id);
            cmdIns.Parameters.AddWithValue("part", (object?)d.ParticipanteId ?? DBNull.Value);
            cmdIns.Parameters.AddWithValue("tipo", tipoStr);
            cmdIns.Parameters.AddWithValue("num", d.Numero);
            cmdIns.Parameters.AddWithValue("em", d.Emissao);
            cmdIns.Parameters.AddWithValue("venc", venc);
            cmdIns.Parameters.AddWithValue("val", d.Valor);
            cmdIns.Parameters.AddWithValue("u", usuarioId);
            geradas += await cmdIns.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        var ignoradas = ids.Length - geradas;
        var resumo = ignoradas > 0
            ? $"{geradas} duplicata(s) gerada(s) em lote ({ignoradas} nota(s) já possuíam duplicata ou tinham valor zerado)."
            : $"{geradas} duplicata(s) gerada(s) em lote com sucesso.";
        return Resultado<ResultadoGeracaoDuplicatasLote>.Ok(new ResultadoGeracaoDuplicatasLote(geradas, ignoradas, resumo));
    }

    /// <summary>Altera a data de vencimento de uma ou mais duplicatas em aberto (individual ou em lote).</summary>
    public async Task<Resultado<int>> AlterarVencimentoDuplicatasAsync(
        long empresaId, IReadOnlyCollection<long> duplicataIds, DateOnly novoVencimento, long usuarioId, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<int>(usuarioId, empresaId, Permissao.FiscalDuplicatasManter, ct) is { } negado)
            return negado;
        var ids = duplicataIds.Distinct().ToArray();
        if (ids.Length == 0)
            return Resultado<int>.Falha("Selecione ou marque ao menos uma duplicata.");

        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var erros = new List<string>();
        await using (var cmdVal = new NpgsqlCommand("""
            SELECT numero_documento || '/' || parcela, emissao, situacao
              FROM fiscal.duplicata
             WHERE empresa_id = @e AND id = ANY(@ids)
            """, conn, tx))
        {
            cmdVal.Parameters.AddWithValue("e", empresaId);
            cmdVal.Parameters.AddWithValue("ids", ids);
            await using var r = await cmdVal.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                var doc = r.GetString(0);
                var emissao = r.GetFieldValue<DateOnly>(1);
                var sit = r.GetString(2);
                if (sit is not ("ABERTA" or "PARCIAL"))
                    erros.Add($"Duplicata {doc} está {sit.ToLowerInvariant()} e não pode ter o vencimento alterado.");
                else if (novoVencimento < emissao)
                    erros.Add($"Duplicata {doc}: o novo vencimento ({novoVencimento:dd/MM/yyyy}) não pode ser anterior à emissão ({emissao:dd/MM/yyyy}).");
            }
        }
        if (erros.Count > 0) return Resultado<int>.Falha(erros);

        await using var cmdUpd = new NpgsqlCommand("""
            UPDATE fiscal.duplicata
               SET vencimento = @venc, atualizado_em = now()
             WHERE empresa_id = @e AND id = ANY(@ids) AND situacao IN ('ABERTA', 'PARCIAL')
            """, conn, tx);
        cmdUpd.Parameters.AddWithValue("e", empresaId);
        cmdUpd.Parameters.AddWithValue("ids", ids);
        cmdUpd.Parameters.AddWithValue("venc", novoVencimento);
        var alteradas = await cmdUpd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        if (alteradas == 0)
            return Resultado<int>.Falha("Nenhuma duplicata em aberto encontrada para alteração.");
        return Resultado<int>.Ok(alteradas);
    }
}
