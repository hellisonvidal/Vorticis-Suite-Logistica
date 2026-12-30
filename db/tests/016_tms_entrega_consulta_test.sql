-- Ações ENTREGA (110180) e CONSULTA no histórico de transmissões SEFAZ do TMS (migração 091).
DO $$
DECLARE v_emp BIGINT;
BEGIN
    SELECT id INTO v_emp FROM core.empresa WHERE cnpj = '90000090000100';
    INSERT INTO tms.transmissao_sefaz (empresa_id, modelo, documento_id, acao, ambiente, tipo_emissao, cstat, motivo, xml_envio)
    VALUES (v_emp, '57', 1, 'ENTREGA', 2, 1, 135, 'Comprovante de entrega registrado', '<eventoCTe/>'),
           (v_emp, '57', 1, 'CONSULTA', 2, 1, 100, 'Autorizado o uso do CT-e', '<consSitCTe/>');
    RAISE NOTICE 'OK 016 tms entrega e consulta';
END $$;
