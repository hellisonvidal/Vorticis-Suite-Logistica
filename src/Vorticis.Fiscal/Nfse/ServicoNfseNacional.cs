using System.Security.Cryptography.X509Certificates;
using Npgsql;
using NpgsqlTypes;
using Vorticis.Application.Relatorios;
using Vorticis.Application.Seguranca;
using Vorticis.Domain.Comum;
using Vorticis.Domain.Seguranca;
using Vorticis.Fiscal.Documentos;
using Vorticis.Fiscal.Postgres;
using Vorticis.Fiscal.Sefaz;
using Vorticis.Infra.Relatorios;

namespace Vorticis.Fiscal.Nfse;

/// <summary>Configuração da emissão de NFS-e nacional da empresa (Configurações › Parâmetros de emissão).</summary>
public sealed record ConfiguracaoNfse(
    int Ambiente = 2, int Serie = 1, long ProximoNumero = 1, string? CodigoMunicipioEmissor = null, string? InscricaoMunicipal = null,
    int OptanteSimples = 3, int RegimeEspecial = 0, string? CodigoTribNacional = null, decimal AliquotaIss = 0, bool IncluirIbsCbs = true);

/// <summary>Pedido de emissão: o que o usuário digita na tela (o resto vem da configuração e da empresa).</summary>
public sealed record NovaNfse(
    TomadorDps Tomador, string Descricao, decimal Valor, DateOnly Competencia, string? CodigoTribNacional = null, decimal? AliquotaIss = null,
    int RetencaoIss = 1, string? CodigoMunicipioPrestacao = null);

public sealed record NfseEmitida(
    long Id, int Ambiente, int Serie, long NumeroDps, string Chave, DateTimeOffset Emissao, DateOnly Competencia, string TomadorDocumento, string TomadorNome,
    string Descricao, decimal Valor, decimal AliquotaIss, bool Cancelada, DateTimeOffset? CanceladaEm, string? MotivoCancelamento,
    decimal Ibs = 0, decimal Cbs = 0);

/// <summary>Resultado de emitir: a nota e, quando a escrituração fiscal falhar, um aviso (a nota já está autorizada na Sefin).</summary>
public sealed record ResultadoEmissaoNfse(NfseEmitida Nota, string? Aviso);

/// <summary>
/// Emissão e cancelamento de NFS-e pelo padrão nacional (Sefin Nacional). Ambiente padrão: produção restrita; a troca para produção é uma
/// escolha explícita na configuração. A nota autorizada é escriturada no Fiscal pelo mesmo importador de XML (livros, apurações e contabilização).
/// </summary>
public sealed class ServicoNfseNacional(NpgsqlDataSource ds, Autorizador autorizador, ServicoDocumentosFiscais documentos)
{
    private const string VersaoApp = "Vorticis 0.5";

    private async Task<(string? Cnpj, string? Municipio, string? Im)> EmpresaAsync(long empresa, CancellationToken ct)
    {
        await using var cmd = ds.CreateCommand("SELECT cnpj, cod_municipio_ibge, inscricao_municipal FROM core.empresa WHERE id = @e").Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.Texto(0), r.Texto(1), r.Texto(2)) : (null, null, null);
    }

    public async Task<Resultado<ConfiguracaoNfse>> ConfiguracaoAsync(long empresa, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<ConfiguracaoNfse>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return negado;
        await using var cmd = ds.CreateCommand("""
            SELECT ambiente, serie, proximo_numero, cod_municipio_emissor, inscricao_municipal, optante_simples, regime_especial,
                   codigo_trib_nacional, aliquota_iss, incluir_ibs_cbs
              FROM fiscal.nfse_configuracao WHERE empresa_id = @e
            """).Com("e", empresa);
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct))
                return Resultado<ConfiguracaoNfse>.Ok(new ConfiguracaoNfse(
                    r.GetInt16(0), r.GetInt32(1), r.GetInt64(2), r.Texto(3), r.Texto(4), r.GetInt16(5), r.GetInt16(6), r.Texto(7), r.GetDecimal(8), r.GetBoolean(9)));
        var (_, municipio, im) = await EmpresaAsync(empresa, ct);   // ainda não configurada: sugere o município e a inscrição do cadastro da empresa
        return Resultado<ConfiguracaoNfse>.Ok(new ConfiguracaoNfse(CodigoMunicipioEmissor: municipio, InscricaoMunicipal: im));
    }

    public async Task<Resultado> GravarConfiguracaoAsync(long empresa, ConfiguracaoNfse c, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<bool>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } negado) return Resultado.Falha(negado.Erros);
        var erros = new List<string>();
        if (c.Ambiente is not (1 or 2)) erros.Add("Ambiente inválido (1 = produção, 2 = produção restrita).");
        if (c.Serie is < 1 or > 99999) erros.Add("A série deve estar entre 1 e 99999.");
        if (c.ProximoNumero < 1) erros.Add("O próximo número da DPS deve ser maior que zero.");
        var mun = Digitos(c.CodigoMunicipioEmissor);
        if (mun.Length != 7) erros.Add("Informe o código IBGE do município emissor (7 dígitos).");
        if (c.OptanteSimples is < 1 or > 3) erros.Add("Informe se a empresa é optante do Simples Nacional.");
        if (c.RegimeEspecial is < 0 or > 6) erros.Add("Regime especial de tributação inválido.");
        var trib = Digitos(c.CodigoTribNacional);
        if (trib.Length is not (0 or 6)) erros.Add("O código de tributação nacional tem 6 dígitos (ex.: 070101).");
        if (c.AliquotaIss is < 0 or > 5) erros.Add("A alíquota do ISS deve estar entre 0% e 5%.");
        if (erros.Count > 0) return Resultado.Falha(erros);

        try
        {
            await Sql.TraduzirErrosAsync(async () =>
            {
                await using var con = await ds.OpenConnectionAsync(ct);
                await using var tx = await con.BeginTransactionAsync(ct);
                await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
                await using var cmd = new NpgsqlCommand("""
                    INSERT INTO fiscal.nfse_configuracao (empresa_id, ambiente, serie, proximo_numero, cod_municipio_emissor, inscricao_municipal, optante_simples,
                                                          regime_especial, codigo_trib_nacional, aliquota_iss, incluir_ibs_cbs)
                    VALUES (@e, @amb, @s, @n, @mun, @im, @op, @re, @ct, @al, @ibs)
                    ON CONFLICT (empresa_id) DO UPDATE SET
                        ambiente = EXCLUDED.ambiente, serie = EXCLUDED.serie, proximo_numero = EXCLUDED.proximo_numero,
                        cod_municipio_emissor = EXCLUDED.cod_municipio_emissor, inscricao_municipal = EXCLUDED.inscricao_municipal,
                        optante_simples = EXCLUDED.optante_simples, regime_especial = EXCLUDED.regime_especial,
                        codigo_trib_nacional = EXCLUDED.codigo_trib_nacional, aliquota_iss = EXCLUDED.aliquota_iss,
                        incluir_ibs_cbs = EXCLUDED.incluir_ibs_cbs
                    """, con, tx)
                    .Com("e", empresa).Com("amb", (short)c.Ambiente).Com("s", c.Serie).Com("n", c.ProximoNumero).Com("mun", mun)
                    .ComTexto("im", Digitos(c.InscricaoMunicipal)).Com("op", (short)c.OptanteSimples).Com("re", (short)c.RegimeEspecial)
                    .Com("ct", NpgsqlDbType.Char, trib.Length == 0 ? null : trib).Com("al", c.AliquotaIss).Com("ibs", c.IncluirIbsCbs);
                await cmd.ExecuteNonQueryAsync(ct);
                await tx.CommitAsync(ct);
                return true;
            });
            return Resultado.Ok();
        }
        catch (ViolacaoRegraException ex) { return Resultado.Falha(ex.Message); }
    }

    private static string Digitos(string? s) => new((s ?? "").Where(char.IsAsciiDigit).ToArray());

    /// <summary>Gera, assina e transmite a DPS; se autorizada, grava a nota, avança a numeração e a escritura no Fiscal.</summary>
    public async Task<Resultado<ResultadoEmissaoNfse>> EmitirAsync(long empresa, NovaNfse n, X509Certificate2 certificado, long usuario,
                                                                    IClienteNfseNacional? cliente = null, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<ResultadoEmissaoNfse>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } negado) return negado;
        var rc = await ConfiguracaoAsync(empresa, usuario, ct);
        if (!rc.Sucesso) return Resultado<ResultadoEmissaoNfse>.Falha(rc.Erros);
        var cfg = rc.Valor;
        var (cnpj, municipioEmpresa, _) = await EmpresaAsync(empresa, ct);
        if (cnpj is null) return Resultado<ResultadoEmissaoNfse>.Falha("Empresa não encontrada.");
        if (Digitos(cfg.CodigoMunicipioEmissor).Length != 7)
            return Resultado<ResultadoEmissaoNfse>.Falha("Antes de emitir, preencha os parâmetros da NFS-e em Configurações › Parâmetros de emissão.");

        TributosIbsCbsFiscal? ibsCbs = null;
        if (cfg.IncluirIbsCbs && await CalculadoraIbsCbsFiscal.ConsultarParametroLegalAsync(ds, CalculadoraIbsCbsFiscal.ChaveNfse, n.Competencia, ct) is { IncluirNoXml: true } pIbs)
            ibsCbs = CalculadoraIbsCbsFiscal.Calcular(n.Valor, pIbs);

        var trib = Digitos(n.CodigoTribNacional).Length == 6 ? Digitos(n.CodigoTribNacional) : Digitos(cfg.CodigoTribNacional);
        var dados = new DadosDps(
            cfg.Ambiente, Digitos(cfg.CodigoMunicipioEmissor), cfg.Serie, cfg.ProximoNumero, DateTimeOffset.Now, n.Competencia,
            new PrestadorDps(cnpj, cfg.InscricaoMunicipal, cfg.OptanteSimples, cfg.RegimeEspecial), n.Tomador,
            Digitos(n.CodigoMunicipioPrestacao).Length == 7 ? Digitos(n.CodigoMunicipioPrestacao) : Digitos(municipioEmpresa ?? cfg.CodigoMunicipioEmissor),
            trib, n.Descricao, n.Valor, 1, n.RetencaoIss, n.AliquotaIss ?? cfg.AliquotaIss, VersaoApp, ibsCbs);
        var erros = GeradorNfseNacional.Validar(dados);
        if (erros.Count > 0) return Resultado<ResultadoEmissaoNfse>.Falha(erros);

        var (idDps, xmlDps) = GeradorNfseNacional.GerarDps(dados);
        var assinada = GeradorNfseNacional.Assinar(xmlDps, "infDPS", certificado);

        using var proprio = cliente is null ? ClienteNfseNacional.Criar(certificado) : null;
        var cli = cliente ?? proprio!;
        RespostaNfse resp;
        try { resp = await cli.EmitirAsync(cfg.Ambiente, assinada, ct); }
        catch (ErroComunicacaoSefaz ex)
        {
            await RegistrarAsync(empresa, "EMISSAO", cfg.Ambiente, idDps, null, false, ex.Message, assinada, null, usuario, ct);
            return Resultado<ResultadoEmissaoNfse>.Falha(ex.Message);
        }
        await RegistrarAsync(empresa, "EMISSAO", cfg.Ambiente, idDps, resp.ChaveAcesso, resp.Sucesso,
                             resp.Sucesso ? "NFS-e autorizada." : string.Join(" | ", resp.Erros), assinada, resp.Json, usuario, ct);
        if (!resp.Sucesso) return Resultado<ResultadoEmissaoNfse>.Falha(["A Sefin Nacional rejeitou a DPS:", .. resp.Erros]);
        if (resp.ChaveAcesso is not { Length: 50 } chave || resp.XmlNfse is null)
            return Resultado<ResultadoEmissaoNfse>.Falha("A Sefin Nacional autorizou a DPS, mas não devolveu a chave de acesso da NFS-e. Consulte o Emissor Nacional antes de emitir de novo.");

        NfseEmitida nota;
        try
        {
            nota = await Sql.TraduzirErrosAsync(async () =>
            {
                await using var con = await ds.OpenConnectionAsync(ct);
                await using var tx = await con.BeginTransactionAsync(ct);
                await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
                long id;
                await using (var ins = new NpgsqlCommand("""
                    INSERT INTO fiscal.nfse_emitida (empresa_id, ambiente, serie, numero_dps, id_dps, chave, emissao, competencia, tomador_documento, tomador_nome, tomador_email,
                                                     codigo_trib_nacional, descricao, valor_servico, aliquota_iss, retencao_iss,
                                                     ibs_uf_pct, ibs_mun_pct, ibs, cbs_pct, cbs, cst_ibs_cbs, class_trib_ibs_cbs,
                                                     xml_dps, xml_nfse, emitida_por)
                    VALUES (@e, @amb, @s, @n, @idd, @ch, @em, @comp, @td, @tn, @te, @ct, @de, @v, @al, @ret,
                            @iuf, @imun, @ibs, @cpct, @cbs, @icst, @icls, @xd, @xn, @u)
                    RETURNING id
                    """, con, tx)
                    .Com("e", empresa).Com("amb", (short)cfg.Ambiente).Com("s", cfg.Serie).Com("n", cfg.ProximoNumero).Com("idd", idDps).Com("ch", NpgsqlDbType.Char, chave)
                    .Com("em", dados.Emissao).Com("comp", dados.Competencia).Com("td", Digitos(n.Tomador.Documento)).Com("tn", n.Tomador.Nome.Trim())
                    .ComTexto("te", n.Tomador.Email).Com("ct", NpgsqlDbType.Char, trib).Com("de", n.Descricao.Trim()).Com("v", n.Valor)
                    .Com("al", dados.AliquotaIss).Com("ret", (short)n.RetencaoIss)
                    .Com("iuf", ibsCbs?.IbsUfPct ?? 0m).Com("imun", ibsCbs?.IbsMunPct ?? 0m).Com("ibs", ibsCbs?.IbsTotal ?? 0m)
                    .Com("cpct", ibsCbs?.CbsPct ?? 0m).Com("cbs", ibsCbs?.Cbs ?? 0m).ComTexto("icst", ibsCbs?.Cst).ComTexto("icls", ibsCbs?.ClassTrib)
                    .Com("xd", assinada).Com("xn", resp.XmlNfse).Com("u", usuario))
                    id = (long)(await ins.ExecuteScalarAsync(ct))!;
                // a numeração só avança com a nota autorizada: DPS rejeitada pode ser reenviada com o mesmo número
                await using (var seq = new NpgsqlCommand("""
                    UPDATE fiscal.nfse_configuracao SET proximo_numero = GREATEST(proximo_numero, @n + 1) WHERE empresa_id = @e
                    """, con, tx).Com("n", cfg.ProximoNumero).Com("e", empresa))
                    await seq.ExecuteNonQueryAsync(ct);
                await tx.CommitAsync(ct);
                return new NfseEmitida(id, cfg.Ambiente, cfg.Serie, cfg.ProximoNumero, chave, dados.Emissao, dados.Competencia, Digitos(n.Tomador.Documento),
                                       n.Tomador.Nome.Trim(), n.Descricao.Trim(), n.Valor, dados.AliquotaIss, false, null, null, ibsCbs?.IbsTotal ?? 0m, ibsCbs?.Cbs ?? 0m);
            });
        }
        catch (ViolacaoRegraException ex)
        {
            return Resultado<ResultadoEmissaoNfse>.Falha($"A NFS-e foi autorizada (chave {chave}), mas não pôde ser gravada: {ex.Message}");
        }

        string? aviso = null;
        var imp = await documentos.ImportarAsync(empresa, [new ArquivoXml($"NFSe-{chave}.xml", System.Text.Encoding.UTF8.GetBytes(resp.XmlNfse))], usuario, ct: ct);
        if (!imp.Sucesso) aviso = "A NFS-e foi emitida, mas não foi escriturada no Fiscal: " + string.Join(" ", imp.Erros);
        else if (imp.Valor.Arquivos.FirstOrDefault(a => a.Situacao is not (SituacaoImportacao.Importado or SituacaoImportacao.Duplicado)) is { } ruim)
            aviso = "A NFS-e foi emitida, mas não foi escriturada no Fiscal: " + ruim.Mensagem;
        return Resultado<ResultadoEmissaoNfse>.Ok(new ResultadoEmissaoNfse(nota, aviso));
    }

    /// <summary>Cancelamento (evento 101101) de uma NFS-e autorizada; também cancela o documento escriturado no Fiscal.</summary>
    public async Task<Resultado> CancelarAsync(long empresa, long id, int motivo, string justificativa, X509Certificate2 certificado, long usuario,
                                               IClienteNfseNacional? cliente = null, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<bool>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } negado) return Resultado.Falha(negado.Erros);
        string chave; int ambiente; bool jaCancelada; string? cnpj;
        await using (var cmd = ds.CreateCommand("""
            SELECT n.chave, n.ambiente, n.situacao = 'CANCELADA', e.cnpj
              FROM fiscal.nfse_emitida n JOIN core.empresa e ON e.id = n.empresa_id WHERE n.id = @i AND n.empresa_id = @e
            """).Com("i", id).Com("e", empresa))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return Resultado.Falha("NFS-e não encontrada.");
            chave = r.GetString(0).Trim(); ambiente = r.GetInt16(1); jaCancelada = r.GetBoolean(2); cnpj = r.Texto(3);
        }
        if (jaCancelada) return Resultado.Falha("Esta NFS-e já está cancelada.");

        string pedido;
        try { pedido = GeradorNfseNacional.Assinar(GeradorNfseNacional.GerarPedidoCancelamento(ambiente, cnpj!, chave, motivo, justificativa, DateTimeOffset.Now, VersaoApp).Xml, "infPedReg", certificado); }
        catch (ArgumentException ex) { return Resultado.Falha(ex.Message); }

        using var proprio = cliente is null ? ClienteNfseNacional.Criar(certificado) : null;
        var cli = cliente ?? proprio!;
        RespostaEventoNfse resp;
        try { resp = await cli.CancelarAsync(ambiente, chave, pedido, ct); }
        catch (ErroComunicacaoSefaz ex)
        {
            await RegistrarAsync(empresa, "CANCELAMENTO", ambiente, null, chave, false, ex.Message, pedido, null, usuario, ct);
            return Resultado.Falha(ex.Message);
        }
        await RegistrarAsync(empresa, "CANCELAMENTO", ambiente, null, chave, resp.Sucesso, resp.Sucesso ? "Cancelamento registrado." : string.Join(" | ", resp.Erros), pedido, resp.Json, usuario, ct);
        if (!resp.Sucesso) return Resultado.Falha(["A Sefin Nacional recusou o cancelamento:", .. resp.Erros]);

        await Sql.TraduzirErrosAsync(async () =>
        {
            await using var con = await ds.OpenConnectionAsync(ct);
            await using var tx = await con.BeginTransactionAsync(ct);
            await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
            await using (var up = new NpgsqlCommand("""
                UPDATE fiscal.nfse_emitida SET situacao = 'CANCELADA', xml_cancelamento = @x, motivo_cancelamento = @m, cancelada_em = now()
                 WHERE id = @i AND empresa_id = @e
                """, con, tx).Com("x", resp.XmlEvento).Com("m", justificativa.Trim()).Com("i", id).Com("e", empresa))
                await up.ExecuteNonQueryAsync(ct);
            await using (var doc = new NpgsqlCommand("""
                UPDATE fiscal.documento SET situacao = 'CANCELADA' WHERE empresa_id = @e AND chave_acesso = @c
                """, con, tx).Com("e", empresa).Com("c", chave))
                await doc.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        });
        return Resultado.Ok();
    }

    public async Task<Resultado<IReadOnlyList<NfseEmitida>>> ListarAsync(long empresa, long usuario, int limite = 500, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<IReadOnlyList<NfseEmitida>>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return negado;
        await using var cmd = ds.CreateCommand("""
            SELECT id, ambiente, serie, numero_dps, chave, emissao, competencia, tomador_documento, tomador_nome, descricao, valor_servico, aliquota_iss,
                   situacao = 'CANCELADA', cancelada_em, motivo_cancelamento, ibs, cbs
              FROM fiscal.nfse_emitida WHERE empresa_id = @e ORDER BY emissao DESC, id DESC LIMIT @l
            """).Com("e", empresa).Com("l", limite);
        var lista = new List<NfseEmitida>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            lista.Add(new NfseEmitida(r.GetInt64(0), r.GetInt16(1), r.GetInt32(2), r.GetInt64(3), r.GetString(4).Trim(), r.GetFieldValue<DateTimeOffset>(5), r.GetFieldValue<DateOnly>(6),
                                      r.GetString(7), r.GetString(8), r.GetString(9), r.GetDecimal(10), r.GetDecimal(11), r.GetBoolean(12),
                                      r.IsDBNull(13) ? null : r.GetFieldValue<DateTimeOffset>(13), r.Texto(14), r.GetDecimal(15), r.GetDecimal(16)));
        return Resultado<IReadOnlyList<NfseEmitida>>.Ok(lista);
    }

    /// <summary>XML da NFS-e autorizada (o que o tomador recebe).</summary>
    public async Task<Resultado<(string Nome, string Xml)>> ObterXmlAsync(long empresa, long id, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<(string, string)>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return negado;
        await using var cmd = ds.CreateCommand("SELECT chave, xml_nfse FROM fiscal.nfse_emitida WHERE id = @i AND empresa_id = @e").Com("i", id).Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Resultado<(string, string)>.Ok(($"NFSe-{r.GetString(0).Trim()}.xml", r.GetString(1))) : Resultado<(string, string)>.Falha("NFS-e não encontrada.");
    }

    /// <summary>Gera o DANFSE (Documento Auxiliar da NFS-e Padrão Nacional) em PDF.</summary>
    public async Task<Resultado<(string Nome, byte[] Pdf)>> DanfsePdfAsync(
        long empresa, long id, string empresaDescricao, string emitidoPor, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<(string, byte[])>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return negado;
        await using var cmd = ds.CreateCommand("""
            SELECT ambiente, serie, numero_dps, chave, emissao, competencia, tomador_documento, tomador_nome,
                   descricao, valor_servico, aliquota_iss, situacao, ibs, cbs
              FROM fiscal.nfse_emitida WHERE id = @i AND empresa_id = @e
            """).Com("i", id).Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return Resultado<(string, byte[])>.Falha("NFS-e não encontrada.");

        int amb = r.GetInt16(0), serie = r.GetInt32(1);
        long numDps = r.GetInt64(2);
        string chave = r.GetString(3).Trim(), tomDoc = r.GetString(6), tomNome = r.GetString(7),
               desc = r.GetString(8), sit = r.GetString(11);
        var emissao = r.GetFieldValue<DateTimeOffset>(4);
        var comp = r.GetFieldValue<DateOnly>(5);
        decimal valor = r.GetDecimal(9), aliqIss = r.GetDecimal(10), ibs = r.GetDecimal(12), cbs = r.GetDecimal(13);
        var valorIss = Math.Round(valor * aliqIss / 100m, 2, MidpointRounding.AwayFromZero);

        var tabDados = new TabelaRelatorio("Identificação da NFS-e (Padrão Nacional)",
            [new("Campo", LarguraCm: 4.5), new("Valor")],
            [
                new(["Chave de acesso (50 dígitos)", chave]),
                new(["DPS / Série", $"Série {serie} · DPS nº {numDps} · Competência {comp:MM/yyyy}"]),
                new(["Tomador do serviço", $"{tomNome} ({tomDoc})"]),
                new(["Discriminação do serviço", desc]),
                new(["Ambiente / Situação", $"{(amb == 1 ? "Produção" : "HOMOLOGAÇÃO — PRODUÇÃO RESTRITA (SEM VALOR FISCAL)")} · {sit}"]),
            ]);
        var tabValores = new TabelaRelatorio("Tributos e Totais",
            [new("Valor do serviço", TipoColuna.Valor), new("Alíq. ISS (%)", TipoColuna.Valor), new("ISS", TipoColuna.Valor),
             new("IBS", TipoColuna.Valor), new("CBS", TipoColuna.Valor), new("Valor líquido", TipoColuna.Valor)],
            [new([valor, aliqIss, valorIss, ibs, cbs, valor], true)],
            amb == 2 ? "EMITIDA EM AMBIENTE DE PRODUÇÃO RESTRITA — SEM VALOR FISCAL." : "Documento Auxiliar da NFS-e — verifique a autenticidade no Portal Nacional da NFS-e.");

        var doc = ExportacaoRelatorio.ParaPdf($"DANFSE — NFS-e {serie}-{numDps}",
            [empresaDescricao, $"Emissão {emissao.LocalDateTime:dd/MM/yyyy HH:mm} · Competência {comp:MM/yyyy}",
             $"Impresso em {DateTime.Now:dd/MM/yyyy HH:mm} por {emitidoPor}"],
            [tabDados, tabValores], paisagem: false);
        return Resultado<(string, byte[])>.Ok(($"DANFSE-{chave}.pdf", new GeradorPdf().Gerar(doc).Conteudo));
    }

    private async Task RegistrarAsync(long empresa, string acao, int ambiente, string? idDps, string? chave, bool sucesso, string? mensagem, string xmlEnvio, string? retorno,
                                      long usuario, CancellationToken ct)
    {
        await using var cmd = ds.CreateCommand("""
            INSERT INTO fiscal.nfse_transmissao (empresa_id, acao, ambiente, id_dps, chave, sucesso, mensagem, xml_envio, retorno, enviado_por)
            VALUES (@e, @a, @amb, @i, @ch, @ok, @m, @x, @r, @u)
            """).Com("e", empresa).Com("a", acao).Com("amb", (short)ambiente).ComTexto("i", idDps)
            .Com("ch", NpgsqlDbType.Char, chave is { Length: 50 } ? chave : null).Com("ok", sucesso)
            .Com("m", NpgsqlDbType.Varchar, mensagem is { Length: > 1000 } ? mensagem[..1000] : mensagem).Com("x", xmlEnvio).Com("r", NpgsqlDbType.Text, retorno).Com("u", usuario);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
