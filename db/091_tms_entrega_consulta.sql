-- 091: ações ENTREGA (comprovante eletrônico 110180) e CONSULTA (consSitCTe) no histórico de transmissões do TMS.
ALTER TABLE tms.transmissao_sefaz DROP CONSTRAINT IF EXISTS transmissao_sefaz_acao_check;
ALTER TABLE tms.transmissao_sefaz
    ADD CONSTRAINT transmissao_sefaz_acao_check CHECK (acao IN ('AUTORIZACAO', 'CANCELAMENTO', 'ENCERRAMENTO', 'CCE', 'CONDUTOR', 'ENTREGA', 'CONSULTA'));
