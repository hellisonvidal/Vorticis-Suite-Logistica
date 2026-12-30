-- Eventos complementares de NF-e, CT-e, MDF-e e averbação de seguro (migração 090).
DO $$
DECLARE v_emp BIGINT; v_nfe BIGINT; v_ok BOOLEAN;
BEGIN
    INSERT INTO core.empresa (cnpj, razao_social, natureza_juridica, cnae_principal, uf, cod_municipio_ibge, data_inicio_ativ,
                              modulo_contabil, modulo_fiscal, modulo_folha, modulo_frota)
    VALUES ('90000090000100', 'Transportadora Eventos LTDA', '2062', '4930202', 'SP', '3550308', '2020-01-01', FALSE, TRUE, FALSE, TRUE)
    RETURNING id INTO v_emp;

    -- NF-e com frete, IPI e ICMS-ST
    INSERT INTO fiscal.nfe_emitida (empresa_id, ambiente, tipo_emissao, serie, numero, chave, protocolo, emissao, natureza_operacao,
                                    destinatario_documento, destinatario_nome, destinatario_uf, valor_produtos, valor_total,
                                    valor_frete, ipi, icms_st, xml_nfe, xml_proc)
    VALUES (v_emp, 2, 1, 1, 1, repeat('5', 44), '135260000000090', now(), 'VENDA DE MERCADORIA',
            '11222333000181', 'Cliente 090', 'SP', 1000.00, 1250.00, 50.00, 100.00, 100.00, '<NFe/>', '<nfeProc/>')
    RETURNING id INTO v_nfe;

    -- Carta de correção de NF-e: exige mínimo de 15 caracteres e sequência 1..20
    INSERT INTO fiscal.nfe_carta_correcao (empresa_id, nfe_id, sequencia, texto, protocolo, xml_evento)
    VALUES (v_emp, v_nfe, 1, 'Correcao do endereco de entrega do destinatario.', '135260000000091', '<retEvento/>');

    v_ok := FALSE;
    BEGIN
        INSERT INTO fiscal.nfe_carta_correcao (empresa_id, nfe_id, sequencia, texto, protocolo, xml_evento)
        VALUES (v_emp, v_nfe, 2, 'Curto demais', '135260000000092', '<retEvento/>');
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfe_carta_correcao: texto com menos de 15 caracteres deveria falhar'; END IF;

    -- Inutilização de faixa: numero_final >= numero_inicial
    INSERT INTO fiscal.nfe_inutilizacao (empresa_id, ambiente, serie, numero_inicial, numero_final, justificativa, protocolo, xml_inutilizacao)
    VALUES (v_emp, 2, 1, 10, 15, 'Salto de numeracao por falha de comunicacao.', '135260000000093', '<retInutNFe/>');

    v_ok := FALSE;
    BEGIN
        INSERT INTO fiscal.nfe_inutilizacao (empresa_id, ambiente, serie, numero_inicial, numero_final, justificativa, protocolo, xml_inutilizacao)
        VALUES (v_emp, 2, 1, 20, 10, 'Faixa invertida nao pode ser aceita no banco.', '135260000000094', '<retInutNFe/>');
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'nfe_inutilizacao: faixa invertida deveria falhar'; END IF;

    -- Novas ações em fiscal.nfe_transmissao e tms.transmissao_sefaz
    INSERT INTO fiscal.nfe_transmissao (empresa_id, acao, ambiente, tipo_emissao, chave, cstat, motivo, xml_envio)
    VALUES (v_emp, 'CONSULTA', 2, 1, repeat('5', 44), 100, 'Autorizado', '<consSitNFe/>'),
           (v_emp, 'CCE', 2, 1, repeat('5', 44), 135, 'Registrado', '<evento/>'),
           (v_emp, 'INUTILIZACAO', 2, 1, NULL, 102, 'Inutilizado', '<inutNFe/>');

    INSERT INTO tms.transmissao_sefaz (empresa_id, modelo, documento_id, acao, ambiente, tipo_emissao, cstat, motivo, xml_envio)
    VALUES (v_emp, '57', 1, 'CCE', 2, 1, 135, 'CC-e registrada', '<eventoCTe/>'),
           (v_emp, '58', 1, 'CONDUTOR', 2, 1, 135, 'Condutor incluido', '<eventoMDFe/>');

    -- Tabelas novas do TMS existem e têm auditoria
    IF to_regclass('tms.cte_carta_correcao') IS NULL OR to_regclass('tms.manifesto_condutor') IS NULL OR to_regclass('tms.cte_averbacao') IS NULL THEN
        RAISE EXCEPTION 'Tabelas da migração 090 no esquema tms não foram criadas';
    END IF;
END $$;
