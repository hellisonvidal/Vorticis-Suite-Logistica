using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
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

namespace Vorticis.Fiscal.Nfe;

/// <summary>Configuração da emissão de NF-e modelo 55 na SEFAZ (Configurações › Parâmetros de emissão).</summary>
public sealed record ConfiguracaoNfe(
    int Ambiente = 2,
    int Serie = 1,
    long ProximoNumero = 1,
    int Crt = 1,
    string NaturezaOperacao = "VENDA DE MERCADORIA",
    bool ContingenciaSvcAutomatica = true,
    bool IncluirIbsCbs = true);

/// <summary>Pedido de emissão de NF-e modelo 55: destinatário, itens e opções da operação.</summary>
public sealed record NovaNfe(
    ParteNfe Destinatario,
    IReadOnlyList<ItemNfe> Itens,
    string? NaturezaOperacao = null,
    string? InformacoesComplementares = null,
    string FormaPagamento = "01",
    decimal Frete = 0,
    int ModalidadeFrete = 9,
    decimal Desconto = 0,
    decimal Seguro = 0,
    decimal OutrasDespesas = 0,
    int Finalidade = 1,
    string? ChaveReferenciada = null,
    IReadOnlyList<DuplicataNfe>? Duplicatas = null,
    TransportadoraNfe? Transportadora = null);

public sealed record NfeEmitida(
    long Id,
    int Ambiente,
    int TipoEmissao,
    int Serie,
    long Numero,
    string Chave,
    string Protocolo,
    DateTimeOffset Emissao,
    string NaturezaOperacao,
    string DestinatarioDocumento,
    string DestinatarioNome,
    string DestinatarioUf,
    decimal ValorTotal,
    decimal Icms,
    decimal Ibs,
    decimal Cbs,
    bool Cancelada,
    DateTimeOffset? CanceladaEm,
    string? MotivoCancelamento);

public sealed record ResultadoEmissaoNfe(NfeEmitida Nota, bool UsouContingenciaSvc, string? Aviso);

/// <summary>
/// Emissão e cancelamento de NF-e modelo 55 (leiaute 4.00) na SEFAZ, com contingência automática SVC-AN/SVC-RS,
/// cálculo de IBS/CBS via <c>core.parametro_legal</c> e escrituração automática no Fiscal (livros, duplicatas, apurações e contabilização).
/// </summary>
public sealed class ServicoNfeSefaz(NpgsqlDataSource ds, Autorizador autorizador, ServicoDocumentosFiscais documentos)
{
    private static string Digitos(string? s) => new((s ?? "").Where(char.IsAsciiDigit).ToArray());

    private async Task<(ParteNfe? Emitente, int CrtSugerido)> EmpresaEmitenteAsync(long empresa, CancellationToken ct)
    {
        await using var cmd = ds.CreateCommand("""
            SELECT e.cnpj, e.razao_social, e.nome_fantasia, e.inscricao_estadual, e.uf, e.cod_municipio_ibge, e.municipio,
                   e.cep, e.logradouro, e.numero, e.bairro, e.email,
                   (SELECT r.regime::text FROM core.empresa_regime r WHERE r.empresa_id = e.id ORDER BY r.vigencia_inicio DESC LIMIT 1)
              FROM core.empresa e WHERE e.id = @e
            """).Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (null, 1);
        var regime = r.Texto(12) ?? "";
        var crt = regime.Equals("MEI", StringComparison.OrdinalIgnoreCase) ? 4
                : regime.Contains("SIMPLES", StringComparison.OrdinalIgnoreCase) ? 1
                : regime.Length > 0 ? 3 : 1;
        var emit = new ParteNfe(
            r.Texto(0) ?? "", r.Texto(1) ?? "", r.Texto(2), r.Texto(3), r.Texto(4) ?? "", r.Texto(5) ?? "", r.Texto(6) ?? "",
            r.Texto(7), r.Texto(8), r.Texto(9), r.Texto(10), r.Texto(11));
        return (emit, crt);
    }

    public async Task<Resultado<ConfiguracaoNfe>> ConfiguracaoAsync(long empresa, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<ConfiguracaoNfe>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return negado;
        await using var cmd = ds.CreateCommand("""
            SELECT ambiente, serie, proximo_numero, crt, natureza_operacao, contingencia_svc_automatica, incluir_ibs_cbs
              FROM fiscal.nfe_configuracao WHERE empresa_id = @e
            """).Com("e", empresa);
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct))
                return Resultado<ConfiguracaoNfe>.Ok(new ConfiguracaoNfe(
                    r.GetInt16(0), r.GetInt32(1), r.GetInt64(2), r.GetInt16(3), r.GetString(4), r.GetBoolean(5), r.GetBoolean(6)));
        var (_, crt) = await EmpresaEmitenteAsync(empresa, ct);
        return Resultado<ConfiguracaoNfe>.Ok(new ConfiguracaoNfe(Crt: crt));
    }

    public async Task<Resultado> GravarConfiguracaoAsync(long empresa, ConfiguracaoNfe c, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<bool>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } negado) return Resultado.Falha(negado.Erros);
        var erros = new List<string>();
        if (c.Ambiente is not (1 or 2)) erros.Add("Ambiente da NF-e inválido (1 = produção, 2 = homologação).");
        if (c.Serie is < 1 or > 999) erros.Add("A série da NF-e deve estar entre 1 e 999.");
        if (c.ProximoNumero < 1) erros.Add("O próximo número da NF-e deve ser maior que zero.");
        if (c.Crt is < 1 or > 4) erros.Add("Informe o regime tributário (CRT) da NF-e.");
        var nat = (c.NaturezaOperacao ?? "").Trim();
        if (nat.Length is < 2 or > 60) erros.Add("A natureza da operação padrão deve ter entre 2 e 60 caracteres.");
        if (erros.Count > 0) return Resultado.Falha(erros);

        try
        {
            await Sql.TraduzirErrosAsync(async () =>
            {
                await using var con = await ds.OpenConnectionAsync(ct);
                await using var tx = await con.BeginTransactionAsync(ct);
                await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
                await using var cmd = new NpgsqlCommand("""
                    INSERT INTO fiscal.nfe_configuracao (empresa_id, ambiente, serie, proximo_numero, crt, natureza_operacao, contingencia_svc_automatica, incluir_ibs_cbs)
                    VALUES (@e, @amb, @s, @n, @crt, @nat, @svc, @ibs)
                    ON CONFLICT (empresa_id) DO UPDATE SET
                        ambiente = EXCLUDED.ambiente, serie = EXCLUDED.serie, proximo_numero = EXCLUDED.proximo_numero,
                        crt = EXCLUDED.crt, natureza_operacao = EXCLUDED.natureza_operacao,
                        contingencia_svc_automatica = EXCLUDED.contingencia_svc_automatica, incluir_ibs_cbs = EXCLUDED.incluir_ibs_cbs
                    """, con, tx)
                    .Com("e", empresa).Com("amb", (short)c.Ambiente).Com("s", c.Serie).Com("n", c.ProximoNumero)
                    .Com("crt", (short)c.Crt).Com("nat", nat).Com("svc", c.ContingenciaSvcAutomatica).Com("ibs", c.IncluirIbsCbs);
                await cmd.ExecuteNonQueryAsync(ct);
                await tx.CommitAsync(ct);
                return true;
            });
            return Resultado.Ok();
        }
        catch (ViolacaoRegraException ex) { return Resultado.Falha(ex.Message); }
    }

    public async Task<Resultado<ResultadoEmissaoNfe>> EmitirAsync(
        long empresa, NovaNfe n, X509Certificate2 certificado, long usuario, IClienteNfeSefaz? cliente = null, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<ResultadoEmissaoNfe>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } negado) return negado;
        var rc = await ConfiguracaoAsync(empresa, usuario, ct);
        if (!rc.Sucesso) return Resultado<ResultadoEmissaoNfe>.Falha(rc.Erros);
        var cfg = rc.Valor;

        var (emitente, _) = await EmpresaEmitenteAsync(empresa, ct);
        if (emitente is null) return Resultado<ResultadoEmissaoNfe>.Falha("Empresa emitente não encontrada.");
        if (Digitos(emitente.Documento).Length != 14 || CodigosUf.De(emitente.Uf) is null || Digitos(emitente.MunicipioIbge).Length != 7)
            return Resultado<ResultadoEmissaoNfe>.Falha("Complete CNPJ, UF e código IBGE do município no cadastro da empresa antes de emitir NF-e.");

        var emissao = DateTimeOffset.Now;
        var data = DateOnly.FromDateTime(emissao.DateTime);
        ParametrosIbsCbsFiscal? ibsCfg = cfg.IncluirIbsCbs
            ? await CalculadoraIbsCbsFiscal.ConsultarParametroLegalAsync(ds, CalculadoraIbsCbsFiscal.ChaveNfe, data, ct)
            : null;

        var nat = string.IsNullOrWhiteSpace(n.NaturezaOperacao) ? cfg.NaturezaOperacao : n.NaturezaOperacao.Trim();
        var codNumerico = GeradorNfeSefaz.GerarCodigoNumerico();
        var dados = new DadosXmlNfe(cfg.Ambiente, EndpointsNfeSefaz.EmissaoNormal, emissao, codNumerico, cfg.Serie, cfg.ProximoNumero,
                                    nat, cfg.Crt, emitente, n.Destinatario, n.Itens, ibsCfg, n.InformacoesComplementares, n.FormaPagamento, n.Frete, n.ModalidadeFrete, n.Desconto, n.Seguro, n.OutrasDespesas, n.Finalidade, n.ChaveReferenciada, n.Duplicatas, n.Transportadora);
        var erros = GeradorNfeSefaz.Validar(dados);
        if (erros.Count > 0) return Resultado<ResultadoEmissaoNfe>.Falha(erros);

        using var proprio = cliente is null ? ClienteNfeSefaz.Criar(certificado) : null;
        var cli = cliente ?? proprio!;
        var loteId = emissao.ToString("yyMMddHHmmss", CultureInfoInvariant);

        var (chave, xmlNfe, totais) = GeradorNfeSefaz.GerarXmlNfe(dados);
        var assinada = GeradorNfeSefaz.Assinar(xmlNfe, "infNFe", certificado);
        var envi = GeradorNfeSefaz.MontarEnviNfe(loteId, assinada);

        var tipoEmissao = EndpointsNfeSefaz.EmissaoNormal;
        var usouSvc = false;
        RespostaAutorizacaoNfe? resp = null;
        var tentarSvc = false;

        try
        {
            resp = await cli.AutorizarAsync(emitente.Uf, cfg.Ambiente, tipoEmissao, envi, ct);
            await RegistrarAsync(empresa, "AUTORIZACAO", cfg.Ambiente, tipoEmissao, false, chave, resp.CStat, resp.Motivo, resp.Protocolo, assinada, resp.XmlRetorno, usuario, ct);
            if (resp.SefazIndisponivel && cfg.ContingenciaSvcAutomatica) tentarSvc = true;
        }
        catch (ErroComunicacaoSefaz ex)
        {
            await RegistrarAsync(empresa, "AUTORIZACAO", cfg.Ambiente, tipoEmissao, false, chave, null, ex.Message, null, assinada, null, usuario, ct);
            if (!cfg.ContingenciaSvcAutomatica) return Resultado<ResultadoEmissaoNfe>.Falha(ex.Message);
            tentarSvc = true;
        }

        if (tentarSvc)
        {
            tipoEmissao = EndpointsNfeSefaz.TipoContingenciaSvc(emitente.Uf);
            usouSvc = true;
            (chave, xmlNfe, totais) = GeradorNfeSefaz.GerarXmlNfe(dados with { TipoEmissao = tipoEmissao });
            assinada = GeradorNfeSefaz.Assinar(xmlNfe, "infNFe", certificado);
            envi = GeradorNfeSefaz.MontarEnviNfe(loteId, assinada);
            try
            {
                resp = await cli.AutorizarAsync(emitente.Uf, cfg.Ambiente, tipoEmissao, envi, ct);
                await RegistrarAsync(empresa, "AUTORIZACAO", cfg.Ambiente, tipoEmissao, true, chave, resp.CStat, resp.Motivo, resp.Protocolo, assinada, resp.XmlRetorno, usuario, ct);
            }
            catch (ErroComunicacaoSefaz ex)
            {
                await RegistrarAsync(empresa, "AUTORIZACAO", cfg.Ambiente, tipoEmissao, true, chave, null, ex.Message, null, assinada, null, usuario, ct);
                return Resultado<ResultadoEmissaoNfe>.Falha(ex.Message);
            }
        }

        if (resp is null || !resp.Autorizado)
            return Resultado<ResultadoEmissaoNfe>.Falha($"A SEFAZ rejeitou a NF-e (cStat {resp?.CStat}): {resp?.Motivo}");

        var chaveFinal = resp.Chave is { Length: 44 } ch ? ch : chave;
        var protocolo = resp.Protocolo ?? "000000000000000";
        var protXml = resp.ProtXml ?? MontarProtPadrao(cfg.Ambiente, chaveFinal, emissao, protocolo, resp.CStat, resp.Motivo);
        var xmlProc = GeradorNfeSefaz.MontarNfeProc(assinada, protXml);
        var docDest = Digitos(n.Destinatario.Documento);
        var nomeDest = n.Destinatario.Nome.Trim();
        var ufDest = n.Destinatario.Uf.Trim().ToUpperInvariant();

        NfeEmitida nota;
        try
        {
            nota = await Sql.TraduzirErrosAsync(async () =>
            {
                await using var con = await ds.OpenConnectionAsync(ct);
                await using var tx = await con.BeginTransactionAsync(ct);
                await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
                long id;
                await using (var ins = new NpgsqlCommand("""
                    INSERT INTO fiscal.nfe_emitida (empresa_id, ambiente, tipo_emissao, serie, numero, chave, protocolo, emissao, natureza_operacao,
                                                    destinatario_documento, destinatario_nome, destinatario_uf, valor_produtos, valor_total,
                                                    icms, pis, cofins, ibs, cbs, cst_ibs_cbs, class_trib_ibs_cbs, valor_frete, ipi, icms_st, xml_nfe, xml_proc, emitida_por)
                    VALUES (@e, @amb, @tp, @s, @n, @ch, @pr, @em, @nat, @dd, @dn, @duf, @vp, @vt,
                            @icms, @pis, @cof, @ibs, @cbs, @icst, @icls, @vfr, @ipi, @ist, @xn, @xp, @u)
                    RETURNING id
                    """, con, tx)
                    .Com("e", empresa).Com("amb", (short)cfg.Ambiente).Com("tp", (short)tipoEmissao).Com("s", cfg.Serie).Com("n", cfg.ProximoNumero)
                    .Com("ch", NpgsqlDbType.Char, chaveFinal).Com("pr", protocolo).Com("em", emissao).Com("nat", nat)
                    .Com("dd", docDest).Com("dn", nomeDest).Com("duf", NpgsqlDbType.Char, ufDest)
                    .Com("vp", totais.ValorProdutos).Com("vt", totais.ValorTotal).Com("icms", totais.Icms).Com("pis", totais.Pis).Com("cof", totais.Cofins)
                    .Com("ibs", totais.Ibs).Com("cbs", totais.Cbs).ComTexto("icst", totais.CstIbsCbs).ComTexto("icls", totais.ClassTribIbsCbs)
                    .Com("vfr", totais.Frete).Com("ipi", totais.Ipi).Com("ist", totais.IcmsSt)
                    .Com("xn", assinada).Com("xp", xmlProc).Com("u", usuario))
                    id = (long)(await ins.ExecuteScalarAsync(ct))!;

                await using (var seq = new NpgsqlCommand("""
                    INSERT INTO fiscal.nfe_configuracao (empresa_id, ambiente, serie, proximo_numero, crt, natureza_operacao, contingencia_svc_automatica, incluir_ibs_cbs)
                    VALUES (@e, @amb, @s, @prox, @crt, @nat, @svc, @ibs)
                    ON CONFLICT (empresa_id) DO UPDATE SET proximo_numero = GREATEST(fiscal.nfe_configuracao.proximo_numero, @prox)
                    """, con, tx)
                    .Com("e", empresa).Com("amb", (short)cfg.Ambiente).Com("s", cfg.Serie).Com("prox", cfg.ProximoNumero + 1)
                    .Com("crt", (short)cfg.Crt).Com("nat", cfg.NaturezaOperacao).Com("svc", cfg.ContingenciaSvcAutomatica).Com("ibs", cfg.IncluirIbsCbs))
                    await seq.ExecuteNonQueryAsync(ct);

                await tx.CommitAsync(ct);
                return new NfeEmitida(id, cfg.Ambiente, tipoEmissao, cfg.Serie, cfg.ProximoNumero, chaveFinal, protocolo, emissao, nat,
                                      docDest, nomeDest, ufDest, totais.ValorTotal, totais.Icms, totais.Ibs, totais.Cbs, false, null, null);
            });
        }
        catch (ViolacaoRegraException ex)
        {
            return Resultado<ResultadoEmissaoNfe>.Falha($"A NF-e foi autorizada (chave {chaveFinal}), mas não pôde ser gravada: {ex.Message}");
        }

        // No ambiente de homologação a SEFAZ exige razão social padrão no XML; para a escrituração interna usamos o nome real do destinatário.
        var xmlEscrituracao = cfg.Ambiente == 2 ? SubstituirNomeDestinatarioHomologacao(xmlProc, nomeDest) : xmlProc;
        string? aviso = null;
        var imp = await documentos.ImportarAsync(empresa, [new ArquivoXml($"NFe-{chaveFinal}.xml", Encoding.UTF8.GetBytes(xmlEscrituracao))], usuario, ct: ct);
        if (!imp.Sucesso) aviso = "A NF-e foi autorizada, mas não foi escriturada no Fiscal: " + string.Join(" ", imp.Erros);
        else if (imp.Valor.Arquivos.FirstOrDefault(a => a.Situacao is not (SituacaoImportacao.Importado or SituacaoImportacao.Duplicado)) is { } ruim)
            aviso = "A NF-e foi autorizada, mas não foi escriturada no Fiscal: " + ruim.Mensagem;

        return Resultado<ResultadoEmissaoNfe>.Ok(new ResultadoEmissaoNfe(nota, usouSvc, aviso));
    }

    public async Task<Resultado> CancelarAsync(
        long empresa, long id, string justificativa, X509Certificate2 certificado, long usuario, IClienteNfeSefaz? cliente = null, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<bool>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } negado) return Resultado.Falha(negado.Erros);
        string chave, protocolo; int ambiente, tipoEmissao; bool jaCancelada; string? cnpj, uf;
        await using (var cmd = ds.CreateCommand("""
            SELECT n.chave, n.protocolo, n.ambiente, n.tipo_emissao, n.situacao = 'CANCELADA', e.cnpj, e.uf
              FROM fiscal.nfe_emitida n JOIN core.empresa e ON e.id = n.empresa_id WHERE n.id = @i AND n.empresa_id = @e
            """).Com("i", id).Com("e", empresa))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return Resultado.Falha("NF-e não encontrada.");
            chave = r.GetString(0).Trim(); protocolo = r.GetString(1).Trim(); ambiente = r.GetInt16(2); tipoEmissao = r.GetInt16(3);
            jaCancelada = r.GetBoolean(4); cnpj = r.Texto(5); uf = r.Texto(6);
        }
        if (jaCancelada) return Resultado.Falha("Esta NF-e já está cancelada.");
        if (CodigosUf.De(uf) is not { } codUf || string.IsNullOrWhiteSpace(cnpj))
            return Resultado.Falha("Cadastro da empresa emitente incompleto (CNPJ/UF).");

        string eventoAssinado, envEvento;
        try
        {
            var (_, xmlEvt) = GeradorNfeSefaz.GerarEventoCancelamento(codUf, ambiente, cnpj, chave, protocolo, justificativa, DateTimeOffset.Now);
            eventoAssinado = GeradorNfeSefaz.Assinar(xmlEvt, "infEvento", certificado);
            envEvento = GeradorNfeSefaz.MontarEnvEvento(DateTimeOffset.Now.ToString("yyMMddHHmmss", CultureInfoInvariant), eventoAssinado);
        }
        catch (ArgumentException ex) { return Resultado.Falha(ex.Message); }

        using var proprio = cliente is null ? ClienteNfeSefaz.Criar(certificado) : null;
        var cli = cliente ?? proprio!;
        RespostaEventoNfe resp;
        try { resp = await cli.EnviarEventoAsync(uf!, ambiente, tipoEmissao, envEvento, ct); }
        catch (ErroComunicacaoSefaz ex)
        {
            await RegistrarAsync(empresa, "CANCELAMENTO", ambiente, tipoEmissao, tipoEmissao != 1, chave, null, ex.Message, null, eventoAssinado, null, usuario, ct);
            return Resultado.Falha(ex.Message);
        }
        await RegistrarAsync(empresa, "CANCELAMENTO", ambiente, tipoEmissao, tipoEmissao != 1, chave, resp.CStat, resp.Motivo, resp.Protocolo, eventoAssinado, resp.XmlRetorno, usuario, ct);
        if (!resp.Registrado)
            return Resultado.Falha($"A SEFAZ recusou o cancelamento da NF-e (cStat {resp.CStat}): {resp.Motivo}");

        await Sql.TraduzirErrosAsync(async () =>
        {
            await using var con = await ds.OpenConnectionAsync(ct);
            await using var tx = await con.BeginTransactionAsync(ct);
            await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
            await using (var up = new NpgsqlCommand("""
                UPDATE fiscal.nfe_emitida SET situacao = 'CANCELADA', xml_cancelamento = @x, protocolo_cancelamento = @p,
                       motivo_cancelamento = @m, cancelada_em = now()
                 WHERE id = @i AND empresa_id = @e
                """, con, tx).Com("x", resp.EventoXml ?? eventoAssinado).ComTexto("p", resp.Protocolo).Com("m", justificativa.Trim()).Com("i", id).Com("e", empresa))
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


    /// <summary>Carta de Correção Eletrônica (CC-e) da NF-e autorizada; a SEFAZ aceita até 20 por nota e a nota cancelada não pode ser corrigida.</summary>
    public async Task<Resultado<int>> CartaCorrecaoAsync(
        long empresa, long id, string correcao, X509Certificate2 certificado, long usuario, IClienteNfeSefaz? cliente = null, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<int>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } negado) return Resultado<int>.Falha(negado.Erros);
        string chave; int ambiente, tipoEmissao; bool cancelada; string? cnpj, uf; int sequencia;
        await using (var cmd = ds.CreateCommand("""
            SELECT n.chave, n.ambiente, n.tipo_emissao, n.situacao = 'CANCELADA', e.cnpj, e.uf,
                   (SELECT count(*)::int FROM fiscal.nfe_carta_correcao c WHERE c.nfe_id = n.id) + 1
              FROM fiscal.nfe_emitida n JOIN core.empresa e ON e.id = n.empresa_id WHERE n.id = @i AND n.empresa_id = @e
            """).Com("i", id).Com("e", empresa))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return Resultado<int>.Falha("NF-e não encontrada.");
            chave = r.GetString(0).Trim(); ambiente = r.GetInt16(1); tipoEmissao = r.GetInt16(2); cancelada = r.GetBoolean(3);
            cnpj = r.Texto(4); uf = r.Texto(5); sequencia = r.GetInt32(6);
        }
        if (cancelada) return Resultado<int>.Falha("A NF-e está cancelada e não pode receber carta de correção.");
        if (CodigosUf.De(uf) is not { } codUf || string.IsNullOrWhiteSpace(cnpj))
            return Resultado<int>.Falha("Cadastro da empresa emitente incompleto (CNPJ/UF).");

        string eventoAssinado, envEvento;
        try
        {
            var (_, xmlEvt) = GeradorNfeSefaz.GerarEventoCartaCorrecao(codUf, ambiente, cnpj, chave, sequencia, correcao, DateTimeOffset.Now);
            eventoAssinado = GeradorNfeSefaz.Assinar(xmlEvt, "infEvento", certificado);
            envEvento = GeradorNfeSefaz.MontarEnvEvento(DateTimeOffset.Now.ToString("yyMMddHHmmss", CultureInfoInvariant), eventoAssinado);
        }
        catch (ArgumentException ex) { return Resultado<int>.Falha(ex.Message); }

        using var proprio = cliente is null ? ClienteNfeSefaz.Criar(certificado) : null;
        var cli = cliente ?? proprio!;
        RespostaEventoNfe resp;
        try { resp = await cli.EnviarEventoAsync(uf!, ambiente, tipoEmissao, envEvento, ct); }
        catch (ErroComunicacaoSefaz ex)
        {
            await RegistrarAsync(empresa, "CCE", ambiente, tipoEmissao, tipoEmissao != 1, chave, null, ex.Message, null, eventoAssinado, null, usuario, ct);
            return Resultado<int>.Falha(ex.Message);
        }
        await RegistrarAsync(empresa, "CCE", ambiente, tipoEmissao, tipoEmissao != 1, chave, resp.CStat, resp.Motivo, resp.Protocolo, eventoAssinado, resp.XmlRetorno, usuario, ct);
        if (!resp.Registrado) return Resultado<int>.Falha($"A SEFAZ recusou a carta de correção (cStat {resp.CStat}): {resp.Motivo}");

        await Sql.TraduzirErrosAsync(async () =>
        {
            await using var con = await ds.OpenConnectionAsync(ct);
            await using var tx = await con.BeginTransactionAsync(ct);
            await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
            await using (var ins = new NpgsqlCommand("""
                INSERT INTO fiscal.nfe_carta_correcao (empresa_id, nfe_id, sequencia, texto, protocolo, xml_evento, enviada_por)
                VALUES (@e, @n, @s, @t, @p, @x, @u)
                """, con, tx).Com("e", empresa).Com("n", id).Com("s", (short)sequencia).Com("t", correcao.Trim()).ComTexto("p", resp.Protocolo)
                .Com("x", resp.EventoXml ?? eventoAssinado).Com("u", usuario))
                await ins.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        });
        return Resultado<int>.Ok(sequencia);
    }

    /// <summary>
    /// Consulta a situação da NF-e na SEFAZ pela chave de acesso. Se a SEFAZ informar cancelamento que o sistema ainda não conhece
    /// (feito por outro programa ou pelo portal), a nota é marcada como cancelada e sai da escrituração.
    /// </summary>
    public async Task<Resultado<RespostaConsultaNfe>> ConsultarSituacaoAsync(
        long empresa, long id, X509Certificate2 certificado, long usuario, IClienteNfeSefaz? cliente = null, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<RespostaConsultaNfe>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return Resultado<RespostaConsultaNfe>.Falha(negado.Erros);
        string chave; int ambiente, tipoEmissao; bool cancelada; string? uf;
        await using (var cmd = ds.CreateCommand("""
            SELECT n.chave, n.ambiente, n.tipo_emissao, n.situacao = 'CANCELADA', e.uf
              FROM fiscal.nfe_emitida n JOIN core.empresa e ON e.id = n.empresa_id WHERE n.id = @i AND n.empresa_id = @e
            """).Com("i", id).Com("e", empresa))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return Resultado<RespostaConsultaNfe>.Falha("NF-e não encontrada.");
            chave = r.GetString(0).Trim(); ambiente = r.GetInt16(1); tipoEmissao = r.GetInt16(2); cancelada = r.GetBoolean(3); uf = r.Texto(4);
        }
        var xml = GeradorNfeSefaz.MontarConsSit(ambiente, chave);
        using var proprio = cliente is null ? ClienteNfeSefaz.Criar(certificado) : null;
        var cli = cliente ?? proprio!;
        RespostaConsultaNfe resp;
        try { resp = await cli.ConsultarSituacaoAsync(uf ?? "", ambiente, tipoEmissao, xml, ct); }
        catch (ErroComunicacaoSefaz ex)
        {
            await RegistrarAsync(empresa, "CONSULTA", ambiente, tipoEmissao, tipoEmissao != 1, chave, null, ex.Message, null, xml, null, usuario, ct);
            return Resultado<RespostaConsultaNfe>.Falha(ex.Message);
        }
        await RegistrarAsync(empresa, "CONSULTA", ambiente, tipoEmissao, tipoEmissao != 1, chave, resp.CStat, resp.Motivo, resp.Protocolo, xml, resp.XmlRetorno, usuario, ct);

        if (resp.Cancelada && !cancelada)
        {
            await Sql.TraduzirErrosAsync(async () =>
            {
                await using var con = await ds.OpenConnectionAsync(ct);
                await using var tx = await con.BeginTransactionAsync(ct);
                await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
                await using (var up = new NpgsqlCommand("""
                    UPDATE fiscal.nfe_emitida SET situacao = 'CANCELADA', protocolo_cancelamento = @p,
                           motivo_cancelamento = 'Cancelamento identificado na consulta à SEFAZ', cancelada_em = now()
                     WHERE id = @i AND empresa_id = @e
                    """, con, tx).ComTexto("p", resp.Protocolo).Com("i", id).Com("e", empresa))
                    await up.ExecuteNonQueryAsync(ct);
                await using (var doc = new NpgsqlCommand("UPDATE fiscal.documento SET situacao = 'CANCELADA' WHERE empresa_id = @e AND chave_acesso = @c", con, tx)
                    .Com("e", empresa).Com("c", chave))
                    await doc.ExecuteNonQueryAsync(ct);
                await tx.CommitAsync(ct);
                return true;
            });
        }
        return Resultado<RespostaConsultaNfe>.Ok(resp);
    }

    /// <summary>Inutiliza uma faixa de numeração da série da NF-e que não será usada (numeração pulada); não vale para números já autorizados.</summary>
    public async Task<Resultado<string>> InutilizarAsync(
        long empresa, int serie, long numeroInicial, long numeroFinal, string justificativa, X509Certificate2 certificado, long usuario,
        IClienteNfeSefaz? cliente = null, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<string>(usuario, empresa, Permissao.FiscalDocumentosImportar, ct) is { } negado) return Resultado<string>.Falha(negado.Erros);
        var (emitente, _) = await EmpresaEmitenteAsync(empresa, ct);
        if (emitente is null) return Resultado<string>.Falha("Empresa emitente não encontrada.");
        if (CodigosUf.De(emitente.Uf) is not { } codUf) return Resultado<string>.Falha("UF do emitente inválida.");
        var cfgRes = await ConfiguracaoAsync(empresa, usuario, ct);
        if (!cfgRes.Sucesso) return Resultado<string>.Falha(cfgRes.Erros);
        var cfg = cfgRes.Valor;

        await using (var cmd = ds.CreateCommand("""
            SELECT count(*) FROM fiscal.nfe_emitida WHERE empresa_id = @e AND serie = @s AND numero BETWEEN @a AND @b
            """).Com("e", empresa).Com("s", (short)serie).Com("a", numeroInicial).Com("b", numeroFinal))
        {
            if ((long)(await cmd.ExecuteScalarAsync(ct))! > 0)
                return Resultado<string>.Falha("A faixa contém NF-e já autorizada; só números não utilizados podem ser inutilizados.");
        }

        string xmlAssinado;
        try
        {
            var (_, xml) = GeradorNfeSefaz.GerarInutilizacao(codUf, cfg.Ambiente, DateTimeOffset.Now.Year, emitente.Documento, serie, numeroInicial, numeroFinal, justificativa);
            xmlAssinado = GeradorNfeSefaz.Assinar(xml, "infInut", certificado);
        }
        catch (ArgumentException ex) { return Resultado<string>.Falha(ex.Message); }

        using var proprio = cliente is null ? ClienteNfeSefaz.Criar(certificado) : null;
        var cli = cliente ?? proprio!;
        RespostaInutilizacaoNfe resp;
        try { resp = await cli.InutilizarAsync(emitente.Uf, cfg.Ambiente, xmlAssinado, ct); }
        catch (ErroComunicacaoSefaz ex)
        {
            await RegistrarAsync(empresa, "INUTILIZACAO", cfg.Ambiente, 1, false, null, null, ex.Message, null, xmlAssinado, null, usuario, ct);
            return Resultado<string>.Falha(ex.Message);
        }
        await RegistrarAsync(empresa, "INUTILIZACAO", cfg.Ambiente, 1, false, null, resp.CStat, resp.Motivo, resp.Protocolo, xmlAssinado, resp.XmlRetorno, usuario, ct);
        if (!resp.Inutilizada || string.IsNullOrEmpty(resp.Protocolo))
            return Resultado<string>.Falha($"A SEFAZ recusou a inutilização (cStat {resp.CStat}): {resp.Motivo}");

        await Sql.TraduzirErrosAsync(async () =>
        {
            await using var con = await ds.OpenConnectionAsync(ct);
            await using var tx = await con.BeginTransactionAsync(ct);
            await Sql.DefinirUsuarioAsync(con, tx, usuario, ct);
            await using (var ins = new NpgsqlCommand("""
                INSERT INTO fiscal.nfe_inutilizacao (empresa_id, ambiente, serie, numero_inicial, numero_final, justificativa, protocolo, xml_inutilizacao, inutilizada_por)
                VALUES (@e, @amb, @s, @a, @b, @j, @p, @x, @u)
                """, con, tx).Com("e", empresa).Com("amb", (short)cfg.Ambiente).Com("s", (short)serie).Com("a", numeroInicial).Com("b", numeroFinal)
                .Com("j", justificativa.Trim()).Com("p", resp.Protocolo).Com("x", resp.XmlRetorno).Com("u", usuario))
                await ins.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        });
        return Resultado<string>.Ok(resp.Protocolo);
    }

    public async Task<Resultado<IReadOnlyList<(int Serie, long Inicial, long Final, string Protocolo, DateTimeOffset Em, string Justificativa)>>> ListarInutilizacoesAsync(
        long empresa, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<IReadOnlyList<(int, long, long, string, DateTimeOffset, string)>>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado)
            return Resultado<IReadOnlyList<(int Serie, long Inicial, long Final, string Protocolo, DateTimeOffset Em, string Justificativa)>>.Falha(negado.Erros);
        var lista = new List<(int, long, long, string, DateTimeOffset, string)>();
        await using var cmd = ds.CreateCommand("""
            SELECT serie, numero_inicial, numero_final, protocolo, inutilizada_em, justificativa
              FROM fiscal.nfe_inutilizacao WHERE empresa_id = @e ORDER BY inutilizada_em DESC LIMIT 200
            """).Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            lista.Add((r.GetInt16(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetFieldValue<DateTimeOffset>(4), r.GetString(5)));
        return Resultado<IReadOnlyList<(int Serie, long Inicial, long Final, string Protocolo, DateTimeOffset Em, string Justificativa)>>.Ok(lista);
    }

    public async Task<Resultado<IReadOnlyList<NfeEmitida>>> ListarAsync(long empresa, long usuario, int limite = 500, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<IReadOnlyList<NfeEmitida>>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return negado;
        await using var cmd = ds.CreateCommand("""
            SELECT id, ambiente, tipo_emissao, serie, numero, chave, protocolo, emissao, natureza_operacao,
                   destinatario_documento, destinatario_nome, destinatario_uf, valor_total, icms, ibs, cbs,
                   situacao = 'CANCELADA', cancelada_em, motivo_cancelamento
              FROM fiscal.nfe_emitida WHERE empresa_id = @e ORDER BY emissao DESC, id DESC LIMIT @l
            """).Com("e", empresa).Com("l", limite);
        var lista = new List<NfeEmitida>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            lista.Add(new NfeEmitida(
                r.GetInt64(0), r.GetInt16(1), r.GetInt16(2), r.GetInt32(3), r.GetInt64(4), r.GetString(5).Trim(), r.GetString(6),
                r.GetFieldValue<DateTimeOffset>(7), r.GetString(8), r.GetString(9), r.GetString(10), r.GetString(11).Trim(),
                r.GetDecimal(12), r.GetDecimal(13), r.GetDecimal(14), r.GetDecimal(15), r.GetBoolean(16),
                r.IsDBNull(17) ? null : r.GetFieldValue<DateTimeOffset>(17), r.Texto(18)));
        return Resultado<IReadOnlyList<NfeEmitida>>.Ok(lista);
    }

    public async Task<Resultado<(string Nome, string Xml)>> ObterXmlAsync(long empresa, long id, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<(string, string)>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return negado;
        await using var cmd = ds.CreateCommand("SELECT chave, xml_proc FROM fiscal.nfe_emitida WHERE id = @i AND empresa_id = @e").Com("i", id).Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? Resultado<(string, string)>.Ok(($"NFe-{r.GetString(0).Trim()}.xml", r.GetString(1)))
            : Resultado<(string, string)>.Falha("NF-e não encontrada.");
    }

    /// <summary>Gera o DANFE (Documento Auxiliar da NF-e) em PDF com chave de acesso, protocolo, destinatário, itens e tributos (incluindo IBS/CBS).</summary>
    public async Task<Resultado<(string Nome, byte[] Pdf)>> DanfePdfAsync(
        long empresa, long id, string empresaDescricao, string emitidoPor, long usuario, CancellationToken ct = default)
    {
        if (await autorizador.NegarAsync<(string, byte[])>(usuario, empresa, Permissao.FiscalDocumentosConsultar, ct) is { } negado) return negado;
        await using var cmd = ds.CreateCommand("""
            SELECT ambiente, tipo_emissao, serie, numero, chave, protocolo, emissao, natureza_operacao,
                   destinatario_documento, destinatario_nome, destinatario_uf, valor_produtos, valor_total,
                   icms, pis, cofins, ibs, cbs, valor_frete, ipi, icms_st, situacao, xml_proc
              FROM fiscal.nfe_emitida WHERE id = @i AND empresa_id = @e
            """).Com("i", id).Com("e", empresa);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return Resultado<(string, byte[])>.Falha("NF-e não encontrada.");

        int amb = r.GetInt16(0), tpEmis = r.GetInt16(1), serie = r.GetInt32(2);
        long numero = r.GetInt64(3);
        string chave = r.GetString(4).Trim(), prot = r.GetString(5), nat = r.GetString(7),
               destDoc = r.GetString(8), destNome = r.GetString(9), destUf = r.GetString(10).Trim(),
               sit = r.GetString(21), xmlProc = r.GetString(22);
        var emissao = r.GetFieldValue<DateTimeOffset>(6);
        decimal vProd = r.GetDecimal(11), vTot = r.GetDecimal(12), vIcms = r.GetDecimal(13), vPis = r.GetDecimal(14),
                vCof = r.GetDecimal(15), vIbs = r.GetDecimal(16), vCbs = r.GetDecimal(17),
                vFrete = r.GetDecimal(18), vIpi = r.GetDecimal(19), vSt = r.GetDecimal(20);

        var chaveFmt = string.Join(" ", Enumerable.Range(0, chave.Length / 4).Select(k => chave.Substring(k * 4, 4)));
        var linhasResumo = new List<LinhaRelatorio>
        {
            new(["Destinatário", $"{destNome} ({destDoc}) · UF {destUf}"]),
            new(["Natureza da operação", nat]),
            new(["Chave de acesso", chaveFmt]),
            new(["Protocolo de autorização", $"{prot} · {(amb == 1 ? "Produção" : "HOMOLOGAÇÃO (SEM VALOR FISCAL)")}{(tpEmis != 1 ? $" · SVC-{(tpEmis == 6 ? "AN" : "RS")}" : "")}"]),
            new(["Situação", sit]),
        };
        var tabDados = new TabelaRelatorio("Identificação da NF-e", [new("Campo", LarguraCm: 4.8), new("Valor")], linhasResumo);

        var linhasItens = new List<LinhaRelatorio>();
        try
        {
            var docXml = XDocument.Parse(xmlProc);
            foreach (var prod in docXml.Descendants().Where(e => e.Name.LocalName == "prod"))
            {
                string G(string n) => prod.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value ?? "";
                decimal D(string n) => decimal.TryParse(G(n), System.Globalization.NumberStyles.Number, CultureInfoInvariant, out var v) ? v : 0m;
                linhasItens.Add(new([G("cProd"), G("xProd"), G("NCM"), G("CFOP"), G("uCom"), D("qCom"), D("vUnCom"), D("vProd")]));
            }
        }
        catch { /* XML parcial: mantém tabela vazia */ }
        linhasItens.Add(new(["TOTAL", $"{linhasItens.Count} item(ns)", "", "", "", 0m, 0m, vProd], true));
        var tabItens = new TabelaRelatorio("Produtos / Serviços",
            [new("Cód.", LarguraCm: 1.5), new("Descrição"), new("NCM", LarguraCm: 2.0), new("CFOP", LarguraCm: 1.3),
             new("Un.", LarguraCm: 1.1), new("Qtd.", TipoColuna.Valor, 1.8), new("V. unit.", TipoColuna.Valor, 2.2), new("Total", TipoColuna.Valor, 2.4)],
            linhasItens);

        var tabTotais = new TabelaRelatorio("Cálculo do Imposto",
            [new("Produtos", TipoColuna.Valor), new("Frete", TipoColuna.Valor), new("ICMS", TipoColuna.Valor), new("IPI", TipoColuna.Valor),
             new("ICMS-ST", TipoColuna.Valor), new("PIS/COFINS", TipoColuna.Valor), new("IBS/CBS", TipoColuna.Valor), new("Total NF-e", TipoColuna.Valor)],
            [new([vProd, vFrete, vIcms, vIpi, vSt, vPis + vCof, vIbs + vCbs, vTot], true)],
            amb == 2 ? "EMITIDA EM AMBIENTE DE HOMOLOGAÇÃO — SEM VALOR FISCAL." : "Documento Auxiliar da Nota Fiscal Eletrônica — consulte pela chave no portal da SEFAZ.");

        var doc = ExportacaoRelatorio.ParaPdf($"DANFE — NF-e {serie}-{numero}",
            [empresaDescricao, $"Emissão {emissao.LocalDateTime:dd/MM/yyyy HH:mm} · Modelo 55 · Série {serie} · Nº {numero}",
             $"Impresso em {DateTime.Now:dd/MM/yyyy HH:mm} por {emitidoPor}"],
            [tabDados, tabItens, tabTotais], paisagem: true);
        return Resultado<(string, byte[])>.Ok(($"DANFE-{chave}.pdf", new GeradorPdf().Gerar(doc).Conteudo));
    }

    private static readonly System.Globalization.CultureInfo CultureInfoInvariant = System.Globalization.CultureInfo.InvariantCulture;

    private static string MontarProtPadrao(int ambiente, string chave, DateTimeOffset dh, string protocolo, int cStat, string motivo)
    {
        XNamespace ns = GeradorNfeSefaz.Ns;
        return new XElement(ns + "protNFe",
            new XAttribute("versao", "4.00"),
            new XElement(ns + "infProt",
                new XElement(ns + "tpAmb", ambiente),
                new XElement(ns + "verAplic", "Vorticis"),
                new XElement(ns + "chNFe", chave),
                new XElement(ns + "dhRecbto", dh.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfoInvariant)),
                new XElement(ns + "nProt", protocolo),
                new XElement(ns + "cStat", cStat),
                new XElement(ns + "xMotivo", motivo))).ToString(SaveOptions.DisableFormatting);
    }

    private static string SubstituirNomeDestinatarioHomologacao(string xmlProc, string nomeReal)
    {
        var doc = XDocument.Parse(xmlProc);
        var xNome = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "dest")
                       ?.Elements().FirstOrDefault(e => e.Name.LocalName == "xNome");
        if (xNome is not null) xNome.Value = nomeReal.Length > 60 ? nomeReal[..60] : nomeReal;
        return doc.Root!.ToString(SaveOptions.DisableFormatting);
    }

    private async Task RegistrarAsync(
        long empresa, string acao, int ambiente, int tipoEmissao, bool svc, string? chave, int? cstat, string? motivo, string? protocolo,
        string xmlEnvio, string? xmlRetorno, long usuario, CancellationToken ct)
    {
        await using var cmd = ds.CreateCommand("""
            INSERT INTO fiscal.nfe_transmissao (empresa_id, acao, ambiente, tipo_emissao, contingencia_svc, chave, cstat, motivo, protocolo, xml_envio, xml_retorno, enviado_por)
            VALUES (@e, @ac, @amb, @tp, @svc, @ch, @cs, @mot, @pr, @xe, @xr, @u)
            """)
            .Com("e", empresa).Com("ac", acao).Com("amb", (short)ambiente).Com("tp", (short)tipoEmissao).Com("svc", svc)
            .Com("ch", NpgsqlDbType.Char, chave is { Length: 44 } ? chave : null).Com("cs", NpgsqlDbType.Integer, cstat)
            .ComTexto("mot", motivo is { Length: > 500 } ? motivo[..500] : motivo).ComTexto("pr", protocolo)
            .Com("xe", xmlEnvio).Com("xr", NpgsqlDbType.Text, xmlRetorno).Com("u", usuario);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
