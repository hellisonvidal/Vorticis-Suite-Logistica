-- Expansão operacional: bancário, pneus, acertos de motorista, SMTP e backup automático (migração 092).
DO $$
DECLARE v_emp BIGINT; v_pneu BIGINT; v_ok BOOLEAN;
BEGIN
    SELECT id INTO v_emp FROM core.empresa WHERE cnpj = '90000090000100';

    -- Bancário
    INSERT INTO fiscal.conta_bancaria_config (empresa_id, codigo_banco, agencia, conta, carteira, chave_pix)
    VALUES (v_emp, '341', '1234', '56789-0', '109', 'financeiro@vorticis.com.br');

    INSERT INTO fiscal.extrato_movimento (empresa_id, origem, fitid, data_movimento, historico, valor, tipo)
    VALUES (v_emp, 'OFX', 'FIT-001', DATE '2026-06-15', 'TED CLIENTE ALFA', 1500.00, 'C');

    v_ok := FALSE;
    BEGIN
        INSERT INTO fiscal.extrato_movimento (empresa_id, origem, fitid, data_movimento, historico, valor, tipo)
        VALUES (v_emp, 'OFX', 'FIT-001', DATE '2026-06-15', 'DUPLICADO', 1500.00, 'C');
    EXCEPTION WHEN unique_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'extrato_movimento: fitid duplicado deveria falhar'; END IF;

    -- Pneus: EM_USO exige veiculo_id e posicao
    INSERT INTO frota.pneu (empresa_id, numero_fogo, marca, medida, valor_aquisicao, sulco_mm)
    VALUES (v_emp, 'FG-0001', 'Michelin', '295/80R22.5', 2800.00, 16.5) RETURNING id INTO v_pneu;

    v_ok := FALSE;
    BEGIN
        UPDATE frota.pneu SET situacao = 'EM_USO' WHERE id = v_pneu;
    EXCEPTION WHEN check_violation THEN v_ok := TRUE; END;
    IF NOT v_ok THEN RAISE EXCEPTION 'frota.pneu: EM_USO sem veículo/posição deveria falhar'; END IF;

    -- SMTP e Backup
    INSERT INTO core.email_configuracao (empresa_id, servidor_smtp, porta, remetente_email, remetente_nome)
    VALUES (v_emp, 'smtp.empresa.com.br', 587, 'fiscal@empresa.com.br', 'Vorticis Fiscal');
    INSERT INTO core.email_envio (empresa_id, destinatario, assunto, tipo_documento, sucesso)
    VALUES (v_emp, 'cliente@teste.com.br', 'DANFE 1-1', 'NFE', TRUE);

    INSERT INTO core.backup_agendamento (id, pasta_destino, intervalo_horas, retencao_arquivos, ativo)
    VALUES (1, '/var/backups/vorticis', 24, 14, TRUE)
    ON CONFLICT (id) DO UPDATE SET ativo = TRUE;

    IF to_regclass('frota.acerto_motorista') IS NULL OR to_regclass('frota.acerto_item') IS NULL THEN
        RAISE EXCEPTION 'Tabelas de acerto de motorista não criadas';
    END IF;
    RAISE NOTICE 'OK 017 suite expansao operacional';
END $$;
