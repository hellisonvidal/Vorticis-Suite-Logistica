-- Fiscal: NFS-e nacional (migração 088) – restrições de configuração, notas emitidas e histórico de transmissões.
DO $$
DECLARE v_emp BIGINT; v_ok BOOLEAN;
BEGIN
    INSERT INTO core.empresa (cnpj, razao_social, natureza_juridica, cnae_principal, uf, cod_municipio_ibge, data_inicio_ativ,
                              modulo_contabil, modulo_fiscal, modulo_folha, modulo_frota)
    VALUES ('90000088000100', 'Empresa NFS-e Teste LTDA', '2062', '6201501', 'SP', '3550308', '2020-01-01', FALSE, TRUE, FALSE, FALSE)
    RETURNING id INTO v_emp;

    INSERT INTO fiscal.nfse_configuracao (empresa_id) VALUES (v_emp);
    IF (SELECT ambiente FROM fiscal.nfse_configuracao WHERE empresa_id = v_emp) <> 2 THEN
        RAISE EXCEPTION 'nfse: o ambiente padrão deve ser homologação (2)';
    END IF;

    v_ok := FALSE;
    BEGIN UPDATE fiscal.nfse_configuracao SET ambiente = 3 WHERE empresa_id = v_emp;
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfse: ambiente inválido deveria ser recusado'; END IF;

    v_ok := FALSE;
    BEGIN UPDATE fiscal.nfse_configuracao SET optante_simples = 9 WHERE empresa_id = v_emp;
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfse: optante_simples inválido deveria ser recusado'; END IF;

    RAISE NOTICE 'OK 013 nfse_configuracao';

    -- nota emitida: chave de 50 dígitos, unicidade e coerência situação x cancelada_em
    INSERT INTO fiscal.nfse_emitida (empresa_id, ambiente, serie, numero_dps, id_dps, chave, emissao, competencia, tomador_documento, tomador_nome,
                                     codigo_trib_nacional, descricao, valor_servico, xml_dps, xml_nfse)
    VALUES (v_emp, 2, 1, 1, repeat('1', 45), repeat('1', 50), now(), CURRENT_DATE, '11222333000181', 'Tomador', '010101', 'Serviço', 100, '<DPS/>', '<NFSe/>');

    v_ok := FALSE;
    BEGIN
        INSERT INTO fiscal.nfse_emitida (empresa_id, ambiente, serie, numero_dps, id_dps, chave, emissao, competencia, tomador_documento, tomador_nome,
                                         codigo_trib_nacional, descricao, valor_servico, xml_dps, xml_nfse)
        VALUES (v_emp, 2, 1, 1, repeat('2', 45), repeat('2', 50), now(), CURRENT_DATE, '11222333000181', 'Tomador', '010101', 'Serviço', 100, '<DPS/>', '<NFSe/>');
    EXCEPTION WHEN unique_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfse: número de DPS repetido deveria ser recusado'; END IF;

    v_ok := FALSE;
    BEGIN UPDATE fiscal.nfse_emitida SET chave = 'abc' WHERE empresa_id = v_emp;
    EXCEPTION WHEN check_violation OR string_data_right_truncation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfse: chave inválida deveria ser recusada'; END IF;

    v_ok := FALSE;
    BEGIN UPDATE fiscal.nfse_emitida SET situacao = 'CANCELADA' WHERE empresa_id = v_emp;
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfse: cancelada sem data de cancelamento deveria ser recusada'; END IF;

    v_ok := FALSE;
    BEGIN
        INSERT INTO fiscal.nfse_transmissao (empresa_id, acao, ambiente, sucesso, xml_envio)
        VALUES (v_emp, 'OUTRA', 2, TRUE, '<DPS/>');
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfse: ação inválida em nfse_transmissao deveria ser recusada'; END IF;

    RAISE NOTICE 'OK 013 nfse_emitida e nfse_transmissao';
END $$;

\echo 'TODOS OS TESTES PASSARAM'
