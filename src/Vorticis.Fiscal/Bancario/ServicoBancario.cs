using Npgsql;
using Vorticis.Application.Seguranca;
using Vorticis.Domain.Comum;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Postgres;

namespace Vorticis.Fiscal.Bancario;

public sealed record ConfiguracaoBancaria(
    string CodigoBanco = "001",
    string Agencia = "0001",
    string Conta = "00001",
    string Carteira = "17",
    string? Convenio = null,
    string? ChavePix = null,
    string CidadePix = "SAO PAULO",
    int UltimoLoteCnab = 0);

public sealed record MovimentoExtrato(
    long Id, string Origem, string FitId, DateOnly Data, string Historico, decimal Valor, char Tipo, long? DuplicataId, DateTimeOffset? ConciliadoEm);

/// <summary>
/// Serviço bancário da empresa: parâmetros de conta/Pix, geração de remessa CNAB 240/400 das duplicatas a receber em aberto,
/// geração de Pix Copia e Cola (BR Code) e importação/conciliação de extratos OFX e CSV.
/// </summary>
public sealed class ServicoBancario(NpgsqlDataSource ds, Autorizador autorizador)
{
    public async Task<Resultado<ConfiguracaoBancaria>> ConfiguracaoAsync(long empresa, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<ConfiguracaoBancaria>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } n) return n;
        await using var cmd = ds.CreateCommand("""
            SELECT codigo_banco, agencia, conta, carteira, convenio, chave_pix, cidade_pix, ultimo_lote_cnab
              FROM fiscal.conta_bancaria_config WHERE empresa_id = @e
            """).Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? Resultado<ConfiguracaoBancaria>.Ok(new ConfiguracaoBancaria(
                r.GetString(0).Trim(), r.GetString(1), r.GetString(2), r.GetString(3), r.Texto(4), r.Texto(5), r.GetString(6), r.GetInt32(7)))
            : Resultado<ConfiguracaoBancaria>.Ok(new ConfiguracaoBancaria());
    }

    public async Task<Resultado> GravarConfiguracaoAsync(long empresa, ConfiguracaoBancaria c, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<bool>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } n) return Resultado.Falha(n.Erros);
        var bco = new string((c.CodigoBanco ?? "").Where(char.IsAsciiDigit).ToArray());
        if (bco.Length != 3) return Resultado.Falha("Código do banco deve ter 3 dígitos (ex.: 001, 033, 237, 341, 756).");
        if (string.IsNullOrWhiteSpace(c.Agencia) || string.IsNullOrWhiteSpace(c.Conta))
            return Resultado.Falha("Informe agência e conta bancária.");
        await Sql.TraduzirErrosAsync(async () =>
        {
            await using var con = await ds.OpenConnectionAsync(ct);
            await using var tx = await con.BeginTransactionAsync(ct);
            await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO fiscal.conta_bancaria_config (empresa_id, codigo_banco, agencia, conta, carteira, convenio, chave_pix, cidade_pix)
                VALUES (@e, @b, @ag, @ct, @ca, @cv, @pix, @cid)
                ON CONFLICT (empresa_id) DO UPDATE
                   SET codigo_banco = EXCLUDED.codigo_banco, agencia = EXCLUDED.agencia, conta = EXCLUDED.conta,
                       carteira = EXCLUDED.carteira, convenio = EXCLUDED.convenio, chave_pix = EXCLUDED.chave_pix,
                       cidade_pix = EXCLUDED.cidade_pix, atualizado_em = now()
                """, con, tx)
                .Com("e", empresa).Com("b", bco).Com("ag", c.Agencia.Trim()).Com("ct", c.Conta.Trim())
                .Com("ca", string.IsNullOrWhiteSpace(c.Carteira) ? "17" : c.Carteira.Trim())
                .ComTexto("cv", string.IsNullOrWhiteSpace(c.Convenio) ? null : c.Convenio.Trim())
                .ComTexto("pix", string.IsNullOrWhiteSpace(c.ChavePix) ? null : c.ChavePix.Trim())
                .Com("cid", string.IsNullOrWhiteSpace(c.CidadePix) ? "SAO PAULO" : c.CidadePix.Trim());
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        });
        return Resultado.Ok();
    }

    public async Task<Resultado<string>> GerarPixAsync(long empresa, decimal valor, string? txId, string? descricao, long usuario, CancellationToken ct = default)
    {
        var cfg = await ConfiguracaoAsync(empresa, usuario, ct);
        if (!cfg.Sucesso) return Resultado<string>.Falha(cfg.Erros);
        if (string.IsNullOrWhiteSpace(cfg.Valor.ChavePix))
            return Resultado<string>.Falha("Configure a chave Pix da empresa antes de gerar o QR Code / Copia e Cola.");
        await using var cmd = ds.CreateCommand("SELECT razao_social FROM core.empresa WHERE id = @e").Com("e", empresa);
        var razao = (string?)await cmd.ExecuteScalarAsync(ct) ?? "EMPRESA";
        try
        {
            return Resultado<string>.Ok(IntegracaoBancaria.GerarPixBrCode(cfg.Valor.ChavePix, razao, cfg.Valor.CidadePix, valor, txId, descricao));
        }
        catch (ArgumentException ex) { return Resultado<string>.Falha(ex.Message); }
    }

    /// <summary>Gera arquivo de remessa CNAB 240 ou CNAB 400 com as duplicatas a receber em aberto da empresa.</summary>
    public async Task<Resultado<(string NomeArquivo, string Conteudo, int Quantidade)>> GerarRemessaCnabAsync(
        long empresa, int layout, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<(string, string, int)>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } n) return n;
        if (layout is not (240 or 400)) return Resultado<(string, string, int)>.Falha("Layout CNAB inválido (use 240 ou 400).");
        var cfgRes = await ConfiguracaoAsync(empresa, usuario, ct);
        if (!cfgRes.Sucesso) return Resultado<(string, string, int)>.Falha(cfgRes.Erros);
        var cfg = cfgRes.Valor;

        string cnpj, razao;
        await using (var eCmd = ds.CreateCommand("SELECT cnpj, razao_social FROM core.empresa WHERE id = @e").Com("e", empresa))
        await using (var er = await eCmd.ExecuteReaderAsync(ct))
        {
            if (!await er.ReadAsync(ct)) return Resultado<(string, string, int)>.Falha("Empresa não encontrada.");
            cnpj = er.GetString(0); razao = er.GetString(1);
        }

        var titulos = new List<TituloCnab>();
        await using (var tCmd = ds.CreateCommand("""
            SELECT d.id, d.numero, d.vencimento, d.valor, COALESCE(p.cnpj_cpf, ''), COALESCE(p.nome, 'CLIENTE'), d.data_emissao
              FROM fiscal.duplicata d
              LEFT JOIN core.participante p ON p.id = d.participante_id
             WHERE d.empresa_id = @e AND d.tipo = 'RECEBER' AND d.situacao = 'ABERTA'
             ORDER BY d.vencimento, d.id LIMIT 500
            """).Com("e", empresa))
        await using (var tr = await tCmd.ExecuteReaderAsync(ct))
            while (await tr.ReadAsync(ct))
                titulos.Add(new TituloCnab(tr.GetInt64(0).ToString(), tr.GetString(1), tr.GetFieldValue<DateOnly>(2),
                                           tr.GetDecimal(3), tr.GetString(4), tr.GetString(5), tr.GetFieldValue<DateOnly>(6)));

        if (titulos.Count == 0) return Resultado<(string, string, int)>.Falha("Não há duplicatas a receber em aberto para gerar remessa CNAB.");

        var lote = cfg.UltimoLoteCnab + 1;
        var conteudo = layout == 240
            ? IntegracaoBancaria.GerarRemessaCnab240(cfg.CodigoBanco, cfg.Agencia, cfg.Conta, cnpj, razao, lote, titulos)
            : IntegracaoBancaria.GerarRemessaCnab400(cfg.CodigoBanco, cfg.Agencia, cfg.Conta, cnpj, razao, lote, titulos);

        await using (var up = ds.CreateCommand("""
            INSERT INTO fiscal.conta_bancaria_config (empresa_id, ultimo_lote_cnab) VALUES (@e, @l)
            ON CONFLICT (empresa_id) DO UPDATE SET ultimo_lote_cnab = @l, atualizado_em = now()
            """).Com("e", empresa).Com("l", lote))
            await up.ExecuteNonQueryAsync(ct);

        return Resultado<(string, string, int)>.Ok(($"CNAB{layout}-Lote{lote:0000}.rem", conteudo, titulos.Count));
    }

    /// <summary>Importa extrato OFX ou CSV ignorando lançamentos já importados (por FITID) e tenta vincular automaticamente a duplicatas abertas de mesmo valor/data.</summary>
    public async Task<Resultado<(int Importados, int Conciliados)>> ImportarExtratoAsync(
        long empresa, string origem, string conteudo, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<(int, int)>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } n) return n;
        var orig = (origem ?? "").Trim().ToUpperInvariant();
        var movs = orig == "OFX" ? IntegracaoBancaria.LerExtratoOfx(conteudo)
                 : orig == "CSV" ? IntegracaoBancaria.LerExtratoCsv(conteudo)
                 : [];
        if (movs.Count == 0) return Resultado<(int, int)>.Falha("Nenhum lançamento válido encontrado no extrato informado.");

        int imp = 0, conc = 0;
        await using var con = await ds.OpenConnectionAsync(ct);
        await using var tx = await con.BeginTransactionAsync(ct);
        await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
        foreach (var m in movs)
        {
            long? dupId = null;
            var tipoDup = m.Tipo == 'C' ? "RECEBER" : "PAGAR";
            await using (var find = new NpgsqlCommand("""
                SELECT id FROM fiscal.duplicata
                 WHERE empresa_id = @e AND tipo = @t AND situacao = 'ABERTA' AND valor = @v
                   AND vencimento BETWEEN @d1 AND @d2
                 ORDER BY abs(vencimento - @d) LIMIT 1
                """, con, tx).Com("e", empresa).Com("t", tipoDup).Com("v", m.Valor)
                .Com("d", m.Data).Com("d1", m.Data.AddDays(-5)).Com("d2", m.Data.AddDays(5)))
            {
                var found = await find.ExecuteScalarAsync(ct);
                if (found is long lid) dupId = lid;
            }

            await using var ins = new NpgsqlCommand("""
                INSERT INTO fiscal.extrato_movimento (empresa_id, origem, fitid, data_movimento, historico, valor, tipo, duplicata_id, conciliado_em, importado_por)
                VALUES (@e, @o, @f, @d, @h, @v, @t, @dup, @cem, @u)
                ON CONFLICT (empresa_id, fitid) DO NOTHING
                """, con, tx)
                .Com("e", empresa).Com("o", orig).Com("f", m.FitId).Com("d", m.Data)
                .Com("h", m.Historico.Length > 240 ? m.Historico[..240] : m.Historico)
                .Com("v", m.Valor).Com("t", m.Tipo.ToString()).Com("dup", dupId is null ? DBNull.Value : dupId.Value)
                .Com("cem", dupId is null ? DBNull.Value : DateTimeOffset.UtcNow).Com("u", usuario);
            var nLinhas = await ins.ExecuteNonQueryAsync(ct);
            if (nLinhas > 0)
            {
                imp++;
                if (dupId is not null) conc++;
            }
        }
        await tx.CommitAsync(ct);
        return Resultado<(int, int)>.Ok((imp, conc));
    }

    public async Task<Resultado<IReadOnlyList<MovimentoExtrato>>> ListarExtratoAsync(long empresa, long usuario, int limite = 300, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<IReadOnlyList<MovimentoExtrato>>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } n) return n;
        var lista = new List<MovimentoExtrato>();
        await using var cmd = ds.CreateCommand("""
            SELECT id, origem, fitid, data_movimento, historico, valor, tipo, duplicata_id, conciliado_em
              FROM fiscal.extrato_movimento WHERE empresa_id = @e ORDER BY data_movimento DESC, id DESC LIMIT @l
            """).Com("e", empresa).Com("l", limite);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            lista.Add(new MovimentoExtrato(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetFieldValue<DateOnly>(3),
                                           r.GetString(4), r.GetDecimal(5), r.GetString(6)[0],
                                           r.IsDBNull(7) ? null : r.GetInt64(7),
                                           r.IsDBNull(8) ? null : r.GetFieldValue<DateTimeOffset>(8)));
        return Resultado<IReadOnlyList<MovimentoExtrato>>.Ok(lista);
    }
}
