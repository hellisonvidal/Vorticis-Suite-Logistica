-- Fiscal: NF-e 4.00 na SEFAZ e IBS/CBS na NF-e e na NFS-e (migração 089).
DO $$
DECLARE v_emp BIGINT; v_ok BOOLEAN;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM core.parametro_legal WHERE chave = 'IBS_CBS_NFSE' AND vigencia_inicio = DATE '2026-01-01') THEN
        RAISE EXCEPTION 'Parâmetro legal IBS_CBS_NFSE não foi semeado pela migração 089';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM core.parametro_legal WHERE chave = 'IBS_CBS_NFE' AND vigencia_inicio = DATE '2026-01-01') THEN
        RAISE EXCEPTION 'Parâmetro legal IBS_CBS_NFE não foi semeado pela migração 089';
    END IF;

    INSERT INTO core.empresa (cnpj, razao_social, natureza_juridica, cnae_principal, uf, cod_municipio_ibge, data_inicio_ativ,
                              modulo_contabil, modulo_fiscal, modulo_folha, modulo_frota)
    VALUES ('90000089000100', 'Empresa NF-e SEFAZ LTDA', '2062', '4751201', 'SP', '3550308', '2020-01-01', FALSE, TRUE, FALSE, FALSE)
    RETURNING id INTO v_emp;

    -- fiscal.nfse_configuracao agora traz incluir_ibs_cbs = TRUE por padrão
    INSERT INTO fiscal.nfse_configuracao (empresa_id) VALUES (v_emp);
    IF NOT (SELECT incluir_ibs_cbs FROM fiscal.nfse_configuracao WHERE empresa_id = v_emp) THEN
        RAISE EXCEPTION 'nfse: incluir_ibs_cbs padrão deve ser TRUE';
    END IF;

    -- fiscal.nfe_configuracao: ambiente padrão homologação (2) e restrições
    INSERT INTO fiscal.nfe_configuracao (empresa_id) VALUES (v_emp);
    IF (SELECT ambiente FROM fiscal.nfe_configuracao WHERE empresa_id = v_emp) <> 2 THEN
        RAISE EXCEPTION 'nfe: o ambiente padrão deve ser homologação (2)';
    END IF;

    v_ok := FALSE;
    BEGIN UPDATE fiscal.nfe_configuracao SET ambiente = 9 WHERE empresa_id = v_emp;
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfe: ambiente inválido deveria ser recusado'; END IF;

    v_ok := FALSE;
    BEGIN UPDATE fiscal.nfe_configuracao SET crt = 9 WHERE empresa_id = v_emp;
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfe: CRT inválido deveria ser recusado'; END IF;

    -- fiscal.nfe_emitida: chave de 44 dígitos, tipo_emissao (1, 6, 7), unicidade e coerência situação x cancelada_em
    INSERT INTO fiscal.nfe_emitida (empresa_id, ambiente, tipo_emissao, serie, numero, chave, protocolo, emissao, natureza_operacao,
                                    destinatario_documento, destinatario_nome, destinatario_uf, valor_produtos, valor_total,
                                    ibs, cbs, cst_ibs_cbs, class_trib_ibs_cbs, xml_nfe, xml_proc)
    VALUES (v_emp, 2, 6, 1, 1, repeat('4', 44), '135260000000001', now(), 'VENDA DE MERCADORIA',
            '11222333000181', 'Cliente Teste', 'SP', 1000.00, 1000.00, 1.00, 9.00, '000', '000001', '<NFe/>', '<nfeProc/>');

    v_ok := FALSE;
    BEGIN
        INSERT INTO fiscal.nfe_emitida (empresa_id, ambiente, tipo_emissao, serie, numero, chave, protocolo, emissao, natureza_operacao,
                                        destinatario_documento, destinatario_nome, destinatario_uf, valor_produtos, valor_total, xml_nfe, xml_proc)
        VALUES (v_emp, 2, 1, 1, 1, repeat('5', 44), '135260000000002', now(), 'VENDA',
                '11222333000181', 'Cliente Teste', 'SP', 100.00, 100.00, '<NFe/>', '<nfeProc/>');
    EXCEPTION WHEN unique_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfe: número repetido na mesma série/ambiente deveria ser recusado'; END IF;

    v_ok := FALSE;
    BEGIN UPDATE fiscal.nfe_emitida SET tipo_emissao = 8 WHERE empresa_id = v_emp;
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfe: tipo_emissao 8 inválido para NF-e deveria ser recusado'; END IF;

    v_ok := FALSE;
    BEGIN UPDATE fiscal.nfe_emitida SET situacao = 'CANCELADA' WHERE empresa_id = v_emp;
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfe: cancelada sem cancelada_em deveria ser recusada'; END IF;

    v_ok := FALSE;
    BEGIN
        INSERT INTO fiscal.nfe_transmissao (empresa_id, acao, ambiente, xml_envio)
        VALUES (v_emp, 'OUTRA', 2, '<NFe/>');
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfe: ação inválida em nfe_transmissao deveria ser recusada'; END IF;

    RAISE NOTICE 'OK 014 nfe_sefaz e ibs_cbs';
END $$;

\echo 'TODOS OS TESTES PASSARAM'
